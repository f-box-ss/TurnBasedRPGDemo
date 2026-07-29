using UnityEngine;

/// <summary>
/// 旋转斩击施法状态：播放 SpinSlash 动画，在动画关键帧触发范围伤害。
/// 由 ReadyToAttackState 在玩家确认施法后切入。
/// </summary>
public class UnitSpinSlashState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已触发生成伤害（防止重复触发）</summary>
    private bool hasDealtDamage;

    /// <summary>进入状态的时间戳（用于计时器兜底）</summary>
    private float enterTime;

    /// <summary>伤害触发兜底延迟（秒），仅在 Animation Event 未触发时生效</summary>
    private const float DamageFallbackDelay = 2.0f;

    /// <summary>施法动画总时长（秒），结束后自动返回 IdleState</summary>
    private const float AnimationCompleteDelay = 3.5f;

    /// <summary>Animator Trigger 参数哈希</summary>
    private static readonly int SpinSlashHash = Animator.StringToHash("SpinSlash");

    /// <summary>是否已向 Animator 发送过 SpinSlash Trigger（延迟一帧发送）</summary>
    private bool _triggerSent;

    public UnitSpinSlashState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        // 不调用 base.Enter() —— SpinSlash 是 Trigger，不能用 SetBool
        // Trigger 延迟到第一帧 Update 再发，让 Animator 有时间完成上一状态的退出过渡

        _triggerSent = false;
        hasDealtDamage = false;
        enterTime = Time.time;

        if (unit.anim != null)
        {
            _trigger = unit.anim.GetComponent<AnimationTrigger>();
        }

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.AddListener(OnDamageKeyframe);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        // 不调用 base.Exit() —— SpinSlash 是 Trigger，不需要 SetBool(false)

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(OnDamageKeyframe);
            _trigger.OnAnimationComplete.RemoveListener(OnAnimationComplete);
            _trigger = null;
        }
    }

    public override void Update()
    {
        base.Update();

        // 延迟一帧发 Trigger：让 Animator 有时间退出上一状态
        if (!_triggerSent)
        {
            _triggerSent = true;

            if (unit.anim != null)
            {
                if (!unit.anim.enabled)
                {
                    unit.anim.enabled = true;
                }

                unit.anim.SetTrigger(SpinSlashHash);
            }
        }

        float elapsed = Time.time - enterTime;

        // 计时器兜底：Animation Event 未触发时，用计时器驱动伤害结算
        if (!hasDealtDamage && elapsed >= DamageFallbackDelay)
        {
            OnDamageKeyframe();
        }

        // 计时器兜底：动画 Complete 事件未触发时，用计时器返回 IdleState
        if (elapsed >= AnimationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 伤害关键帧：消耗 AP/冷却 + 对范围内所有敌人造成伤害。
    /// 可能由 Animation Event（OnProjectileSpawn）或计时器触发。
    /// </summary>
    private void OnDamageKeyframe()
    {
        if (hasDealtDamage)
        {
            return;
        }

        hasDealtDamage = true;

        // 消耗 AP / 进入冷却并对范围内敌人造成伤害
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

        // 收武器
        if (unit.weaponPrefab != null)
        {
            unit.weaponPrefab.SetActive(false);
        }

        stateMachine.ChangeState(unit.idleState);
    }
}
