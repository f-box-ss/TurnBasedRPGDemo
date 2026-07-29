using UnityEngine;

public class UnitDeadState : UnitState
{
    public UnitDeadState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    private static readonly int DeadHash = Animator.StringToHash("Dead");

    public override void Enter()
    {
        // 不调用 base.Enter() —— 基类用 SetBool("Dead", true)，
        // 配合 Animator 的 AnyState → Dead 过渡会导致死循环（抽搐）。
        // 改为 Trigger 一次性触发。
        if (unit.anim != null)
        {
            if (!unit.anim.enabled)
            {
                unit.anim.enabled = true;
            }

            unit.anim.SetTrigger(DeadHash);
        }

        // 关闭选中状态与视觉
        if (unit.isSelected)
        {
            unit.isSelected = false;
        }

        if (unit.UnitSelectedUI != null)
        {
            unit.UnitSelectedUI.SetActive(false);
        }

        // 若当前外部的选中系统也指向本单位，清除选中引用
        if (UnitSelectedSystem.Instance != null
            && UnitSelectedSystem.Instance.selectedUnit == unit)
        {
            UnitSelectedSystem.Instance.SetSelectedUnit(null);
        }

        // 禁用碰撞体：死亡单位不再阻挡射线，不会被点击或作为索敌目标
        Collider col = unit.GetComponent<Collider>();
        if (col != null)
        {
            col.enabled = false;
        }

        // 清除待处理技能和移动后状态，防止残留导致异常
        unit.pendingSkill = null;
        unit.pendingSkillTarget = null;
        unit.postMoveState = null;

        // 敌人死亡后启用战利品交互（高亮 + 点击打开 EnemyBagUI）
        DeadEnemyLootInteraction lootInteraction = unit.GetComponent<DeadEnemyLootInteraction>();
        if (lootInteraction != null)
        {
            lootInteraction.EnableLootInteraction();
        }
    }

    public override void Exit()
    {
        // 不调用 base.Exit() —— Trigger 不需要重置
    }

    public override void Update()
    {
        // 死亡后不执行任何逻辑
    }
}
