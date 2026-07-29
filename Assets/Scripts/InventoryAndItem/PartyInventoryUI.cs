using System;
using System.Collections.Generic;
using UnityEngine;

public class PartyInventoryUI : MonoBehaviour
{
    public enum BagFilterType
    {
        All,        // 显示全部
        Weapons,    // 武器
        Equipments, // 全部装备
        Armors,     // 护甲
        Helmets,    // 头盔
        Shoes,      // 鞋子
        Gloves,     // 手套
        Rings,      // 戒指
        Amulets,    // 护符
        SkillBook,  // 技能书
        Consumable, // 消耗品
        Materials   // 材料
    }

    [Header("筛选按钮")]
    [SerializeField] private BagFilterType currentFilter = BagFilterType.All;

    [Tooltip("分类按钮容器（默认隐藏，点击分类按钮时切换显示/隐藏）")]
    [SerializeField] private GameObject typeButtonContainer;

    public static PartyInventoryUI Instance;

    private List<Unit> partyUnitsList;

    /// <summary>当前订阅了 Buff 事件的 BuffManager（选中单位身上），用于切换单位时正确解绑</summary>
    private BuffManager subscribedBuffManager;

    /// <summary>当前订阅了属性点事件的 UnitStats（选中单位身上），用于切换单位时正确解绑</summary>
    private UnitStats subscribedUnitStats;

    /// <summary>当前订阅了属性点事件的 UnitStats（面板显示单位身上），ShowUnitPanel 管理</summary>
    private UnitStats subscribedDisplayedStats;

    /// <summary>
    /// 左侧面板当前显示的单位。
    /// 与 UnitSelectedSystem.selectedUnit（世界选中）解耦：
    /// 点击 UnitToggleItemInInventory 时由 ShowUnitPanel 设置，
    /// 世界选中变更时由 RefreshLeftPanel/OnSelectedUnitChanged 同步。
    /// </summary>
    public Unit DisplayedUnit { get; private set; }

    [Header("左面板")]
    [SerializeField] private Transform statTextParent;
    private EquipmentSlotUI[] equipmentSlots;
    private UnitStatTextUI[] statTexts;
    private UnitLevelUpButton[] levelUpButtons;


    [Header("右侧背包")]
    private BagUI[] bagUIs;
    private Dictionary<Unit, BagUI> unitBagDictionary;
    private ItemSlotUI[] inventoryItemSlots;

    [Header("底部信息")]
    [SerializeField] private CanvasGroup canvasGroup;
    private bool panelActive;

    [Header("右键菜单")]
    [Tooltip("场景中的 ItemTransferMenu 组件（关闭背包面板时自动隐藏右键菜单）")]
    [SerializeField] private ItemTransferMenu transferMenu;



    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There's more than one PartyInventoryUI" + transform + "-" + Instance);
            Destroy(gameObject);
            return;
        }
        Instance = this;

        canvasGroup.alpha = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        unitBagDictionary = new Dictionary<Unit, BagUI>();

        inventoryItemSlots = GetComponentsInChildren<ItemSlotUI>();
        equipmentSlots = GetComponentsInChildren<EquipmentSlotUI>();
        bagUIs = GetComponentsInChildren<BagUI>();
        statTexts = statTextParent.GetComponentsInChildren<UnitStatTextUI>();
        levelUpButtons = GetComponentsInChildren<UnitLevelUpButton>();

        // 分类按钮容器默认隐藏
        if (typeButtonContainer != null)
        {
            typeButtonContainer.SetActive(false);
        }
    }

    private void OnSelectedUnitChanged(Unit _unit)
    {
        // 取消订阅旧单位的 Buff 事件
        if (subscribedBuffManager != null)
        {
            subscribedBuffManager.OnBuffApplied -= OnUnitBuffChanged;
            subscribedBuffManager.OnBuffRemoved -= OnUnitBuffChanged;
            subscribedBuffManager = null;
        }

        // 取消订阅旧单位的属性点事件
        if (subscribedUnitStats != null)
        {
            subscribedUnitStats.OnAttributePointsChanged -= OnAttributePointsChanged;
            subscribedUnitStats = null;
        }

        // 订阅新单位的 Buff 事件：属性修正类 Buff（FakeHealth +StoneShield 等）
        // 施加/移除时自动刷新左侧状态面板，确保 UI 实时反映 Buff 带来的属性变化
        if (_unit != null)
        {
            BuffManager bm = _unit.GetComponent<BuffManager>();
            if (bm != null)
            {
                bm.OnBuffApplied += OnUnitBuffChanged;
                bm.OnBuffRemoved += OnUnitBuffChanged;
                subscribedBuffManager = bm;
            }

            // 订阅属性点变化事件：升级/分配属性点时刷新左侧面板（XP 进度 + 属性值）
            UnitStats us = _unit.GetComponent<UnitStats>();
            if (us != null)
            {
                us.OnAttributePointsChanged += OnAttributePointsChanged;
                subscribedUnitStats = us;
            }
        }

        RefreshLeftPanel();
    }

    /// <summary>
    /// 属性点变化回调（升级获得或分配消耗时触发）。
    /// 刷新左侧面板，使 XP 进度条和属性值实时更新。
    /// </summary>
    private void OnAttributePointsChanged()
    {
        RefreshLeftPanel();
    }

    /// <summary>
    /// 单位 Buff 变更回调（OnBuffApplied / OnBuffRemoved 共用的 handler）。
    /// 刷新左侧状态面板，使属性修正类 Buff（如 FakeHealth 提升最大生命值、
    /// StoneShield 提升护甲/魔抗）的效果立即反映在 UI 上。
    /// 无论 Buff 类型是否影响属性，都刷新一次——开销很小，保证健壮性。
    /// </summary>
    private void OnUnitBuffChanged(BuffType _type)
    {
        RefreshLeftPanel();
    }

    private void Start()
    {
        // 订阅放在 Start：此时所有 Awake 已执行完毕，UnitSelectedSystem.Instance 保证存在
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnSelectedUnitChanged;
        }

        partyUnitsList = UnitManager.Instance.GetFriendlyUnitList();
        //为每个背包绑定角色
        for (int i = 0; i < bagUIs.Length && i < partyUnitsList.Count; i++)
        {
            Unit unit = partyUnitsList[i];
            unitBagDictionary[unit] = bagUIs[i];
            InventoryData inventoryData = PartyInventoryManager.Instance.GetInventory(unit);
            bagUIs[i].Setup(unit, inventoryData.inventoryItemList);
        }

        // 主动同步一次当前选中单位：UnitSelectedSystem 的初始选中事件可能早于本组件订阅
        // （两者都在 Start 中，执行顺序不确定），若不主动刷新，开局左侧面板会停留在场景初始值，
        // 必须手动点击角色头像才更新。这里补一次刷新，确保开局即显示正确数值。
        if (UnitSelectedSystem.Instance != null
            && UnitSelectedSystem.Instance.selectedUnit != null)
        {
            RefreshLeftPanel();
        }

    }

    private void OnDestroy()
    {
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnSelectedUnitChanged;
        }

        // 取消当前选中单位的 Buff 事件订阅
        if (subscribedBuffManager != null)
        {
            subscribedBuffManager.OnBuffApplied -= OnUnitBuffChanged;
            subscribedBuffManager.OnBuffRemoved -= OnUnitBuffChanged;
            subscribedBuffManager = null;
        }

        // 取消当前选中单位的属性点事件订阅
        if (subscribedUnitStats != null)
        {
            subscribedUnitStats.OnAttributePointsChanged -= OnAttributePointsChanged;
            subscribedUnitStats = null;
        }

        // 取消面板显示单位的属性点事件订阅
        if (subscribedDisplayedStats != null)
        {
            subscribedDisplayedStats.OnAttributePointsChanged -= OnDisplayedUnitAttributePointsChanged;
            subscribedDisplayedStats = null;
        }
    }

    private void Update()
    {
        if(Input.GetKeyDown(KeyCode.I))
        {
            TogglePanel();
        }
    }

    //打开或关闭仓库面板
    private void TogglePanel()
    {
        if (!panelActive)
        {
            canvasGroup.alpha = 1f;
            canvasGroup.interactable = true;
            canvasGroup.blocksRaycasts = true;
            panelActive = true;
        }
        else
        {
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            panelActive = false;

            // 关闭背包时同时关闭可能正在显示的右键菜单
            if (transferMenu != null)
            {
                transferMenu.Hide();
            }
        }

        // 面板打开时禁用摄像机缩放，关闭后恢复
        if (CameraController.Instance != null)
        {
            CameraController.Instance.zoomEnabled = !panelActive;
        }

        if (panelActive)
        {
           // RefreshAllBags();
        }
    }


    public void RefreshLeftPanel()
    {
        Unit currentUnit = UnitSelectedSystem.Instance.selectedUnit;

        if (currentUnit == null)
        {
            RefreshLevelUpButtons(null);
            return;
        }

        // 切换到选中单位时，清除显示单位订阅（避免旧单位的属性变化覆盖面板）
        if (subscribedDisplayedStats != null)
        {
            subscribedDisplayedStats.OnAttributePointsChanged -= OnDisplayedUnitAttributePointsChanged;
            subscribedDisplayedStats = null;
        }

        DisplayedUnit = currentUnit;

        UnitStats currentUnitStats = currentUnit.GetComponent<UnitStats>();

        RefreshEquipment(currentUnit);
        RefreshStats(currentUnit, currentUnitStats);
        RefreshLevelUpButtons(currentUnitStats);
    }

    /// <summary>
    /// 根据当前单位属性点刷新四个 LevelUpButton 的显隐。
    /// </summary>
    private void RefreshLevelUpButtons(UnitStats stats)
    {
        for (int i = 0; i < levelUpButtons.Length; i++)
        {
            if (levelUpButtons[i] != null)
            {
                levelUpButtons[i].RefreshVisibility(stats);
            }
        }
    }

    /// <summary>
    /// 切换左侧面板显示指定单位的数据（装备 + 属性），不改变全局选中单位。
    /// 供 UnitToggleItemInInventory 点击时调用。
    ///
    /// 与 RefreshLeftPanel() 的区别：
    /// - RefreshLeftPanel() 读取 SelectedUnit 并管理 Buff 事件订阅
    /// - ShowUnitPanel() 只刷新 UI 显示，不改 SelectedUnit 和 Buff 订阅
    /// </summary>
    public void ShowUnitPanel(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        // 取消旧显示单位的属性点事件订阅
        if (subscribedDisplayedStats != null)
        {
            subscribedDisplayedStats.OnAttributePointsChanged -= OnDisplayedUnitAttributePointsChanged;
            subscribedDisplayedStats = null;
        }

        DisplayedUnit = _unit;

        UnitStats unitStats = _unit.GetComponent<UnitStats>();
        if (unitStats != null)
        {
            unitStats.OnAttributePointsChanged += OnDisplayedUnitAttributePointsChanged;
            subscribedDisplayedStats = unitStats;
        }

        RefreshEquipment(_unit);
        RefreshStats(_unit, unitStats);
        RefreshLevelUpButtons(unitStats);
    }

    /// <summary>
    /// 面板显示单位的属性点变化回调。
    /// 用 DisplayedUnit 重新刷新面板（不同于 OnAttributePointsChanged 用 selectedUnit）。
    /// </summary>
    private void OnDisplayedUnitAttributePointsChanged()
    {
        if (DisplayedUnit == null) return;
        ShowUnitPanel(DisplayedUnit);
    }

    //刷新状态值 UI
    private void RefreshStats(Unit currentUnit, UnitStats currentUnitStats)
    {
        // 以 allStats 为准遍历，缺失的文本对象动态创建。
        // 使用整数值比较两个 StatType 枚举（结构完全一致，同顺序同位置），
        // 避免枚举成员重命名时 ToString() 名称不匹配。
        for (int s = 0; s < currentUnitStats.allStats.Count; s++)
        {
            Stat stat = currentUnitStats.allStats[s];
            int statTypeValue = (int)(object)stat.type;

            // 查找已有的匹配文本对象
            UnitStatTextUI match = null;
            for (int t = 0; t < statTexts.Length; t++)
            {
                if (statTexts[t] != null
                    && (int)(object)statTexts[t].statType == statTypeValue)
                {
                    match = statTexts[t];
                    break;
                }
            }

            if (match == null)
            {
                continue;
            }

            // 更新文本
            string displayName = stat.type.ToString();

            if (stat.type == Stat.StatType.Level)
            {
                int currentXP = currentUnitStats.GetCurrentExp();
                int requiredXP = currentUnitStats.GetXPForNextLevel();
                match.textMesh.SetText($"{displayName} : {stat.GetValue()}  (XP: {currentXP}/{requiredXP})");
            }
            else if (stat.type == Stat.StatType.CritChance)
            {
                // 暴击率：含敏捷加成（每点敏捷 +1%）
                int effective = currentUnitStats.GetEffectiveCritChance();
                match.textMesh.SetText($"{displayName} : {effective}%");
            }
            else if (stat.type == Stat.StatType.CritPower)
            {
                // 暴击伤害：含敏捷加成（每点敏捷 +5%）
                int effective = currentUnitStats.GetEffectiveCritPower();
                match.textMesh.SetText($"{displayName} : {effective}%");
            }
            else if (stat.type == Stat.StatType.MaxHealth)
            {
                // 最大生命值：含生命力加成（每点 vitality +10%）
                int effective = currentUnitStats.GetMaxHealth();
                match.textMesh.SetText($"{displayName} : {effective}");
            }
            else
            {
                match.textMesh.SetText($"{displayName} : {stat.GetValue()}");
            }
        }

        // 单位名字（不在 allStats 中，单独处理）
        for (int t = 0; t < statTexts.Length; t++)
        {
            if (statTexts[t] != null
                && statTexts[t].statType.ToString() == "UnitName")
            {
                statTexts[t].textMesh.SetText(currentUnit.name);
                break;
            }
        }
    }

    //刷新装备槽 UI
    private void RefreshEquipment(Unit currentUnit)
    {
        foreach (var slot in equipmentSlots)
        {
            slot.CleanUpSlot();
        }

        var inventory = PartyInventoryManager.Instance.GetInventory(currentUnit);

        // 记录每种装备类型已填充到第几个匹配槽（支持多槽位类型如戒指×2）
        Dictionary<EquipmentType, int> usedSlotIndex = new Dictionary<EquipmentType, int>();

        // 遍历 equipmentList 而非 equipmentDictionary.Values，
        // 确保相同 ItemData 的多件装备（如两枚相同戒指）都能正确显示。
        foreach (var equipment in inventory.equipmentList)
        {
            if (equipment == null)
            {
                continue;
            }

            var equipData = equipment.data as ItemData_Equipment;
            if (equipData == null)
            {
                continue;
            }

            // 找到所有同类型槽位，按顺序填充
            var matchingSlots = System.Array.FindAll(equipmentSlots, s => s.slotType == equipData.equipmentType);

            int index = usedSlotIndex.TryGetValue(equipData.equipmentType, out int current)
                ? current
                : 0;

            if (index < matchingSlots.Length)
            {
                matchingSlots[index]?.UpdateSlot(equipment);
                usedSlotIndex[equipData.equipmentType] = index + 1;
            }
        }
    }

    //更新当前角色背包
    public void RefreshUnitBag(Unit unit)
    {
        if(unitBagDictionary.TryGetValue(unit, out BagUI bag))
        {
            InventoryData inventoryData = PartyInventoryManager.Instance.GetInventory(unit);
            List<InventoryItem> inventoryItemList = GetCategoryOfItems(inventoryData);
            bag.RefreshItems(inventoryItemList);
        }
    }

    //刷新所有角色背包
    public void RefreshAllBags()
    {
        foreach(var (unit, bag) in unitBagDictionary)
        {
            InventoryData inventoryData = PartyInventoryManager.Instance.GetInventory(unit);
            List<InventoryItem> inventoryItemList = GetCategoryOfItems(inventoryData);
            bag.RefreshItems(inventoryItemList);
        }
    }

    //获取当前展示类型的仓库物品列表
    private List<InventoryItem> GetCategoryOfItems(InventoryData inv)
    {
        switch (currentFilter)
        {
            // ──── 装备子类型 ────
            case BagFilterType.Weapons:
                return FilterByEquipmentType(inv, EquipmentType.Weapon);
            case BagFilterType.Equipments:
                return inv.inventoryItemList.FindAll(item => item != null && item.data.itemType == ItemType.Equipment);
            case BagFilterType.Armors:
                return FilterByEquipmentType(inv, EquipmentType.Armor);
            case BagFilterType.Helmets:
                return FilterByEquipmentType(inv, EquipmentType.Helmet);
            case BagFilterType.Shoes:
                return FilterByEquipmentType(inv, EquipmentType.Shoes);
            case BagFilterType.Gloves:
                return FilterByEquipmentType(inv, EquipmentType.Glove);
            case BagFilterType.Rings:
                return FilterByEquipmentType(inv, EquipmentType.Ring);
            case BagFilterType.Amulets:
                return FilterByEquipmentType(inv, EquipmentType.Amulet);

            // ──── 物品类型 ────
            case BagFilterType.SkillBook:
                return inv.inventoryItemList.FindAll(item => item != null && item.data.itemType == ItemType.SkillBook);
            case BagFilterType.Consumable:
                return inv.inventoryItemList.FindAll(item => item != null && item.data.itemType == ItemType.Consumable);
            case BagFilterType.Materials:
                return inv.inventoryItemList.FindAll(item => item != null && item.data.itemType == ItemType.Material);

            default:
                return new List<InventoryItem>(inv.inventoryItemList);
        }
    }

    /// <summary>从背包中筛选指定装备类型的物品</summary>
    private static List<InventoryItem> FilterByEquipmentType(InventoryData _inv, EquipmentType _equipType)
    {
        List<InventoryItem> equipmentList = _inv.inventoryItemList.FindAll(
            item => item != null && item.data.itemType == ItemType.Equipment);
        return equipmentList.FindAll(
            item => (item.data as ItemData_Equipment).equipmentType == _equipType);
    }


    /// <summary>切换分类按钮容器的显示/隐藏</summary>
    public void ToggleTypeButtonContainer()
    {
        if (typeButtonContainer != null)
        {
            typeButtonContainer.SetActive(!typeButtonContainer.activeSelf);
        }
    }

    //点击按钮使仓库物品分类展示
    public void SetCategoryAll()
    {
        currentFilter = BagFilterType.All;
        RefreshAllBags();
    }

    public void SetCategoryWeapons()
    {
        currentFilter = BagFilterType.Weapons;
        RefreshAllBags();
    }

    public void SetCategoryEquipments()
    {
        currentFilter = BagFilterType.Equipments;
        RefreshAllBags();
    }

    public void SetCategoryArmors()
    {
        currentFilter = BagFilterType.Armors;
        RefreshAllBags();
    }

    public void SetCategoryHelmets()
    {
        currentFilter = BagFilterType.Helmets;
        RefreshAllBags();
    }

    public void SetCategoryShoes()
    {
        currentFilter = BagFilterType.Shoes;
        RefreshAllBags();
    }

    public void SetCategoryGloves()
    {
        currentFilter = BagFilterType.Gloves;
        RefreshAllBags();
    }

    public void SetCategoryRings()
    {
        currentFilter = BagFilterType.Rings;
        RefreshAllBags();
    }

    public void SetCategoryAmulets()
    {
        currentFilter = BagFilterType.Amulets;
        RefreshAllBags();
    }

    public void SetCategorySkillBook()
    {
        currentFilter = BagFilterType.SkillBook;
        RefreshAllBags();
    }

    public void SetCategoryConsumable()
    {
        currentFilter = BagFilterType.Consumable;
        RefreshAllBags();
    }

    public void SetCategoryMaterials()
    {
        currentFilter = BagFilterType.Materials;
        RefreshAllBags();
    }

}
