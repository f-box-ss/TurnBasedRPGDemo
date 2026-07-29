using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 单位悬浮提示 UI（可挂载在场景任意位置，不需要作为 Unit 子级）。
/// 通过 UnitLayerMask 射线检测鼠标下的 Unit，显示其名字、血量、护甲、魔抗条。
/// 鼠标离开 Unit 后全透明，始终禁用射线阻挡以免影响点击游戏对象。
/// 需要 CanvasGroup 组件。
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class UnitStatWorldUI : MonoBehaviour
{
    [Header("UI 组件")]
    [SerializeField] private Image HealthBar;
    [SerializeField] private TextMeshProUGUI HealthBarText;

    [SerializeField] private Image ArmorBar;
    [SerializeField] private TextMeshProUGUI ArmorBarText;

    [SerializeField] private Image MagicResistanceBar;
    [SerializeField] private TextMeshProUGUI MagicResistanceBarText;
    [SerializeField] private TextMeshProUGUI UnitNameText;

    [Header("Buff 图标行")]
    [Tooltip("挂载 BuffIconDisplay 组件的 GameObject，负责显示目标单位的所有 Buff 图标和剩余回合")]
    [SerializeField] private BuffIconDisplay buffIconDisplay;

    /// <summary>当前悬浮的 Unit</summary>
    private Unit hoveredUnit;

    /// <summary>当前悬浮 Unit 的属性组件</summary>
    private UnitStats hoveredStats;

    /// <summary>当前悬浮 Unit 的 BuffManager 组件</summary>
    private BuffManager hoveredBuffManager;

    /// <summary>面板上的 CanvasGroup，用于控制透明度和射线阻挡</summary>
    private CanvasGroup canvasGroup;

    /// <summary>已缓存的相机引用</summary>
    private Camera cachedCamera;

    #region Unity 生命周期

    private void Start()
    {
        canvasGroup = GetComponent<CanvasGroup>();

        // 缓存相机
        cachedCamera = Camera.main;
        if (cachedCamera == null)
        {
            cachedCamera = FindAnyObjectByType<Camera>();
        }

        // 初始全透明 + 关闭射线阻挡
        SetUIVisible(false);
    }

    private void OnDestroy()
    {
        // 取消当前订阅，防止内存泄漏
        UnbindStatsEvents();
    }

    private void Update()
    {
        if (cachedCamera == null)
        {
            return;
        }

        // 射线检测鼠标下是否有 Unit
        Unit hitUnit = RaycastForUnit();

        if (hitUnit != hoveredUnit)
        {
            // 悬浮目标变化：解绑旧的，绑定新的
            UnbindStatsEvents();
            HideUI();

            if (hitUnit != null)
            {
                hoveredUnit = hitUnit;
                hoveredStats = hitUnit.GetComponent<UnitStats>();
                hoveredBuffManager = hitUnit.GetComponent<BuffManager>();
                BindStatsEvents();
                ShowUI();
                RefreshAll();

                // 绑定 Buff 图标行（解耦：仅传递引用，BuffIconDisplay 自行管理订阅）
                if (buffIconDisplay != null)
                {
                    buffIconDisplay.SetTarget(hoveredBuffManager, hitUnit);
                }
            }
            else
            {
                if (buffIconDisplay != null)
                {
                    buffIconDisplay.Clear();
                }

                hoveredUnit = null;
                hoveredStats = null;
                hoveredBuffManager = null;
            }
        }
    }

    #endregion

    #region 射线检测

    /// <summary>
    /// 从鼠标位置发射射线，检测 UnitLayerMask 上的 Unit。
    /// </summary>
    /// <returns>命中的 Unit，未命中返回 null</returns>
    private Unit RaycastForUnit()
    {
        if (UnitSelectedSystem.Instance == null)
        {
            return null;
        }

        Ray ray = cachedCamera.ScreenPointToRay(Input.mousePosition);
        if (Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                UnitSelectedSystem.Instance.UnitLayerMask))
        {
            return hit.collider.GetComponentInParent<Unit>();
        }

        return null;
    }

    #endregion

    #region 事件订阅管理

    /// <summary>订阅当前 hoveredStats / hoveredBuffManager 的属性变化事件</summary>
    private void BindStatsEvents()
    {
        if (hoveredStats != null)
        {
            hoveredStats.OnDamaged += OnUnitDamaged;
            hoveredStats.OnArmorChanged += OnUnitArmorChanged;
            hoveredStats.OnMagicResistanceChanged += OnUnitMagicResistanceChanged;
        }

        if (hoveredBuffManager != null)
        {
            hoveredBuffManager.OnBuffApplied += OnBuffChanged;
            hoveredBuffManager.OnBuffRemoved += OnBuffChanged;
        }
    }

    /// <summary>取消订阅当前 hoveredStats / hoveredBuffManager 的属性变化事件</summary>
    private void UnbindStatsEvents()
    {
        if (hoveredStats != null)
        {
            hoveredStats.OnDamaged -= OnUnitDamaged;
            hoveredStats.OnArmorChanged -= OnUnitArmorChanged;
            hoveredStats.OnMagicResistanceChanged -= OnUnitMagicResistanceChanged;
        }

        if (hoveredBuffManager != null)
        {
            hoveredBuffManager.OnBuffApplied -= OnBuffChanged;
            hoveredBuffManager.OnBuffRemoved -= OnBuffChanged;
        }
    }

    #endregion

    #region 显示 / 隐藏

    /// <summary>
    /// 通过 CanvasGroup 切换 UI 可见性。
    /// 不改变 GameObject 的 Active 状态，确保 Update() 持续运行。
    /// blocksRaycasts 始终为 false，避免阻挡点击游戏对象。
    /// </summary>
    private void SetUIVisible(bool _visible)
    {
        if (canvasGroup != null)
        {
            canvasGroup.alpha = _visible ? 1f : 0f;
            canvasGroup.blocksRaycasts = false;
        }
    }

    private void ShowUI()
    {
        SetUIVisible(true);
    }

    private void HideUI()
    {
        SetUIVisible(false);
    }

    #endregion

    #region 刷新 UI

    /// <summary>
    /// 刷新全部 UI 显示（名字 + 三条状态栏）。
    /// </summary>
    private void RefreshAll()
    {
        if (hoveredStats == null)
        {
            return;
        }

        // 单位名字
        if (UnitNameText != null)
        {
            UnitNameText.text = hoveredStats.GetUnitName();
        }

        RefreshHealthBar();
        RefreshArmorBar();
        RefreshMagicResistanceBar();
    }

    /// <summary>刷新血条：文字 = 当前/最大，FillAmount = 百分比</summary>
    private void RefreshHealthBar()
    {
        if (hoveredStats == null)
        {
            return;
        }

        if (HealthBarText != null)
        {
            HealthBarText.text = $"{hoveredStats.GetCurrentHealth()}/{hoveredStats.GetMaxHealth()}";
        }

        if (HealthBar != null)
        {
            HealthBar.fillAmount = hoveredStats.GetHealthNormalized();
        }
    }

    /// <summary>刷新护甲条：文字 = 当前/最大，FillAmount = 百分比</summary>
    private void RefreshArmorBar()
    {
        if (hoveredStats == null)
        {
            return;
        }

        if (ArmorBarText != null)
        {
            ArmorBarText.text = $"{hoveredStats.GetCurrentArmor()}/{hoveredStats.GetMaxArmor()}";
        }

        if (ArmorBar != null)
        {
            ArmorBar.fillAmount = hoveredStats.GetArmorNormalized();
        }
    }

    /// <summary>刷新魔抗条：文字 = 当前/最大，FillAmount = 百分比</summary>
    private void RefreshMagicResistanceBar()
    {
        if (hoveredStats == null)
        {
            return;
        }

        if (MagicResistanceBarText != null)
        {
            MagicResistanceBarText.text =
                $"{hoveredStats.GetCurrentMagicResistance()}/{hoveredStats.GetMaxMagicResistance()}";
        }

        if (MagicResistanceBar != null)
        {
            MagicResistanceBar.fillAmount = hoveredStats.GetMagicResistanceNormalized();
        }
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

    /// <summary>
    /// BuffManager.OnBuffApplied / OnBuffRemoved → 刷新全部状态条。
    /// Buff 可能影响最大生命值（FalseLife）、护甲有效性（Chilled）等，
    /// 因此 Buff 变化时全面刷新。
    /// </summary>
    private void OnBuffChanged(BuffType _type)
    {
        RefreshAll();
    }

    #endregion
}
