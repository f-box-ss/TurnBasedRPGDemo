using System.Collections.Generic;
using UnityEngine;

public class Skill_StoneShield : Skill
{
    [Header("岩石护盾 VFX")]
    [SerializeField] private Transform stoneShieldVFXPrefab;

    [Header("岩石护盾 数值")]
    [Tooltip("护甲加成百分比（0~1）。基于目标最大护甲计算，0.1 = 10%")]
    [Range(0f, 1f)]
    [SerializeField] private float armorBonusPercent = 0.1f;

    [Tooltip("魔抗加成百分比（0~1）。基于目标最大魔抗计算，0.1 = 10%")]
    [Range(0f, 1f)]
    [SerializeField] private float magicResistanceBonusPercent = 0.1f;

    [Tooltip("双抗加成的最小值。百分比计算出的加成低于此值时，使用此保底值")]
    [SerializeField] private int minArmorMRBonus = 20;

    /// <summary>是否以友方为目标（影响 ChantState 高亮色）</summary>
    public override bool TargetsFriendlies
    {
        get { return true; }
    }

    /// <summary>
    /// AI 评分优先级（动态）：
    /// 范围内存在未持有 StoneShield 的友军 → 200（优先释放）；
    /// 所有友军已持有 StoneShield → 10（最低优先度，仅作兜底）。
    /// </summary>
    public override int GetSkillValue()
    {
        Unit caster = GetComponent<Unit>();
        if (caster != null && HasUnbuffedFriendlyInRange(caster))
        {
            return 200;
        }

        return 10;
    }

    /// <summary>
    /// 效果半径 = 施法距离（不区分施放范围和效果范围，
    /// ChantState 中点击任意网格即对施法者周围 skillCastDistance 内所有友军生效）
    /// </summary>
    public override int GetEffectRadius()
    {
        return skillCastDistance;
    }

    /// <summary>
    /// 无 AOE 预览。StoneShield 的效果以施法者自身为中心，
    /// 基础范围高亮已足以展示受影响区域，悬停时不需要额外预览层。
    /// 返回 -1 禁用 ChantState 的鼠标悬停 AOE 预览。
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
            return unit.castStoneShieldState;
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

        // 对每个友方单位施加 StoneShield Buff + 生成 VFX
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

            // 施加岩石护盾 Buff
            BuffManager targetBuffManager = target.GetComponent<BuffManager>();
            if (targetBuffManager == null)
            {
                continue;
            }

            bool alreadyHasBuff = targetBuffManager.HasBuff(BuffType.StoneShield);

            // 将技能实例的百分比配置和最小值传入 BuffInstance.customData，
            // BuffEffects.onApply 会优先使用这些覆盖值
            var initData = new Dictionary<string, object>
            {
                { "armorBonusPercent", armorBonusPercent },
                { "magicResistanceBonusPercent", magicResistanceBonusPercent },
                { "minArmorMRBonus", minArmorMRBonus },
            };
            targetBuffManager.ApplyBuff(BuffType.StoneShield, -1f, casterUnit, initData);

            // VFX 仅在首次施加时生成（刷新时长不重复生成）
            if (!alreadyHasBuff && stoneShieldVFXPrefab != null)
            {
                Transform vfx = Instantiate(stoneShieldVFXPrefab,
                    target.transform.position, Quaternion.identity, target.transform);
                vfx.localPosition = new Vector3(0f, 1f, 0f);
                // BuffVFX 组件负责缩放入场 + Buff 移除时自毁
            }
        }
    }

    /// <summary>
    /// 获取以 _center 为中心、_radius 范围内的与施法者同阵营的存活单位。
    /// </summary>
    /// <param name="_center">中心网格坐标</param>
    /// <param name="_radius">范围（格数）</param>
    /// <param name="_caster">施法者 Unit（用于判断阵营）</param>
    /// <returns>范围内的同阵营存活单位列表</returns>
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

    #region AI 寻敌

    /// <summary>
    /// AI 评估岩石护盾技能的最佳施法目标。
    /// 效果以施法者自身为中心，统计范围内有多少友方单位尚未持有 StoneShield。
    /// GetSkillValue() 配合：有未 buff 友军 → 200（优先），全已 buff → 10（兜底）。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    /// <returns>最佳施法目标信息；范围内无友方单位时 isValid = false</returns>
    public override EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // 范围内至少有一个友方单位（无论是否已 buff）才能施放
        int totalFriendlyCount = CountFriendlyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster);

        if (totalFriendlyCount <= 0)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // enemyTargetCount = 未持有 StoneShield 的友方单位数量
        // 全部已 buff → enemyTargetCount = 0 → 评分公式自然打出最低分
        int unbuffedCount = CountUnbuffedFriendlyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster);

        // 施法目标为施法者自身所在格（效果从自身辐射，选哪个落点都一样）
        HexCell casterCell = HexGridManager.Instance.GetCell(_caster.currentGridPos);
        Vector3 castPos = (casterCell != null) ? casterCell.worldCenter : _caster.transform.position;

        return new EnemyAISkillTarget
        {
            castWorldPosition = castPos,
            enemyTargetCount = unbuffedCount,
            pathDistance = 0,
            targetUnit = null,
            isValid = true
        };
    }

    /// <summary>
    /// 检查施法者周围范围内是否存在至少一个未持有 StoneShield 的友方单位。
    /// 供 GetSkillValue() 动态调整 AI 优先级。
    /// </summary>
    private bool HasUnbuffedFriendlyInRange(Unit _caster)
    {
        return CountUnbuffedFriendlyUnitsInRange(
            _caster.currentGridPos, skillCastDistance, _caster) > 0;
    }

    /// <summary>
    /// 统计范围内有多少同阵营存活单位尚未持有 StoneShield Buff。
    /// </summary>
    private int CountUnbuffedFriendlyUnitsInRange(HexCoordinates _center, int _radius, Unit _caster)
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

            // 已持有 StoneShield → 跳过
            BuffManager bm = u.GetComponent<BuffManager>();
            if (bm != null && bm.HasBuff(BuffType.StoneShield))
            {
                continue;
            }

            count++;
        }

        return count;
    }

    /// <summary>
    /// 统计以 _center 为中心、_radius 范围内的与施法者同阵营的存活单位数量。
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
                count++;
            }
        }

        return count;
    }

    #endregion

    /// <summary>
    /// StoneShield 的效果始终从施法者自身辐射，点击落点仅用于触发施法，
    /// 不影响效果范围。因此任意网格位置均合法（包括施法范围外）。
    /// </summary>
    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        // 仅需确保 HexGridManager 可用即可，不限制距离
        if (HexGridManager.Instance == null)
        {
            return false;
        }

        return true;
    }
}
