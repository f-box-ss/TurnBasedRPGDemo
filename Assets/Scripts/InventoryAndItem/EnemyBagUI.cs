using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 敌人战利品面板（单例）。
/// 点击死亡敌人时弹出，显示该敌人的战利品 ItemSlotUI 列表。
/// 双击槽位拾取到当前选中单位背包，右键弹出转移菜单。
///
/// 使用方式：挂载到 Canvas 下的 EnemyBagPanel 上。
/// 在 Inspector 中配置 ItemSlotUI 容器和关闭按钮。
/// </summary>
public class EnemyBagUI : MonoBehaviour
{
    public static EnemyBagUI Instance { get; private set; }

    [Header("面板")]
    [Tooltip("面板内容根节点（包含 Background、ItemSlotContainer 等视觉元素）。初始 SetActive=false，Open/Close 控制显隐。\n注意：EnemyBagPanel 自身必须保持 active，否则 Awake 不执行、Instance 为 null。")]
    [SerializeField] private GameObject panelRoot;

    [Tooltip("面板背景图（点击关闭？可选）")]
    [SerializeField] private Image panelBackground;

    [Header("定位")]
    [Tooltip("面板相对于尸体屏幕坐标的偏移（像素）。X 正值=右移，Y 正值=上移。")]
    [SerializeField] private Vector2 screenPositionOffset = new Vector2(100f, 0f);

    [Header("敌人信息")]
    [Tooltip("显示敌人名称的文本")]
    [SerializeField] private TextMeshProUGUI enemyNameText;

    [Header("战利品槽位")]
    [Tooltip("ItemSlotUI 槽位的父 Transform")]
    [SerializeField] private Transform slotsParent;

    [Tooltip("右键菜单的 ItemTransferMenu 组件（与 BagUI 共用同一个实例）")]
    [SerializeField] private ItemTransferMenu transferMenu;

    [Header("关闭按钮")]
    [Tooltip("关闭面板的按钮")]
    [SerializeField] private Button closeButton;

    /// <summary>所有战利品槽位（EnemyLootSlotUI[]）</summary>
    private EnemyLootSlotUI[] allSlots;

    /// <summary>当前正在查看的死亡敌人（公开，供 DeadEnemyLootInteraction 判断 toggle 行为）</summary>
    public Unit CurrentDeadEnemy { get; private set; }

    /// <summary>当前面板的 EnemyLoot 数据源（用于拾取后同步）</summary>
    private EnemyLoot currentLootSource;

    /// <summary>面板是否已打开</summary>
    public bool IsOpen { get; private set; }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("EnemyBagUI: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }

        // 收集所有子槽位（includeInactive: true — 面板初始可能是 inactive 状态）
        if (slotsParent != null)
        {
            allSlots = slotsParent.GetComponentsInChildren<EnemyLootSlotUI>(includeInactive: true);
        }

        // 初始隐藏
        if (panelRoot != null)
        {
            panelRoot.SetActive(false);
        }

        // 绑定关闭按钮
        if (closeButton != null)
        {
            closeButton.onClick.AddListener(Close);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    /// <summary>
    /// 更新时检测 Escape 键关闭面板。
    /// </summary>
    private void Update()
    {
        if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
        }
    }

    #region 打开 / 关闭

    /// <summary>
    /// 打开战利品面板，显示指定死亡敌人的战利品。
    /// </summary>
    /// <param name="_enemyLoot">敌人的 EnemyLoot 组件</param>
    /// <param name="_deadEnemy">死亡敌方单位</param>
    public void Open(EnemyLoot _enemyLoot, Unit _deadEnemy)
    {
        if (_enemyLoot == null || _deadEnemy == null)
        {
            return;
        }

        // 若面板已打开，先关闭（切换敌人）
        if (IsOpen)
        {
            Close();
        }

        CurrentDeadEnemy = _deadEnemy;
        currentLootSource = _enemyLoot;

        // 设置敌人名称
        if (enemyNameText != null)
        {
            enemyNameText.text = _deadEnemy.name;
        }

        // 填充战利品槽位
        PopulateSlots(_enemyLoot);

        // 显示面板
        if (panelRoot != null)
        {
            panelRoot.SetActive(true);
        }

        // 将面板定位到死亡敌人尸体的屏幕坐标 + 偏移
        PositionPanelAtEnemy(_deadEnemy);

        IsOpen = true;

        // 打开战利品面板时禁用摄像机缩放
        if (CameraController.Instance != null)
        {
            CameraController.Instance.zoomEnabled = false;
        }

        Debug.Log($"[EnemyBagUI] 打开战利品面板：{_deadEnemy.name}");
    }

    /// <summary>
    /// 将面板 RectTransform 定位到死亡敌人尸体的屏幕坐标 + Inspector 中配置的偏移。
    /// </summary>
    private void PositionPanelAtEnemy(Unit _deadEnemy)
    {
        if (_deadEnemy == null || Camera.main == null)
        {
            return;
        }

        RectTransform panelRect = GetComponent<RectTransform>();
        if (panelRect == null)
        {
            return;
        }

        // 尸体世界坐标 → 屏幕坐标
        Vector3 worldPos = _deadEnemy.transform.position;
        Vector3 screenPos = Camera.main.WorldToScreenPoint(worldPos);

        // 应用偏移
        screenPos.x += screenPositionOffset.x;
        screenPos.y += screenPositionOffset.y;

        panelRect.position = screenPos;
    }

    /// <summary>
    /// 关闭战利品面板。
    /// </summary>
    public void Close()
    {
        // 隐藏视觉内容（恢复到初始 inactive 状态）
        if (panelRoot != null)
        {
            panelRoot.SetActive(false);
        }

        // 关闭战利品面板的同时关闭可能正在显示的右键菜单
        if (transferMenu != null)
        {
            transferMenu.Hide();
        }

        IsOpen = false;
        CurrentDeadEnemy = null;
        currentLootSource = null;

        // 恢复摄像机缩放
        if (CameraController.Instance != null)
        {
            CameraController.Instance.zoomEnabled = true;
        }

        Debug.Log("[EnemyBagUI] 关闭战利品面板。");
    }

    #endregion

    #region 槽位填充

    /// <summary>
    /// 用 EnemyLoot 数据填充 ItemSlotUI 槽位。
    /// 每个非 null 的 ItemData 占用一个槽位。
    /// 槽位数量不足时，多余的物品被忽略。
    /// </summary>
    private void PopulateSlots(EnemyLoot _enemyLoot)
    {
        if (allSlots == null || allSlots.Length == 0)
        {
            Debug.LogWarning("[EnemyBagUI] 未配置战利品槽位！请在 slotsParent 下添加 EnemyLootSlotUI 子物体。");
            return;
        }

        ItemData[] lootItems = _enemyLoot.LootItems;
        if (lootItems == null || lootItems.Length == 0)
        {
            // 没有战利品：清空所有槽位
            for (int i = 0; i < allSlots.Length; i++)
            {
                if (allSlots[i] != null)
                {
                    allSlots[i].CleanUpSlot();
                    allSlots[i].LootItemData = null;
                    allSlots[i].DeadEnemyUnit = null;
                }
            }

            return;
        }

        // 遍历槽位，按顺序填充战利品
        for (int i = 0; i < allSlots.Length; i++)
        {
            EnemyLootSlotUI slot = allSlots[i];
            if (slot == null)
            {
                continue;
            }

            // 确保每个槽位都有 transferMenu 引用（从 EnemyBagUI 注入，不需要在每个槽位 Inspector 单独挂载）
            if (transferMenu != null)
            {
                slot.SetTransferMenu(transferMenu);
            }

            if (i < lootItems.Length && lootItems[i] != null)
            {
                // 创建临时的 InventoryItem 用于显示（不关联任何真实背包）
                InventoryItem displayItem = new InventoryItem(lootItems[i], 1);
                slot.UpdateSlot(displayItem);
                slot.LootItemData = lootItems[i];
                slot.LootIndex = i;
                slot.DeadEnemyUnit = CurrentDeadEnemy;
            }
            else
            {
                slot.CleanUpSlot();
                slot.LootItemData = null;
                slot.LootIndex = -1;
                slot.DeadEnemyUnit = null;
            }
        }
    }

    /// <summary>
    /// 战利品被拾取后的回调。
    /// 将物品从源 EnemyLoot 数据中标记为已拾取，防止关闭重开后重复出现。
    /// 若所有槽位已空则自动关闭面板。
    /// </summary>
    public void OnLootItemPickedUp(EnemyLootSlotUI _slot)
    {
        // 从源数据中标记已拾取（防止关闭重开后重复）
        if (currentLootSource != null && _slot != null && _slot.LootIndex >= 0)
        {
            currentLootSource.MarkItemAsLooted(_slot.LootIndex);
        }

        // 检查是否所有槽位已空
        bool anyLootLeft = false;
        for (int i = 0; i < allSlots.Length; i++)
        {
            if (allSlots[i] != null && allSlots[i].LootItemData != null)
            {
                anyLootLeft = true;
                break;
            }
        }

        if (!anyLootLeft)
        {
            Close();
        }
    }

    #endregion
}
