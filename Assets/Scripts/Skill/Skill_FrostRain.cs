using UnityEngine;

/// <summary>
/// 霜雨技能：在目标网格处生成持续 6 秒的冰霜 VFX，
/// VFX 范围内敌人每秒受到一次冰霜伤害（共 3 次），
/// 并对魔抗耗尽的敌人施加冰冻 Debuff（移动距离 -2，持续 2 回合）。
/// 无需弹体，无 CastPoint。
/// </summary>
public class Skill_FrostRain : Skill
{
    [Header("霜雨")]
    [Tooltip("霜雨 VFX 预制体（需挂载 FrostRainArea 组件）")]
    [SerializeField] private Transform frostRainVFXPrefab;

    [Tooltip("VFX 的 AOE 半径（格数），影响伤害范围和施法预览")]
    [SerializeField] private int aoeRadius = 3;

    [Tooltip("每次伤害 = IceDamage × 此百分比。0.5 = 50%")]
    [Range(0f, 2f)]
    [SerializeField] private float damagePercent = 0.5f;

    /// <summary>缓存的 AOE 预览半径：-2=尚未探测，>=0=已缓存</summary>
    private int cachedAoeRadius = -2;

    protected override void Start()
    {
        base.Start();
    }

    /// <summary>
    /// 返回 AOE 伤害半径用于施法预览（黄色范围高亮）。
    /// </summary>
    public override int GetAoePreviewRadius()
    {
        if (cachedAoeRadius == -2)
        {
            cachedAoeRadius = aoeRadius;
        }

        return cachedAoeRadius;
    }

    /// <summary>AI 评分系统使用的效果半径</summary>
    public override int GetEffectRadius()
    {
        return aoeRadius;
    }

    public override bool CanUseSkill(Vector3 _castPosition)
    {
        return base.CanUseSkill(_castPosition);
    }

    /// <summary>
    /// 在目标位置生成霜雨 VFX，初始化区域伤害参数。
    /// 无弹体，无 CastPoint，VFX 在 AnimationEvent 时生成。
    /// </summary>
    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);

        if (frostRainVFXPrefab == null)
        {
            Debug.LogWarning("Skill_FrostRain: frostRainVFXPrefab 未赋值。");
            return;
        }

        // 获取目标网格中心作为 VFX 生成位置
        Vector3 spawnPos = _castPosition;
        if (HexGridManager.Instance != null)
        {
            HexCell targetCell = HexGridManager.Instance.GetCellAtWorldPosition(_castPosition);
            if (targetCell != null)
            {
                spawnPos = targetCell.worldCenter;
            }
        }

        Transform vfx = Instantiate(frostRainVFXPrefab, spawnPos, Quaternion.Euler(-90f, 0f, 0f));

        // 初始化 VFX 上的 FrostRainArea 组件
        FrostRainArea area = vfx.GetComponent<FrostRainArea>();
        if (area != null)
        {
            Unit casterUnit = GetComponent<Unit>();
            UnitStats casterStats = (casterUnit != null)
                ? casterUnit.GetComponent<UnitStats>()
                : null;

            if (casterStats != null)
            {
                area.Initialize(casterStats, aoeRadius, damageCategory, magicDamageType, damagePercent);
            }
        }
        else
        {
            Debug.LogWarning("Skill_FrostRain: VFX 预制体上未找到 FrostRainArea 组件，区域伤害不会生效。");
            if (vfx != null)
            {
                Destroy(vfx.gameObject);
            }
        }
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.castFrostRainState;
        }

        return null;
    }

    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        return base.IsValidCastGridPosition(_castPosition);
    }

    /// <summary>
    /// 技能描述（含 AOE 半径信息）。
    /// </summary>
    public override string GetSkillDescription()
    {
        string baseDesc = base.GetSkillDescription();

        string aoeInfo = $"AOE 半径: {aoeRadius} 格\n" +
            "持续 3 次冰霜伤害，魔抗耗尽者冰冻 2 回合";

        return $"{baseDesc}\n{aoeInfo}";
    }
}
