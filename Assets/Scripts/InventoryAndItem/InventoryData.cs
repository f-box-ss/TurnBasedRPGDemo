using System.Collections.Generic;
using UnityEngine;

public class InventoryData
{
    public Unit owner { get; set; }

    /// <summary>
    /// 仓库物品列表。每个槽位对应一个 UI 格子，空槽位为 null。
    /// 列表长度随使用扩展（惰性填充 null），保证索引 == UI 槽位索引。
    /// </summary>
    public List<InventoryItem> inventoryItemList;

    /// <summary>键：仓库中物品数据；值：对应的 InventoryItem</summary>
    public Dictionary<ItemData, InventoryItem> inventoryDictionary;


    public List<InventoryItem> equipmentList;//装备栏
    public Dictionary<ItemData_Equipment, InventoryItem> equipmentDictionary;


    public InventoryData()
    {
        inventoryItemList = new List<InventoryItem>();
        inventoryDictionary = new Dictionary<ItemData, InventoryItem>();

        equipmentList = new List<InventoryItem>();
        equipmentDictionary = new Dictionary<ItemData_Equipment, InventoryItem>();
    }

    public void EquipItem(ItemData item)
    {
        //装备新的物品，并将卸下的物品放回仓库
        ItemData_Equipment newEquipment = item as ItemData_Equipment;

        InventoryItem newItem = new InventoryItem(newEquipment);

        // 统计已装备的同类物品数量（遍历 equipmentList 而非 equipmentDictionary，
        // 因为字典中相同 ItemData 只有一条记录，无法反映多件同款装备的真实数量）。
        // 若已达上限，卸下第一个腾出槽位。
        int typeCount = 0;
        InventoryItem firstOfTypeItem = null;
        foreach (InventoryItem _invItem in equipmentList)
        {
            if (_invItem?.data is ItemData_Equipment _equip
                && _equip.equipmentType == newEquipment.equipmentType)
            {
                typeCount++;
                if (firstOfTypeItem == null)
                {
                    firstOfTypeItem = _invItem;
                }
            }
        }

        int maxSlots = ItemData_Equipment.GetMaxSlotsForType(newEquipment.equipmentType);
        if (typeCount >= maxSlots && firstOfTypeItem != null)
        {
            // 使用 InventoryItem 重载精确卸下指定实例，
            // 避免旧重载从字典取到的 value 是悬空引用（已在之前被移除的旧实例）
            UnEquipItem(firstOfTypeItem);
            AddItem(firstOfTypeItem.data);
        }

        equipmentList.Add(newItem);

        // 同一 ItemData 可能已存在于字典中（如装备两枚相同戒指），
        // 此时仅加入 equipmentList，不重复添加到字典。
        if (!equipmentDictionary.ContainsKey(newEquipment))
        {
            equipmentDictionary.Add(newEquipment, newItem);
        }

        newEquipment.AddModifiers(this);

    }

    public void UnEquipItem(ItemData_Equipment itemToRemove)
    {
        //卸下装备
        if (equipmentDictionary.TryGetValue(itemToRemove, out InventoryItem value))
        {
            equipmentList.Remove(value);
            itemToRemove.RemoveModifiers(this);

            // 若装备列表中仍有同款物品，更新字典 value 指向剩余的有效实例；
            // 否则移除字典 key。
            InventoryItem remaining = equipmentList.Find(
                e => e != null && e.data == itemToRemove);
            if (remaining != null)
            {
                equipmentDictionary[itemToRemove] = remaining;
            }
            else
            {
                equipmentDictionary.Remove(itemToRemove);
            }
        }
    }

    /// <summary>
    /// 卸下装备（按具体 InventoryItem 实例精确移除）。
    /// 用于装备槽 UI 点击卸下时，区分相同 ItemData 的多件装备（如两枚相同戒指）。
    /// </summary>
    public void UnEquipItem(InventoryItem itemToRemove)
    {
        if (itemToRemove == null || itemToRemove.data == null)
        {
            return;
        }

        ItemData_Equipment equipData = itemToRemove.data as ItemData_Equipment;
        if (equipData == null)
        {
            return;
        }

        equipmentList.Remove(itemToRemove);
        equipData.RemoveModifiers(this);

        // 若装备列表中仍有同款物品，更新字典 value 指向剩余的有效实例；
        // 否则移除字典 key。防止字典持有已被移除的悬空引用。
        InventoryItem remaining = equipmentList.Find(
            e => e != null && e.data == equipData);
        if (remaining != null)
        {
            equipmentDictionary[equipData] = remaining;
        }
        else
        {
            equipmentDictionary.Remove(equipData);
        }
    }

    public void AddItem(ItemData item)
    {
        AddToInventory(item);
    }



    public void AddToInventory(ItemData item)
    {
        // 若已有该物品则增加堆叠，否则放入第一个空槽位（或新增末尾）
        if (inventoryDictionary.TryGetValue(item, out InventoryItem value))
        {
            value.AddStack();
        }
        else
        {
            InventoryItem newItem = new InventoryItem(item);

            // 查找第一个空槽位（null）放入
            int emptyIndex = inventoryItemList.FindIndex(x => x == null);
            if (emptyIndex >= 0)
            {
                inventoryItemList[emptyIndex] = newItem;
            }
            else
            {
                inventoryItemList.Add(newItem);
            }

            inventoryDictionary.Add(item, newItem);
        }
    }

    public void RemoveItem(ItemData item)
    {
        if (inventoryDictionary.TryGetValue(item, out InventoryItem value))
        {
            // 如果堆叠数 <= 1 则移除物品（设槽位为 null），否则减少堆叠
            if (value.stackSize <= 1)
            {
                int index = inventoryItemList.IndexOf(value);
                if (index >= 0)
                {
                    inventoryItemList[index] = null;
                }

                inventoryDictionary.Remove(item);
            }
            else
            {
                value.RemoveStack();
            }
        }
    }

    /// <summary>
    /// 完整移除物品（无视堆叠数，整组移除）。
    /// 用于丢弃等功能——丢弃整组物品而不是逐个减少堆叠。
    /// </summary>
    public void RemoveItemCompletely(ItemData item)
    {
        if (inventoryDictionary.TryGetValue(item, out InventoryItem value))
        {
            int index = inventoryItemList.IndexOf(value);
            if (index >= 0)
            {
                inventoryItemList[index] = null;
            }

            inventoryDictionary.Remove(item);
        }
    }

    /// <summary>
    /// 按指定堆叠数添加物品（用于拾取带堆叠的 ItemObject）。
    /// 若背包中已有该物品则累加堆叠，否则创建新条目。
    /// </summary>
    public void AddItemWithStack(ItemData item, int stackCount)
    {
        if (item == null || stackCount <= 0)
        {
            return;
        }

        if (inventoryDictionary.TryGetValue(item, out InventoryItem value))
        {
            // 已有该物品：累加堆叠
            for (int i = 0; i < stackCount; i++)
            {
                value.AddStack();
            }
        }
        else
        {
            // 新物品：创建指定堆叠数的条目
            InventoryItem newItem = new InventoryItem(item, stackCount);

            int emptyIndex = inventoryItemList.FindIndex(x => x == null);
            if (emptyIndex >= 0)
            {
                inventoryItemList[emptyIndex] = newItem;
            }
            else
            {
                inventoryItemList.Add(newItem);
            }

            inventoryDictionary.Add(item, newItem);
        }
    }

    /// <summary>按索引获取背包物品（0-based），越界或空槽位返回 null</summary>
    public InventoryItem GetItemAt(int _index)
    {
        if (_index >= 0 && _index < inventoryItemList.Count)
        {
            return inventoryItemList[_index];
        }

        return null;
    }

    /// <summary>按索引移除背包物品（设槽位为 null，不收紧列表）</summary>
    public void RemoveItemAt(int _index)
    {
        if (_index < 0 || _index >= inventoryItemList.Count)
        {
            return;
        }

        InventoryItem item = inventoryItemList[_index];
        if (item != null)
        {
            inventoryDictionary.Remove(item.data);
            inventoryItemList[_index] = null;
        }
    }

    /// <summary>
    /// 在指定槽位放入物品（保留原始堆叠数）。
    /// 若该槽位已有物品则替换（旧物品从字典移除并返回）。
    /// </summary>
    /// <param name="_stackCount">堆叠数（默认 1）</param>
    /// <returns>槽位上原有的物品（被替换掉），空槽位则返回 null</returns>
    public InventoryItem InsertItemAt(int _index, ItemData _itemData, int _stackCount = 1)
    {
        EnsureSlotCount(_index + 1);

        InventoryItem existing = inventoryItemList[_index];
        if (existing != null)
        {
            inventoryDictionary.Remove(existing.data);
        }

        InventoryItem newItem = new InventoryItem(_itemData, _stackCount);
        inventoryItemList[_index] = newItem;
        inventoryDictionary[_itemData] = newItem;

        return existing;
    }

    /// <summary>交换背包中两个位置的物品，同时确保列表覆盖到两个索引</summary>
    public void SwapItems(int _indexA, int _indexB)
    {
        if (_indexA < 0 || _indexB < 0 || _indexA == _indexB)
        {
            return;
        }

        int maxIndex = Mathf.Max(_indexA, _indexB);
        EnsureSlotCount(maxIndex + 1);

        InventoryItem temp = inventoryItemList[_indexA];
        inventoryItemList[_indexA] = inventoryItemList[_indexB];
        inventoryItemList[_indexB] = temp;
    }

    /// <summary>确保列表至少有 _count 个槽位（不足时用 null 填充）</summary>
    public void EnsureSlotCount(int _count)
    {
        while (inventoryItemList.Count < _count)
        {
            inventoryItemList.Add(null);
        }
    }

    /// <summary>
    /// 清空本单位所有背包与装备数据（不改变 owner）。
    /// 读档还原前调用，避免与场景初始数据叠加。
    /// 会先移除所有已装备物品的属性修饰，防止 UnitStats 修饰残留。
    /// </summary>
    public void ClearAll()
    {
        // 逐件卸下装备以撤销其 UnitStats 修饰（owner 存在时）。
        // 遍历 equipmentList 而非 equipmentDictionary.Keys，
        // 确保相同 ItemData 的多件装备（如两枚相同戒指）的修饰都被正确移除。
        if (owner != null)
        {
            foreach (InventoryItem _item in equipmentList)
            {
                if (_item?.data is ItemData_Equipment _equip)
                {
                    _equip.RemoveModifiers(this);
                }
            }
        }

        equipmentList.Clear();
        equipmentDictionary.Clear();

        inventoryItemList.Clear();
        inventoryDictionary.Clear();
    }

}
