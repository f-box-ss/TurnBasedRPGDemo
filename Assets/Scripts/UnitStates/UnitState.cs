using UnityEngine;

public class UnitState
{
    protected UnitStateMachine stateMachine;
    protected Unit unit;

    /// <summary>动画状态机中对应的 Bool 参数名（子类可用于检测 Animator 是否支持该动画）</summary>
    protected readonly string animBoolName;

    protected UnitState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
    {
        this.unit = unit;
        this.stateMachine = stateMachine;
        this.animBoolName = animBoolName;
    }

    public virtual void Enter()
    {
        if (unit.anim != null)
        {
            // 确保 Animator 启用（某些情况下可能被意外禁用）
            if (!unit.anim.enabled)
            {
                unit.anim.enabled = true;
            }

            unit.anim.SetBool(animBoolName, true);
        }
    }

    public virtual void Update() { }

    public virtual void Exit()
    {
        if (unit.anim != null)
        {
            unit.anim.SetBool(animBoolName, false);
        }
    }
}
