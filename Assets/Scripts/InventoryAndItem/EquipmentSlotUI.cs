using UnityEngine;

public class EquipmentSlotUI : ItemSlotUI
{
    public EquipmentType slotType;

    /// <summary>装备槽不支持拖拽（仅点击卸下）</summary>
    protected override bool CanDrag
    {
        get { return false; }
    }

    /// <summary>装备槽单击即可卸下（不需要双击）</summary>
    protected override bool RequireDoubleClick
    {
        get { return false; }
    }

    private void OnValidate()
    {
        gameObject.name = slotType.ToString() + "Slot";
    }

    /// <summary>
    /// 左键单击：卸下装备放回该单位自己的背包。
    /// 使用左侧面板当前显示的单位（而非世界选中单位）。
    /// </summary>
    protected override void HandleLeftClick()
    {
        if (item == null || item.data == null)
        {
            return;
        }

        // 使用左侧面板当前显示的单位（与 UnitToggleItemInInventory 选择一致）
        Unit targetUnit = PartyInventoryUI.Instance != null
            ? PartyInventoryUI.Instance.DisplayedUnit
            : null;

        if (targetUnit == null)
        {
            return;
        }

        InventoryData inventoryData = PartyInventoryManager.Instance.GetInventory(targetUnit);
        // 传入具体的 InventoryItem 实例，确保多件相同装备时卸下正确的那一件
        inventoryData.UnEquipItem(item);
        inventoryData.AddItem(item.data);

        PartyInventoryUI.Instance.RefreshAllBags();
        PartyInventoryUI.Instance.ShowUnitPanel(targetUnit);
    }
}
