using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 借机攻击（被动技能）：当敌方单位尝试离开自身周围 1 格范围时，
/// 自动对其发动一次剑击（复用 Skill_Common_SwordSlash 的伤害+动画）。
///
/// 规则：
/// - 每回合每角色可借机攻击任意敌人，但同一敌人每轮最多被同一角色借机攻击一次
/// - 不消耗 AP、不触发 Skill_Common_SwordSlash 的冷却
/// - 被借机攻击的敌人暂停移动 → 借机攻击结束后继续移动
/// </summary>
public class Skill_Passive_OpportunityAttack : Skill
{
    [Header("借机攻击配置")]
    [Tooltip("引用的剑击技能（共用伤害公式、动画和相邻格判定）")]
    [SerializeField]
    private Skill_Common_SwordSlash swordSlashSkill;

    /// <summary>本回合内已被此角色借机攻击过的敌人集合（每轮重置）</summary>
    private HashSet<Unit> attackedThisRound = new HashSet<Unit>();

    /// <summary>当前正在执行的 OA 协程引用（防止重入）</summary>
    private Coroutine activeOACoroutine;

    protected override void Start()
    {
        base.Start();

        // 订阅新单位生成事件，以便追踪所有敌方单位的移动
        Unit.OnUnitSpawn += OnAnyUnitSpawned;

        // 兜底：遍历已存在的敌人（本技能 Start 晚于敌人 Start 时，OnUnitSpawn 已错过）
        if (UnitManager.Instance != null)
        {
            Unit me = GetComponent<Unit>();
            if (me != null)
            {
                for (int i = 0; i < UnitManager.Instance.units.Count; i++)
                {
                    Unit u = UnitManager.Instance.units[i];
                    if (u != null && u.GetIsEnemy() != me.GetIsEnemy())
                    {
                        u.OnHexStepMoved += OnEnemyStepMoved;
                    }
                }
            }
        }

        // 订阅回合事件：每轮重置单角色单敌人限制
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnRoundCompleted += OnRoundCompleted;
        }
    }

    private void OnDestroy()
    {
        Unit.OnUnitSpawn -= OnAnyUnitSpawned;

        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnRoundCompleted -= OnRoundCompleted;
        }

        // 取消订阅所有已追踪敌人的步进事件
        if (UnitManager.Instance != null)
        {
            for (int i = 0; i < UnitManager.Instance.units.Count; i++)
            {
                Unit u = UnitManager.Instance.units[i];
                if (u != null)
                {
                    u.OnHexStepMoved -= OnEnemyStepMoved;
                }
            }
        }
    }

    /// <summary>被动技能不显示在技能槽 UI 中</summary>
    public override bool IsPassive => true;

    #region 事件订阅

    /// <summary>
    /// 新单位生成时：若为敌方单位，订阅其六边形步进移动事件。
    /// </summary>
    private void OnAnyUnitSpawned(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        Unit me = GetComponent<Unit>();
        if (me == null)
        {
            return;
        }

        // 只追踪敌方单位的移动
        if (_unit.GetIsEnemy() != me.GetIsEnemy())
        {
            _unit.OnHexStepMoved += OnEnemyStepMoved;
        }
    }

    /// <summary>
    /// 每轮完成时清空借机攻击记录（允许下一轮再次借机攻击相同敌人）。
    /// </summary>
    private void OnRoundCompleted()
    {
        attackedThisRound.Clear();
    }

    /// <summary>
    /// 敌方单位即将完成一个六边形步进时触发（在坐标更新之前）。
    /// 检查是否满足借机攻击条件：敌人正从邻接格（距离 ≤ 1）移动到非邻接格（距离 > 1）。
    /// 满足时立即中断敌人移动（使其停在旧格），再由协程执行斩击。
    /// </summary>
    /// <param name="_enemy">移动的敌方单位</param>
    /// <param name="_fromCell">敌人当前所在的格子（旧格）</param>
    /// <param name="_toCell">敌人即将进入的格子（目标格）</param>
    private void OnEnemyStepMoved(Unit _enemy, HexCoordinates _fromCell, HexCoordinates _toCell)
    {
        // 已有 OA 协程运行中，跳过（防止同帧多次触发）
        if (activeOACoroutine != null)
        {
            return;
        }

        Unit me = GetComponent<Unit>();
        if (me == null)
        {
            return;
        }

        // 自身已死亡 → 不触发
        UnitStats myStats = me.GetComponent<UnitStats>();
        if (myStats != null && myStats.GetWhetherUnitDead())
        {
            return;
        }

        // 本回合已对此敌人发动过 OA → 不重复触发
        if (attackedThisRound.Contains(_enemy))
        {
            return;
        }

        // 核心判定：敌人从邻接格（距离 ≤ 1）试图移动到非邻接格（距离 > 1）
        int distFrom = me.currentGridPos.DistanceTo(_fromCell);
        int distTo = me.currentGridPos.DistanceTo(_toCell);

        if (distFrom <= 1 && distTo > 1)
        {
            attackedThisRound.Add(_enemy);

            // 立即中断敌人移动（在 MoveState 位置更新之前拦截，敌人仍停在旧格）
            _enemy.isMovementInterrupted = true;
            _enemy.SaveMovementState();
            _enemy.stateMachine.ChangeState(_enemy.idleState);

            // 通知 EnemyAI 进入 OA 僵直，阻止 EnemyTurnCoroutine 在 OA 期间继续调用 TakeTurn
            EnemyAI enemyAI = _enemy.GetComponent<EnemyAI>();
            if (enemyAI != null)
            {
                enemyAI.OnOpportunityAttacked();
            }

            // 启动 OA 协程：攻击者已邻接敌人，无需移动，直接斩击
            activeOACoroutine = StartCoroutine(ExecuteOA(_enemy));
        }
    }

    #endregion

    #region OA 执行协程

    /// <summary>
    /// 执行借机攻击的协程：
    /// 1. 敌人已停在旧格（邻接），攻击者无需移动
    /// 2. 面朝敌人 → 激活武器 → 直接进入 SwordSlashState
    /// 3. 等待斩击动画完成 → 清理状态 → 恢复敌人移动
    /// </summary>
    private IEnumerator ExecuteOA(Unit _enemy)
    {
        Unit me = GetComponent<Unit>();
        if (me == null)
        {
            // OA 无法执行：取消敌人僵直，立即恢复移动
            EnemyAI enemyAI = _enemy.GetComponent<EnemyAI>();
            if (enemyAI != null) enemyAI.CancelOAStun();
            else _enemy.ResumeMovement();
            activeOACoroutine = null;
            yield break;
        }

        if (swordSlashSkill == null)
        {
            Debug.LogWarning("Skill_Passive_OpportunityAttack: swordSlashSkill 未赋值。");
            EnemyAI enemyAI = _enemy.GetComponent<EnemyAI>();
            if (enemyAI != null) enemyAI.CancelOAStun();
            else _enemy.ResumeMovement();
            activeOACoroutine = null;
            yield break;
        }

        // ── 1. 配置 OA 攻击参数 ──
        me.isOpportunityAttack = true;
        me.pendingSkill = swordSlashSkill;
        me.pendingSkillTarget = _enemy;
        me.pendingCastPosition = _enemy.transform.position;

        // ── 2. 激活武器 ──
        if (me.weaponPrefab != null)
        {
            me.weaponPrefab.SetActive(true);
        }

        // ── 3. 面朝敌人（原地斩击，无需移动）──
        Vector3 dir = _enemy.transform.position - me.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.0001f)
        {
            me.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }

        // ── 4. 直接进入 SwordSlashState（敌人仍停在旧格，攻击者已邻接）──
        if (me.swordSlashState == null)
        {
            Debug.LogWarning($"[OA] {me.name}: swordSlashState 未初始化，OA 中断。");
            me.isOpportunityAttack = false;
            // OA 无法执行：取消敌人僵直，立即恢复移动
            EnemyAI enemyAI = _enemy.GetComponent<EnemyAI>();
            if (enemyAI != null) enemyAI.CancelOAStun();
            else _enemy.ResumeMovement();
            activeOACoroutine = null;
            yield break;
        }

        me.stateMachine.ChangeState(me.swordSlashState);

        // 等待斩击动画完成（SwordSlashState.OnAnimationComplete 回到 IdleState）
        // 带超时保护：最多等待 5 秒，防止动画事件丢失导致永久死循环
        const float oaTimeout = 5f;
        float oaElapsed = 0f;
        while (me != null && me.stateMachine.currentState != me.idleState && oaElapsed < oaTimeout)
        {
            yield return null;
            oaElapsed += Time.deltaTime;
        }

        if (oaElapsed >= oaTimeout)
        {
            Debug.LogWarning($"[OA] {me.name}: 等待 SwordSlash 完成超时 ({oaTimeout}s)，强制恢复。");
        }

        // 额外一帧确保状态稳定
        yield return null;

        // ── 5. 清理攻击者状态 ──
        if (me != null)
        {
            me.isOpportunityAttack = false;
            me.pendingSkill = null;
            me.pendingSkillTarget = null;
        }

        // ── 6. 启动敌人 OA 僵直恢复（替代直接 ResumeMovement）。
        //     由 EnemyAI 协程控制：等待 oaRecoveryTime → 清除僵直 → 恢复移动。
        //     这确保 EnemyTurnCoroutine 不会在 OA 动画结束后立即调用 TakeTurn，
        //     而是等待敌人完成僵直 + 移动恢复后再继续 AI 决策。
        EnemyAI enemyAIComponent = _enemy.GetComponent<EnemyAI>();
        if (enemyAIComponent != null)
        {
            enemyAIComponent.StartOAStunRecovery();
        }
        else
        {
            // 兜底：若 EnemyAI 组件缺失，直接恢复移动
            _enemy.ResumeMovement();
        }

        activeOACoroutine = null;
    }

    #endregion
}
