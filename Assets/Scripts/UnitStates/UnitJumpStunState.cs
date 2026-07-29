using UnityEngine;

/// <summary>
/// 跳跃眩晕施法状态：播放 JumpStun 动画，在动画关键帧触发逐行生成地刺。
/// 由 ReadyToAttackState 在玩家确认目标方向后切入。
/// </summary>
public class UnitJumpStunState : UnitState
{
    private AnimationTrigger _trigger;

    /// <summary>是否已触发生成地刺（防止重复触发）</summary>
    private bool hasSpawnedSpikes;

    /// <summary>进入状态的时间戳（用于计时器兜底）</summary>
    private float enterTime;

    /// <summary>地刺生成兜底延迟（秒），仅在 Animation Event 未触发时生效</summary>
    private const float SpikeSpawnFallbackDelay = 1.5f;

    /// <summary>施法动画总时长（秒），结束后自动返回 IdleState</summary>
    private const float AnimationCompleteDelay = 2.0f;

    /// <summary>Animator Trigger 参数哈希</summary>
    private static readonly int JumpStunHash = Animator.StringToHash("JumpStun");

    /// <summary>是否已向 Animator 发送过 JumpStun Trigger（延迟一帧发送）</summary>
    private bool _triggerSent;

    public UnitJumpStunState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        // 不调用 base.Enter() —— JumpStun 是 Trigger，不能用 SetBool
        // Trigger 延迟到第一帧 Update 再发，让 Animator 有时间完成上一状态的退出过渡

        _triggerSent = false;
        hasSpawnedSpikes = false;
        enterTime = Time.time;

        // 面朝目标方向：优先 pendingCastPosition（ReadyToAttackState 点击的格子世界中心）
        Vector3 targetPos = unit.pendingCastPosition;
        if (targetPos == default && unit.pendingSkillTarget != null)
        {
            targetPos = unit.pendingSkillTarget.transform.position;
        }

        if (targetPos != default)
        {
            Vector3 dir = targetPos - unit.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f)
            {
                unit.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
        }

        if (unit.anim != null)
        {
            _trigger = unit.anim.GetComponent<AnimationTrigger>();
        }

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.AddListener(OnSpikeSpawn);
            _trigger.OnAnimationComplete.AddListener(OnAnimationComplete);
        }
    }

    public override void Exit()
    {
        // 不调用 base.Exit() —— JumpStun 是 Trigger，不需要 SetBool(false)

        if (_trigger != null)
        {
            _trigger.OnProjectileSpawn.RemoveListener(OnSpikeSpawn);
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

                unit.anim.SetTrigger(JumpStunHash);
            }
        }

        float elapsed = Time.time - enterTime;

        // 计时器兜底：Animation Event 未触发时，用计时器驱动地刺生成
        if (!hasSpawnedSpikes && elapsed >= SpikeSpawnFallbackDelay)
        {
            OnSpikeSpawn();
        }

        // 计时器兜底：动画 Complete 事件未触发时，用计时器返回 IdleState
        if (elapsed >= AnimationCompleteDelay)
        {
            OnAnimationComplete();
        }
    }

    /// <summary>
    /// 地刺生成关键帧：消耗 AP/冷却 + 触发逐行生成地刺。
    /// 可能由 Animation Event（OnProjectileSpawn）或计时器触发。
    /// </summary>
    private void OnSpikeSpawn()
    {
        if (hasSpawnedSpikes)
        {
            return;
        }

        hasSpawnedSpikes = true;

        // 消耗 AP / 进入冷却
        if (unit.pendingSkill != null)
        {
            if (unit.pendingSkill.CanUseSkill(unit.pendingCastPosition))
            {
                unit.pendingSkill.UseSkill(unit.pendingCastPosition);
            }
        }

        // 触发逐行生成地刺（每行 2 个，行间隔 0.05s，每行 scale +0.5）
        if (unit.pendingSkill is Skill_JumpStun jumpStun)
        {
            HexCoordinates targetCoords = default;
            if (HexGridManager.Instance != null)
            {
                targetCoords = HexGridManager.Instance.GetGridPosition(unit.pendingCastPosition);
            }

            jumpStun.SpawnSpikeBeam(unit, targetCoords);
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
