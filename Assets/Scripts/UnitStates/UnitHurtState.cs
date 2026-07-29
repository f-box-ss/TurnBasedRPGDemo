using UnityEngine;

/// <summary>
/// 受伤状态：播放 Hurt 动画后自动返回 IdleState。
/// 非致命伤害时由 UnitStats 进入。
/// </summary>
public class UnitHurtState : UnitState
{
    private static readonly int HurtHash = Animator.StringToHash("Hurt");

    /// <summary>受伤动画持续时间（秒），之后自动返回 IdleState</summary>
    private const float HurtDuration = 0.5f;

    private float elapsed;

    public UnitHurtState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        // 不使用 base.Enter() —— 基类用 SetBool，此处用 Trigger 一次性触发
        if (unit.anim != null)
        {
            if (!unit.anim.enabled)
            {
                unit.anim.enabled = true;
            }

            unit.anim.SetTrigger(HurtHash);
        }

        elapsed = 0f;
    }

    public override void Update()
    {
        elapsed += Time.deltaTime;
        if (elapsed >= HurtDuration)
        {
            stateMachine.ChangeState(unit.idleState);
        }
    }

    public override void Exit()
    {
        // Trigger 不需要重置
    }
}
