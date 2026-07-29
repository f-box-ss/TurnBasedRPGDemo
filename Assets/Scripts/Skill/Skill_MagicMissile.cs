using UnityEngine;

public class Skill_MagicMissile : Skill
{
    [SerializeField] private Transform magicMissilePrefab;
    [SerializeField] private Transform magicMissileCastPoint;

    [Header("弹道")]
    [Tooltip("魔法飞弹飞行速度（世界单位/秒）")]
    [SerializeField]
    private float missileSpeed = 12f;

    protected override void Start()
    {
        base.Start();
    }

    public override bool CanUseSkill(Vector3 _castPosition)
    {
        return base.CanUseSkill(_castPosition);
    }

    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);

        if (magicMissilePrefab == null)
        {
            Debug.LogWarning("MagicMissileSkill: magicMissilePrefab 未赋值。");
            return;
        }

        // 在施法点生成弹道预制体
        Vector3 spawnPos = (magicMissileCastPoint != null)
            ? magicMissileCastPoint.position
            : transform.position;

        Transform missile = Instantiate(magicMissilePrefab, spawnPos, Quaternion.identity);

        // 配置弹道：飞向目标位置
        Projectile projectile = missile.GetComponent<Projectile>();
        if (projectile != null)
        {
            projectile.SetSpeed(missileSpeed);
            projectile.SetTarget(_castPosition);

            // 查找目标敌人，绑定到达时的伤害回调
            Unit casterUnit = GetComponent<Unit>();
            Unit targetUnit = GetEnemyAtGridPosition(_castPosition);

            UnitStats casterStats = (casterUnit != null)
                ? casterUnit.GetComponent<UnitStats>()
                : null;
            UnitStats targetStats = (targetUnit != null)
                ? targetUnit.GetComponent<UnitStats>()
                : null;

            // 落点可破坏物伤害半径（单格）
            float destructibleRadius = (HexGridManager.Instance != null)
                ? HexGridManager.Instance.hexSize
                : 1f;

            if (casterStats != null)
            {
                projectile.OnArrival += () =>
                {
                    // 对目标单位造成伤害（走完整管线）
                    if (targetStats != null)
                    {
                        casterStats.DoDamage(targetStats, damageCategory, magicDamageType);
                    }

                    // 同时对落点范围内的可破坏物造成伤害
                    DestructibleDamage.ApplyInRadius(
                        _castPosition, destructibleRadius, casterStats,
                        damageCategory, magicDamageType);
                };
            }
        }
        else
        {
            Debug.LogWarning("MagicMissileSkill: 弹道预制体上未找到 Projectile 组件，无法自动飞行。");
            if (missile != null)
            {
                Destroy(missile.gameObject);
            }
        }
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.castMagicMissileState;
        }

        return null;
    }

    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        // 先检查基础范围
        if (!base.IsValidCastGridPosition(_castPosition))
        {
            return false;
        }

        // 目标格上有敌方单位 → 合法
        if (GetEnemyAtGridPosition(_castPosition) != null)
        {
            return true;
        }

        // 目标格上有可破坏物 → 同样合法（可破坏物可被单体技能选中）
        float destructibleRadius = (HexGridManager.Instance != null)
            ? HexGridManager.Instance.hexSize
            : 1f;
        if (DestructibleDamage.HasDestructibleAt(_castPosition, destructibleRadius))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 获取指定世界坐标对应网格上与施法者对立的单位。
    /// 施法者为友方时查找敌方（isEnemy=true），施法者为敌方时查找友方（isEnemy=false）。
    /// 用于 IsValidCastGridPosition 验证和 UseSkill 中的伤害目标查找。
    /// </summary>
    /// <returns>对立的单位引用，未找到时返回 null</returns>
    private Unit GetEnemyAtGridPosition(Vector3 _worldPosition)
    {
        if (HexGridManager.Instance == null)
        {
            return null;
        }

        if (UnitManager.Instance == null)
        {
            return null;
        }

        HexCoordinates targetCoords = HexGridManager.Instance.GetGridPosition(_worldPosition);

        Unit caster = GetComponent<Unit>();
        bool casterIsEnemy = (caster != null) && caster.GetIsEnemy();

        for (int i = 0; i < UnitManager.Instance.units.Count; i++)
        {
            Unit other = UnitManager.Instance.units[i];
            if (other == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats otherStats = other.GetComponent<UnitStats>();
            if (otherStats != null && otherStats.GetWhetherUnitDead())
            {
                continue;
            }

            // 查找与施法者阵营对立的单位
            if (other.currentGridPos == targetCoords && other.GetIsEnemy() != casterIsEnemy)
            {
                return other;
            }
        }

        return null;
    }
}
