using System.Collections.Generic;
using UnityEngine;

public class Skill_GroupHealing : Skill
{
    [Header("群体治疗 VFX")]
    [SerializeField] private Transform groupHealingVFXPrefab;

    [Header("治疗量")]
    [Tooltip("治疗最大生命值的百分比（0~1），默认 0.25 = 25%")]
    [SerializeField] private float healPercent = 0.25f;

    /// <summary>是否以友方为目标（影响 ChantState 高亮色）</summary>
    public override bool TargetsFriendlies
    {
        get { return true; }
    }

    /// <summary>
    /// AI 评分优先级（动态）：
    /// 范围内存在受伤或有 Debuff 的友军 → 200（优先释放）；
    /// 所有友军满血且无 Debuff → 10（最低优先度，仅作兜底）。
    /// </summary>
    public override int GetSkillValue()
    {
        Unit caster = GetComponent<Unit>();
        if (caster != null && HasHealableFriendlyInRange(caster))
        {
            return 200;
        }

        return 10;
    }

    /// <summary>
    /// 效果半径 = 施法距离（效果以施法者自身为中心，
    /// 对周围 skillCastDistance 内所有友军生效）
    /// </summary>
    public override int GetEffectRadius()
    {
        return skillCastDistance;
    }

    /// <summary>
    /// 无 AOE 预览。效果以施法者自身为中心，
    /// 基础范围高亮已足以展示受影响区域。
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
            return unit.castGroupHealingState;
        }

        return null;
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

        if (UnitManager.Instance == null)
        {
            return;
        }

        // 获取施法者周围 skillCastDistance 内的所有友方单位
        List<Unit> friendlyTargets = GetFriendlyUnitsInRange(
            casterUnit.currentGridPos, skillCastDistance, casterUnit);

        for (int i = 0; i < friendlyTargets.Count; i++)
        {
            Unit target = friendlyTargets[i];
            if (target == null)
            {
                continue;
            }

            UnitStats targetStats = target.GetComponent<UnitStats>();
            if (targetStats == null || targetStats.GetWhetherUnitDead())
            {
                continue;
            }

            // 治疗：恢复最大生命值的指定百分比
            int healAmount = Mathf.RoundToInt(targetStats.GetMaxHealth() * healPercent);
            if (healAmount > 0)
            {
                int maxHP = targetStats.GetMaxHealth();
                int currentHP = targetStats.GetCurrentHealth();
                int actualHeal = Mathf.Min(healAmount, maxHP - currentHP);
                if (actualHeal > 0)
                {
                    // 直接用负伤害实现治疗（绕过护甲/魔抗，直接加血）
                    targetStats.Heal(actualHeal);
                }
            }

            // 清除所有负面效果（Debuff）
            BuffManager targetBuffManager = target.GetComponent<BuffManager>();
            targetBuffManager?.RemoveAllDebuffs();

            // 在友方单位位置生成 VFX
            if (groupHealingVFXPrefab != null)
            {
                Transform vfx = Instantiate(groupHealingVFXPrefab,
                    target.transform.position, Quaternion.Euler(-90f, 0f, 0f));
                Destroy(vfx.gameObject, 3f);
            }
        }
    }

    /// <summary>
    /// 获取以 _center 为中心、_radius 范围内的与施法者同阵营的存活单位。
    /// </summary>
    private List<Unit> GetFriendlyUnitsInRange(HexCoordinates _center, int _radius, Unit _caster)
    {
        List<Unit> result = new List<Unit>();

        if (UnitManager.Instance == null || _caster == null)
        {
            return result;
        }

        List<Unit> allUnits = UnitManager.Instance.units;
        if (allUnits == null || allUnits.Count == 0)
        {
            return result;
        }

        bool casterIsEnemy = _caster.GetIsEnemy();

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit u = allUnits[i];
            if (u == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            // 敌对阵营跳过
            if (u.GetIsEnemy() != casterIsEnemy)
            {
                continue;
            }

            if (u.currentGridPos.DistanceTo(_center) <= _radius)
            {
                result.Add(u);
            }
        }

        return result;
    }

    /// <summary>
    /// FakeHealth 的效果始终从施法者自身辐射，点击落点仅用于触发施法，
    /// 不影响效果范围。因此任意网格位置均合法（包括施法范围外）。
    /// </summary>
    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        if (HexGridManager.Instance == null)
        {
            return false;
        }

        return true;
    }

    #region AI 寻敌

    /// <summary>
    /// AI 评估群体治疗技能的最佳施法目标。
    /// 效果以施法者自身为中心，统计范围内有多少友方单位需要治疗或有 Debuff。
    /// GetSkillValue() 配合：有需要治疗的友军 → 200（优先），全满血无 Debuff → 10（兜底）。
    /// </summary>
    public override EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // 范围内至少有一个友方单位才能施放
        int totalFriendlyCount = CountFriendlyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster);

        if (totalFriendlyCount <= 0)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // enemyTargetCount = 需要治疗的友方数量（受伤或有 Debuff）
        int healableCount = CountHealableFriendlyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster);

        HexCell casterCell = HexGridManager.Instance.GetCell(_caster.currentGridPos);
        Vector3 castPos = (casterCell != null) ? casterCell.worldCenter : _caster.transform.position;

        return new EnemyAISkillTarget
        {
            castWorldPosition = castPos,
            enemyTargetCount = healableCount,
            pathDistance = 0,
            targetUnit = null,
            isValid = true
        };
    }

    /// <summary>
    /// 检查施法者周围范围内是否存在需要治疗的友方单位（受伤或有 Debuff）。
    /// </summary>
    private bool HasHealableFriendlyInRange(Unit _caster)
    {
        return CountHealableFriendlyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster) > 0;
    }

    /// <summary>
    /// 统计范围内有多少同阵营存活单位需要治疗（HP 未满 或 持有 Debuff）。
    /// </summary>
    private int CountHealableFriendlyUnitsInRange(HexCoordinates _center, int _radius, Unit _caster)
    {
        if (UnitManager.Instance == null || _caster == null)
        {
            return 0;
        }

        List<Unit> allUnits = UnitManager.Instance.units;
        if (allUnits == null || allUnits.Count == 0)
        {
            return 0;
        }

        bool casterIsEnemy = _caster.GetIsEnemy();
        int count = 0;

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit u = allUnits[i];
            if (u == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            // 敌对阵营跳过
            if (u.GetIsEnemy() != casterIsEnemy)
            {
                continue;
            }

            // 超出范围跳过
            if (u.currentGridPos.DistanceTo(_center) > _radius)
            {
                continue;
            }

            // 需要治疗：HP 未满 或 持有 Debuff
            if (stats != null && stats.GetCurrentHealth() < stats.GetMaxHealth())
            {
                count++;
                continue;
            }

            BuffManager bm = u.GetComponent<BuffManager>();
            if (bm != null && HasAnyDebuff(bm))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>检查 BuffManager 中是否存在任何 Debuff</summary>
    private bool HasAnyDebuff(BuffManager _bm)
    {
        IReadOnlyList<BuffInstance> buffs = _bm.ActiveBuffs;
        for (int i = 0; i < buffs.Count; i++)
        {
            if (BuffEffects.IsDebuff(buffs[i].type))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 统计范围内同阵营存活单位总数。
    /// </summary>
    private int CountFriendlyUnitsInRange(HexCoordinates _center, int _radius, Unit _caster)
    {
        if (UnitManager.Instance == null || _caster == null)
        {
            return 0;
        }

        List<Unit> allUnits = UnitManager.Instance.units;
        if (allUnits == null || allUnits.Count == 0)
        {
            return 0;
        }

        bool casterIsEnemy = _caster.GetIsEnemy();
        int count = 0;

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit u = allUnits[i];
            if (u == null) continue;

            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            if (u.GetIsEnemy() != casterIsEnemy) continue;

            if (u.currentGridPos.DistanceTo(_center) <= _radius) count++;
        }

        return count;
    }

    #endregion
}
