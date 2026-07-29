using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 霜雨 VFX 区域效果：生成后对范围内敌人周期性造成冰霜伤害，
/// 并对魔抗耗尽的敌人施加冰冻 Debuff（移动距离 -2，持续 2 回合）。
/// VFX 在 6 秒后自动销毁。
/// </summary>
public class FrostRainArea : MonoBehaviour
{
    [Header("配置")]
    [Tooltip("VFX 总持续时间（秒）")]
    [SerializeField] private float vfxDuration = 6f;

    [Tooltip("伤害次数")]
    [SerializeField] private int damageTicks = 3;

    [Tooltip("每次伤害间隔（秒）")]
    [SerializeField] private float tickInterval = 1f;

    /// <summary>施法者的 UnitStats</summary>
    private UnitStats casterStats;

    /// <summary>AOE 半径（格数）</summary>
    private int aoeRadius;

    /// <summary>伤害类别</summary>
    private DamageCategory damageCategory;

    /// <summary>魔法伤害子类型</summary>
    private MagicDamageType magicDamageType;

    /// <summary>每次伤害 = IceDamage × 此百分比</summary>
    private float damagePercent = 1f;

    /// <summary>VFX 已存活时间（秒）</summary>
    private float elapsed;

    /// <summary>初始化区域效果参数。由 Skill_FrostRain.UseSkill 调用。</summary>
    public void Initialize(UnitStats _casterStats, int _aoeRadius,
        DamageCategory _damageCategory, MagicDamageType _magicDamageType,
        float _damagePercent = 1f)
    {
        casterStats = _casterStats;
        aoeRadius = _aoeRadius;
        damageCategory = _damageCategory;
        magicDamageType = _magicDamageType;
        damagePercent = _damagePercent;

        StartCoroutine(DamageRoutine());
    }

    /// <summary>周期性伤害协程：每 tickInterval 秒造成一次范围伤害</summary>
    private IEnumerator DamageRoutine()
    {
        for (int i = 0; i < damageTicks; i++)
        {
            yield return new WaitForSeconds(tickInterval);
            ApplyAreaDamage();
        }
    }

    private void Update()
    {
        elapsed += Time.deltaTime;
        if (elapsed >= vfxDuration)
        {
            Destroy(gameObject);
        }
    }

    /// <summary>对 AOE 范围内所有敌方单位造成冰霜伤害，并对魔抗已空的敌人施加冰冻</summary>
    private void ApplyAreaDamage()
    {
        if (casterStats == null || HexGridManager.Instance == null)
        {
            return;
        }

        HexCoordinates center = HexGridManager.Instance.GetGridPosition(transform.position);
        List<Unit> allUnits = (UnitManager.Instance != null)
            ? UnitManager.Instance.units
            : null;

        if (allUnits == null || allUnits.Count == 0)
        {
            return;
        }

        bool casterIsEnemy = casterStats.GetUnit().GetIsEnemy();

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit target = allUnits[i];
            if (target == null)
            {
                continue;
            }

            // 跳过同阵营
            if (target.GetIsEnemy() == casterIsEnemy)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats targetStats = target.GetComponent<UnitStats>();
            if (targetStats == null || targetStats.GetWhetherUnitDead())
            {
                continue;
            }

            // 检查是否在 AOE 范围内
            if (target.currentGridPos.DistanceTo(center) > aoeRadius)
            {
                continue;
            }

            // 造成冰霜伤害（不自动施加元素异常，后续手动控制）
            // 伤害 = IceDamage × damagePercent，手工走 MR 吸收管线
            int rawDamage = casterStats.GetDamageValue(damageCategory, magicDamageType);
            int actualDamage = Mathf.RoundToInt(rawDamage * damagePercent);
            if (actualDamage > 0)
            {
                UnitStats.InvokeDamagePopup(actualDamage, damageCategory, magicDamageType,
                    targetStats.transform.position);
                targetStats.AbsorbMagicDamage(actualDamage);
            }

            // 对魔抗已空的敌人施加 2 回合冰冻（12s）
            if (targetStats.GetCurrentMagicResistance() <= 0)
            {
                BuffManager targetBM = targetStats.GetComponent<BuffManager>();
                if (targetBM != null)
                {
                    targetBM.ApplyBuff(BuffType.Chilled, 12f, casterStats.GetUnit());
                }
            }
        }

        // 同时对 AOE 范围内的可破坏物造成伤害（同样应用百分比）
        int destructibleDamage = Mathf.RoundToInt(
            casterStats.GetDamageValue(damageCategory, magicDamageType) * damagePercent);
        float destructibleRadius = aoeRadius * (HexGridManager.Instance.hexSize);
        DestructibleDamage.ApplyInRadius(transform.position, destructibleRadius, destructibleDamage);
    }
}
