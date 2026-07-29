using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 队伍背包管理器（单例）。
/// 维护每个单位的 InventoryData，并负责背包/装备数据的存档与读档（实现 ISaveManager）。
/// </summary>
public class PartyInventoryManager : MonoBehaviour, ISaveManager
{
    public static PartyInventoryManager Instance;

    private Dictionary<Unit, InventoryData> unitInventoriesDictionary;

    [Header("物品数据库（存档还原用）")]
    [Tooltip("项目中所有可被拾取/装备的 ItemData 资源。读档时通过 itemId 从这里还原物品引用。可右键组件用 \"Rebuild Item Database\" 自动收集。")]
    [SerializeField] private List<ItemData> itemDatabase = new List<ItemData>();

    /// <summary>itemId → ItemData 的运行时查找表（Awake 中由 itemDatabase 构建）</summary>
    private Dictionary<string, ItemData> itemLookup;

    /// <summary>
    /// 待还原的背包数据（读档时填充，按 unitId 索引）。
    /// 单位可能在读档之前或之后才生成，用此表在单位就绪时按需消费，消费后移除。
    /// </summary>
    private Dictionary<string, UnitInventorySaveData> pendingRestore
        = new Dictionary<string, UnitInventorySaveData>();

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There's more than one PartyInventoryManager" + transform + "-" + Instance);
            Destroy(gameObject);
            return;
        }
        Instance = this;

        // 初始化放在 Awake：LoadData 可能在本组件 Start 之前由 SaveManager.Start 调用
        unitInventoriesDictionary = new Dictionary<Unit, InventoryData>();
        BuildItemLookup();

        // 订阅单位生成事件（Awake 早于所有 Unit.Start，确保不漏收）：
        // 单位就绪时若存在待还原数据则立即还原（处理"读档在前、单位生成在后"的时序）
        Unit.OnUnitSpawn += OnUnitSpawned;
    }

    private void OnDestroy()
    {
        Unit.OnUnitSpawn -= OnUnitSpawned;

        if (Instance == this)
        {
            Instance = null;
        }
    }

    /// <summary>由 itemDatabase 构建 itemId → ItemData 查找表。</summary>
    private void BuildItemLookup()
    {
        itemLookup = new Dictionary<string, ItemData>();

        if (itemDatabase == null)
        {
            return;
        }

        foreach (ItemData _item in itemDatabase)
        {
            if (_item == null)
            {
                continue;
            }

            string key = ResolveItemKey(_item);
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            if (!itemLookup.ContainsKey(key))
            {
                itemLookup.Add(key, _item);
            }
        }
    }

    /// <summary>
    /// 计算 ItemData 的存档键：优先用 itemId（资源 GUID），为空时退回 itemName。
    /// 存档与查找必须使用同一套键规则。
    /// </summary>
    private static string ResolveItemKey(ItemData _item)
    {
        if (_item == null)
        {
            return null;
        }

        return string.IsNullOrEmpty(_item.itemId) ? _item.itemName : _item.itemId;
    }

    public InventoryData GetInventory(Unit unit)
    {
        if (!unitInventoriesDictionary.ContainsKey(unit))
        {
            unitInventoriesDictionary[unit] = new InventoryData();
            unitInventoriesDictionary[unit].owner = unit;
        }

        return unitInventoriesDictionary[unit];
    }

    /// <summary>
    /// 拖拽交换/转移物品（精确槽位）。
    /// 相同物品 → 堆叠合并；不同物品 → 交换/转移。
    /// </summary>
    public void SwapOrTransferItems(Unit _fromUnit, int _fromSlot, Unit _toUnit, int _toSlot)
    {
        if (_fromUnit == null || _toUnit == null)
        {
            return;
        }

        InventoryData fromInv = GetInventory(_fromUnit);
        InventoryData toInv = GetInventory(_toUnit);

        InventoryItem fromItem = fromInv.GetItemAt(_fromSlot);
        if (fromItem == null)
        {
            return;
        }

        InventoryItem toItem = toInv.GetItemAt(_toSlot);

        // 目标槽位有相同物品 → 堆叠合并（非交换）
        if (toItem != null && fromItem.data == toItem.data)
        {
            int stackCount = fromItem.stackSize;

            // 源槽位移除（设 null + 从字典移除）
            fromInv.RemoveItemAt(_fromSlot);

            // 全部堆叠加到目标
            for (int i = 0; i < stackCount; i++)
            {
                toItem.AddStack();
            }

            return;
        }

        // 不同物品 → 交换/转移
        ItemData fromItemData = fromItem.data;
        int fromStack = fromItem.stackSize;

        if (_fromUnit == _toUnit)
        {
            // 同单位：直接交换（SwapItems 交换列表引用，保留各自堆叠数）
            fromInv.SwapItems(_fromSlot, _toSlot);
        }
        else
        {
            // 跨单位：源物品放入目标槽位，目标槽位原有物品移回源槽位
            fromInv.RemoveItemAt(_fromSlot);

            if (toItem != null)
            {
                ItemData toItemData = toItem.data;
                int toStack = toItem.stackSize;
                toInv.RemoveItemAt(_toSlot);
                fromInv.InsertItemAt(_fromSlot, toItemData, toStack);
            }

            toInv.InsertItemAt(_toSlot, fromItemData, fromStack);
        }
    }

    /// <summary>
    /// 将物品从来源单位转移给目标单位。
    /// 来源背包 → 移除物品；目标背包 → 添加物品。
    /// </summary>
    /// <param name="_from">物品当前所属单位</param>
    /// <param name="_to">目标接收单位</param>
    /// <param name="_itemData">要转移的物品数据</param>
    public void TransferItem(Unit _from, Unit _to, ItemData _itemData)
    {
        if (_from == null || _to == null || _itemData == null)
        {
            return;
        }

        if (_from == _to)
        {
            return;
        }

        InventoryData fromInventory = GetInventory(_from);
        InventoryData toInventory = GetInventory(_to);

        fromInventory.RemoveItem(_itemData);
        toInventory.AddItem(_itemData);
    }

    public List<(InventoryItem item, Unit owner)> GetAllPartyItems()
    {
        var allItem = new List<(InventoryItem item, Unit owner)>();
        foreach (var (unit, inventory) in unitInventoriesDictionary)
        {
            foreach (var item in inventory.inventoryItemList)
            {
                if (item == null)
                {
                    continue;
                }

                allItem.Add((item, unit));
            }
        }
        return allItem;
    }

    #region 存档系统（ISaveManager）

    /// <summary>
    /// 读档：把各单位的背包/装备数据缓存到 pendingRestore，并立即还原当前场景中已存在的单位。
    /// 尚未生成的单位会在 OnUnitSpawned 时按需还原。
    /// </summary>
    [System.Obsolete]

    public void LoadData(GameData _data)
    {
        if (_data == null || _data.partyInventory == null || !_data.partyInventory.hasData)
        {
            return;
        }

        pendingRestore.Clear();
        foreach (UnitInventorySaveData _record in _data.partyInventory.unitInventories)
        {
            if (_record == null || string.IsNullOrEmpty(_record.unitId))
            {
                continue;
            }

            // 检测存档中的重复 unitId：说明场景里多个单位共用了同一 id（通常是 prefab 继承 id 导致），
            // 后写入的会覆盖前者，只能还原一个。这是数据问题而非本方法的 bug，故大声告警提示修复。
            if (pendingRestore.ContainsKey(_record.unitId))
            {
                Debug.LogError($"PartyInventoryManager: 存档中存在重复 unitId={_record.unitId}，" +
                    "多个单位共用了同一标识，背包数据将互相覆盖。请用菜单 \"Tools/存档/修复单位 UnitId（去重）\" 修复场景后重新存档。");
            }

            pendingRestore[_record.unitId] = _record;
        }

        // 还原当前已存在于场景中的单位（处理"单位生成在前、读档在后"的时序）
        Unit[] existingUnits = FindObjectsByType<Unit>(FindObjectsSortMode.None);
        foreach (Unit _unit in existingUnits)
        {
            TryRestoreUnit(_unit);
        }
    }

    /// <summary>
    /// 写档：把每个单位的背包与装备数据写入 GameData。
    /// </summary>
    public void SaveData(ref GameData _data)
    {
        if (_data == null || unitInventoriesDictionary == null)
        {
            return;
        }

        PartyInventorySaveData party = new PartyInventorySaveData();
        HashSet<string> seenUnitIds = new HashSet<string>();

        foreach (var (unit, inventory) in unitInventoriesDictionary)
        {
            if (unit == null || inventory == null)
            {
                continue;
            }

            UnitInventorySaveData record = new UnitInventorySaveData();
            record.unitId = unit.UnitId;

            // 写档阶段就检测重复 unitId，尽早暴露"多个单位共用 id"的数据问题
            if (!seenUnitIds.Add(record.unitId))
            {
                Debug.LogError($"PartyInventoryManager: 单位 {unit.name} 的 unitId={record.unitId} 与其他单位重复，" +
                    "存档将无法区分它们。请用菜单 \"Tools/存档/修复单位 UnitId（去重）\" 修复。");
            }

            // 背包
            foreach (InventoryItem _item in inventory.inventoryItemList)
            {
                if (_item == null)
                {
                    continue;
                }

                InventoryItemSaveData rec = BuildItemRecord(_item);
                if (rec != null)
                {
                    record.backpackItems.Add(rec);
                }
            }

            // 装备
            foreach (InventoryItem _item in inventory.equipmentList)
            {
                InventoryItemSaveData rec = BuildItemRecord(_item);
                if (rec != null)
                {
                    record.equippedItems.Add(rec);
                }
            }

            party.unitInventories.Add(record);
        }

        party.hasData = party.unitInventories.Count > 0;
        _data.partyInventory = party;
    }

    /// <summary>把一个 InventoryItem 转换为可序列化记录；数据缺失或 itemId 为空时返回 null。</summary>
    private InventoryItemSaveData BuildItemRecord(InventoryItem _item)
    {
        if (_item == null || _item.data == null)
        {
            return null;
        }

        string key = ResolveItemKey(_item.data);
        if (string.IsNullOrEmpty(key))
        {
            Debug.LogWarning($"PartyInventoryManager: 物品 {_item.data.itemName} 缺少 itemId，无法存档。");
            return null;
        }

        return new InventoryItemSaveData
        {
            itemId = key,
            stackSize = _item.stackSize
        };
    }

    /// <summary>
    /// 若 pendingRestore 中存在该单位的待还原数据则执行还原并消费（一次性）。
    /// </summary>
    private void TryRestoreUnit(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        string unitId = _unit.UnitId;
        if (string.IsNullOrEmpty(unitId))
        {
            return;
        }

        if (!pendingRestore.TryGetValue(unitId, out UnitInventorySaveData record))
        {
            return;
        }

        // 消费一次，避免重复还原
        pendingRestore.Remove(unitId);
        RestoreUnitInventory(_unit, record);
    }

    /// <summary>把存档记录还原到指定单位的 InventoryData 上。</summary>
    private void RestoreUnitInventory(Unit _unit, UnitInventorySaveData _record)
    {
        InventoryData inventory = GetInventory(_unit);

        // 先清空场景初始数据，避免与存档叠加或装备修饰残留
        inventory.ClearAll();

        // 背包：按堆叠数逐次 AddItem（AddItem 内部会正确累加堆叠）
        foreach (InventoryItemSaveData _rec in _record.backpackItems)
        {
            ItemData data = ResolveItem(_rec);
            if (data == null)
            {
                continue;
            }

            int count = Mathf.Max(1, _rec.stackSize);
            for (int i = 0; i < count; i++)
            {
                inventory.AddItem(data);
            }
        }

        // 装备：经 EquipItem 装上，以正确应用 UnitStats 属性修饰
        foreach (InventoryItemSaveData _rec in _record.equippedItems)
        {
            ItemData data = ResolveItem(_rec);
            if (data is ItemData_Equipment)
            {
                inventory.EquipItem(data);
            }
            else if (data != null)
            {
                Debug.LogWarning($"PartyInventoryManager: 存档中装备 {data.itemName} 不是 ItemData_Equipment，已跳过。");
            }
        }

        // 单位在 UI 初始化之后才还原时，刷新其背包显示（UI 未就绪时内部安全空操作）
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshUnitBag(_unit);
        }
    }

    /// <summary>通过 itemId 从数据库解析出 ItemData；找不到时告警并返回 null。</summary>
    private ItemData ResolveItem(InventoryItemSaveData _rec)
    {
        if (_rec == null || string.IsNullOrEmpty(_rec.itemId))
        {
            return null;
        }

        if (itemLookup != null && itemLookup.TryGetValue(_rec.itemId, out ItemData data))
        {
            return data;
        }

        Debug.LogWarning($"PartyInventoryManager: 找不到 itemId={_rec.itemId} 对应的物品，可能未加入 itemDatabase。");
        return null;
    }

    #endregion

    /// <summary>OnUnitSpawn 回调：单位就绪时尝试还原其存档背包。</summary>
    private void OnUnitSpawned(Unit _unit)
    {
        TryRestoreUnit(_unit);
    }

#if UNITY_EDITOR
    /// <summary>
    /// 编辑器工具：扫描项目中所有 ItemData 资源填充 itemDatabase。
    /// 右键组件 → "Rebuild Item Database" 调用。
    /// </summary>
    [ContextMenu("Rebuild Item Database")]
    private void RebuildItemDatabase()
    {
        itemDatabase = new List<ItemData>();

        string[] guids = UnityEditor.AssetDatabase.FindAssets("t:ItemData");
        foreach (string guid in guids)
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            ItemData item = UnityEditor.AssetDatabase.LoadAssetAtPath<ItemData>(path);
            if (item != null)
            {
                itemDatabase.Add(item);
            }
        }

        UnityEditor.EditorUtility.SetDirty(this);
        Debug.Log($"PartyInventoryManager: 已收集 {itemDatabase.Count} 个 ItemData 到数据库。");
    }
#endif
}
