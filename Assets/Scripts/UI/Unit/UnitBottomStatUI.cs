using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 屏幕底部单位状态面板：实时显示选中单位的血量、护甲、魔抗条（仅进度条，无文字）。
/// 通过 UnitSelectedSystem.OnSelectedUnitChanged 感知切换，通过
/// UnitStats 事件（OnDamaged / OnArmorChanged / OnMagicResistanceChanged）
/// 实现属性变化时实时刷新。
/// </summary>
public class UnitBottomStatUI : MonoBehaviour
{
    [Header("UI 组件")]
    [SerializeField] private Image HealthBar;
    [SerializeField] private Image ArmorBar;
    [SerializeField] private Image MagicResistanceBar;

    /// <summary>当前选中单位的属性组件</summary>
    private UnitStats currentStats;

    #region Unity 生命周期

    private void Start()
    {
        // 订阅选中单位变化事件
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnSelectedUnitChanged;
        }

        // 若已有默认选中（Inspector 预设），立即绑定
        if (UnitSelectedSystem.Instance != null
            && UnitSelectedSystem.Instance.selectedUnit != null)
        {
            BindToUnit(UnitSelectedSystem.Instance.selectedUnit);
        }
        else
        {
            RefreshAll();
        }
    }

    private void OnDestroy()
    {
        // 取消选中变化订阅
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnSelectedUnitChanged;
        }

        // 取消属性变化订阅
        UnbindStatsEvents();
    }

    #endregion

    #region 选中切换

    /// <summary>
    /// UnitSelectedSystem.OnSelectedUnitChanged 回调。
    /// 切换绑定的 UnitStats 并刷新所有状态条。
    /// </summary>
    private void OnSelectedUnitChanged(Unit _selectedUnit)
    {
        // 解绑旧的
        UnbindStatsEvents();

        if (_selectedUnit != null)
        {
            BindToUnit(_selectedUnit);
        }
        else
        {
            currentStats = null;
        }

        RefreshAll();
    }

    /// <summary>
    /// 绑定到指定单位：获取 UnitStats 并订阅属性变化事件。
    /// </summary>
    private void BindToUnit(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        currentStats = _unit.GetComponent<UnitStats>();
        BindStatsEvents();
    }

    #endregion

    #region 事件订阅管理

    /// <summary>订阅 currentStats 的属性变化事件</summary>
    private void BindStatsEvents()
    {
        if (currentStats != null)
        {
            currentStats.OnDamaged += OnUnitDamaged;
            currentStats.OnArmorChanged += OnUnitArmorChanged;
            currentStats.OnMagicResistanceChanged += OnUnitMagicResistanceChanged;
        }
    }

    /// <summary>取消订阅 currentStats 的属性变化事件</summary>
    private void UnbindStatsEvents()
    {
        if (currentStats != null)
        {
            currentStats.OnDamaged -= OnUnitDamaged;
            currentStats.OnArmorChanged -= OnUnitArmorChanged;
            currentStats.OnMagicResistanceChanged -= OnUnitMagicResistanceChanged;
        }
    }

    #endregion

    #region 刷新 UI

    /// <summary>
    /// 刷新全部三条状态栏。无选中单位时清空所有条。
    /// </summary>
    private void RefreshAll()
    {
        if (currentStats == null)
        {
            ClearAllBars();
            return;
        }

        RefreshHealthBar();
        RefreshArmorBar();
        RefreshMagicResistanceBar();
    }

    /// <summary>清空所有状态栏（选中取消或单位死亡时）</summary>
    private void ClearAllBars()
    {
        if (HealthBar != null)
        {
            HealthBar.fillAmount = 0f;
        }

        if (ArmorBar != null)
        {
            ArmorBar.fillAmount = 0f;
        }

        if (MagicResistanceBar != null)
        {
            MagicResistanceBar.fillAmount = 0f;
        }
    }

    /// <summary>刷新血条 fillAmount</summary>
    private void RefreshHealthBar()
    {
        if (currentStats == null || HealthBar == null)
        {
            return;
        }

        HealthBar.fillAmount = currentStats.GetHealthNormalized();
    }

    /// <summary>刷新护甲条 fillAmount</summary>
    private void RefreshArmorBar()
    {
        if (currentStats == null || ArmorBar == null)
        {
            return;
        }

        ArmorBar.fillAmount = currentStats.GetArmorNormalized();
    }

    /// <summary>刷新魔抗条 fillAmount</summary>
    private void RefreshMagicResistanceBar()
    {
        if (currentStats == null || MagicResistanceBar == null)
        {
            return;
        }

        MagicResistanceBar.fillAmount = currentStats.GetMagicResistanceNormalized();
    }

    #endregion

    #region 事件回调

    /// <summary>UnitStats.OnDamaged → 刷新血量显示</summary>
    private void OnUnitDamaged(object _sender, EventArgs _e)
    {
        RefreshHealthBar();
    }

    /// <summary>UnitStats.OnArmorChanged → 刷新护甲显示</summary>
    private void OnUnitArmorChanged(object _sender, EventArgs _e)
    {
        RefreshArmorBar();
    }

    /// <summary>UnitStats.OnMagicResistanceChanged → 刷新魔抗显示</summary>
    private void OnUnitMagicResistanceChanged(object _sender, EventArgs _e)
    {
        RefreshMagicResistanceBar();
    }

    #endregion
}
