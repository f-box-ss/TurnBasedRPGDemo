using System.Collections.Generic;
using UnityEngine;

public class UnitSwordSlashState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已造成伤害（防止重复结算）</summary>
    private bool hasDealtDamage;

    /// <summary>进入状态的时间戳（用于计时器兜底）</summary>
    private float enterTime;

    /// <summary>斩击命中延迟（秒），从 pendingSkill.SkillCastDuration 计算（默认 4s × 0.5 = 2s）</summary>
    private float slashHitDelay;

    /// <summary>斩击动画总时长（秒），兜底计时器到期后强制返回 IdleState。取自 pendingSkill.SkillCastDuration（默认 4s）</summary>
    private float animationCompleteDelay;

    /// <summary>命中后到强制返回 Idle 的等待时间（秒）。取自 castDuration × 0.15</summary>
    private float postHitReturnDelay;

    /// <summary>是否已触发返回 IdleState（防止 OnAnimationComplete 重复调用）</summary>
    private bool _hasReturnedToIdle;

    public UnitSwordSlashState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    private static readonly int SlashSwordHash = Animator.StringToHash("SlashSword");

    /// <summary>是否已向 Animator 发送过 SlashSword Trigger（延迟一帧发送，见 Enter 注释）</summary>
    private bool _slashTriggered;

    public override void Enter()
    {
        // 不调用 base.Enter() —— 基类用 SetBool("SlashSword", true)，
        // 但 Animator 中 SlashSword 是 Trigger 参数，必须用 SetTrigger。
        //
        // Trigger 不能立刻发送：当从 MoveState 切换过来时，MoveState.Exit 在同一帧
        // 刚把 "Move" 设为 false，Animator 仍在 Move 状态退出过程中。
        // 若立刻发 SlashSword Trigger，Animator 还没进入可接收 Trigger 的空闲状态，
        // Trigger 被丢弃，表现为"没有进入 SwordSlashState"。
        // 因此延迟到第一帧 Update 时再发 Trigger。

        _slashTriggered = false;

        hasDealtDamage = false;
        _hasReturnedToIdle = false;
        enterTime = Time.time;

        // 从 pendingSkill 读取施法时长（默认 4s），计算各阶段计时器
        float castDuration = (unit.pendingSkill != null)
            ? unit.pendingSkill.SkillCastDuration
            : 1.5f;
        slashHitDelay = castDuration * 0.5f;
        animationCompleteDelay = castDuration;
        postHitReturnDelay = castDuration * 0.15f;

        // 面朝目标：优先 pendingSkillTarget（单位目标），其次 pendingCastPosition（可破坏物落地）
        Vector3 targetPos;
        if (unit.pendingSkillTarget != null)
        {
            targetPos = unit.pendingSkillTarget.transform.position;
        }
        else if (unit.pendingCastPosition != default)
        {
            targetPos = unit.pendingCastPosition;
        }
        else
        {
            targetPos = unit.transform.position + unit.transform.forward;
        }

        Vector3 dir = targetPos - unit.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.0001f)
        {
            unit.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }

        if (unit.anim != null)
        {
            _trigger = unit.anim.GetComponent<AnimationTrigger>();
        }

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.AddListener(OnSlashHit);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        // 不调用 base.Exit() —— SlashSword 是 Trigger，不需要 SetBool(false)

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(OnSlashHit);
            _trigger.OnAnimationComplete.RemoveListener(OnAnimationComplete);
            _trigger = null;
        }
    }

    public override void Update()
    {
        base.Update();

        // 延迟一帧发 Trigger：让 Animator 有时间完成上一状态（Move/Idle）的退出过渡，
        // 否则 Trigger 被丢弃，动画不会切到 SlashSword
        if (!_slashTriggered)
        {
            _slashTriggered = true;

            if (unit.anim != null)
            {
                if (!unit.anim.enabled)
                {
                    unit.anim.enabled = true;
                }

                unit.anim.SetTrigger(SlashSwordHash);
            }
        }

        float elapsed = Time.time - enterTime;

        // 计时器兜底：动画事件未触发时，用计时器驱动斩击命中和状态推进
        if (!hasDealtDamage && elapsed >= slashHitDelay)
        {
            OnSlashHit();
        }

        // 命中后提前返回 Idle（不等完整动画结束，类似 ChantState 右键取消的快速切回逻辑）
        if (hasDealtDamage && !_hasReturnedToIdle && elapsed >= slashHitDelay + postHitReturnDelay)
        {
            OnAnimationComplete();
            return;
        }

        if (elapsed >= animationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 斩击命中帧：消耗 AP/冷却并造成伤害。
    /// 可能由 Animation Event 或计时器触发（hasDealtDamage 防止重复）。
    /// pendingSkillTarget 优先；为 null 时从 pendingCastPosition 反查目标单位。
    /// </summary>
    private void OnSlashHit()
    {
        if (hasDealtDamage)
        {
            return;
        }

        hasDealtDamage = true;

        // 兜底：若 pendingSkillTarget 为 null，从 pendingCastPosition 反查目标
        Unit target = unit.pendingSkillTarget;
        if (target == null && HexGridManager.Instance != null)
        {
            HexCoordinates castCoords = HexGridManager.Instance.GetGridPosition(
                unit.pendingCastPosition);

            if (UnitManager.Instance != null)
            {
                List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
                if (aliveUnits != null)
                {
                    bool unitIsEnemy = unit.GetIsEnemy();
                    for (int i = 0; i < aliveUnits.Count; i++)
                    {
                        Unit u = aliveUnits[i];
                        if (u != null
                            && u.GetIsEnemy() != unitIsEnemy
                            && u.currentGridPos == castCoords)
                        {
                            target = u;
                            break;
                        }
                    }
                }
            }
        }

        // 调用 UseSkill 消耗 AP 和设置冷却
        // 施法位置：有单位目标时取其所在格中心；否则用已设的 pendingCastPosition
        // （近战劈砍可破坏物时，IdleState 已将其设为可破坏物所在格中心）；
        // 两者都无则回退到自身位置。
        Vector3 castPos;
        if (target != null && HexGridManager.Instance != null)
        {
            castPos = HexGridManager.Instance.GetCell(target.currentGridPos)?.worldCenter
                ?? unit.pendingCastPosition;
        }
        else
        {
            castPos = unit.pendingCastPosition;
        }

        // OA 模式下跳过 UseSkill（不消耗 AP、不设置冷却）
        if (!unit.isOpportunityAttack)
        {
            if (unit.pendingSkill != null)
            {
                if (unit.pendingSkill.CanUseSkill(castPos))
                {
                    unit.pendingSkill.UseSkill(castPos);
                }
            }
        }

        // 造成伤害（对单位 + 落点范围内的可破坏物）—— OA 与普通攻击均结算
        if (unit.pendingSkill is Skill_Common_SwordSlash slash)
        {
            slash.ExecuteSlashDamage(target, castPos);
        }
    }

    /// <summary>
    /// 斩击动画结束，返回 IdleState。
    /// 可能由 Animation Event、命中后提前返回计时器或最终兜底计时器触发。
    /// </summary>
    private void OnAnimationComplete()
    {
        if (_hasReturnedToIdle)
        {
            return;
        }

        _hasReturnedToIdle = true;

        unit.pendingSkill = null;
        unit.pendingSkillTarget = null;

        // 收武器
        if (unit.weaponPrefab != null)
        {
            unit.weaponPrefab.SetActive(false);
        }

        // 快速平滑切回 Idle 动画（跳过 SlashSword 的 Exit Time 等待，参考 ChantState 右键取消逻辑）
        if (unit.anim != null)
        {
            unit.anim.CrossFade("Idle", 0.15f, 0);
        }

        stateMachine.ChangeState(unit.idleState);
    }
}
