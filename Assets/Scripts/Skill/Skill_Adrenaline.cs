using UnityEngine;

/// <summary>
/// 肾上腺素技能：消耗 AP 为自身注入额外行动点（默认 +2）。
/// 非吟唱技能，点击技能图标后进入 ReadyToAttackState，
/// 点击任意网格确认施法 → CastAdrenalineState 播放动画 → 增加 AP。
/// </summary>
public class Skill_Adrenaline : Skill
{
    [Header("肾上腺素 数值")]
    [Tooltip("为自身增加的行动点数")]
    [SerializeField] private int apBonus = 2;

    /// <summary>吟唱技能，点击后进入 ChantState 选择落点</summary>
    public override bool RequiresChanting
    {
        get { return true; }
    }

    /// <summary>无需移动到目标旁，自 Buff 技能</summary>
    public override bool RequiresMoveToTarget
    {
        get { return false; }
    }

    /// <summary>
    /// AI 评分优先级：AP 未满时始终最优先（999），AP 已满则不使用（0）。
    /// </summary>
    public override int GetSkillValue()
    {
        Unit caster = GetComponent<Unit>();
        if (caster != null)
        {
            UnitActionPoints ap = caster.GetComponent<UnitActionPoints>();
            if (ap != null)
            {
                // AP 已满 → 不自动使用
                if (ap.CurrentActionPoints >= ap.MaxActionPoints)
                {
                    return 0;
                }
            }
        }

        // AP 未满 → 最优先使用（远高于其他技能的评分）
        return 999;
    }

    /// <summary>效果半径 = 0（仅自身）</summary>
    public override int GetEffectRadius()
    {
        return 0;
    }

    /// <summary>无 AOE 预览</summary>
    public override int GetAoePreviewRadius()
    {
        return -1;
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.castAdrenalineState;
        }

        return null;
    }

    /// <summary>自目标技能，任意网格位置均合法</summary>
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

        UnitActionPoints ap = casterUnit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            ap.AddAP(apBonus);
        }
    }

    #region AI 寻敌

    /// <summary>
    /// AI 评估肾上腺素：自 Buff 技能，始终以自身所在格为目标。
    /// AP 已满时返回 Invalid，避免 AI 浪费回合。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    /// <returns>最佳施法目标信息；AP 已满时 isValid = false</returns>
    public override EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
        {
            return EnemyAISkillTarget.Invalid;
        }

        // AP 已满 → 不自动使用
        UnitActionPoints ap = _caster.GetComponent<UnitActionPoints>();
        if (ap != null && ap.CurrentActionPoints >= ap.MaxActionPoints)
        {
            return EnemyAISkillTarget.Invalid;
        }

        HexCell casterCell = HexGridManager.Instance.GetCell(_caster.currentGridPos);
        Vector3 castPos = (casterCell != null)
            ? casterCell.worldCenter
            : _caster.transform.position;

        return new EnemyAISkillTarget
        {
            castWorldPosition = castPos,
            enemyTargetCount = 0,
            pathDistance = 0,
            targetUnit = null,
            isValid = true
        };
    }

    #endregion
}
