using System;
using UnityEngine;

[Serializable]  
public class InventoryItem
{
    public ItemData data;
    public int stackSize;

    public InventoryItem(ItemData itemData)
    {
        data = itemData;
        AddStack();
    }

    /// <summary>创建指定堆叠数的物品（用于拖拽转移时保留堆叠数）</summary>
    public InventoryItem(ItemData itemData, int _stackSize)
    {
        data = itemData;
        stackSize = Mathf.Max(1, _stackSize);
    }

    //仓库物品数量的堆叠
    public void AddStack()
    {
        stackSize++;
    }

    public void RemoveStack()
    {
       stackSize--;
    }
}
