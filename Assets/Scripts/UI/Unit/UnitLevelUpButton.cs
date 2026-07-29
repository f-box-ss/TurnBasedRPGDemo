using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 属性升级按钮。
/// 挂载到四个主属性（Strength/Agility/Intelligence/Vitality）右侧的按钮上。
/// Inspector 中绑定 Button.onClick → AllocatePoint()。
/// 显隐由 PartyInventoryUI 在刷新时统一控制。
/// </summary>
[RequireComponent(typeof(Button))]
public class UnitLevelUpButton : MonoBehaviour
{
    [Header("目标属性")]
    [Tooltip("此按钮分配的目标属性（仅四大主属性有效）")]
    [SerializeField] private Stat.StatType targetStat;

    /// <summary>
    /// 公开方法，绑定到 Inspector 中 Button 的 OnClick 事件。
    /// 对当前选中单位的目标属性 +1，消耗 1 属性点。
    /// </summary>
    public void AllocatePoint()
    {
        Unit targetUnit = null;
        if (PartyInventoryUI.Instance != null && PartyInventoryUI.Instance.DisplayedUnit != null)
        {
            targetUnit = PartyInventoryUI.Instance.DisplayedUnit;
        }
        else if (UnitSelectedSystem.Instance != null)
        {
            targetUnit = UnitSelectedSystem.Instance.selectedUnit;
        }

        if (targetUnit == null) return;

        UnitStats stats = targetUnit.GetComponent<UnitStats>();
        if (stats == null) return;
        if (stats.AvailableAttributePoints <= 0) return;

        stats.UseAttributePoint(targetStat);
    }

    /// <summary>
    /// 由 PartyInventoryUI 调用，根据指定 UnitStats 的属性点决定按钮显隐。
    /// </summary>
    public void RefreshVisibility(UnitStats stats)
    {
        gameObject.SetActive(stats != null && stats.AvailableAttributePoints > 0);
    }
}
