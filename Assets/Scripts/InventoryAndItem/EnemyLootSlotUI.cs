using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 敌人战利品槽位 UI（继承 ItemSlotUI）。
/// 与普通 ItemSlotUI 的区别：
/// - 不可拖拽（CanDrag = false）
/// - 双击 → 拾取到当前选中单位背包
/// - 右键 → 弹出 ItemTransferMenu（复用基类 transferMenu），第一项为"拾取"
/// </summary>
public class EnemyLootSlotUI : ItemSlotUI
{
    /// <summary>当前战利品数据（EnemyBagUI 在填充槽位时设置）</summary>
    public ItemData LootItemData { get; set; }

    /// <summary>战利品在 EnemyLoot.LootItems 数组中的索引</summary>
    public int LootIndex { get; set; } = -1;

    /// <summary>战利品来源敌人</summary>
    public Unit DeadEnemyUnit { get; set; }

    protected override bool CanDrag
    {
        get { return false; }
    }

    #region 左键行为：拾取

    /// <summary>
    /// 双击 → 拾取到当前选中单位背包。
    /// 逻辑与 ItemObject.PickUp 相同。
    /// </summary>
    protected override void HandleLeftClick()
    {
        PickUpToUnit(GetSelectedUnit());
    }

    #endregion

    #region 右键行为：复用 ItemTransferMenu

    public override void OnPointerDown(PointerEventData eventData)
    {
        if (item == null || item.data == null)
        {
            return;
        }

        // 右键 → 弹出战利品菜单（复用基类的 transferMenu）
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            ShowLootTransferMenu();
            return;
        }

        // 左键 → 复用基类的双击检测逻辑（最终调用 HandleLeftClick）
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            base.OnPointerDown(eventData);
        }
    }

    /// <summary>
    /// 弹出战利品右键菜单。
    /// 第一项"拾取"，后续项"给 UnitX"（与 BagUI 中 ItemSlotUI 的转移菜单格式一致）。
    /// </summary>
    private void ShowLootTransferMenu()
    {
        if (transferMenu == null || LootItemData == null)
        {
            return;
        }

        // 计算槽位右下角屏幕坐标作为菜单锚点（与基类 ShowTransferMenu 相同方式）
        RectTransform slotRect = GetComponent<RectTransform>();
        Vector3[] corners = new Vector3[4];
        slotRect.GetWorldCorners(corners);
        Vector2 slotBottomRight = corners[3];

        transferMenu.ShowLootMenu(
            LootItemData,
            slotBottomRight,
            _onPickUp: () => PickUpToUnit(GetSelectedUnit()),
            _onTransfer: (Unit target) => PickUpToUnit(target)
        );
    }

    #endregion

    #region 拾取逻辑

    /// <summary>获取当前选中的友方单位</summary>
    private static Unit GetSelectedUnit()
    {
        return UnitSelectedSystem.Instance != null
            ? UnitSelectedSystem.Instance.selectedUnit
            : null;
    }

    /// <summary>将战利品转移到指定单位背包</summary>
    private void PickUpToUnit(Unit _targetUnit)
    {
        if (LootItemData == null || _targetUnit == null)
        {
            return;
        }

        InventoryData inventoryData = PartyInventoryManager.Instance.GetInventory(_targetUnit);
        inventoryData.AddItemWithStack(LootItemData, 1);

        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshUnitBag(_targetUnit);
        }

        LootItemData = null;
        CleanUpSlot();

        // 槽位清理后鼠标仍在原位置，OnPointerExit 不会触发，需手动关闭 tooltip
        HideTooltip();

        if (EnemyBagUI.Instance != null)
        {
            EnemyBagUI.Instance.OnLootItemPickedUp(this);
        }

        Debug.Log($"[EnemyLootSlotUI] 战利品已转移给 {_targetUnit.name}。");
    }

    #endregion
}
