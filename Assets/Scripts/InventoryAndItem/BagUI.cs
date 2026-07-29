using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class BagUI : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI unitName;
    [SerializeField] private Transform slotsParent;

    private ItemSlotUI[] allSlots;
    private Unit belongedUnit;

    private void Awake()
    {
        allSlots = slotsParent.GetComponentsInChildren<ItemSlotUI>();

        // 为每个槽位设置其在背包中的顺序索引，供拖拽交换使用
        for (int i = 0; i < allSlots.Length; i++)
        {
            allSlots[i].SetSlotIndex(i);
        }
    }

    public void Setup(Unit unit, List<InventoryItem> items)
    {
        belongedUnit = unit;
        unitName.text = unit.name;
        UpdateSlots(items);
    }

    public void RefreshItems(List<InventoryItem> items)
    {
        UpdateSlots(items);
    }

    public void UpdateSlots(List<InventoryItem> items)
    {
        for(int i = 0; i < allSlots.Length; i++)
        {
            if(i < items.Count && items[i] != null)
            {
                allSlots[i].UpdateSlot(items[i]);
            }
            else
            {
                allSlots[i].CleanUpSlot();
            }
        }
    }

    public Unit GetBelongedUnit()
    {
        return belongedUnit;
    }
}
