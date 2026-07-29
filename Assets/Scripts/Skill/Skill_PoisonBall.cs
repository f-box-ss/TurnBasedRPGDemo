using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 毒球技能：以施法者自身为中心，对 skillCastDistance 范围内的所有敌人，
/// 从角色的 castPoint 射出毒球弹体。
/// 弹体以抛物线飞行至每个敌人位置，到达后对落点周围造成范围伤害并生成 VFX。
/// 施法者无需手动选择投掷位置（类似 FakeHealth），吟唱中范围内敌人网格显示为红色。
/// 弹体射出时机由 AnimationEvent 控制。
/// 每个弹体到达落点后对周围造成范围伤害，并施加腐蚀 Debuff（减少护甲/魔抗）。
/// </summary>
public class Skill_PoisonBall : Skill
{
    [Header("弹体配置")]
    [Tooltip("毒球弹体预制体（需挂载 Projectile_Parabola 组件）")]
    [SerializeField]
    private Transform poisonBallPrefab;

    [Tooltip("弹体生成位置（角色的施法点，如手部/法杖尖端）")]
    [SerializeField]
    private Transform poisonBallCastPoint;

    [Tooltip("弹体飞行速度（世界单位/秒）")]
    [SerializeField]
    private float poisonBallSpeed = 10f;

    [Tooltip("抛物线顶点高度（世界单位）")]
    [SerializeField]
    private float arcHeight = 3f;

    [Header("效果范围")]
    [Tooltip("每个弹体到达后的范围伤害半径（格数）")]
    [SerializeField]
    private int projectileDamageRange = 1;

    /// <summary>
    /// 效果半径 = 施法距离（以施法者自身为中心的搜索范围）。
    /// 与 FakeHealth 一致：不区分施法范围和效果范围，
    /// ChantState 中点击任意网格即对施法者周围 skillCastDistance 内所有敌人发射弹体。
    /// </summary>
    public override int GetEffectRadius()
    {
        return skillCastDistance;
    }

    /// <summary>
    /// 无 AOE 预览。毒球效果以施法者自身为中心，
    /// 基础范围高亮已足以展示受影响区域（敌人格标红），悬停时不需要额外预览层。
    /// 返回 -1 禁用 ChantState 的鼠标悬停 AOE 预览。
    /// </summary>
    public override int GetAoePreviewRadius()
    {
        return -1;
    }

    /// <summary>
    /// 追加弹体范围伤害预览黄色层。
    /// 由 UnitChantState 在基础高亮（红色=敌人、紫色=空网格）完成后调用。
    /// 每个敌人周围 projectileDamageRange 格显示为黄色，敌人所在格保持红色不覆盖。
    /// </summary>
    public override void OnHighlightExtraCells(Unit _caster, List<HexCell> _extraCells)
    {
        if (HexGridManager.Instance == null || UnitManager.Instance == null)
        {
            return;
        }

        if (_caster == null)
        {
            return;
        }

        HexCoordinates casterPos = _caster.currentGridPos;
        bool casterIsEnemy = _caster.GetIsEnemy();

        // 遍历施法范围内所有敌方存活单位
        for (int i = 0; i < UnitManager.Instance.units.Count; i++)
        {
            Unit u = UnitManager.Instance.units[i];
            if (u == null)
            {
                continue;
            }

            if (u.GetIsEnemy() == casterIsEnemy)
            {
                continue;
            }

            if (u.currentGridPos.DistanceTo(casterPos) > skillCastDistance)
            {
                continue;
            }

            UnitStats s = u.GetComponent<UnitStats>();
            if (s != null && s.GetWhetherUnitDead())
            {
                continue;
            }

            // 获取该敌人周围 projectileDamageRange 格范围内的所有格子
            List<HexCell> aoeCells = HexGridManager.Instance.GetCellsInRange(
                u.currentGridPos, projectileDamageRange);

            if (aoeCells == null)
            {
                continue;
            }

            for (int j = 0; j < aoeCells.Count; j++)
            {
                HexCell cell = aoeCells[j];
                if (cell == null)
                {
                    continue;
                }

                // 敌人所在格保持红色，不覆盖
                if (HasEnemyAtCell(cell.Coordinates, _caster))
                {
                    continue;
                }

                // 已在基础高亮列表中 → 覆盖为黄色（替换紫色）
                // 不在列表中 → 格子可能超出施法范围，但也设为黄色（弹体仍会波及）
                cell.SetOutlineMaterial(HexCell.GetYellowOutlineMaterial());
                cell.SetOutlineVisible(true);

                // 加入额外列表供 UnitChantState 退出时统一清理
                if (!_extraCells.Contains(cell))
                {
                    _extraCells.Add(cell);
                }
            }
        }
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.castPoisonBallState;
        }

        return null;
    }

    public override bool CanUseSkill(Vector3 _castPosition)
    {
        return base.CanUseSkill(_castPosition);
    }

    /// <summary>
    /// 毒球效果始终从施法者自身辐射，点击落点仅用于触发施法，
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

    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);

        if (poisonBallPrefab == null)
        {
            Debug.LogWarning("Skill_PoisonBall: poisonBallPrefab 未赋值。");
            return;
        }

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

        // 弹体生成位置（castPoint 或角色位置回退）
        Vector3 spawnPos = (poisonBallCastPoint != null)
            ? poisonBallCastPoint.position
            : transform.position;

        // 以施法者自身为中心搜索范围内所有敌方存活单位
        HexCoordinates casterPos = casterUnit.currentGridPos;
        bool casterIsEnemy = casterUnit.GetIsEnemy();

        // —— 快照：收集 skillCastDistance 范围内所有敌方存活单位 ——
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

            // 超出施法范围跳过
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

        // 对每个目标生成抛物线弹体（弹体到达时结算伤害 + 施加腐蚀 Debuff）
        for (int i = 0; i < targets.Count; i++)
        {
            Unit target = targets[i];
            if (target == null)
            {
                continue;
            }

            Transform missile = Instantiate(poisonBallPrefab, spawnPos, Quaternion.identity);
            Projectile_Parabola parabola = missile.GetComponent<Projectile_Parabola>();
            if (parabola != null)
            {
                // 以目标单位当前位置作为弹体飞行终点，到达后对落点范围造成伤害 + 腐蚀
                Vector3 targetPos = target.transform.position;
                parabola.Setup(targetPos, target, casterStats, casterUnit, poisonBallSpeed,
                    arcHeight, projectileDamageRange, damageCategory, magicDamageType);
            }
            else
            {
                Debug.LogWarning("Skill_PoisonBall: 弹体预制体上未找到 Projectile_Parabola 组件。");
                if (missile != null)
                {
                    Destroy(missile.gameObject);
                }
            }
        }
    }

    #region AI 寻敌

    /// <summary>
    /// AI 评估毒球技能的最佳施法目标。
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
