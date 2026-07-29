using System.Collections.Generic;
using HighlightPlus;
using UnityEngine;

/// <summary>
/// 死亡敌人战利品交互组件。挂载到敌方 Unit 上，敌人死亡后启用。
/// 负责：鼠标悬停白色高亮 + 点击打开 EnemyBagUI。
/// 模仿 ItemObject 的悬停/点击模式，在 Update 中轮询射线检测。
/// </summary>
[RequireComponent(typeof(Unit))]
public class DeadEnemyLootInteraction : MonoBehaviour
{
    [Header("战利品交互")]
    [Tooltip("悬停时的高亮颜色（白色）")]
    [SerializeField] private Color hoverHighlightColor = Color.white;

    [Tooltip("死亡后启用的碰撞体（放在 Unit 子物体上，贴近地面，尺寸覆盖躺下尸体）。\n不配置则回退到 GetComponent<Collider>()。")]
    [SerializeField] private Collider lootCollider;

    private Unit unit;
    private HighlightEffect highlightEffect;
    private EnemyLoot enemyLoot;

    /// <summary>死亡后切换到的层级索引（"DeadUnit" 层，用于射线检测）</summary>
    private int deadUnitLayer;

    /// <summary>"DeadUnit" 层的 LayerMask（射线检测用）</summary>
    private int deadUnitLayerMask;

    /// <summary>鼠标是否悬浮在死亡敌人上</summary>
    private bool mouseHovering;

    /// <summary>是否已启用战利品交互（敌人死亡后设为 true）</summary>
    private bool isLootable;

    /// <summary>正在等待单位移动到尸体旁后打开面板，防止重复触发</summary>
    private bool isPendingOpen;

    /// <summary>正在前来拾取战利品的单位</summary>
    private Unit pendingUnit;

    private void Awake()
    {
        unit = GetComponent<Unit>();
        enemyLoot = GetComponent<EnemyLoot>();

        // 获取敌人身上的 HighlightPlus 组件（与 UnitSelectedSystem 共用）
        highlightEffect = GetComponentInChildren<HighlightEffect>();

        // 若未手动配置战利品碰撞体，回退到 Unit 根节点的 Collider
        if (lootCollider == null)
        {
            lootCollider = GetComponent<Collider>();
        }

        // 缓存 "DeadUnit" 层级
        deadUnitLayer = LayerMask.NameToLayer("DeadUnit");
        if (deadUnitLayer < 0)
        {
            Debug.LogError("[DeadEnemyLootInteraction] 未找到 \"DeadUnit\" 层级！请在 Edit → Project Settings → Tags and Layers 中添加 DeadUnit 层。", this);
        }

        deadUnitLayerMask = 1 << deadUnitLayer;
    }

    /// <summary>
    /// 启用战利品交互（由 UnitDeadState 在敌人死亡时调用）。
    /// 重新启用碰撞体用于鼠标检测，激活高亮组件。
    /// </summary>
    public void EnableLootInteraction()
    {
        if (!unit.GetIsEnemy())
        {
            return;
        }

        // 只有有战利品的敌人才可交互
        if (enemyLoot == null || !enemyLoot.HasAnyLoot)
        {
            return;
        }

        isLootable = true;

        // 重新启用碰撞体用于鼠标检测，并切换到 DeadUnit 层
        if (lootCollider != null)
        {
            lootCollider.enabled = true;

            if (deadUnitLayer >= 0)
            {
                lootCollider.gameObject.layer = deadUnitLayer;
            }
        }

        // 确保高亮组件存在且初始关闭
        if (highlightEffect != null)
        {
            highlightEffect.highlighted = false;
        }
    }

    private void Update()
    {
        if (!isLootable)
        {
            return;
        }

        // ──── 1. 鼠标悬浮检测 ────
        mouseHovering = false;
        if (lootCollider != null && lootCollider.enabled && Camera.main != null)
        {
            Ray hoverRay = Camera.main.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(hoverRay, out RaycastHit hit, float.MaxValue, deadUnitLayerMask))
            {
                if (hit.transform == transform || hit.transform.IsChildOf(transform))
                {
                    mouseHovering = true;
                }
            }
        }

        // ──── 2. 应用高亮：鼠标悬浮时白色 ────
        if (highlightEffect != null)
        {
            if (mouseHovering && !highlightEffect.highlighted)
            {
                // 保存原始颜色，切换到白色
                highlightEffect.outlineColor = hoverHighlightColor;
                highlightEffect.UpdateMaterialProperties();
                highlightEffect.highlighted = true;
            }
            else if (!mouseHovering && highlightEffect.highlighted)
            {
                highlightEffect.highlighted = false;
            }
        }

        // ──── 3. 点击检测 ────
        if (!mouseHovering)
        {
            return;
        }

        if (!Input.GetMouseButtonDown(0))
        {
            return;
        }

        // 若鼠标在 UI 上（如 EnemyBagUI 面板/ItemSlotUI），不处理点击尸体，防止误触其他尸体
        if (UnityEngine.EventSystems.EventSystem.current != null
            && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        // 正在等待移动完成后打开面板，不重复处理
        if (isPendingOpen)
        {
            return;
        }

        // 点击死亡敌人 → 先移动到尸体旁，再打开战利品面板（与 ItemObject 拾取流程一致）
        HandleLootClick();
    }

    /// <summary>
    /// 处理点击战利品尸体：
    /// - 若单位已在邻格 → 直接打开面板
    /// - 否则 → 寻路到尸体最近的可行走邻格 → onMoveComplete 回调打开面板
    /// 模仿 ItemObject 的点击移动拾取流程。
    /// </summary>
    private void HandleLootClick()
    {
        Unit selectedUnit = UnitSelectedSystem.Instance != null
            ? UnitSelectedSystem.Instance.selectedUnit
            : null;

        if (selectedUnit == null || selectedUnit.GetIsEnemy())
        {
            return;
        }

        // 非 IdleState（ChantState / ReadyToAttackState 等）下不响应尸体点击，优先处理战斗目标
        if (!(selectedUnit.stateMachine.currentState is UnitIdleState))
        {
            return;
        }

        if (HexGridManager.Instance == null)
        {
            return;
        }

        // 回合制下：非当前行动单位不可移动
        bool isTurnBased = GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased;

        if (isTurnBased)
        {
            if (TurnManager.Instance == null
                || TurnManager.Instance.CurrentTurnUnit != selectedUnit)
            {
                return;
            }
        }

        // 获取尸体网格坐标
        HexCoordinates corpseGridPos = HexGridManager.Instance.GetGridPosition(transform.position);

        // 已在尸体邻格（距离 ≤ 1）→ 直接打开面板
        if (selectedUnit.currentGridPos.DistanceTo(corpseGridPos) <= 1)
        {
            OpenBagOrToggle();
            return;
        }

        // 寻找尸体周围最近的可行走邻格
        HexCoordinates? targetHex = FindNearestWalkableAdjacentHex(selectedUnit, corpseGridPos);
        if (!targetHex.HasValue)
        {
            Debug.Log("[DeadEnemyLootInteraction] 尸体周围没有可行走的邻格。");
            return;
        }

        // 寻路到目标邻格
        List<HexCoordinates> path = selectedUnit.pathfinding.FindPath(
            selectedUnit.currentGridPos, targetHex.Value);

        if (!selectedUnit.pathfinding.HasPath() || path.Count <= 1)
        {
            Debug.Log("[DeadEnemyLootInteraction] 无法到达尸体旁的格子。");
            return;
        }

        int moveSteps = path.Count - 1;

        // 回合制下：检查移动距离并消耗 AP
        if (isTurnBased)
        {
            UnitActionPoints ap = selectedUnit.GetComponent<UnitActionPoints>();
            if (ap == null || !ap.CanMoveDistance(moveSteps))
            {
                return;
            }

            ap.ConsumeMove(moveSteps);
        }

        // 标记等待移动完成
        isPendingOpen = true;
        pendingUnit = selectedUnit;

        // 注册移动完成回调：到达后打开战利品面板
        selectedUnit.onMoveComplete = () =>
        {
            if (isPendingOpen && EnemyBagUI.Instance != null)
            {
                OpenBagOrToggle();
            }

            isPendingOpen = false;
            pendingUnit = null;
        };

        // 设置移动路径
        selectedUnit.currentPath = path;
        selectedUnit.pathIndex = 1;
        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            selectedUnit.targetPosition = firstWaypoint.worldCenter;
        }

        // 切换到移动状态
        selectedUnit.stateMachine.ChangeState(selectedUnit.moveState);
    }

    /// <summary>
    /// 打开战利品面板（或同一尸体 toggle 关闭）。
    /// 抽取为独立方法，直接打开和移动回调共用。
    /// </summary>
    private void OpenBagOrToggle()
    {
        if (EnemyBagUI.Instance == null)
        {
            return;
        }

        // 若面板已打开且是同一敌人，关闭面板（toggle 行为）
        if (EnemyBagUI.Instance.IsOpen && EnemyBagUI.Instance.CurrentDeadEnemy == unit)
        {
            EnemyBagUI.Instance.Close();
            return;
        }

        EnemyBagUI.Instance.Open(enemyLoot, unit);
    }

    /// <summary>
    /// 寻找尸体周围最近的可行走邻格（6 个方向中距 selectedUnit 当前格最近者）。
    /// 返回 null 表示尸体周围没有可行走的格子。
    /// </summary>
    private HexCoordinates? FindNearestWalkableAdjacentHex(Unit _selectedUnit, HexCoordinates _corpseGridPos)
    {
        HexCoordinates? best = null;
        int bestDist = int.MaxValue;

        for (int dir = 0; dir < 6; dir++)
        {
            HexCoordinates neighbor = _corpseGridPos.GetNeighbor(dir);
            HexCell cell = HexGridManager.Instance.GetCell(neighbor);
            if (cell == null || !cell.walkable)
            {
                continue;
            }

            int dist = _selectedUnit.currentGridPos.DistanceTo(neighbor);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = neighbor;
            }
        }

        return best;
    }

    private void OnDisable()
    {
        // 组件禁用时关闭高亮
        if (highlightEffect != null)
        {
            highlightEffect.highlighted = false;
        }

        mouseHovering = false;
    }

}
