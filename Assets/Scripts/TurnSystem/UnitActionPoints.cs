using System;
using UnityEngine;

/// <summary>
/// 单位行动点组件。
/// 挂载在 Unit GameObject 上，管理每回合的行动点（AP）和移动距离。
/// 移动消耗 1 AP/格，上限为 baseMoveDistance + (agility / 3)。
/// </summary>
[RequireComponent(typeof(Unit))]
public class UnitActionPoints : MonoBehaviour
{
    [Header("配置")]
    [SerializeField] private int maxActionPoints = 6;
    [SerializeField] private int baseMoveDistance = 4;
    [Tooltip("每回合开始时恢复到的行动点数（≤ maxActionPoints）")]
    [SerializeField] private int startActionPoints = 4;

    /// <summary>当前剩余行动点</summary>
    public int CurrentActionPoints { get; private set; }

    /// <summary>最大行动点</summary>
    public int MaxActionPoints
    {
        get { return maxActionPoints; }
    }

    /// <summary>本回合最大移动距离（base + agility）</summary>
    public int MoveDistance { get; private set; }

    /// <summary>本回合剩余可移动格数</summary>
    public int CurrentMoveRemaining { get; private set; }

    /// <summary>上回合剩余行动点，继承到下一回合（InitializeForTurn 时消费）</summary>
    private int carryOverAP = 0;

    /// <summary>行动点变化事件（current, max）</summary>
    public event Action<int, int> OnAPChanged;

    /// <summary>行动点耗尽事件</summary>
    public event Action OnAPExhausted;

    #region Unity 生命周期

    private const int RealTimeMoveDistance = 999;

    private void Awake()
    {
        CurrentActionPoints = startActionPoints;
        MoveDistance = RealTimeMoveDistance;
    }

    private void Start()
    {
        // 跟随模式切换动态调整 MoveDistance
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnModeChanged;
        }
    }

    private void OnDestroy()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged;
        }
    }

    /// <summary>
    /// 模式切换时调整 MoveDistance：即时制 → 999（无限制），回合制 → 正常计算值。
    /// </summary>
    private void OnModeChanged(GameMode _oldMode, GameMode _newMode)
    {
        if (_newMode == GameMode.RealTime)
        {
            MoveDistance = RealTimeMoveDistance;
        }
        else
        {
            RecalculateMoveDistance();
        }
    }

    #endregion

    #region 公开方法

    /// <summary>
    /// 回合开始时调用：重置 AP 和移动距离。
    /// 根据 UnitStats.agility 重新计算本回合最大移动格数，并扣除 Buff 惩罚。
    /// 当前回合 AP = startActionPoints + 上回合剩余继承（不超过 maxActionPoints）。
    /// 继承值消费后清零，防止重复加算。
    /// </summary>
    public void InitializeForTurn()
    {
        RecalculateMoveDistance();

        CurrentActionPoints = Mathf.Min(maxActionPoints, startActionPoints + carryOverAP);
        carryOverAP = 0;
        OnAPChanged?.Invoke(CurrentActionPoints, maxActionPoints);
    }

    /// <summary>
    /// 新轮开始时调用：仅重置 AP 到基础值（不含上回合继承），重新计算移动距离。
    /// 与 InitializeForTurn 的区别：不加 carryOverAP，确保 FindNextAvailableUnit 能找到有 AP 的单位。
    /// 真正的继承在 InitializeForTurn（单位回合正式开始时）才加上。
    /// 同时清零 carryOverAP，防止跨轮次/跨战斗残留。
    /// </summary>
    public void ResetForNewRound()
    {
        RecalculateMoveDistance();

        CurrentActionPoints = startActionPoints;
        carryOverAP = 0;
        OnAPChanged?.Invoke(CurrentActionPoints, maxActionPoints);
    }

    /// <summary>
    /// 重新计算移动距离：baseMoveDistance + agility/3 - Buff惩罚（如冰冻 -2）。
    /// 结果不低于 1。
    /// </summary>
    private void RecalculateMoveDistance()
    {
        UnitStats stats = GetComponent<UnitStats>();
        int agiBonus = (stats != null) ? Mathf.RoundToInt(stats.agility.GetValue() / 3) : 0;

        int penalty = 0;
        BuffManager bm = GetComponent<BuffManager>();
        if (bm != null)
        {
            penalty = BuffEffects.CalculateMoveDistancePenalty(bm.ActiveBuffs);
        }

        MoveDistance = baseMoveDistance + agiBonus - penalty;
        if (MoveDistance < 1)
        {
            MoveDistance = 1;
        }
    }

    /// <summary>
    /// 检查是否可以支付指定数量的 AP。
    /// </summary>
    public bool CanAfford(int _amount)
    {
        return CurrentActionPoints >= _amount;
    }

    /// <summary>
    /// 检查是否可以移动指定距离（格数）。
    /// 每次移动行动最多可走 MoveDistance 格，且需要至少有 1 AP。
    /// </summary>
    public bool CanMoveDistance(int _distance)
    {
        return MoveDistance >= _distance && CurrentActionPoints >= 1;
    }

    /// <summary>
    /// 消耗指定数量的 AP（用于技能）。
    /// 即时制下不消耗行动点，AP 始终固定为最大值。
    /// </summary>
    public void ConsumeAP(int _amount)
    {
        // 防御性检查：负数消耗无效
        if (_amount <= 0)
        {
            return;
        }

        // 即时制下不消耗行动点
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime)
        {
            return;
        }

        CurrentActionPoints = Mathf.Max(0, CurrentActionPoints - _amount);
        OnAPChanged?.Invoke(CurrentActionPoints, maxActionPoints);

        if (CurrentActionPoints <= 0)
        {
            OnAPExhausted?.Invoke();
        }
    }

    /// <summary>
    /// 消耗 AP（移动行动）。
    /// 每次移动行动消耗 1 AP，在该行动内最多可走 MoveDistance 格。
    /// 即时制下不消耗，移动距离无限。
    /// </summary>
    public void ConsumeMove(int _distance)
    {
        // 即时制下不消耗移动距离和 AP
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime)
        {
            return;
        }

        if (_distance <= 0)
        {
            return;
        }

        // 每次移动行动消耗 1 AP，不追踪每回合剩余移动距离
        ConsumeAP(1);
    }

    /// <summary>
    /// AP 是否已耗尽。
    /// </summary>
    public bool IsExhausted()
    {
        return CurrentActionPoints <= 0;
    }

    /// <summary>
    /// 为当前单位增加行动点（不超过上限）。
    /// 供技能（如 Adrenaline）或 Buff 效果使用。
    /// </summary>
    /// <param name="_amount">增加的行动点数</param>
    public void AddAP(int _amount)
    {
        if (_amount <= 0)
        {
            return;
        }

        // 即时制下 AP 固定为最大值，不需要增加
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime)
        {
            return;
        }

        CurrentActionPoints = Mathf.Min(maxActionPoints, CurrentActionPoints + _amount);
        OnAPChanged?.Invoke(CurrentActionPoints, maxActionPoints);
    }

    /// <summary>
    /// 强制清空所有 AP 和移动距离（用于手动结束回合）。
    /// 清零前将剩余 AP 保存到 carryOverAP，供该单位下一回合继承。
    /// </summary>
    public void DepleteAll()
    {
        carryOverAP = CurrentActionPoints;
        CurrentActionPoints = 0;
        OnAPChanged?.Invoke(CurrentActionPoints, maxActionPoints);
        OnAPExhausted?.Invoke();
    }

    #endregion
}
