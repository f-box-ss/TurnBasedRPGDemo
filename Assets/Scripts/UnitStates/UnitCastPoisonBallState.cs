using UnityEngine;

/// <summary>
/// 毒球施法状态：播放 CastPoisonBall 动画，
/// 在 AnimationEvent（OnProjectileSpawn）触发时生成抛物线弹体，
/// 弹体到达各自目标后结算伤害。
/// 由 ChantState 在玩家/敌人确认施法目标后切入。
/// </summary>
public class UnitCastPoisonBallState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已施放技能（防止重复施放）</summary>
    private bool hasCastSkill;

    /// <summary>进入状态的时间戳（用于计时器兜底）</summary>
    private float enterTime;

    /// <summary>弹道生成延迟（秒），给 Animator 足够时间过渡到施法动画并播放到关键帧</summary>
    private const float ProjectileSpawnDelay = 1.0f;

    /// <summary>施法动画总时长（秒），结束后自动返回 IdleState</summary>
    private const float AnimationCompleteDelay = 2.0f;

    public UnitCastPoisonBallState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        base.Enter();

        hasCastSkill = false;
        enterTime = Time.time;

        if (unit.anim != null)
        {
            _trigger = unit.anim.GetComponent<AnimationTrigger>();
        }

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.AddListener(OnProjectileSpawn);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        base.Exit();

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(OnProjectileSpawn);
            _trigger.OnAnimationComplete.RemoveListener(OnAnimationComplete);
            _trigger = null;
        }
    }

    public override void Update()
    {
        base.Update();

        float elapsed = Time.time - enterTime;

        // 计时器兜底：Animation Event 未触发时，用计时器驱动弹道生成
        if (!hasCastSkill && elapsed >= ProjectileSpawnDelay)
        {
            OnProjectileSpawn();
        }

        // 计时器兜底：动画 Complete 事件未触发时，用计时器返回 IdleState
        if (elapsed >= AnimationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 生成弹道。可能由 Animation Event（OnProjectileSpawn）或计时器触发。
    /// hasCastSkill 防止重复触发。
    /// </summary>
    private void OnProjectileSpawn()
    {
        if (hasCastSkill)
        {
            return;
        }

        if (unit.pendingSkill == null)
        {
            return;
        }

        hasCastSkill = true;
        unit.pendingSkill.UseSkill(unit.pendingCastPosition);
    }

    /// <summary>
    /// 施法结束，返回 IdleState。
    /// 可能由 Animation Event 或计时器触发。
    /// </summary>
    private void OnAnimationComplete()
    {
        stateMachine.ChangeState(unit.idleState);
    }
}
