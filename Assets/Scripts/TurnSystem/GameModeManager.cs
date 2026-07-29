using System;
using UnityEngine;

/// <summary>
/// 游戏模式枚举。
/// </summary>
public enum GameMode
{
    RealTime,
    TurnBased
}

/// <summary>
/// 双模式管理器（单例）。
/// 管理即时制 ↔ 回合制切换，即时制下驱动异常状态实时计时。
///
/// 状态机：
/// - Peace（友方未处于战斗）：即时制/回合制自由切换
/// - Combat（友方处于战斗）：强制回合制，禁止手动切回即时制
/// - Combat → Peace：敌人全灭后自动切回即时制
///
/// 使用方式：
/// - 通过 Button 调用 ToggleMode() 或直接调用 SwitchToTurnBasedMode() / SwitchToRealTimeMode()
/// - 通过 OnModeChanged 事件监听模式切换
/// - 按 Tab 键可快速切换模式
/// </summary>
public class GameModeManager : MonoBehaviour
{
    public static GameModeManager Instance { get; private set; }

    [SerializeField] private GameMode currentMode = GameMode.RealTime;

    [Header("按钮 UI")]
    [Tooltip("结束回合按钮（仅回合制显示）")]
    [SerializeField] private GameObject endTurnButton;

    /// <summary>当前游戏模式</summary>
    public GameMode CurrentMode
    {
        get { return currentMode; }
        private set
        {
            if (currentMode != value)
            {
                GameMode oldMode = currentMode;
                currentMode = value;
                OnModeChanged?.Invoke(oldMode, value);
            }
        }
    }

    /// <summary>模式切换事件（oldMode, newMode）</summary>
    public event Action<GameMode, GameMode> OnModeChanged;

    #region Unity 生命周期

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("GameModeManager: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }

        // 订阅自身事件，用于更新按钮 UI
        OnModeChanged += OnModeChanged_UpdateButton;
    }

    private void Start()
    {
        // 初始化按钮为当前模式的图标
        RefreshModeButtonUI();

        // 订阅战斗结束事件：一方全灭后自动切回即时制
        TrySubscribeCombatEnd();
    }

    /// <summary>
    /// 订阅 TurnManager.OnCombatEnd。若 Start 时 TurnManager.Instance 尚未就绪，
    /// 延迟到下一帧重试（防御脚本执行顺序不确定的情况）。
    /// </summary>
    private void TrySubscribeCombatEnd()
    {
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnCombatEnd += OnCombatEnd_Handle;
            Debug.Log("[GameModeManager] 已订阅 TurnManager.OnCombatEnd。");
        }
        else
        {
            Debug.LogWarning("[GameModeManager] TurnManager.Instance 为 null，1 秒后重试订阅…");
            StartCoroutine(RetrySubscribeCombatEnd());
        }
    }

    private System.Collections.IEnumerator RetrySubscribeCombatEnd()
    {
        yield return new WaitForSeconds(1f);
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnCombatEnd += OnCombatEnd_Handle;
            Debug.Log("[GameModeManager] 重试成功：已订阅 TurnManager.OnCombatEnd。");
        }
        else
        {
            Debug.LogError("[GameModeManager] 重试失败：TurnManager.Instance 仍为 null，战斗结束后无法自动切回即时制！");
        }
    }

    private void Update()
    {
        // 即时制下：驱动所有存活单位的异常状态实时计时
        if (currentMode == GameMode.RealTime)
        {
            UpdateAilmentsRealTime();
            UpdateCooldownsRealTime();
        }

        // Tab 键快捷切换模式
        if (Input.GetKeyDown(KeyCode.Tab))
        {
            ToggleMode();
        }
    }

    private void OnDestroy()
    {
        // 取消自身事件订阅（Awake 中 += 的配对）
        OnModeChanged -= OnModeChanged_UpdateButton;

        // 取消外部事件订阅（Start 中 += 的配对）
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnCombatEnd -= OnCombatEnd_Handle;
        }
    }

    #endregion

    #region 模式切换（预留给 Button 绑定）

    /// <summary>
    /// 切换到回合制模式。
    /// 预留给 Button onClick 或敌人发现逻辑调用。
    /// </summary>
    public void SwitchToTurnBasedMode()
    {
        if (currentMode == GameMode.TurnBased)
        {
            return;
        }

        // 强制所有单位回到 IdleState，清除进行中的动作
        CancelAllUnitActions();

        // 先启动 TurnManager（构建行动顺序），再切换模式。
        // 确保 OnModeChanged 回调中能读取到已构建好的 turnOrder。
        if (TurnManager.Instance == null)
        {
            Debug.LogError("GameModeManager: TurnManager.Instance 为 null，无法切换到回合制。");
            return;
        }

        TurnManager.Instance.StartTurnBasedMode();
        CurrentMode = GameMode.TurnBased;
    }

    /// <summary>
    /// 切换回即时制模式。
    /// 预留给 Button onClick 或战斗结束逻辑调用。
    /// 注意：战斗状态下不允许手动切回即时制（由 ToggleMode 门控），
    /// 但 OnCombatEnd_Handle 会使用 force=true 先清除战斗状态再强制切换。
    /// </summary>
    /// <param name="_force">true=强制切换，跳过 IsAnyFriendlyInCombat 检查（仅供战斗结束回调使用）</param>
    public void SwitchToRealTimeMode(bool _force = false)
    {
        if (currentMode == GameMode.RealTime)
        {
            Debug.Log("[GameModeManager] SwitchToRealTimeMode: 已是即时制，无需切换。");
            return;
        }

        // 非强制模式下：战斗状态中不允许切回即时制
        if (!_force && IsAnyFriendlyInCombat())
        {
            Debug.Log("[GameModeManager] SwitchToRealTimeMode: 仍有友方处于战斗状态，阻止切换。");
            return;
        }

        Debug.Log($"[GameModeManager] 切换到即时制 (force={_force})");

        // 先切换模式，防止后续清理操作触发回合制逻辑（如 CheckAutoEndTurn 递归）
        CurrentMode = GameMode.RealTime;

        // 通知 TurnManager 停止回合制
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.StopTurnBasedMode();
        }
    }

    /// <summary>
    /// 即时制 ↔ 回合制切换（供 Button onClick / Tab 键绑定）。
    /// 即时制 → 回合制：直接切换。
    /// 回合制 → 即时制：仅在友方未处于战斗状态时允许。
    /// </summary>
    public void ToggleMode()
    {
        if (currentMode == GameMode.RealTime)
        {
            SwitchToTurnBasedMode();
        }
        else
        {
            // 战斗状态下不允许手动切回即时制
            if (IsAnyFriendlyInCombat())
            {
                return;
            }

            SwitchToRealTimeMode();
        }
    }

    #endregion

    #region 按钮 UI

    /// <summary>
    /// OnModeChanged 回调：模式切换时刷新按钮图标。
    /// </summary>
    private void OnModeChanged_UpdateButton(GameMode _oldMode, GameMode _newMode)
    {
        RefreshModeButtonUI();
    }

    /// <summary>
    /// 根据当前模式更新按钮上显示的文字。
    /// </summary>
    private void RefreshModeButtonUI()
    {
        if (endTurnButton != null)
        {
            endTurnButton.SetActive(currentMode == GameMode.TurnBased);
        }
    }

    #endregion

    #region 内部方法

    /// <summary>
    /// 检查是否有友方单位处于战斗状态。
    /// </summary>
    private bool IsAnyFriendlyInCombat()
    {
        if (UnitManager.Instance == null)
        {
            return false;
        }

        System.Collections.Generic.List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null)
        {
            return false;
        }

        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit u = friendlies[i];
            if (u != null && u.isInCombat)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 战斗结束回调：清除所有单位的战斗状态，强制切回即时制。
    /// force=true 会跳过 IsAnyFriendlyInCombat 检查（因为 ClearAllCombatState 刚执行完，检查理应通过；
    /// 若未通过说明有残留的 isInCombat 没被清理，强制跳过以免卡在回合制）。
    /// </summary>
    private void OnCombatEnd_Handle()
    {
        Debug.Log("[GameModeManager] OnCombatEnd 触发，准备切回即时制…");

        // 清除战斗状态
        if (UnitManager.Instance != null)
        {
            UnitManager.Instance.ClearAllCombatState();
        }

        // 强制切回即时制（跳过 IsAnyFriendlyInCombat 检查）
        SwitchToRealTimeMode(_force: true);
    }

    /// <summary>
    /// 即时制下：遍历所有存活单位，驱动异常状态实时衰减。
    /// </summary>
    private void UpdateAilmentsRealTime()
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        System.Collections.Generic.List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        if (aliveUnits == null)
        {
            return;
        }

        float deltaTime = Time.deltaTime;
        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit unit = aliveUnits[i];
            if (unit == null)
            {
                continue;
            }

            UnitStats stats = unit.GetComponent<UnitStats>();
            if (stats != null)
            {
                stats.UpdateAilmentsRealTime(deltaTime);
            }
        }
    }

    /// <summary>
    /// 即时制下：遍历所有存活单位的所有技能，驱动冷却实时计时。
    /// 6 秒 = 1 回合冷却，与回合制 DecrementCooldown() 等效。
    /// </summary>
    private void UpdateCooldownsRealTime()
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        System.Collections.Generic.List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        if (aliveUnits == null)
        {
            return;
        }

        float deltaTime = Time.deltaTime;
        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit unit = aliveUnits[i];
            if (unit == null)
            {
                continue;
            }

            Skill[] skills = unit.GetComponents<Skill>();
            for (int j = 0; j < skills.Length; j++)
            {
                if (skills[j] != null)
                {
                    skills[j].UpdateCooldownRealTime(deltaTime);
                }
            }
        }
    }

    /// <summary>
    /// 强制所有单位回到 IdleState，清除待处理的技能和路径。
    /// 在切换到回合制时调用，确保所有单位从一致的状态开始。
    /// </summary>
    private void CancelAllUnitActions()
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        for (int i = 0; i < UnitManager.Instance.units.Count; i++)
        {
            Unit unit = UnitManager.Instance.units[i];
            if (unit == null)
            {
                continue;
            }

            unit.pendingSkill = null;
            unit.currentPath = null;
            unit.pathIndex = 0;

            // 如果不在 IdleState，强制切回
            if (!(unit.stateMachine.currentState is UnitIdleState))
            {
                unit.stateMachine.ChangeState(unit.idleState);
            }
        }
    }

    #endregion
}
