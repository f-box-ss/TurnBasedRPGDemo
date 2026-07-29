using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Buff 图标行显示组件。挂载到任意 UI 面板下，通过 SetTarget() 绑定目标单位的
/// BuffManager，自动显示/更新该单位所有活跃 Buff 的图标和剩余回合数。
///
/// 使用方式：
/// 1. 在 Inspector 中配置 iconPrefab（BuffIconUI 预制体）、container（水平 LayoutGroup）、iconMap
/// 2. 外部调用 SetTarget(buffManager, unit) 绑定目标
/// 3. 切换目标或离开时调用 Clear()
///
/// 解耦设计：不依赖 UnitStatWorldUI 或其他 UI 系统，仅依赖 BuffManager + TurnManager 单例。
/// 可在 UnitStatWorldUI、UnitPortraitUI 等任意面板上复用。
/// </summary>
public class BuffIconDisplay : MonoBehaviour
{
    [Header("预制体与容器")]
    [Tooltip("单个 Buff 图标预制体（需挂 BuffIconUI 组件）")]
    [SerializeField] private BuffIconUI iconPrefab;

    [Tooltip("图标排列容器（建议使用 HorizontalLayoutGroup）")]
    [SerializeField] private Transform container;

    [Header("图标映射")]
    [Tooltip("BuffType → Sprite 映射表。未来新增 Buff 在此补一行即可。")]
    [SerializeField] private BuffIconEntry[] iconMap;

    /// <summary>当前绑定的 BuffManager</summary>
    private BuffManager targetBuffManager;

    /// <summary>当前绑定的 Unit（用于判断回合事件）</summary>
    private Unit targetUnit;

    /// <summary>BuffType → Sprite 运行时字典</summary>
    private Dictionary<BuffType, Sprite> iconDict;

    /// <summary>活跃的图标实例列表（对象池：超出时隐藏而非销毁）</summary>
    private List<BuffIconUI> activeIcons = new List<BuffIconUI>();

    /// <summary>是否已订阅 TurnManager 回合事件</summary>
    private bool subscribedToTurnManager;

    /// <summary>即时制下定时刷新计时器（秒）</summary>
    private float realTimeRefreshTimer;

    /// <summary>即时制刷新间隔（秒）——高频刷新保证圆环倒计时动画平滑</summary>
    private const float RealTimeRefreshInterval = 0.1f;

    /// <summary>预热池大小：预实例化此数量的图标实例，避免首次悬停 Unit 时 Instantiate 卡顿</summary>
    private const int PrewarmPoolSize = 6;

    #region 初始化

    private void Awake()
    {
        // 构建运行时字典
        iconDict = new Dictionary<BuffType, Sprite>();
        if (iconMap != null)
        {
            for (int i = 0; i < iconMap.Length; i++)
            {
                if (!iconDict.ContainsKey(iconMap[i].type))
                {
                    iconDict[iconMap[i].type] = iconMap[i].icon;
                }
            }
        }

        // 预热对象池：提前 Instantiate 并隐藏图标实例，避免首次鼠标悬停 Unit 时
        // Refresh() 中 Instantiate(iconPrefab) 触发资源加载/Shader 编译导致单帧卡顿
        PrewarmPool();
    }

    /// <summary>
    /// 预热对象池：预创建 PrewarmPoolSize 个图标实例并全部隐藏。
    /// 将这些实例放入 activeIcons 列表供 Refresh() 复用，消除首次使用时的 Instantiate 开销。
    /// </summary>
    private void PrewarmPool()
    {
        if (iconPrefab == null || container == null)
        {
            return;
        }

        for (int i = 0; i < PrewarmPoolSize; i++)
        {
            BuffIconUI icon = Instantiate(iconPrefab, container);
            icon.gameObject.SetActive(false);
            activeIcons.Add(icon);
        }
    }

    private void OnDestroy()
    {
        Clear();
    }

    /// <summary>
    /// 即时制下定时刷新：回合制通过 OnTurnStarted 驱动，
    /// 即时制无回合事件，需要手动轮询 remainingDuration 变化。
    /// 每 RealTimeRefreshInterval 秒刷新一次，性能可忽略。
    /// </summary>
    private void Update()
    {
        if (targetBuffManager == null)
        {
            return;
        }

        if (GameModeManager.Instance == null
            || GameModeManager.Instance.CurrentMode != GameMode.RealTime)
        {
            return;
        }

        realTimeRefreshTimer += Time.deltaTime;
        if (realTimeRefreshTimer >= RealTimeRefreshInterval)
        {
            realTimeRefreshTimer = 0f;
            Refresh();
        }
    }

    #endregion

    #region 公共 API

    /// <summary>
    /// 绑定目标单位并立即刷新 Buff 图标。
    /// 传入 null 等效于 Clear()。
    /// </summary>
    /// <param name="_bm">目标 BuffManager</param>
    /// <param name="_unit">目标 Unit（用于判断回合事件中是否该刷新）</param>
    public void SetTarget(BuffManager _bm, Unit _unit)
    {
        // 先清理旧绑定
        ClearInternal();

        if (_bm == null)
        {
            return;
        }

        targetBuffManager = _bm;
        targetUnit = _unit;

        targetBuffManager.OnBuffApplied += OnBuffChanged;
        targetBuffManager.OnBuffRemoved += OnBuffChanged;

        realTimeRefreshTimer = 0f;
        SubscribeToTurnManager();
        Refresh();
    }

    /// <summary>
    /// 清除绑定，取消所有事件订阅，隐藏所有图标。
    /// </summary>
    public void Clear()
    {
        ClearInternal();
        HideAllIcons();
    }

    #endregion

    #region 事件回调

    private void OnBuffChanged(BuffType _type)
    {
        Refresh();
    }

    /// <summary>
    /// 回合开始时：若当前回合单位正是绑定的目标，刷新剩余回合数。
    /// Buff 时长在 SettleTurnEffects() 中递减，但不会触发 OnBuffApplied/Removed
    /// （除非过期），因此需要在此更新回合显示。
    /// </summary>
    private void OnTurnStarted(Unit _startedUnit)
    {
        if (_startedUnit == targetUnit)
        {
            Refresh();
        }
    }

    #endregion

    #region 刷新逻辑

    /// <summary>
    /// 读取 targetBuffManager.ActiveBuffs，创建/更新图标实例。
    /// 对象池策略：优先复用已有实例，多余的隐藏，不够的 Instantiate。
    /// </summary>
    private void Refresh()
    {
        if (targetBuffManager == null)
        {
            return;
        }

        // 防御性检查：避免 Inspector 漏配导致静默失败
        if (iconPrefab == null)
        {
            Debug.LogWarning($"[BuffIconDisplay] {name}: iconPrefab 未配置，无法创建 Buff 图标。请在 Inspector 中拖入 BuffIconUI 预制体。", this);
            return;
        }

        if (container == null)
        {
            Debug.LogWarning($"[BuffIconDisplay] {name}: container 未配置，无法创建 Buff 图标。请在 Inspector 中拖入图标容器 Transform。", this);
            return;
        }

        IReadOnlyList<BuffInstance> buffs = targetBuffManager.ActiveBuffs;
        if (buffs == null || buffs.Count == 0)
        {
            HideAllIcons();
            return;
        }

        int buffCount = buffs.Count;

        // 确保有足够的图标实例（对象池）
        while (activeIcons.Count < buffCount)
        {
            BuffIconUI newIcon = Instantiate(iconPrefab, container);
            activeIcons.Add(newIcon);
        }

        // 更新每个图标
        for (int i = 0; i < activeIcons.Count; i++)
        {
            BuffIconUI icon = activeIcons[i];
            if (i < buffCount)
            {
                BuffInstance buff = buffs[i];
                icon.gameObject.SetActive(true);

                Sprite sprite = GetIcon(buff.type);
                string turnsText = GetTurnsText(buff);
                float fillAmount = GetFillAmount(buff);

                icon.SetData(sprite, turnsText, fillAmount, buff.type);
            }
            else
            {
                // 超出当前 Buff 数量的实例：隐藏（回池）
                icon.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>隐藏所有图标实例</summary>
    private void HideAllIcons()
    {
        for (int i = 0; i < activeIcons.Count; i++)
        {
            if (activeIcons[i] != null)
            {
                activeIcons[i].gameObject.SetActive(false);
            }
        }
    }

    #endregion

    #region 内部辅助

    private void ClearInternal()
    {
        if (targetBuffManager != null)
        {
            targetBuffManager.OnBuffApplied -= OnBuffChanged;
            targetBuffManager.OnBuffRemoved -= OnBuffChanged;
            targetBuffManager = null;
        }

        targetUnit = null;
        UnsubscribeFromTurnManager();
    }

    private void SubscribeToTurnManager()
    {
        if (subscribedToTurnManager)
        {
            return;
        }

        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnStarted += OnTurnStarted;
            subscribedToTurnManager = true;
        }
    }

    private void UnsubscribeFromTurnManager()
    {
        if (!subscribedToTurnManager)
        {
            return;
        }

        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnStarted -= OnTurnStarted;
        }

        subscribedToTurnManager = false;
    }

    /// <summary>从映射字典中获取 Buff 类型对应的 Sprite</summary>
    private Sprite GetIcon(BuffType _type)
    {
        iconDict.TryGetValue(_type, out Sprite sprite);
        return sprite; // 未找到时返回 null，Image 显示空白
    }

    /// <summary>
    /// 根据 Buff 实例计算剩余回合显示文字。
    /// 永久 Buff → "∞"；普通 Buff → 向上取整的剩余回合数。
    /// </summary>
    private static string GetTurnsText(BuffInstance _buff)
    {
        if (_buff == null)
        {
            return "";
        }

        if (BuffEffects.IsPermanent(_buff.type))
        {
            return "∞";
        }

        int turns = Mathf.CeilToInt(_buff.remainingDuration / 6f);
        if (turns <= 0)
        {
            turns = 0;
        }

        return turns.ToString();
    }

    /// <summary>
    /// 计算倒计时圆环的填充量。
    /// 永久 Buff 或初始时长为 0 → 满环 1f。
    ///
    /// 即时制：remainingDuration 每 6 秒跳变一次，turnTimer 记录 6s 窗口内的进度。
    /// 用 remainingDuration - turnTimer 作为有效剩余时间，圆环随时间平滑减少。
    ///
    /// 回合制：remainingDuration 在回合边界跳变，圆环跟随跳变（无中间帧）。
    /// </summary>
    private static float GetFillAmount(BuffInstance _buff)
    {
        if (_buff == null)
        {
            return 1f;
        }

        if (BuffEffects.IsPermanent(_buff.type))
        {
            return 1f;
        }

        float initial = _buff.initialDuration;
        if (initial <= 0f)
        {
            return 1f;
        }

        float effectiveRemaining = _buff.remainingDuration;

        // 即时制：扣除 6s 窗口内已流逝的时间，使圆环平滑动画
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime)
        {
            effectiveRemaining -= _buff.turnTimer;
        }

        float ratio = effectiveRemaining / initial;
        return Mathf.Clamp01(ratio);
    }

    #endregion

    #region 序列化类型

    /// <summary>BuffType → Sprite 映射条目（Inspector 可配置）</summary>
    [System.Serializable]
    public struct BuffIconEntry
    {
        [Tooltip("Buff/Debuff 类型")]
        public BuffType type;

        [Tooltip("对应的图标 Sprite")]
        public Sprite icon;
    }

    #endregion
}
