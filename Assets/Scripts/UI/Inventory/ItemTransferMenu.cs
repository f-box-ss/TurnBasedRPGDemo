using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 物品右键菜单：
/// - 第一行：动作按钮（消耗品 → "使用"、装备 → "装备"）
/// - 后续行：单位转移按钮（"给 UnitX"）
///
/// 使用方式：挂载到 PartyInventoryUI Canvas 下的菜单 Panel 上。
/// 需要在 Inspector 中配置 buttonPrefab、buttonsContainer、backgroundBlocker。
/// </summary>
public class ItemTransferMenu : MonoBehaviour
{
    [Header("按钮模板")]
    [Tooltip("菜单按钮预制体（需有 Button + TMP Text 子节点）")]
    [SerializeField] private GameObject buttonPrefab;

    [Header("按钮容器")]
    [Tooltip("按钮排列的父 Transform（需挂 VerticalLayoutGroup + ContentSizeFitter）")]
    [SerializeField] private Transform buttonsContainer;

    [Header("位置")]
    [Tooltip("菜单相对槽位右下角的偏移（像素），X 正值=更右，Y 负值=更下")]
    [SerializeField] private Vector2 positionOffset = new Vector2(0f, 0f);

    [Header("点击空白关闭")]
    [Tooltip("菜单背后的透明全屏 Image，点击时关闭菜单")]
    [SerializeField] private Image backgroundBlocker;

    [Header("丢弃")]
    [Tooltip("ItemObject 预制体（丢弃物品时在角色脚下生成）")]
    [SerializeField] private GameObject itemObjectPrefab;

    [Tooltip("生成的 ItemObject 父容器（不设置则直接放在场景根下）")]
    [SerializeField] private Transform itemObjectContainer;

    /// <summary>当前待操作的物品数据</summary>
    private ItemData currentItemData;

    /// <summary>物品来源单位（物品当前所属）</summary>
    private Unit fromUnit;

    /// <summary>当前物品的堆叠数</summary>
    private int currentStackSize;

    /// <summary>生成的按钮实例列表（菜单关闭时销毁）</summary>
    private readonly List<GameObject> spawnedButtons = new List<GameObject>();

    private void Awake()
    {
        // 初始隐藏
        if (backgroundBlocker != null)
        {
            backgroundBlocker.gameObject.SetActive(false);
        }

        gameObject.SetActive(false);
    }

    /// <summary>
    /// 显示右键菜单。
    /// </summary>
    /// <param name="_itemData">要操作的物品数据</param>
    /// <param name="_fromUnit">物品当前所属单位</param>
    /// <param name="_screenPosition">菜单锚点屏幕坐标（ItemSlotUI 右下角）</param>
    /// <param name="_stackSize">物品当前堆叠数</param>
    public void Show(ItemData _itemData, Unit _fromUnit, Vector2 _screenPosition, int _stackSize = 1)
    {
        if (_itemData == null || _fromUnit == null)
        {
            return;
        }

        currentItemData = _itemData;
        fromUnit = _fromUnit;
        currentStackSize = _stackSize;

        // 先激活 GameObject（确保子层级 activeInHierarchy），再生成按钮。
        // 顺序反了会导致 Instantiate 在禁用父层级下创建出 inactive 的按钮副本。
        gameObject.SetActive(true);

        if (backgroundBlocker != null)
        {
            backgroundBlocker.gameObject.SetActive(true);
        }

        // 1. 动作按钮（第一行）
        BuildActionButton();

        // 2. 单位转移按钮（后续行）
        BuildUnitButtons();

        // 3. 丢弃按钮（固定最后一行）
        BuildDiscardButton();

        // 定位到槽位右下角 + 可调偏移
        RectTransform rect = GetComponent<RectTransform>();
        if (rect != null)
        {
            rect.position = _screenPosition + positionOffset;
        }
    }

    /// <summary>
    /// 关闭菜单并清理按钮。
    /// </summary>
    public void Hide()
    {
        ClearButtons();
        currentItemData = null;
        fromUnit = null;
        currentStackSize = 1;

        if (backgroundBlocker != null)
        {
            backgroundBlocker.gameObject.SetActive(false);
        }

        gameObject.SetActive(false);
    }

    /// <summary>
    /// 点击空白区域关闭菜单（由 backgroundBlocker 的 Button 或 EventTrigger 触发）。
    /// </summary>
    public void OnClickBackground()
    {
        Hide();
    }

    /// <summary>
    /// 生成第一行动作按钮。
    /// 消耗品 → "使用"；装备 → "装备"；材料 → 无动作按钮。
    /// </summary>
    private void BuildActionButton()
    {
        if (currentItemData == null)
        {
            return;
        }

        string actionLabel = null;
        System.Action onClickAction = null;

        // 消耗品 → "使用 (目标角色名)"
        if (currentItemData.itemType == ItemType.Consumable)
        {
            Unit targetUnit = PartyInventoryUI.Instance != null
                ? PartyInventoryUI.Instance.DisplayedUnit
                : null;
            string targetName = targetUnit != null ? targetUnit.name : "???";
            actionLabel = $"使用 ({targetName})";
            onClickAction = OnUseClicked;
        }
        // 技能书 → "使用 (目标角色名)"
        else if (currentItemData.itemType == ItemType.SkillBook)
        {
            Unit targetUnit = PartyInventoryUI.Instance != null
                ? PartyInventoryUI.Instance.DisplayedUnit
                : null;
            string targetName = targetUnit != null ? targetUnit.name : "???";
            actionLabel = $"使用 ({targetName})";
            onClickAction = OnUseSkillBookClicked;
        }
        // 装备 → "装备"
        else if (currentItemData.itemType == ItemType.Equipment)
        {
            actionLabel = "装备";
            onClickAction = OnEquipClicked;
        }

        if (string.IsNullOrEmpty(actionLabel))
        {
            return;
        }

        GameObject buttonObj = Instantiate(buttonPrefab, buttonsContainer);
        buttonObj.SetActive(true);
        spawnedButtons.Add(buttonObj);

        TextMeshProUGUI label = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
        if (label != null)
        {
            label.text = actionLabel;
        }

        Button btn = buttonObj.GetComponent<Button>();
        if (btn != null)
        {
            btn.onClick.AddListener(() => onClickAction?.Invoke());
        }
    }

    /// <summary>
    /// "使用"按钮回调：对左侧面板选中的角色使用消耗品，消耗 1 个堆叠。
    /// </summary>
    private void OnUseClicked()
    {
        if (currentItemData == null || fromUnit == null)
        {
            Hide();
            return;
        }

        ItemData_Consumable consumable = currentItemData as ItemData_Consumable;
        if (consumable == null)
        {
            Hide();
            return;
        }

        // 使用目标 = 左侧面板当前显示的角色（UnitToggleItemInInventory 选中）
        Unit targetUnit = PartyInventoryUI.Instance != null
            ? PartyInventoryUI.Instance.DisplayedUnit
            : null;

        if (targetUnit == null)
        {
            Hide();
            return;
        }

        // 对目标单位使用消耗品
        consumable.Use(targetUnit);

        // 从物品所属背包消耗 1 个堆叠
        InventoryData inventory = PartyInventoryManager.Instance.GetInventory(fromUnit);
        inventory.RemoveItem(currentItemData);

        // 刷新 UI
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshAllBags();
            PartyInventoryUI.Instance.ShowUnitPanel(targetUnit);
        }

        Hide();
    }

    /// <summary>
    /// "装备"按钮回调：将装备穿到左侧面板当前显示的单位身上。
    /// 效果与双击 ItemSlotUI 装备相同。
    /// </summary>
    private void OnEquipClicked()
    {
        if (currentItemData == null || fromUnit == null)
        {
            Hide();
            return;
        }

        // 装备到左侧面板当前显示的单位
        Unit targetUnit = PartyInventoryUI.Instance != null
            ? PartyInventoryUI.Instance.DisplayedUnit
            : null;

        if (targetUnit == null)
        {
            Hide();
            return;
        }

        // 从物品所在背包移除
        InventoryData fromInventory = PartyInventoryManager.Instance.GetInventory(fromUnit);
        fromInventory.RemoveItem(currentItemData);

        // 装备到目标单位
        InventoryData toInventory = PartyInventoryManager.Instance.GetInventory(targetUnit);
        toInventory.EquipItem(currentItemData);

        // 刷新 UI
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshAllBags();
            PartyInventoryUI.Instance.ShowUnitPanel(targetUnit);
        }

        Hide();
    }

    /// <summary>
    /// "使用技能书"回调：对左侧面板选中的角色使用技能书，教授新技能。
    /// 若目标角色已有该技能（enabled=true），技能书不消耗。
    /// </summary>
    private void OnUseSkillBookClicked()
    {
        if (currentItemData == null || fromUnit == null)
        {
            Hide();
            return;
        }

        ItemData_SkillBook skillBook = currentItemData as ItemData_SkillBook;
        if (skillBook == null)
        {
            Hide();
            return;
        }

        // 使用目标 = 左侧面板当前显示的角色
        Unit targetUnit = PartyInventoryUI.Instance != null
            ? PartyInventoryUI.Instance.DisplayedUnit
            : null;

        if (targetUnit == null)
        {
            Hide();
            return;
        }

        // 尝试教授技能。false = 已有技能或组件缺失，不消耗书
        bool used = skillBook.Use(targetUnit);
        if (!used)
        {
            Hide();
            return;
        }

        // 从物品所属背包移除技能书
        InventoryData inventory = PartyInventoryManager.Instance.GetInventory(fromUnit);
        inventory.RemoveItem(currentItemData);

        // 刷新仓库面板
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshAllBags();
            PartyInventoryUI.Instance.ShowUnitPanel(targetUnit);
        }

        // 刷新技能槽 UI：新习得技能应出现在技能栏上
        if (SkillManager.Instance != null)
        {
            SkillManager.Instance.RefreshSkillUI();
        }

        Hide();
    }

    /// <summary>
    /// 遍历所有友方存活单位，为除 fromUnit 外的每个单位生成一个转移按钮。
    /// </summary>
    private void BuildUnitButtons()
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0)
        {
            return;
        }

        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit targetUnit = friendlies[i];
            if (targetUnit == null || targetUnit == fromUnit)
            {
                continue;
            }

            GameObject buttonObj = Instantiate(buttonPrefab, buttonsContainer);
            // 无论模板本身是否禁用，生成的实例必须激活
            buttonObj.SetActive(true);
            spawnedButtons.Add(buttonObj);

            // 设置按钮文字
            TextMeshProUGUI label = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null)
            {
                label.text = $"给 {targetUnit.name}";
            }

            // 绑定点击事件
            Button btn = buttonObj.GetComponent<Button>();
            if (btn != null)
            {
                Unit capturedUnit = targetUnit; // 闭包捕获
                btn.onClick.AddListener(() => OnUnitButtonClicked(capturedUnit));
            }
        }
    }

    /// <summary>
    /// 生成"丢弃"按钮（固定最后一行）。
    /// 点击后从背包中移除该物品整组，并在角色脚下生成 ItemObject。
    /// </summary>
    private void BuildDiscardButton()
    {
        if (currentItemData == null)
        {
            return;
        }

        GameObject buttonObj = Instantiate(buttonPrefab, buttonsContainer);
        buttonObj.SetActive(true);
        spawnedButtons.Add(buttonObj);

        // 按钮文字：显示堆叠数
        TextMeshProUGUI label = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
        if (label != null)
        {
            if (currentStackSize > 1)
            {
                label.text = $"丢弃 ({currentStackSize})";
            }
            else
            {
                label.text = "丢弃";
            }
        }

        Button btn = buttonObj.GetComponent<Button>();
        if (btn != null)
        {
            btn.onClick.AddListener(OnDiscardClicked);
        }
    }

    /// <summary>
    /// "丢弃"按钮回调：从背包整组移除物品，在角色脚下生成 ItemObject。
    /// </summary>
    private void OnDiscardClicked()
    {
        if (currentItemData == null || fromUnit == null)
        {
            Hide();
            return;
        }

        // 1. 从背包整组移除
        InventoryData inventory = PartyInventoryManager.Instance.GetInventory(fromUnit);
        inventory.RemoveItemCompletely(currentItemData);

        // 2. 在角色脚下生成 ItemObject
        if (itemObjectPrefab != null)
        {
            // 获取角色脚下地面位置
            Vector3 dropPosition = fromUnit.transform.position;

            // 尝试对齐到地面
            if (HexGridManager.Instance != null)
            {
                HexCell cell = HexGridManager.Instance.GetCell(fromUnit.currentGridPos);
                if (cell != null)
                {
                    dropPosition = cell.worldCenter;
                }
            }

            GameObject itemObj = Instantiate(itemObjectPrefab, dropPosition, Quaternion.identity,
                itemObjectContainer != null ? itemObjectContainer : null);
            ItemObject itemObject = itemObj.GetComponent<ItemObject>();
            if (itemObject != null)
            {
                itemObject.Initialize(currentItemData, currentStackSize);
            }
        }
        else
        {
            Debug.LogWarning("[ItemTransferMenu] itemObjectPrefab 未配置，物品已从背包移除但未在世界上生成。请在 Inspector 中拖入 ItemObject 预制体。", this);
        }

        // 3. 刷新 UI
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshAllBags();
        }

        Hide();
    }

    /// <summary>
    /// 单位按钮点击回调：执行物品转移。
    /// </summary>
    private void OnUnitButtonClicked(Unit _toUnit)
    {
        if (currentItemData == null || fromUnit == null || _toUnit == null)
        {
            Hide();
            return;
        }

        // 执行转移
        PartyInventoryManager.Instance.TransferItem(fromUnit, _toUnit, currentItemData);

        // 刷新 UI
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshAllBags();
        }

        Hide();
    }

    /// <summary>
    /// 显示战利品右键菜单（用于 EnemyLootSlotUI）。
    /// 与普通背包菜单不同：第一项固定为"拾取"，不需要 fromUnit。
    /// </summary>
    /// <param name="_itemData">战利品数据</param>
    /// <param name="_screenPosition">菜单锚点屏幕坐标</param>
    /// <param name="_onPickUp">点击"拾取"时的回调</param>
    /// <param name="_onTransfer">点击"给 UnitX"时的回调，参数为目标 Unit</param>
    public void ShowLootMenu(ItemData _itemData, Vector2 _screenPosition,
        System.Action _onPickUp, System.Action<Unit> _onTransfer)
    {
        if (_itemData == null)
        {
            return;
        }

        currentItemData = _itemData;
        fromUnit = null;  // 战利品无来源单位
        currentStackSize = 1;

        gameObject.SetActive(true);

        if (backgroundBlocker != null)
        {
            backgroundBlocker.gameObject.SetActive(true);
        }

        // 1. "拾取"按钮（第一行）
        BuildPickUpButton(_onPickUp);

        // 2. 单位转移按钮（后续行）
        BuildLootUnitButtons(_onTransfer);

        // 定位
        RectTransform rect = GetComponent<RectTransform>();
        if (rect != null)
        {
            rect.position = _screenPosition + positionOffset;
        }
    }

    /// <summary>生成"拾取"按钮</summary>
    private void BuildPickUpButton(System.Action _onPickUp)
    {
        if (currentItemData == null)
        {
            return;
        }

        GameObject buttonObj = Instantiate(buttonPrefab, buttonsContainer);
        buttonObj.SetActive(true);
        spawnedButtons.Add(buttonObj);

        TextMeshProUGUI label = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
        if (label != null)
        {
            label.text = "拾取";
        }

        Button btn = buttonObj.GetComponent<Button>();
        if (btn != null)
        {
            btn.onClick.AddListener(() =>
            {
                _onPickUp?.Invoke();
                Hide();
            });
        }
    }

    /// <summary>生成战利品转移按钮（"给 UnitX"，不排除任何友方单位）</summary>
    private void BuildLootUnitButtons(System.Action<Unit> _onTransfer)
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0)
        {
            return;
        }

        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit targetUnit = friendlies[i];
            if (targetUnit == null)
            {
                continue;
            }

            UnitStats stats = targetUnit.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            GameObject buttonObj = Instantiate(buttonPrefab, buttonsContainer);
            buttonObj.SetActive(true);
            spawnedButtons.Add(buttonObj);

            TextMeshProUGUI label = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null)
            {
                label.text = $"给 {targetUnit.name}";
            }

            Button btn = buttonObj.GetComponent<Button>();
            if (btn != null)
            {
                Unit captured = targetUnit;
                btn.onClick.AddListener(() =>
                {
                    _onTransfer?.Invoke(captured);
                    Hide();
                });
            }
        }
    }

    /// <summary>销毁所有已生成的按钮实例</summary>
    private void ClearButtons()
    {
        for (int i = 0; i < spawnedButtons.Count; i++)
        {
            if (spawnedButtons[i] != null)
            {
                Destroy(spawnedButtons[i]);
            }
        }

        spawnedButtons.Clear();
    }
}
