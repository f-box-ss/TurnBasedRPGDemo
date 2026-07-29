using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 回合管理器（单例）。
/// 维护行动顺序队列（按 Agility 降序）、推进回合、触发回合事件、驱动敌人 AI。
///
/// 回合流程：
/// 1. StartTurnBasedMode() 构建行动顺序，开始第一个单位的回合
/// 2. 玩家回合：自动选中单位，玩家手动移动/使用技能
/// 3. 敌人回合：EnemyAI 自动操控，完成后自动结束
/// 4. AP 耗尽或手动调用 EndCurrentTurn() → 下一单位
/// 5. 所有单位行动完毕 → 新回合开始
/// </summary>
public class TurnManager : MonoBehaviour
{
    public static TurnManager Instance { get; private set; }

    /// <summary>当前正在行动的单位</summary>
    public Unit CurrentTurnUnit { get; private set; }

    /// <summary>当前回合数（从 1 开始）</summary>
    public int TurnNumber { get; private set; }

    /// <summary>当前是否为玩家回合（友方单位）</summary>
    public bool IsPlayerTurn { get; private set; }

    /// <summary>单位回合开始事件</summary>
    public event Action<Unit> OnTurnStarted;

    /// <summary>单位回合结束事件</summary>
    public event Action<Unit> OnTurnEnded;

    /// <summary>所有单位行动完毕（新一轮开始）事件</summary>
    public event Action OnRoundCompleted;

    /// <summary>战斗开始事件（检测到敌方单位时触发）</summary>
    public event Action OnCombatStart;

    /// <summary>战斗结束事件（一方全灭）</summary>
    public event Action OnCombatEnd;

    [Header("战斗开始 UI")]
    [Tooltip("战斗开始时显示的 UI（如「战斗开始」文字），显示 2 秒后自动隐藏")]
    [SerializeField] private GameObject combatBeginUI;

    [Header("战斗开始朝向")]
    [Tooltip("敌人朝向友方的旋转过渡时长（秒）")]
    [SerializeField] private float faceTargetDuration = 0.35f;

    /// <summary>获取当前行动顺序列表（按 Agility 降序，只读副本）</summary>
    public List<Unit> GetTurnOrder()
    {
        return new List<Unit>(turnOrder);
    }

    #region 内部状态

    /// <summary>行动顺序列表（按 Agility 降序）</summary>
    private List<Unit> turnOrder = new List<Unit>();

    /// <summary>当前在 turnOrder 中的索引</summary>
    private int currentTurnIndex;

    /// <summary>是否正在处理回合切换（防止重入）</summary>
    private bool isProcessingTurn;

    /// <summary>是否正在执行 EndCurrentTurn（防重复点击）</summary>
    private bool isEndingTurn;

    /// <summary>上次 EndCurrentTurn 时间（防快速连点，秒）</summary>
    private float lastEndTurnTime = -1f;

    /// <summary>两次 EndCurrentTurn 之间最小间隔（秒）</summary>
    private const float EndTurnMinInterval = 0.5f;

    /// <summary>是否处于回合制模式中</summary>
    private bool isActive;

    /// <summary>是否处于战斗状态（启动时有敌方单位）</summary>
    private bool isInCombat;

    /// <summary>敌人回合协程引用</summary>
    private Coroutine enemyTurnCoroutine;

    #endregion

    #region Unity 生命周期

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("TurnManager: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }

        Unit.OnUnitSpawn += OnUnitSpawned_AddToTurnOrder;
    }

    private void OnDestroy()
    {
        Unit.OnUnitSpawn -= OnUnitSpawned_AddToTurnOrder;

        if (enemyTurnCoroutine != null)
        {
            StopCoroutine(enemyTurnCoroutine);
        }
    }

    #endregion

    #region 回合制启动 / 停止

    /// <summary>
    /// 启动回合制模式。
    /// 由 GameModeManager.SwitchToTurnBasedMode() 调用。
    /// </summary>
    public void StartTurnBasedMode()
    {
        isActive = true;
        TurnNumber = 1;
        isProcessingTurn = false;

        // 战斗列表为空时（手动 Tab 进入），扫描敌人探测范围决定是否触发战斗。
        // 放在 BuildTurnOrder 之前确保每次启动回合制都会执行。
        if (UnitManager.Instance != null
            && UnitManager.Instance.GetCombatUnitList().Count == 0)
        {
            EnemyAIDetection.TryTriggerCombatFromProximity();
        }

        // 构建行动顺序：所有存活单位按 Agility 降序排列
        BuildTurnOrder();

        // 记录启动时是否存在敌方单位（决定是否处于战斗状态）
        isInCombat = false;
        for (int i = 0; i < turnOrder.Count; i++)
        {
            Unit u = turnOrder[i];
            if (u != null && u.GetIsEnemy())
            {
                isInCombat = true;
                break;
            }
        }

        if (turnOrder.Count == 0)
        {
            Debug.LogWarning("TurnManager: 没有可用的单位，回合制无法启动。");
            return;
        }

        // 战斗开始时显示 CombatBeginUI（2 秒后自动隐藏）并触发事件
        if (isInCombat)
        {
            OnCombatStart?.Invoke();
            FaceEnemiesTowardFriendlies();
            if (combatBeginUI != null)
            {
                StartCoroutine(ShowCombatBeginUI());
            }
        }

        // 重置所有参与单位的 AP，确保新战斗从全新状态开始。
        // 上一场战斗可能中途结束（敌人死亡触发 OnCombatEnd），部分单位
        // AP 未耗尽，会导致 FindNextAvailableUnit 跳过这些单位，
        // 造成行动顺序与 turnOrder（按敏捷排序）不一致。
        for (int i = 0; i < turnOrder.Count; i++)
        {
            UnitActionPoints ap = turnOrder[i].GetComponent<UnitActionPoints>();
            if (ap != null)
            {
                ap.ResetForNewRound();
            }
        }

        currentTurnIndex = -1;
        AdvanceTurn();
    }

    /// <summary>
    /// 停止回合制模式。
    /// 由 GameModeManager.SwitchToRealTimeMode() 调用。
    /// </summary>
    public void StopTurnBasedMode()
    {
        isActive = false;
        isInCombat = false;

        if (enemyTurnCoroutine != null)
        {
            StopCoroutine(enemyTurnCoroutine);
            enemyTurnCoroutine = null;
        }

        CurrentTurnUnit = null;
        turnOrder.Clear();

        // 重置防连点和重入标志，确保下一场战斗从干净状态开始
        isEndingTurn = false;
        lastEndTurnTime = -1f;
        isProcessingTurn = false;
    }

    #endregion

    #region 回合推进

    /// <summary>
    /// 手动结束当前回合（预留给 Button 绑定）。
    /// 仅在玩家回合有效，敌人回合点击无效。
    /// 内置防重复点击机制（0.5s 冷却 + 重入锁）。
    /// </summary>
    public void EndCurrentTurn()
    {
        EndCurrentTurnInternal(_manualClick: true);
    }

    /// <summary>
    /// 结束当前回合的内部实现。
    /// </summary>
    /// <param name="_manualClick">
    /// true = 玩家手动点击按钮，应用玩家回合检查 + 防连点保护。
    /// false = 程序自动调用（敌人协程结束等），跳过按钮保护。
    /// </param>
    private void EndCurrentTurnInternal(bool _manualClick)
    {
        if (!isActive || !isProcessingTurn)
        {
            return;
        }

        if (_manualClick)
        {
            // 敌人回合手动点击无效（防止打断敌人协程导致 UI 异常刷新）
            if (!IsPlayerTurn)
            {
                return;
            }

            // 防重入：正在执行中 → 忽略
            if (isEndingTurn)
            {
                return;
            }

            // 防连点：距离上次调用不足最小间隔 → 忽略
            if (lastEndTurnTime >= 0f && Time.time - lastEndTurnTime < EndTurnMinInterval)
            {
                return;
            }

            isEndingTurn = true;
            lastEndTurnTime = Time.time;
        }

        // 强制耗尽当前单位的 AP
        if (CurrentTurnUnit != null)
        {
            UnitActionPoints ap = CurrentTurnUnit.GetComponent<UnitActionPoints>();
            if (ap != null)
            {
                ap.DepleteAll();
            }
        }

        AdvanceTurn();

        if (_manualClick)
        {
            isEndingTurn = false;
        }
    }

    /// <summary>
    /// 推进到下一个可用单位。
    /// </summary>
    private void AdvanceTurn()
    {
        if (!isActive)
        {
            return;
        }

        isProcessingTurn = false;

        // 结束当前单位的回合
        Unit previousUnit = CurrentTurnUnit;
        if (previousUnit != null)
        {
            OnTurnEnded?.Invoke(previousUnit);
        }
        CurrentTurnUnit = null;

        // 仅战斗状态下检查战斗是否结束（一方全灭）
        if (isInCombat && CheckCombatEnd())
        {
            isInCombat = false;
            OnCombatEnd?.Invoke();
            return;
        }

        // 寻找下一个有 AP 的存活单位
        Unit nextUnit = FindNextAvailableUnit();

        if (nextUnit == null)
        {
            // 所有单位 AP 耗尽：开始新回合
            TurnNumber++;
            ResetAllUnitsForNewRound();
            BuildTurnOrder();
            currentTurnIndex = -1;
            nextUnit = FindNextAvailableUnit();

            if (nextUnit == null)
            {
                Debug.LogWarning("TurnManager: 新回合仍然没有可用的单位。");
                return;
            }

            OnRoundCompleted?.Invoke();
        }

        // 开始新单位的回合
        CurrentTurnUnit = nextUnit;
        isProcessingTurn = true;
        StartCurrentUnitTurn();
        OnTurnStarted?.Invoke(CurrentTurnUnit);
    }

    /// <summary>
    /// 从 turnOrder 中寻找下一个有 AP 的存活单位。
    /// </summary>
    private Unit FindNextAvailableUnit()
    {
        int startIndex = currentTurnIndex;
        int attempts = 0;

        while (attempts < turnOrder.Count)
        {
            currentTurnIndex = (currentTurnIndex + 1) % turnOrder.Count;
            attempts++;

            Unit candidate = turnOrder[currentTurnIndex];
            if (candidate == null)
            {
                continue;
            }

            // 检查是否死亡
            UnitStats stats = candidate.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            // 检查是否有 AP
            UnitActionPoints ap = candidate.GetComponent<UnitActionPoints>();
            if (ap != null && ap.CurrentActionPoints > 0)
            {
                return candidate;
            }
        }

        return null;
    }

    #endregion

    #region 单位回合生命周期

    /// <summary>
    /// 开始当前单位的回合：结算异常 → 减技能冷却 → 初始化 AP → 选中/EnemyAI。
    /// </summary>
    private void StartCurrentUnitTurn()
    {
        if (CurrentTurnUnit == null)
        {
            return;
        }

        UnitStats stats = CurrentTurnUnit.GetComponent<UnitStats>();

        // 1. 结算异常状态（-6s = 1 回合）
        if (stats != null)
        {
            stats.SettleAlimentsEffect();
        }

        // 结算异常状态可能导致单位死亡 → 战斗结束 → 自动切回即时制。
        // 此情况下 isActive 已变为 false，CurrentTurnUnit 已置 null，直接返回。
        if (!isActive || CurrentTurnUnit == null)
        {
            return;
        }

        // 结算异常状态可能导致单位死亡但战斗未结束（友方/敌方仍有余力）。
        // 此时自动跳过死亡单位，推进到下一个可用单位。
        if (stats != null && stats.GetWhetherUnitDead())
        {
            AdvanceTurn();
            return;
        }

        // 2. 减少所有技能的冷却回合
        Skill[] skills = CurrentTurnUnit.GetComponents<Skill>();
        for (int i = 0; i < skills.Length; i++)
        {
            if (skills[i] != null)
            {
                skills[i].DecrementCooldown();
            }
        }

        // 4. 初始化行动点
        UnitActionPoints ap = CurrentTurnUnit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            ap.InitializeForTurn();
        }

        // 5. 设置相机跟随目标（持续跟随当前行动单位的高度）
        if (CameraController.Instance != null)
        {
            CameraController.Instance.SetFollowTarget(CurrentTurnUnit.transform);
            CameraController.Instance.MoveToWorldPosition(CurrentTurnUnit.transform.position);
        }

        // 6. 根据阵营分支处理
        if (!CurrentTurnUnit.GetIsEnemy())
        {
            // 玩家回合：自动选中单位
            IsPlayerTurn = true;

            if (UnitSelectedSystem.Instance != null)
            {
                UnitSelectedSystem.Instance.SetSelectedUnit(CurrentTurnUnit);
            }
        }
        else
        {
            // 敌人回合：启动 EnemyAI 协程
            IsPlayerTurn = false;

            enemyTurnCoroutine = StartCoroutine(EnemyTurnCoroutine(CurrentTurnUnit));
        }
    }

    /// <summary>
    /// 敌人回合协程：循环行动直到 AP 耗尽或无法继续行动，然后自动结束回合。
    /// 每次循环：TakeTurn 执行一次行动（技能或移动）→ 等待回到 IdleState → 检查 AP。
    /// </summary>
    private IEnumerator EnemyTurnCoroutine(Unit _enemyUnit)
    {
        // 等待一帧让 UI 更新
        yield return null;

        EnemyAI enemyAI = _enemyUnit.GetComponent<EnemyAI>();
        if (enemyAI != null)
        {
            UnitActionPoints ap = _enemyUnit.GetComponent<UnitActionPoints>();

            // 循环行动直到 AP 耗尽或无法继续行动
            while (ap != null && !ap.IsExhausted())
            {
                // 记录行动前的状态，用于判断 TakeTurn 是否实际执行了行动
                UnitState stateBefore = _enemyUnit.stateMachine.currentState;
                enemyAI.TakeTurn(_enemyUnit);
                UnitState stateAfter = _enemyUnit.stateMachine.currentState;

                // 如果 TakeTurn 前后都处于 IdleState → 无有效行动可执行，退出循环
                if (stateBefore is UnitIdleState && stateAfter is UnitIdleState)
                {
                    break;
                }

                // 等待敌人回到 IdleState（移动/技能完成）。
                // 若处于 OA 僵直中则继续等待（即使已在 IdleState），
                // 防止 OA 中断移动后协程提前退出等待循环。
                float timeout = 10f;
                float elapsed = 0f;
                while (_enemyUnit != null
                    && (!(_enemyUnit.stateMachine.currentState is UnitIdleState)
                        || (enemyAI != null && enemyAI.IsOAStunned))
                    && elapsed < timeout)
                {
                    yield return null;
                    elapsed += Time.deltaTime;
                }

                if (elapsed >= timeout)
                {
                    Debug.LogWarning($"[TurnManager] EnemyTurnCoroutine: 等待 {_enemyUnit.name} 回到 IdleState 超时 ({timeout}s)");
                    break;
                }

                // 技能间停留时间，防止技能连发导致逻辑混乱
                float idleWait = (enemyAI != null) ? enemyAI.SkillCooldownIdleTime : 1f;
                yield return new WaitForSeconds(idleWait);
            }
        }
        else
        {
            Debug.LogWarning($"[TurnManager] EnemyTurnCoroutine: {_enemyUnit.name} 上没有 EnemyAI 组件!");
        }

        // 短暂停顿让玩家看到敌人最终状态
        yield return new WaitForSeconds(0.5f);

        // 结束回合（程序自动调用，跳过按钮保护）
        enemyTurnCoroutine = null;
        if (isActive && isProcessingTurn && CurrentTurnUnit == _enemyUnit)
        {
            EndCurrentTurnInternal(_manualClick: false);
        }
    }

    /// <summary>
    /// 战斗开始时显示 CombatBeginUI 2 秒后自动隐藏。
    /// </summary>
    private IEnumerator ShowCombatBeginUI()
    {
        combatBeginUI.SetActive(true);
        yield return new WaitForSeconds(2f);
        combatBeginUI.SetActive(false);
    }

    #endregion

    #region 辅助方法

    /// <summary>
    /// 按 Agility 降序构建行动顺序列表。
    ///
    /// 单位来源优先级：
    /// 1. 战斗列表非空 → 仅包含战斗列表中的存活单位（探测触发或附近拉入的敌人）
    /// 2. 战斗列表为空 → 仅包含友方单位（和平回合制，手动 Tab 且无敌人在探测范围内）
    /// </summary>
    private void BuildTurnOrder()
    {
        turnOrder.Clear();

        if (UnitManager.Instance == null)
        {
            return;
        }

        // 战斗列表非空 → 仅战斗参与单位进入行动顺序
        List<Unit> combatList = UnitManager.Instance.GetCombatUnitList();
        List<Unit> sourceList = (combatList != null && combatList.Count > 0)
            ? combatList
            : UnitManager.Instance.GetFriendlyUnitList();

        if (sourceList == null)
        {
            return;
        }

        // 收集所有存活单位
        List<Unit> validUnits = new List<Unit>();
        for (int i = 0; i < sourceList.Count; i++)
        {
            Unit unit = sourceList[i];
            if (unit == null)
            {
                continue;
            }

            UnitStats stats = unit.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            validUnits.Add(unit);
        }

        // 按 Agility 降序排序（Agility 高的先行动）
        validUnits.Sort((Unit a, Unit b) =>
        {
            UnitStats sa = a.GetComponent<UnitStats>();
            UnitStats sb = b.GetComponent<UnitStats>();
            int agiA = (sa != null) ? sa.agility.GetValue() : 0;
            int agiB = (sb != null) ? sb.agility.GetValue() : 0;
            return agiB.CompareTo(agiA); // 降序
        });

        turnOrder = validUnits;
    }

    /// <summary>
    /// 新单位生成回调：始终插入 turnOrder 末尾。
    /// 当前轮次中新单位排最后行动；下一轮 BuildTurnOrder 会按敏捷重新排序。
    /// 插入末尾不影响 currentTurnIndex，无需调整指针。
    /// </summary>
    private void OnUnitSpawned_AddToTurnOrder(Unit _unit)
    {
        if (!isActive)
        {
            return;
        }

        if (_unit == null)
        {
            return;
        }

        if (turnOrder.Contains(_unit))
        {
            return;
        }

        turnOrder.Add(_unit);

        // 新生成的敌方单位加入回合后，更新战斗状态标记，
        // 确保后续 AdvanceTurn 中能正确执行战斗结束检测
        if (_unit.GetIsEnemy() && !isInCombat)
        {
            isInCombat = true;
            OnCombatStart?.Invoke();
            FaceEnemiesTowardFriendlies();
        }
    }

    /// <summary>
    /// 战斗开始时，所有敌方单位平滑转向离各自最近的友方单位。
    /// 仅绕世界 Y 轴旋转，不改变 X/Z 分量。
    /// </summary>
    private void FaceEnemiesTowardFriendlies()
    {
        if (UnitManager.Instance == null) return;

        List<Unit> enemies = UnitManager.Instance.GetEnemyUnitList();
        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();

        if (enemies == null || friendlies == null) return;
        if (enemies.Count == 0 || friendlies.Count == 0) return;

        for (int i = 0; i < enemies.Count; i++)
        {
            Unit enemy = enemies[i];
            if (enemy == null) continue;

            // 找最近的友方
            Unit nearest = null;
            float nearestDistSq = float.MaxValue;
            for (int j = 0; j < friendlies.Count; j++)
            {
                Unit f = friendlies[j];
                if (f == null) continue;

                float dSq = (f.transform.position - enemy.transform.position).sqrMagnitude;
                if (dSq < nearestDistSq)
                {
                    nearestDistSq = dSq;
                    nearest = f;
                }
            }

            if (nearest == null) continue;

            // 计算水平方向（仅 XZ 平面），用 Atan2 得到目标 Y 轴旋转角
            Vector3 dir = nearest.transform.position - enemy.transform.position;
            float targetYAngle = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            Quaternion targetRot = Quaternion.Euler(0f, targetYAngle, 0f);

            StartCoroutine(FaceTargetRoutine(enemy.transform, targetRot, faceTargetDuration));
        }
    }

    /// <summary>
    /// 平滑旋转协程：从当前朝向 Slerp 到目标朝向。
    /// </summary>
    private System.Collections.IEnumerator FaceTargetRoutine(
        Transform trans, Quaternion targetRot, float duration)
    {
        if (duration <= 0f)
        {
            trans.rotation = targetRot;
            yield break;
        }

        Quaternion startRot = trans.rotation;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            trans.rotation = Quaternion.Slerp(startRot, targetRot, t);
            yield return null;
        }

        trans.rotation = targetRot;
    }

    /// <summary>
    /// 检查战斗是否结束（当前战斗参与列表中一方全灭）。
    /// 仅检查 combatUnitsList（探测范围内加入本次战斗的单位），
    /// 不检查全局存活单位（远处未参战的敌人不影响本次战斗结束判定）。
    /// </summary>
    private bool CheckCombatEnd()
    {
        if (UnitManager.Instance == null)
        {
            return false;
        }

        List<Unit> combatUnits = UnitManager.Instance.GetCombatUnitList();
        if (combatUnits == null || combatUnits.Count == 0)
        {
            return false;
        }

        bool hasFriendly = false;
        bool hasEnemy = false;

        for (int i = 0; i < combatUnits.Count; i++)
        {
            Unit unit = combatUnits[i];
            if (unit == null)
            {
                continue;
            }

            UnitStats stats = unit.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            if (unit.GetIsEnemy())
            {
                hasEnemy = true;
            }
            else
            {
                hasFriendly = true;
            }
        }

        bool combatEnded = !hasFriendly || !hasEnemy;
        return combatEnded;
    }

    /// <summary>
    /// 检查战斗是否结束，若结束则立即触发 OnCombatEnd。
    /// 供外部在单位死亡时调用（不等待 AdvanceTurn）。
    /// 仅在战斗状态下才检查（无敌人时进入回合制不算战斗，友方阵亡不应退出）。
    /// </summary>
    public void CheckAndHandleCombatEnd()
    {
        if (!isActive)
        {
            return;
        }

        if (!isInCombat)
        {
            return;
        }

        if (CheckCombatEnd())
        {
            OnCombatEnd?.Invoke();
        }
    }

    /// <summary>
    /// 回合中途触发战斗（和平回合制下玩家走进探测范围）。
    ///
    /// 重建行动顺序（按敏捷降序），中断当前单位行动，让敏捷最高的单位
    /// （无论敌我）第一个行动。与 StartTurnBasedMode 不同：不重置回合计数，
    /// 不重新初始化 AP（避免给已行动过的单位回满 AP）。
    ///
    /// 由 EnemyAIDetection.TriggerCombat() 在回合制下探测到友方时调用。
    /// </summary>
    public void HandleCombatTriggeredDuringTurn()
    {
        if (!isActive)
        {
            return;
        }

        List<Unit> combatList = UnitManager.Instance.GetCombatUnitList();
        if (combatList == null || combatList.Count == 0)
        {
            return;
        }

        bool wasFirstCombat = !isInCombat;
        isInCombat = true;

        // 1. 中断当前单位行动：强制回到 IdleState，清除 pendingSkill/path
        if (CurrentTurnUnit != null)
        {
            CurrentTurnUnit.pendingSkill = null;
            CurrentTurnUnit.currentPath = null;
            CurrentTurnUnit.pathIndex = 0;

            if (!(CurrentTurnUnit.stateMachine.currentState is UnitIdleState))
            {
                CurrentTurnUnit.stateMachine.ChangeState(CurrentTurnUnit.idleState);
            }
        }

        // 2. 停止敌人回合协程（正常不应存在，但做防御性清理）
        if (enemyTurnCoroutine != null)
        {
            StopCoroutine(enemyTurnCoroutine);
            enemyTurnCoroutine = null;
        }

        // 3. 重置处理状态
        isProcessingTurn = false;
        CurrentTurnUnit = null;

        // 4. 按敏捷降序重建行动顺序（包含所有战斗单位）
        BuildTurnOrder();

        if (turnOrder.Count == 0)
        {
            Debug.LogWarning("[TurnManager] HandleCombatTriggeredDuringTurn: 重建后行动顺序为空");
            return;
        }

        // 5. 战斗事件、朝向与 UI（仅首次）
        if (wasFirstCombat)
        {
            OnCombatStart?.Invoke();
            FaceEnemiesTowardFriendlies();
            if (combatBeginUI != null)
            {
                StartCoroutine(ShowCombatBeginUI());
            }
        }

        // 6. 从最高敏捷单位开始行动
        currentTurnIndex = -1;
        AdvanceTurn();
    }

    /// <summary>
    /// 新回合开始时，重置所有存活单位的 AP。
    /// </summary>
    private void ResetAllUnitsForNewRound()
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        if (aliveUnits == null)
        {
            return;
        }

        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit unit = aliveUnits[i];
            if (unit == null)
            {
                continue;
            }

            UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
            if (ap != null)
            {
                // 新轮重置：仅恢复到基础 AP（不含上回合继承），
                // 确保 FindNextAvailableUnit 能找到有 AP 的单位。
                // 真正的继承在 InitializeForTurn（单位回合正式开始时）才加上。
                ap.ResetForNewRound();
            }
        }
    }

    #endregion
}
