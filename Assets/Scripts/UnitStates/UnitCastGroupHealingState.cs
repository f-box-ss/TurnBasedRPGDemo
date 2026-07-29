using UnityEngine;

public class UnitCastGroupHealingState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已施放技能（防止重复施放）</summary>
    private bool hasCastSkill;

    /// <summary>进入状态的时间戳（用于计时器回退）</summary>
    private float enterTime;

    /// <summary>计时器回退延迟（秒），仅在 Animation Event 缺失时兜底。设得比动画长以避免抢跑</summary>
    private const float CastDelay = 4.0f;

    /// <summary>计时器回退总时长（秒），仅在 Animation Event 缺失时兜底</summary>
    private const float AnimationCompleteDelay = 6.0f;

    public UnitCastGroupHealingState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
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
            // Animation Event "TriggerProjectileSpawn" → 在指定帧治疗 + 清除 Debuff + 生成 VFX
            _trigger.OnProjectileSpawn.AddListener(ApplyHealEffect);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        base.Exit();

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(ApplyHealEffect);
            _trigger.OnAnimationComplete.RemoveListener(OnAnimationComplete);
            _trigger = null;
        }
    }

    public override void Update()
    {
        base.Update();

        float elapsed = Time.time - enterTime;

        // 计时器回退：Animation Event 未触发时，用计时器驱动治疗生效
        if (!hasCastSkill && elapsed >= CastDelay)
        {
            ApplyHealEffect();
        }

        if (elapsed >= AnimationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 执行治疗效果：治疗友军 + 清除 Debuff + 生成 VFX。
    /// 优先由 Animation Event 触发，计时器仅作回退。
    /// hasCastSkill 防止重复触发。
    /// </summary>
    private void ApplyHealEffect()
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
