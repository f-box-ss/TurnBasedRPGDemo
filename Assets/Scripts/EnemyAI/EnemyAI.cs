using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人 AI 组件（挂载在敌方 Unit 上）。
///
/// 即时制：持续探测范围内友方单位 → 发现后触发战斗（强制切回合制）。
/// 回合制：评分系统驱动 → 遍历技能调用各自的 EvaluateBestAITarget() →
///         选最高分技能释放 → 无技能可用则评分移动。
///
/// 技能专属的寻敌逻辑由 Skill.EvaluateBestAITarget() 实现（子类可重写）；
/// 移动评分和探测逻辑分别由 EnemyAIMoveEvaluator / EnemyAIDetection 辅助类实现。
/// </summary>
[RequireComponent(typeof(Unit))]
public class EnemyAI : MonoBehaviour
{
    private Unit unit;

    [Header("探测")]
    [SerializeField] private int detectionRange = 5;

    /// <summary>探测范围（格数），供 EnemyAIDetection 等外部查询</summary>
    public int DetectionRange => detectionRange;

    [Header("评分系统")]
    [Tooltip("技能范围内每多一个敌人目标的加分")]
    [SerializeField] private int targetEnemyBonus = 50;

    [Tooltip("每格距离的扣分值")]
    [SerializeField] private int distancePenalty = 10;

    [Tooltip("移动评分的基础分值")]
    [SerializeField] private int moveBaseScore = 100;

    [Header("僵直/冷却")]
    [Tooltip("被借机攻击后的僵直时间（秒），在此期间 AI 暂停决策，防止逻辑混乱")]
    [SerializeField] private float oaRecoveryTime = 1.5f;

    [Tooltip("释放技能后在 IdleState 的停留时间（秒），防止技能连发导致逻辑混乱")]
    [SerializeField] private float skillCooldownIdleTime = 1f;

    /// <summary>是否处于 OA 僵直中（AI 暂停决策，TurnManager 协程等待恢复）</summary>
    public bool IsOAStunned { get; private set; }

    /// <summary>技能间 Idle 停留时间（供 TurnManager 读取）</summary>
    public float SkillCooldownIdleTime => skillCooldownIdleTime;

    /// <summary>OA 僵直恢复协程引用（防止重复启动）</summary>
    private Coroutine oaStunCoroutine;

    #region Unity 生命周期

    private void Awake()
    {
        unit = GetComponent<Unit>();
    }

    private void Update()
    {
        // 即时制或回合制（和平状态下手动 Tab）均进行探测；
        // 已处于战斗状态则跳过。
        if (GameModeManager.Instance == null)
        {
            return;
        }

        // 死亡单位不进行探测，防止战斗结束后重新触发回合制
        if (unit != null)
        {
            UnitStats stats = unit.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                return;
            }
        }

        if (unit.isInCombat)
        {
            return;
        }

        // 探测范围内是否有友方单位 → 触发战斗（委托给 EnemyAIDetection 辅助类）
        if (EnemyAIDetection.DetectFriendlyInRange(unit, detectionRange))
        {
            EnemyAIDetection.TriggerCombat(unit, detectionRange);
        }
    }

    /// <summary>
    /// 技能施放期间（pendingSkill != null，即 ChantState / CastState），
    /// 在 LateUpdate 中强制朝向最近友方。
    /// 必须在 LateUpdate 而非 Update 中执行，因为 Animator.WriteTransforms
    /// 在 Update 之后、LateUpdate 之前写入 transform.rotation，
    /// LateUpdate 是渲染前最后一次修正机会。
    /// </summary>
    private void LateUpdate()
    {
        if (unit.pendingSkill != null)
        {
            FaceNearestFriendly();
        }
    }

    #endregion

    #region 朝向锁定

    /// <summary>
    /// 技能施放期间每帧强制朝向最近存活的友方单位（isEnemy == false）。
    /// 在 LateUpdate 中调用，确保在 Animator.WriteTransforms 之后执行。
    /// </summary>
    private void FaceNearestFriendly()
    {
        if (UnitManager.Instance == null) return;

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0) return;

        Unit nearest = null;
        float nearestDistSq = float.MaxValue;
        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit f = friendlies[i];
            if (f == null) continue;

            UnitStats stats = f.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            float dSq = (f.transform.position - unit.transform.position).sqrMagnitude;
            if (dSq < nearestDistSq)
            {
                nearestDistSq = dSq;
                nearest = f;
            }
        }

        if (nearest == null) return;

        Vector3 dir = nearest.transform.position - unit.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.0001f)
        {
            unit.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }

    #endregion

    #region OA 僵直与恢复

    /// <summary>
    /// 被借机攻击命中时由 Skill_Passive_OpportunityAttack 调用。
    /// 设置僵直标志并强制进入 IdleState，阻止 EnemyTurnCoroutine 继续调用 TakeTurn。
    /// </summary>
    public void OnOpportunityAttacked()
    {
        IsOAStunned = true;

        // 强制 IdleState（OA 中已切换过，此处防御性确保）
        if (unit != null && !(unit.stateMachine.currentState is UnitIdleState))
        {
            unit.stateMachine.ChangeState(unit.idleState);
        }
    }

    /// <summary>
    /// OA 动画播放完毕后由 Skill_Passive_OpportunityAttack 调用。
    /// 启动僵直恢复协程：等待 oaRecoveryTime → 清除僵直 → 恢复移动。
    /// </summary>
    public void StartOAStunRecovery()
    {
        if (oaStunCoroutine != null)
        {
            StopCoroutine(oaStunCoroutine);
        }

        oaStunCoroutine = StartCoroutine(OAStunRecoveryCoroutine());
    }

    /// <summary>
    /// OA 僵直恢复协程：
    /// 1. 等待 oaRecoveryTime（默认 1.5s）让 AI 逻辑稳定
    /// 2. 清除僵直标志，允许 TakeTurn 被再次调用
    /// 3. 清除移动中断标志，恢复之前保存的移动路径
    /// </summary>
    private System.Collections.IEnumerator OAStunRecoveryCoroutine()
    {
        yield return new WaitForSeconds(oaRecoveryTime);

        IsOAStunned = false;

        if (unit != null)
        {
            unit.isMovementInterrupted = false;
            unit.ResumeMovement();
        }

        oaStunCoroutine = null;
    }

    /// <summary>
    /// 立即取消 OA 僵直并恢复移动（不等待 oaRecoveryTime）。
    /// 供 OA 执行失败（swordSlashSkill 未赋值等异常情况）时使用，
    /// 确保敌人不会因 IsOAStunned 永久为 true 而卡死。
    /// </summary>
    public void CancelOAStun()
    {
        IsOAStunned = false;

        if (oaStunCoroutine != null)
        {
            StopCoroutine(oaStunCoroutine);
            oaStunCoroutine = null;
        }

        if (unit != null)
        {
            unit.isMovementInterrupted = false;
            unit.ResumeMovement();
        }
    }

    #endregion

    #region 回合制行为（入口）

    /// <summary>
    /// 执行敌人回合行为。
    /// 由 TurnManager.EnemyTurnCoroutine 调用。
    ///
    /// 决策流程：
    /// 1. AP 耗尽 → 不行动
    /// 2. 遍历所有技能，调用 skill.EvaluateBestAITarget() 获取最佳目标
    ///    → 应用评分公式 → 选最高分技能释放
    /// 3. 无技能可用 → 评分移动（委托给 EnemyAIMoveEvaluator）
    /// 4. 评分移动失败 → 回退：直接走向最近友方（部分移动）
    /// </summary>
    public void TakeTurn(Unit _enemyUnit)
    {
        if (_enemyUnit == null)
        {
            return;
        }

        // OA 僵直中不进行 AI 决策，等待恢复协程完成后再继续
        if (IsOAStunned)
        {
            return;
        }

        // 确保 unit 引用有效（可能在运行时被外部重新赋值）
        if (unit == null)
        {
            unit = _enemyUnit;
        }

        UnitActionPoints ap = GetComponent<UnitActionPoints>();

        if (ap != null && ap.IsExhausted())
        {
            return;
        }

        // 优先尝试释放技能
        ScoredAction? bestSkillAction = EvaluateBestSkill(ap);
        if (bestSkillAction.HasValue)
        {
            ScoredAction action = bestSkillAction.Value;

            unit.pendingSkill = action.skill;
            unit.pendingCastPosition = action.castWorldPosition;

            // 非吟唱技能（物理/方向）：进入 ReadyToAttackState
            if (!action.skill.RequiresChanting)
            {
                // 使用 EvaluateBestAITarget 中已查找到的目标单位。
                // 近战技能（SwordSlash）的 targetUnit 非 null；
                // 方向/自中心 AOE 技能（JumpStun/SpinSlash）的 targetUnit 为 null，均无害。
                unit.pendingSkillTarget = action.targetUnit;

                Debug.Log($"[AI] {unit.name} TakeTurn: 选中技能={action.skill.GetType().Name}, targetUnit={action.targetUnit?.name}, castPos={action.castWorldPosition}, score={action.score}");

                unit.stateMachine.ChangeState(unit.readyToAttackState);
                return;
            }

            // 吟唱技能：进入 ChantState，计时结束后自动转入 CastState 施放技能
            unit.stateMachine.ChangeState(unit.chantState);

            return;
        }

        // 无技能可用 → 评分移动（委托给 EnemyAIMoveEvaluator）
        ScoredAction? bestMoveAction = EnemyAIMoveEvaluator.EvaluateBestMove(
            unit, ap, targetEnemyBonus, distancePenalty, moveBaseScore);
        if (bestMoveAction.HasValue)
        {
            EnemyAIMoveEvaluator.ExecuteMove(unit, bestMoveAction.Value.moveDestination);
            return;
        }

        // 评分移动失败 → 回退：直接走向最近友方（部分移动）
        EnemyAIMoveEvaluator.MoveTowardNearestEnemy(unit, ap);
    }

    #endregion

    #region 技能评分

    /// <summary>
    /// 遍历所有技能，调用各自的 EvaluateBestAITarget() 获取最佳施法目标，
    /// 应用全局评分公式，返回评分最高的技能行动。
    ///
    /// 评分公式：skill.GetSkillValue() + (敌人数 × targetEnemyBonus) - (距离 × distancePenalty)
    ///
    /// 技能专属的寻敌逻辑（圆形范围 vs 矩形波束等）由各 Skill 子类的
    /// EvaluateBestAITarget() 重写实现，EnemyAI 无需了解技能内部细节。
    /// </summary>
    /// <returns>评分最高的技能候选行动；无合法目标时返回 null</returns>
    private ScoredAction? EvaluateBestSkill(UnitActionPoints _ap)
    {
        if (HexGridManager.Instance == null)
        {
            return null;
        }

        Skill[] skills = GetComponents<Skill>();

        if (skills == null || skills.Length == 0)
        {
            return null;
        }

        int bestScore = int.MinValue;
        ScoredAction bestAction = new ScoredAction();

        for (int s = 0; s < skills.Length; s++)
        {
            Skill skill = skills[s];
            if (skill == null)
            {
                continue;
            }

            // 禁用的技能跳过（通过 Inspector 中 Skill 组件的勾选框控制）
            if (!skill.enabled)
            {
                continue;
            }

            // 冷却中跳过
            if (skill.CurrentCooldown > 0)
            {
                continue;
            }

            // AP 不足以支付技能消耗
            if (_ap != null && !_ap.CanAfford(skill.ActionPointCost))
            {
                continue;
            }

            // 调用技能自身的寻敌逻辑（子类可重写，无需类型检查）
            EnemyAISkillTarget target = skill.EvaluateBestAITarget(unit);
            if (!target.isValid)
            {
                continue;
            }

            // 应用全局评分公式
            int skillValue = skill.GetSkillValue();
            int score = skillValue
                + (target.enemyTargetCount * targetEnemyBonus)
                - (target.pathDistance * distancePenalty);

            if (score > bestScore)
            {
                bestScore = score;
                bestAction.skill = skill;
                bestAction.castWorldPosition = target.castWorldPosition;
                bestAction.score = score;
                bestAction.isSkillAction = true;
                bestAction.enemyTargetCount = target.enemyTargetCount;
                bestAction.pathDistance = target.pathDistance;
                bestAction.targetUnit = target.targetUnit;
            }
        }

        if (bestScore == int.MinValue)
        {
            return null;
        }

        return bestAction;
    }

    #endregion
}
