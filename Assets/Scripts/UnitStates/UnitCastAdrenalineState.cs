using UnityEngine;

/// <summary>
/// 肾上腺素施法状态：播放 CastAdrenaline 动画，在关键帧触发 +AP 效果。
/// 由 ChantState 在玩家确认施法后切入。
/// 使用 Animator Bool "CastAdrenaline" 驱动动画过渡。
/// </summary>
public class UnitCastAdrenalineState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已触发技能效果（防止重复触发）</summary>
    private bool hasCasted;

    /// <summary>进入状态的时间戳（用于计时器兜底）</summary>
    private float enterTime;

    /// <summary>技能效果触发兜底延迟（秒），仅在 Animation Event 未触发时生效</summary>
    private const float CastFallbackDelay = 1.5f;

    /// <summary>施法动画总时长（秒），结束后自动返回 IdleState</summary>
    private const float AnimationCompleteDelay = 2.5f;

    public UnitCastAdrenalineState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        base.Enter();

        hasCasted = false;
        enterTime = Time.time;

        if (unit.anim != null)
        {
            _trigger = unit.anim.GetComponent<AnimationTrigger>();
        }

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.AddListener(OnCastKeyframe);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        base.Exit();

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(OnCastKeyframe);
            _trigger.OnAnimationComplete.RemoveListener(OnAnimationComplete);
            _trigger = null;
        }
    }

    public override void Update()
    {
        base.Update();

        float elapsed = Time.time - enterTime;

        if (!hasCasted && elapsed >= CastFallbackDelay)
        {
            OnCastKeyframe();
        }

        if (elapsed >= AnimationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 技能效果关键帧：消耗 AP/冷却 + 为自身增加行动点。
    /// 可能由 Animation Event（OnProjectileSpawn）或计时器触发。
    /// </summary>
    private void OnCastKeyframe()
    {
        if (hasCasted)
        {
            return;
        }

        hasCasted = true;

        if (unit.pendingSkill != null)
        {
            if (unit.pendingSkill.CanUseSkill(unit.pendingCastPosition))
            {
                unit.pendingSkill.UseSkill(unit.pendingCastPosition);
            }
        }
    }

    /// <summary>
    /// 施法动画结束，返回 IdleState。
    /// 可能由 Animation Event 或计时器触发。
    /// </summary>
    private void OnAnimationComplete()
    {
        unit.pendingSkill = null;
        unit.pendingSkillTarget = null;
        unit.pendingCastPosition = default;

        stateMachine.ChangeState(unit.idleState);
    }
}
