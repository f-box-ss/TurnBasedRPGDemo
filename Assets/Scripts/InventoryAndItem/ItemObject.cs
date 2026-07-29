using System.Collections.Generic;
using HighlightPlus;
using UnityEngine;

public class ItemObject : MonoBehaviour
{
    [SerializeField] private ItemData itemData;
    [SerializeField] private LayerMask itemLayerMask;

    [Header("堆叠")]
    [Tooltip("拾取时恢复的堆叠数（丢弃物品时由 ItemTransferMenu 设置）")]
    [SerializeField] private int stackSize = 1;

    private GameObject model;
    private Collider itemCollider;
    private HighlightEffect highlightEffect;

    /// <summary>正在等待单位移动到物品格后拾取，防止重复触发</summary>
    private bool isPendingPickup;

    /// <summary>正在前来拾取的单位</summary>
    private Unit pendingUnit;

    /// <summary>鼠标是否悬浮在物品上</summary>
    private bool mouseHovering;

    /// <summary>缓存的网格坐标（物品不移动，仅计算一次）</summary>
    private HexCoordinates? cachedGridPos;

    /// <summary>Alt 高亮的最远六边形距离（环数）</summary>
    private const int AltHighlightRange = 10;

    /// <summary>拾取时恢复的堆叠数</summary>
    public int StackSize
    {
        get { return stackSize; }
        set { stackSize = Mathf.Max(1, value); }
    }

    /// <summary>物品数据（只读）</summary>
    public ItemData ItemData => itemData;

    private void Start()
    {
        // 若 itemData 已设置（预制体中预设），初始化模型
        if (itemData != null && itemData.itemModel != null)
        {
            model = Instantiate(itemData.itemModel, transform);
        }

        itemCollider = GetComponentInChildren<Collider>();

        // 获取子节点的 HighlightEffect，初始关闭高亮
        highlightEffect = GetComponentInChildren<HighlightEffect>();
        if (highlightEffect != null)
        {
            highlightEffect.highlighted = false;
        }
    }

    /// <summary>
    /// 运行时初始化物品数据与模型（用于丢弃等动态生成场景）。
    /// 必须在 Instantiate 后立刻调用，替换预制体上的默认空数据。
    /// </summary>
    /// <param name="data">物品 ScriptableObject 数据</param>
    /// <param name="stack">堆叠数</param>
    public void Initialize(ItemData data, int stack)
    {
        itemData = data;
        stackSize = Mathf.Max(1, stack);

        // 清理旧模型（如果有），重新实例化新模型
        if (model != null)
        {
            Destroy(model);
        }

        if (itemData != null && itemData.itemModel != null)
        {
            model = Instantiate(itemData.itemModel, transform);
        }

        // 重新获取子节点的组件（模型已更换）
        itemCollider = GetComponentInChildren<Collider>();
        highlightEffect = GetComponentInChildren<HighlightEffect>();
        if (highlightEffect != null)
        {
            highlightEffect.highlighted = false;
        }

        // 重置拾取状态
        isPendingPickup = false;
        pendingUnit = null;
        cachedGridPos = null;
    }

    private void Update()
    {
        // ──── 1. 鼠标悬浮检测：射线轮询（避免 OnMouseEnter/Exit 在子物体 collider 间的闪烁）────
        mouseHovering = false;
        if (itemCollider != null && itemCollider.enabled && Camera.main != null)
        {
            Ray hoverRay = Camera.main.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(hoverRay, out RaycastHit hit, float.MaxValue, itemLayerMask))
            {
                if (hit.transform == transform || hit.transform.IsChildOf(transform))
                {
                    mouseHovering = true;
                }
            }
        }

        // ──── 2. Alt 距离检测 ────
        bool altInRange = false;
        if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
        {
            Unit selectedUnit = UnitSelectedSystem.Instance != null
                ? UnitSelectedSystem.Instance.selectedUnit
                : null;

            if (selectedUnit != null && HexGridManager.Instance != null)
            {
                if (!cachedGridPos.HasValue)
                {
                    cachedGridPos = HexGridManager.Instance.GetGridPosition(transform.position);
                }

                int dist = cachedGridPos.Value.DistanceTo(selectedUnit.currentGridPos);
                altInRange = dist <= AltHighlightRange;
            }
        }

        // ──── 3. 应用高亮：鼠标悬浮 或 Alt 范围内 任意满足即亮 ────
        bool shouldHighlight = mouseHovering || altInRange;
        if (highlightEffect != null && highlightEffect.highlighted != shouldHighlight)
        {
            highlightEffect.highlighted = shouldHighlight;
        }

        // ──── 4. 拾取逻辑 ────
        if (isPendingPickup)
        {
            return;
        }

        if (!InputManager.Instance.IsMouseButtonDownLeft())
        {
            return;
        }

        Unit currentUnit = UnitSelectedSystem.Instance.selectedUnit;

        if (currentUnit == null)
        {
            return;
        }

        // 非 IdleState（ChantState / ReadyToAttackState 等）下不响应物品点击，优先处理战斗目标
        if (!(currentUnit.stateMachine.currentState is UnitIdleState))
        {
            return;
        }

        Ray ray = Camera.main.ScreenPointToRay(InputManager.Instance.GetMouseScreenPosition());

        if (!Physics.Raycast(ray, out RaycastHit raycastHit, float.MaxValue, itemLayerMask))
        {
            return;
        }

        if (raycastHit.transform != transform && !raycastHit.transform.IsChildOf(transform))
        {
            return;
        }

        if (HexGridManager.Instance == null)
        {
            return;
        }

        // 获取物品所在网格坐标
        HexCoordinates itemGridPos = HexGridManager.Instance.GetGridPosition(transform.position);

        // 已在物品所在格 → 直接拾取
        if (currentUnit.currentGridPos.Equals(itemGridPos))
        {
            PickUp(currentUnit);
            return;
        }

        // 检查是否可以到达物品所在格
        List<HexCoordinates> path = currentUnit.pathfinding.FindPath(
            currentUnit.currentGridPos, itemGridPos);

        if (!currentUnit.pathfinding.HasPath())
        {
            return;
        }

        if (path.Count <= 1)
        {
            return;
        }

        int moveSteps = path.Count - 1;

        // 回合制下：检查移动距离 + 状态门控
        bool isTurnBased = GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased;

        if (isTurnBased)
        {
            // 非当前行动单位不可移动
            if (TurnManager.Instance == null
                || TurnManager.Instance.CurrentTurnUnit != currentUnit)
            {
                return;
            }

            // 如果单位已在 MoveState（说明 IdleState 已抢先处理了同一帧的点击），
            // 只追加拾取回调到已有的移动上，不发起二次移动
            if (currentUnit.stateMachine.currentState is UnitMoveState)
            {
                if (itemCollider != null)
                {
                    itemCollider.enabled = false;
                }
                isPendingPickup = true;
                pendingUnit = currentUnit;
                currentUnit.onMoveComplete = () => PickUp(pendingUnit);
                return;
            }

            // 非 IdleState 不可移动
            if (!(currentUnit.stateMachine.currentState is UnitIdleState))
            {
                return;
            }

            // 检查移动距离是否在每次行动上限内
            UnitActionPoints ap = currentUnit.GetComponent<UnitActionPoints>();
            if (ap == null || !ap.CanMoveDistance(moveSteps))
            {
                return;
            }

            // 消耗 1 AP
            ap.ConsumeMove(moveSteps);
        }

        // 可以到达 → 隐藏物品并标记等待，避免重复点击
        if (itemCollider != null)
        {
            itemCollider.enabled = false;
        }
        isPendingPickup = true;
        pendingUnit = currentUnit;

        // 注册移动完成回调：单位到达后自动拾取
        currentUnit.onMoveComplete = () => PickUp(pendingUnit);

        // 设置移动路径
        currentUnit.currentPath = path;
        currentUnit.pathIndex = 1;
        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            currentUnit.targetPosition = firstWaypoint.worldCenter;
        }

        // 切换到移动状态
        currentUnit.stateMachine.ChangeState(currentUnit.moveState);
    }

    private void PickUp(Unit currentUnit)
    {
        if (currentUnit == null)
        {
            return;
        }

        InventoryData inventoryData = PartyInventoryManager.Instance.GetInventory(currentUnit);
        inventoryData.AddItemWithStack(itemData, stackSize);

        PartyInventoryUI.Instance.RefreshUnitBag(currentUnit);

        Destroy(gameObject);
    }
}
