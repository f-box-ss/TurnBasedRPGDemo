using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 旋转斩击技能：圆形范围，以施法者为中心，
/// 对 skillCastDistance 内的所有敌人造成伤害。
/// 非吟唱技能，点击技能图标后进入 ReadyToAttackState，
/// 点击任意网格确认施法，进入 SpinSlashState 播放动画，
/// 伤害由 AnimationEvent 控制时机。
/// </summary>
public class Skill_SpinSlash : Skill
{
    /// <summary>非吟唱技能，直接进入 ReadyToAttackState 索敌</summary>
    public override bool RequiresChanting
    {
        get { return false; }
    }

    /// <summary>无需移动到目标旁，直接施放</summary>
    public override bool RequiresMoveToTarget
    {
        get { return false; }
    }

    /// <summary>效果半径 = 施法距离（以施法者为中心的圆形范围）</summary>
    public override int GetEffectRadius()
    {
        return skillCastDistance;
    }

    /// <summary>
    /// 无需鼠标跟随 AOE 预览。技能效果以施法者自身为中心，
    /// 基础范围高亮已足以展示受影响区域。
    /// 返回 -1 禁用鼠标悬停 AOE 预览。
    /// </summary>
    public override int GetAoePreviewRadius()
    {
        return -1;
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.spinSlashState;
        }

        return null;
    }

    /// <summary>
    /// SpinSlash 效果始终以施法者自身为中心，点击落点仅用于触发施法，
    /// 不影响效果范围。因此任意网格位置均合法。
    /// </summary>
    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        if (HexGridManager.Instance == null)
        {
            return false;
        }

        return true;
    }

    public override bool CanUseSkill(Vector3 _castPosition)
    {
        return base.CanUseSkill(_castPosition);
    }

    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);

        Unit casterUnit = GetComponent<Unit>();
        if (casterUnit == null)
        {
            return;
        }

        UnitStats casterStats = casterUnit.GetComponent<UnitStats>();
        if (casterStats == null)
        {
            return;
        }

        if (UnitManager.Instance == null || HexGridManager.Instance == null)
        {
            return;
        }

        bool casterIsEnemy = casterUnit.GetIsEnemy();
        HexCoordinates casterPos = casterUnit.currentGridPos;

        // —— 快照：先收集范围内所有敌方存活单位 ——
        // 采用与 Projectile_AOE 一致的快照模式：
        // 先收集目标到独立列表，再结算伤害。避免 DoDamage → Die →
        // OnDead → UnitManager.OnUnitDied 修改 aliveUnitsList 导致遍历异常。
        List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        List<Unit> targets = new List<Unit>();

        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit u = aliveUnits[i];
            if (u == null)
            {
                continue;
            }

            // 同阵营跳过
            if (u.GetIsEnemy() == casterIsEnemy)
            {
                continue;
            }

            // 超出技能范围跳过
            if (u.currentGridPos.DistanceTo(casterPos) > skillCastDistance)
            {
                continue;
            }

            UnitStats s = u.GetComponent<UnitStats>();
            if (s != null && s.GetWhetherUnitDead())
            {
                continue;
            }

            targets.Add(u);
        }

        // 遍历快照统一结算伤害
        for (int i = 0; i < targets.Count; i++)
        {
            Unit target = targets[i];
            if (target == null)
            {
                continue;
            }

            UnitStats targetStats = target.GetComponent<UnitStats>();
            if (targetStats == null || targetStats.GetWhetherUnitDead())
            {
                continue;
            }

            casterStats.DoDamage(targetStats, damageCategory, magicDamageType);
        }

        // 对范围内可破坏物造成伤害
        // 逐格收集世界中心，统一去重结算（与 Projectile_AOE 一致）
        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            casterPos, skillCastDistance);
        List<Vector3> destructibleCenters = new List<Vector3>(cellsInRange.Count);
        for (int i = 0; i < cellsInRange.Count; i++)
        {
            if (cellsInRange[i] != null)
            {
                destructibleCenters.Add(cellsInRange[i].worldCenter);
            }
        }

        DestructibleDamage.ApplyAtCenters(destructibleCenters,
            HexGridManager.Instance.hexSize, casterStats,
            damageCategory, magicDamageType);
    }

    #region AI 寻敌

    /// <summary>
    /// AI 评估旋转斩击的最佳施法目标。
    /// 效果以施法者自身为中心，统计范围内有多少敌人。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    /// <returns>最佳施法目标信息；范围内无敌人时 isValid = false</returns>
    public override EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // 统计范围内敌人数量
        int enemyCount = CountEnemyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster);

        if (enemyCount <= 0)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // 施法目标为施法者自身所在格（效果从自身辐射，选哪个落点都一样）
        HexCell casterCell = HexGridManager.Instance.GetCell(_caster.currentGridPos);
        Vector3 castPos = (casterCell != null)
            ? casterCell.worldCenter
            : _caster.transform.position;

        return new EnemyAISkillTarget
        {
            castWorldPosition = castPos,
            enemyTargetCount = enemyCount,
            pathDistance = 0,
            targetUnit = null,
            isValid = true
        };
    }

    #endregion
}
