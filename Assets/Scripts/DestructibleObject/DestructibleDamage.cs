using System.Collections.Generic;
using UnityEngine;
using IndieKit;

/// <summary>
/// 可破坏物伤害工具类。
///
/// 单位（Unit）走 UnitStats.DoDamage 的完整管线；可破坏物（DestructibleObject）
/// 不在 UnitManager 中、也不参与阵营/护甲/异常结算，只实现 IDamageable 接口。
/// 本工具集中封装"在指定世界位置对范围内所有 IDamageable 造成伤害"的逻辑，
/// 供各技能在结算单位伤害的同时一并调用，避免每个技能重复实现物理查找。
///
/// 解耦：技能只需提供"伤害中心 + 半径 + 伤害值"，不关心可破坏物如何被找到与销毁。
/// 健壮：靠 GetComponentInParent&lt;IDamageable&gt; 过滤，单位不实现该接口天然免疫；
///       跨碰撞体 / 跨中心去重，确保一个可破坏物一次结算只受一次伤害。
/// </summary>
public static class DestructibleDamage
{
    /// <summary>物理重叠检测的复用缓冲区，避免每次调用产生 GC</summary>
    private static readonly Collider[] OverlapBuffer = new Collider[64];

    /// <summary>可破坏物所在层的名称（用于解析层掩码）</summary>
    private const string DestructibleLayerName = "DestructibleObject";

    /// <summary>缓存的可破坏物层掩码（-1 = 尚未解析，0 = 场景中无此层）</summary>
    private static int cachedDestructibleMask = -1;

    /// <summary>
    /// 可破坏物层掩码（懒解析并缓存）。
    /// 层不存在时返回 0，调用方可据此跳过物理查询——避免用 ~0 扫全场景。
    /// </summary>
    public static int DestructibleMask
    {
        get
        {
            if (cachedDestructibleMask == -1)
            {
                cachedDestructibleMask = LayerMask.GetMask(DestructibleLayerName);
            }
            return cachedDestructibleMask;
        }
    }

    /// <summary>场景中是否存在可破坏物层（掩码非 0 即有该层）</summary>
    public static bool HasDestructibleLayer => DestructibleMask != 0;

    /// <summary>
    /// 判断指定世界位置周围 _radius 范围内是否存在可破坏物（IDamageable）。
    /// 用于技能目标合法性校验："目标格上有可破坏物"视为合法目标。
    /// </summary>
    /// <param name="_worldCenter">检测中心世界坐标</param>
    /// <param name="_radius">检测半径（世界单位）</param>
    /// <returns>范围内存在可破坏物时返回 true</returns>
    public static bool HasDestructibleAt(Vector3 _worldCenter, float _radius)
    {
        if (_radius <= 0f)
        {
            return false;
        }

        // 场景中无可破坏物层 → 跳过物理查询，避免用 ~0 扫全场景
        int mask = DestructibleMask;
        if (mask == 0)
        {
            return false;
        }

        int count = Physics.OverlapSphereNonAlloc(
            _worldCenter, _radius, OverlapBuffer, mask, QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            Collider col = OverlapBuffer[i];
            if (col != null && col.GetComponentInParent<IDamageable>() != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 对以 _worldCenter 为中心、_worldRadius 为半径的球形范围内的
    /// 所有可破坏物（IDamageable）造成 _damage 点伤害（单点）。
    /// </summary>
    /// <param name="_worldCenter">伤害中心世界坐标</param>
    /// <param name="_worldRadius">检测半径（世界单位）</param>
    /// <param name="_damage">伤害值（&lt;= 0 时不处理）</param>
    public static void ApplyInRadius(Vector3 _worldCenter, float _worldRadius, float _damage)
    {
        if (_damage <= 0f || _worldRadius <= 0f)
        {
            return;
        }

        ApplyAtCenter(_worldCenter, _worldRadius, _damage, null);
    }

    /// <summary>
    /// 便捷重载：以施法者的总伤害值，对指定中心 / 半径范围内的可破坏物造成伤害（单点）。
    /// _casterStats 为 null 时不处理。
    /// </summary>
    [System.Obsolete("Use ApplyInRadius with DamageCategory and MagicDamageType parameters.")]
    public static void ApplyInRadius(Vector3 _worldCenter, float _worldRadius, UnitStats _casterStats)
    {
        if (_casterStats == null)
        {
            return;
        }

        ApplyInRadius(_worldCenter, _worldRadius, _casterStats.GetTotalDamageValue());
    }

    /// <summary>
    /// 便捷重载：按技能伤害类别计算伤害值，对指定中心 / 半径范围内的可破坏物造成伤害（单点）。
    /// </summary>
    public static void ApplyInRadius(Vector3 _worldCenter, float _worldRadius,
        UnitStats _casterStats, DamageCategory _damageCategory, MagicDamageType _magicType)
    {
        if (_casterStats == null)
        {
            return;
        }

        ApplyInRadius(_worldCenter, _worldRadius,
            _casterStats.GetDamageValue(_damageCategory, _magicType));
    }

    /// <summary>
    /// 对多个中心点（如 AOE 覆盖的每个网格中心）范围内的可破坏物造成伤害。
    /// 跨所有中心统一去重，边界处的可破坏物只受一次伤害。
    /// </summary>
    /// <param name="_worldCenters">各伤害中心世界坐标</param>
    /// <param name="_perCenterRadius">每个中心的检测半径（世界单位）</param>
    /// <param name="_damage">伤害值（&lt;= 0 时不处理）</param>
    public static void ApplyAtCenters(IReadOnlyList<Vector3> _worldCenters, float _perCenterRadius, float _damage)
    {
        if (_worldCenters == null || _worldCenters.Count == 0)
        {
            return;
        }

        if (_damage <= 0f || _perCenterRadius <= 0f)
        {
            return;
        }

        // 跨所有中心共享去重集合
        HashSet<IDamageable> damaged = new HashSet<IDamageable>();
        for (int i = 0; i < _worldCenters.Count; i++)
        {
            ApplyAtCenter(_worldCenters[i], _perCenterRadius, _damage, damaged);
        }
    }

    /// <summary>
    /// 便捷重载：以施法者的总伤害值，对多个中心范围内的可破坏物造成伤害。
    /// </summary>
    [System.Obsolete("Use ApplyAtCenters with DamageCategory and MagicDamageType parameters.")]
    public static void ApplyAtCenters(IReadOnlyList<Vector3> _worldCenters, float _perCenterRadius, UnitStats _casterStats)
    {
        if (_casterStats == null)
        {
            return;
        }

        ApplyAtCenters(_worldCenters, _perCenterRadius, _casterStats.GetTotalDamageValue());
    }

    /// <summary>
    /// 便捷重载：按技能伤害类别计算伤害值，对多个中心范围内的可破坏物造成伤害。
    /// </summary>
    public static void ApplyAtCenters(IReadOnlyList<Vector3> _worldCenters, float _perCenterRadius,
        UnitStats _casterStats, DamageCategory _damageCategory, MagicDamageType _magicType)
    {
        if (_casterStats == null)
        {
            return;
        }

        ApplyAtCenters(_worldCenters, _perCenterRadius,
            _casterStats.GetDamageValue(_damageCategory, _magicType));
    }

    /// <summary>
    /// 核心实现：对单个中心的球形范围结算伤害。
    /// _alreadyDamaged 非 null 时用于跨中心去重（同一 IDamageable 只结算一次）。
    /// </summary>
    private static void ApplyAtCenter(Vector3 _worldCenter, float _worldRadius, float _damage,
        HashSet<IDamageable> _alreadyDamaged)
    {
        int count = Physics.OverlapSphereNonAlloc(
            _worldCenter, _worldRadius, OverlapBuffer, DestructibleMask, QueryTriggerInteraction.Collide);

        HashSet<IDamageable> damaged = _alreadyDamaged;

        for (int i = 0; i < count; i++)
        {
            Collider col = OverlapBuffer[i];
            if (col == null)
            {
                continue;
            }

            IDamageable damageable = col.GetComponentInParent<IDamageable>();
            if (damageable == null)
            {
                continue;
            }

            if (damaged == null)
            {
                damaged = new HashSet<IDamageable>();
            }

            // 已结算过的跳过（去重）
            if (!damaged.Add(damageable))
            {
                continue;
            }

            damageable.ApplyDamage(_damage);
        }
    }
}
