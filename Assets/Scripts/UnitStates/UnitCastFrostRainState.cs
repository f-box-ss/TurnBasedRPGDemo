using UnityEngine;

/// <summary>
/// 霜雨施法状态：播放 CastFrostRain 动画，由 AnimationEvent 或计时器触发 VFX 生成，
/// 动画结束后返回 IdleState。无弹体逻辑。
/// </summary>
public class UnitCastFrostRainState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已施放技能（防止重复施放）</summary>
    private bool hasCastSkill;

    /// <summary>进入状态的时间戳（用于计时器回退）</summary>
    private float enterTime;

    /// <summary>VFX 生成延迟（秒），给 Animator 足够时间过渡到施法动画并播放到关键帧</summary>
    private const float CastDelay = 1.0f;

    /// <summary>施法动画总时长（秒），结束后自动返回 IdleState</summary>
    private const float AnimationCompleteDelay = 2.0f;

    public UnitCastFrostRainState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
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
            _trigger.OnProjectileSpawn.AddListener(OnEffectSpawn);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        base.Exit();

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(OnEffectSpawn);
            _trigger.OnAnimationComplete.RemoveListener(OnAnimationComplete);
            _trigger = null;
        }
    }

    public override void Update()
    {
        base.Update();

        float elapsed = Time.time - enterTime;

        // 计时器回退：动画事件未触发时，用计时器驱动 VFX 生成和状态推进
        if (!hasCastSkill && elapsed >= CastDelay)
        {
            OnEffectSpawn();
        }

        if (elapsed >= AnimationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 生成霜雨 VFX。可能由 Animation Event 或计时器触发（hasCastSkill 防止重复）。
    /// </summary>
    private void OnEffectSpawn()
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
