using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 行动点圆珠 UI 组件。
/// 用绿 / 红 / 黑三色圆珠替代纯文字行动点显示。
///
/// 圆珠含义：
/// - 绿色：可用行动点
/// - 红色：即将消耗的行动点（技能预览，pendingSkill 非空时显示）
/// - 黑色：已使用 / 空行动点
///
/// 交互流程：
/// 1. 点击技能图标 → pendingSkill 被设置 → AP 预览消耗数变为红色
/// 2. 取消技能释放 → pendingSkill 被清空 → 红色还原为绿色
/// 3. 技能释放完毕 → AP 扣除 → 已消耗部分变为黑色
///
/// 挂载到 Canvas 下的 ActionPointPanel（或任意容器父级）上。
/// </summary>
public class ActionPointUI : MonoBehaviour
{
    [Header("预制体与容器")]
    [Tooltip("单个行动点圆珠预制体（需挂载 Image 组件，sprite 由本脚本运行时替换）")]
    [SerializeField] private GameObject dotPrefab;

    [Tooltip("圆珠的父级容器（建议挂载 HorizontalLayoutGroup，间距 4~8px）")]
    [SerializeField] private Transform dotsContainer;

    [Header("圆珠 Sprite")]
    [Tooltip("绿色圆珠 — 可用行动点")]
    [SerializeField] private Sprite greenDot;

    [Tooltip("红色圆珠 — 即将消耗的行动点（技能预览）")]
    [SerializeField] private Sprite redDot;

    [Tooltip("黑色圆珠 — 已使用 / 空行动点")]
    [SerializeField] private Sprite blackDot;

    // ──── 运行时状态 ────

    private readonly List<Image> dotImages = new List<Image>();

    private Unit subscribedUnit;
    private UnitActionPoints subscribedAP;
    private Skill lastPendingSkill;
    private int lastCurrentAP = -1;
    private int lastMaxAP = -1;

    // ──── 生命周期 ────

    private void Start()
    {
        // 防御性检查：预制体和容器未赋值时静默退出
        if (dotPrefab == null)
        {
            Debug.LogError("ActionPointUI: dotPrefab 未在 Inspector 中赋值。");
            return;
        }

        if (dotsContainer == null)
        {
            Debug.LogError("ActionPointUI: dotsContainer 未在 Inspector 中赋值。");
            return;
        }

        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnSelectedUnitChanged;
            // 初始同步：可能已有选中单位
            OnSelectedUnitChanged(UnitSelectedSystem.Instance.selectedUnit);
        }

        // 订阅模式切换：即时制隐藏，回合制显示
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnModeChanged_UpdateVisibility;
            // 初始同步
            UpdateContainerVisibility(GameModeManager.Instance.CurrentMode);
        }
    }

    private void Update()
    {
        // 轻量轮询：仅在 pendingSkill 变化时刷新红/绿分配
        if (subscribedUnit != null)
        {
            if (subscribedUnit.pendingSkill != lastPendingSkill)
            {
                RefreshDots();
            }
        }
    }

    private void OnDestroy()
    {
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnSelectedUnitChanged;
        }

        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged_UpdateVisibility;
        }

        UnsubscribeFromAP();
    }

    // ──── 事件处理 ────

    private void OnSelectedUnitChanged(Unit _unit)
    {
        UnsubscribeFromAP();
        subscribedUnit = _unit;

        if (_unit != null)
        {
            UnitActionPoints ap = _unit.GetComponent<UnitActionPoints>();
            if (ap != null)
            {
                ap.OnAPChanged += OnAPChanged;
                subscribedAP = ap;
            }
        }

        // 选中单位变化 → 完全重建圆珠（maxAP 可能不同）
        RebuildDots();
        RefreshDots();
    }

    private void OnAPChanged(int _current, int _max)
    {
        // maxAP 变化时需要重建圆珠数量
        if (_max != lastMaxAP)
        {
            RebuildDots();
        }

        RefreshDots();
    }

    private void OnModeChanged_UpdateVisibility(GameMode _oldMode, GameMode _newMode)
    {
        UpdateContainerVisibility(_newMode);
        // 模式切换后立即刷新一次圆珠：
        // SwitchToTurnBasedMode() 中 InitializeForTurn → OnAPChanged 触发 RefreshDots()
        // 时 CurrentMode 仍为 RealTime（CurrentMode = TurnBased 在其后才执行），
        // 导致 RefreshDots() 内 isRealTime=true → displayCurrentAP=maxAP → 全绿。
        // 此处补一次刷新，确保回合制下用正确的 CurrentActionPoints 值。
        RefreshDots();
    }

    /// <summary>
    /// 即时制隐藏 dotsContainer，回合制显示。
    /// </summary>
    private void UpdateContainerVisibility(GameMode _mode)
    {
        if (dotsContainer != null)
        {
            dotsContainer.gameObject.SetActive(_mode == GameMode.TurnBased);
        }
    }

    private void UnsubscribeFromAP()
    {
        if (subscribedAP != null)
        {
            subscribedAP.OnAPChanged -= OnAPChanged;
            subscribedAP = null;
        }
    }

    // ──── 圆珠管理 ────

    /// <summary>
    /// 根据当前单位的 maxAP 重新实例化圆珠。
    /// 先销毁旧的，再按 maxAP 数量创建新的。
    /// </summary>
    private void RebuildDots()
    {
        // 销毁旧圆珠
        for (int i = 0; i < dotImages.Count; i++)
        {
            if (dotImages[i] != null)
            {
                Destroy(dotImages[i].gameObject);
            }
        }
        dotImages.Clear();

        if (subscribedAP == null || dotPrefab == null || dotsContainer == null)
        {
            return;
        }

        int maxAP = subscribedAP.MaxActionPoints;

        for (int i = 0; i < maxAP; i++)
        {
            GameObject dot = Instantiate(dotPrefab, dotsContainer);
            Image img = dot.GetComponent<Image>();
            if (img == null)
            {
                Debug.LogWarning($"ActionPointUI: dotPrefab 上未找到 Image 组件，已自动添加。", dotPrefab);
                img = dot.AddComponent<Image>();
            }
            dotImages.Add(img);
        }

        // 强制刷新布局（确保 HorizontalLayoutGroup 立即排列）
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dotsContainer);
    }

    /// <summary>
    /// 根据当前 AP 和 pendingSkill 刷新所有圆珠的 sprite。
    /// 排列规则（从左到右）：绿色 → 红色 → 黑色。
    /// </summary>
    private void RefreshDots()
    {
        if (subscribedAP == null || dotImages.Count == 0)
        {
            return;
        }

        int currentAP = subscribedAP.CurrentActionPoints;
        int maxAP = subscribedAP.MaxActionPoints;

        // 即时制下 AP 不消耗，始终显示全绿
        bool isRealTime = GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime;

        int displayCurrentAP = isRealTime ? maxAP : currentAP;

        // 计算预览消耗：仅在索敌状态（ChantState / ReadyToAttackState）且回合制下显示。
        // CastState 期间 UseSkill() 已消耗 AP 但 pendingSkill 尚未清空，
        // 此时不应再显示红色预览，否则已释放的技能会短暂染红剩余可用行动点。
        int previewCost = 0;
        if (!isRealTime && subscribedUnit != null && subscribedUnit.pendingSkill != null)
        {
            UnitState currentState = subscribedUnit.stateMachine?.currentState;
            bool isTargeting = currentState is UnitChantState
                            || currentState is UnitReadyToAttackState;
            if (isTargeting)
            {
                previewCost = Mathf.Min(subscribedUnit.pendingSkill.ActionPointCost, displayCurrentAP);
            }
        }

        int greenCount = displayCurrentAP - previewCost;
        int redCount = previewCost;
        int blackCount = maxAP - displayCurrentAP;

        // 缓存当前状态（用于下次 Update 的 pendingSkill 变化检测）
        lastCurrentAP = currentAP;
        lastMaxAP = maxAP;
        lastPendingSkill = subscribedUnit?.pendingSkill;

        // 分配 sprite（从左到右：绿 → 红 → 黑）
        for (int i = 0; i < dotImages.Count; i++)
        {
            if (dotImages[i] == null)
            {
                continue;
            }

            if (i < greenCount)
            {
                dotImages[i].sprite = greenDot;
            }
            else if (i < greenCount + redCount)
            {
                dotImages[i].sprite = redDot;
            }
            else
            {
                dotImages[i].sprite = blackDot;
            }
        }
    }
}
