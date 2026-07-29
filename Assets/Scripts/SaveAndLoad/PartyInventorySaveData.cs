using System.Collections.Generic;

/// <summary>
/// 单件背包/装备条目的存档记录。
/// 只存 itemId（ItemData 的 GUID）与堆叠数量，读档时由 PartyInventoryManager
/// 通过物品数据库把 itemId 还原成具体的 ItemData 引用。
/// </summary>
[System.Serializable]
public class InventoryItemSaveData
{
    /// <summary>对应 ItemData.itemId（资源 GUID）</summary>
    public string itemId;
    /// <summary>堆叠数量</summary>
    public int stackSize;
}

/// <summary>
/// 单个单位的背包 + 装备存档记录，按 unitId 关联到具体单位。
/// </summary>
[System.Serializable]
public class UnitInventorySaveData
{
    /// <summary>单位的稳定唯一标识（Unit.UnitId）</summary>
    public string unitId;

    /// <summary>背包内物品</summary>
    public List<InventoryItemSaveData> backpackItems = new List<InventoryItemSaveData>();

    /// <summary>已装备物品</summary>
    public List<InventoryItemSaveData> equippedItems = new List<InventoryItemSaveData>();
}

/// <summary>
/// 全队伍所有单位的背包/装备存档数据。
/// 作为 GameData 的一个字段随存档系统一并写入 persistentDataPath 下的存档文件。
/// 全部字段均为 JsonUtility 可序列化类型（string / int / List&lt;[Serializable]&gt;）。
/// </summary>
[System.Serializable]
public class PartyInventorySaveData
{
    /// <summary>是否包含有效数据（无数据时读档不还原）</summary>
    public bool hasData;

    /// <summary>所有单位的背包/装备记录</summary>
    public List<UnitInventorySaveData> unitInventories = new List<UnitInventorySaveData>();
}
