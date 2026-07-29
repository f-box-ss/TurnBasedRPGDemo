using UnityEngine;

public class Skill_FireBall : Skill
{
    [SerializeField] private Transform fireBallPrefab;
    [SerializeField] private Transform fireBallCastPoint;

    [Header("弹道")]
    [Tooltip("火球飞行速度（世界单位/秒）")]
    [SerializeField]
    private float fireBallSpeed = 12f;

    /// <summary>缓存的 AOE 预览半径：-2=尚未探测，-1=非 AOE 弹体，>=0=弹体 DamageRange</summary>
    private int cachedAoeRadius = -2;

    protected override void Start()
    {
        base.Start();
    }

    /// <summary>
    /// 返回弹体的 AOE 伤害半径用于施法预览。
    /// 从 fireBallPrefab 上的 Projectile_AOE 组件读取 DamageRange 并缓存
    /// （预制体上的值固定，无需每帧 GetComponent）；非 AOE 弹体返回 -1。
    /// </summary>
    public override int GetAoePreviewRadius()
    {
        if (cachedAoeRadius == -2)
        {
            cachedAoeRadius = -1;
            if (fireBallPrefab != null)
            {
                Projectile_AOE aoe = fireBallPrefab.GetComponent<Projectile_AOE>();
                if (aoe != null)
                {
                    cachedAoeRadius = Mathf.Max(0, aoe.DamageRange);
                }
            }
        }

        return cachedAoeRadius;
    }

    public override bool CanUseSkill(Vector3 _castPosition)
    {
        return base.CanUseSkill(_castPosition);
    }

    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);

        if (fireBallPrefab == null)
        {
            Debug.LogWarning("FireBallSkill: fireBallPrefab 未赋值。");
            return;
        }

        // 在施法点生成弹道预制体
        Vector3 spawnPos = (fireBallCastPoint != null)
            ? fireBallCastPoint.position
            : transform.position;

        Transform missile = Instantiate(fireBallPrefab, spawnPos, Quaternion.identity);

        // 配置弹道：飞向目标位置
        Projectile projectile = missile.GetComponent<Projectile>();
        if (projectile != null)
        {
            projectile.SetSpeed(fireBallSpeed);
            projectile.SetTarget(_castPosition);

            Unit casterUnit = GetComponent<Unit>();

            // AOE 弹体：注入施法者，由弹体自行结算落点范围内所有单位的伤害。
            // 不再绑定单体 OnArrival 回调，避免中心目标被重复结算。
            Projectile_AOE aoeProjectile = projectile as Projectile_AOE;
            if (aoeProjectile != null)
            {
                aoeProjectile.SetCaster(casterUnit);
                aoeProjectile.SetDamageInfo(damageCategory, magicDamageType);
            }
            else
            {
                // 普通单体弹体：查找目标敌人，绑定到达时的伤害回调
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
        }
        else
        {
            Debug.LogWarning("FireBallSkill: 弹道预制体上未找到 Projectile 组件，无法自动飞行。");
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
            return unit.castFireBallState;
        }

        return null;
    }

    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        return base.IsValidCastGridPosition(_castPosition);
    }


    /// <summary>
    /// 获取指定世界坐标对应网格上与施法者对立的单位。
    /// 施法者为友方时查找敌方（isEnemy=true），施法者为敌方时查找友方（isEnemy=false）。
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
