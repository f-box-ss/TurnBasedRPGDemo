using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 抛物线飞行弹体组件。
/// 挂载在毒球等弹体预制体上，以抛物线轨迹飞向目标位置。
///
/// 两种模式：
/// - damageRange = 0：单体伤害（仅对 targetUnit 结算）
/// - damageRange > 0：落点范围伤害（对范围内所有敌方单位 + 可破坏物结算）
///
/// 与直线飞行的 Projectile 不同：
/// - 不继承 Projectile（Update 为 private 且移动方式根本不同）
/// - XZ 平面线性插值，Y 轴叠加抛物线弧
/// - 伤害在到达时直接结算，由技能注入施法者属性
/// </summary>
public class Projectile_Parabola : MonoBehaviour
{
    [Header("飞行")]
    [Tooltip("飞行速度（世界单位/秒）")]
    [SerializeField]
    private float speed = 10f;

    [Tooltip("抛物线顶点高度（世界单位，额外叠加在线性插值的 Y 之上）")]
    [SerializeField]
    private float arcHeight = 3f;

    [Header("范围伤害")]
    [Tooltip("到达后范围伤害半径（六边形格数）。0 = 仅对主目标单体伤害")]
    [SerializeField]
    private int damageRange = 0;

    [Header("特效")]
    [Tooltip("弹体到达时生成的特效（可选）")]
    [SerializeField]
    private GameObject endVFX;

    /// <summary>弹体到达目标时触发的回调（单体，可选）</summary>
    public Action<Unit> OnArrival;

    /// <summary>
    /// 范围伤害结算后触发的回调，参数为本次实际命中的单位列表。
    /// 仅在 damageRange > 0 时有效，供技能绑定 Debuff 等非伤害逻辑。
    /// </summary>
    public Action<List<Unit>> OnAreaArrival;

    /// <summary>飞行起点世界坐标</summary>
    private Vector3 startPosition;

    /// <summary>飞行终点世界坐标（目标单位位置）</summary>
    private Vector3 targetPosition;

    /// <summary>起点到终点的总距离（XZ 平面，用于进度计算）</summary>
    private float journeyLength;

    /// <summary>飞行开始时间戳</summary>
    private float startTime;

    /// <summary>是否已初始化目标位置</summary>
    private bool initialized;

    /// <summary>目标单位（到达时作为单体伤害目标或 AOE 主目标）</summary>
    private Unit targetUnit;

    /// <summary>施法者的属性组件（伤害来源）</summary>
    private UnitStats casterStats;

    /// <summary>施法者 Unit（用于施加 Debuff 等非伤害逻辑）</summary>
    private Unit casterUnit;

    /// <summary>伤害类别，由技能通过 Setup 注入</summary>
    private DamageCategory damageCategory = DamageCategory.Physic;

    /// <summary>魔法伤害子类型，由技能通过 Setup 注入</summary>
    private MagicDamageType magicDamageType = MagicDamageType.Fire;

    /// <summary>
    /// 配置弹体飞行参数。
    /// 由技能脚本在 Instantiate 弹体后调用。
    /// </summary>
    /// <param name="_targetPosition">目标世界坐标</param>
    /// <param name="_targetUnit">目标单位（可为 null，null 时 skip 单体伤害但 AOE 仍生效）</param>
    /// <param name="_casterStats">施法者属性（伤害来源）</param>
    /// <param name="_casterUnit">施法者 Unit（用于施加 Debuff 等）</param>
    /// <param name="_speed">飞行速度（覆盖预制体默认值）</param>
    /// <param name="_arcHeight">抛物线顶点高度（覆盖预制体默认值）</param>
    /// <param name="_damageRange">落点范围伤害半径（格数，覆盖预制体默认值。0 = 单体）</param>
    public void Setup(Vector3 _targetPosition, Unit _targetUnit, UnitStats _casterStats,
        Unit _casterUnit, float _speed, float _arcHeight, int _damageRange = 0,
        DamageCategory _damageCategory = DamageCategory.Physic,
        MagicDamageType _magicType = MagicDamageType.Fire)
    {
        targetPosition = _targetPosition;
        targetUnit = _targetUnit;
        casterStats = _casterStats;
        casterUnit = _casterUnit;
        speed = _speed;
        arcHeight = _arcHeight;
        damageRange = _damageRange;
        damageCategory = _damageCategory;
        magicDamageType = _magicType;

        startPosition = transform.position;
        journeyLength = Vector3.Distance(
            new Vector3(startPosition.x, 0, startPosition.z),
            new Vector3(targetPosition.x, 0, targetPosition.z));
        startTime = Time.time;

        initialized = true;
    }

    private void Update()
    {
        if (!initialized)
        {
            return;
        }

        // 以 XZ 平面距离计算进度，不受 Y 轴差异影响
        float distCovered = (Time.time - startTime) * speed;
        float fraction = (journeyLength > 0.001f)
            ? distCovered / journeyLength
            : 1f;

        if (fraction >= 1f)
        {
            OnArrived();
            return;
        }

        // XZ 平面线性插值
        Vector3 flatStart = new Vector3(startPosition.x, 0, startPosition.z);
        Vector3 flatTarget = new Vector3(targetPosition.x, 0, targetPosition.z);
        Vector3 flatPos = Vector3.Lerp(flatStart, flatTarget, fraction);

        // Y 轴：线性插值 + 抛物线弧
        float baseY = Mathf.Lerp(startPosition.y, targetPosition.y, fraction);
        float arcY = arcHeight * 4f * fraction * (1f - fraction);

        transform.position = new Vector3(flatPos.x, baseY + arcY, flatPos.z);
    }

    /// <summary>
    /// 弹体到达目标：结算伤害（单体或 AOE）、生成 VFX、触发回调、自毁。
    /// </summary>
    private void OnArrived()
    {
        List<Unit> hitTargets = null;

        if (damageRange > 0)
        {
            // 范围伤害模式：对落点周围所有敌方单位 + 可破坏物结算
            hitTargets = ApplyAreaDamage();
        }
        else if (casterStats != null && targetUnit != null)
        {
            // 单体伤害模式（向后兼容）
            UnitStats targetStats = targetUnit.GetComponent<UnitStats>();
            if (targetStats != null && !targetStats.GetWhetherUnitDead())
            {
                casterStats.DoDamage(targetStats, damageCategory, magicDamageType, applyElementalAilment: false);
            }
        }

        // 生成到达特效
        if (endVFX != null)
        {
            GameObject vfx = Instantiate(endVFX, transform.position, Quaternion.identity);
            Destroy(vfx, 3f);
        }

        // 通知监听者
        OnArrival?.Invoke(targetUnit);
        if (hitTargets != null)
        {
            OnAreaArrival?.Invoke(hitTargets);
        }

        Destroy(gameObject);
    }

    /// <summary>
    /// 对落点周围 damageRange 格内的所有敌方单位（与施法者对立的阵营）结算伤害。
    /// 同时对范围内可破坏物造成伤害。
    /// 采用快照模式避免遍历中集合被修改。
    /// </summary>
    /// <returns>本次实际命中的单位列表（供 Debuff 等后续逻辑使用）</returns>
    private List<Unit> ApplyAreaDamage()
    {
        List<Unit> hitTargets = new List<Unit>();

        if (casterStats == null)
        {
            return hitTargets;
        }

        if (HexGridManager.Instance == null || UnitManager.Instance == null)
        {
            return hitTargets;
        }

        HexCoordinates impactCoords = HexGridManager.Instance.GetGridPosition(transform.position);
        List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        if (aliveUnits == null || aliveUnits.Count == 0)
        {
            return hitTargets;
        }

        // 确定施法者阵营（优先使用直接传入的 casterUnit）
        bool casterIsEnemy = false;
        if (casterUnit != null)
        {
            casterIsEnemy = casterUnit.GetIsEnemy();
        }
        else if (targetUnit != null)
        {
            // 回退：由主目标反推（主目标与施法者阵营相反）
            casterIsEnemy = !targetUnit.GetIsEnemy();
        }

        // 快照：收集范围内所有敌方存活单位
        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit u = aliveUnits[i];
            if (u == null)
            {
                continue;
            }

            // 与施法者同阵营跳过
            if (u.GetIsEnemy() == casterIsEnemy)
            {
                continue;
            }

            // 超出范围跳过
            if (u.currentGridPos.DistanceTo(impactCoords) > damageRange)
            {
                continue;
            }

            UnitStats s = u.GetComponent<UnitStats>();
            if (s != null && s.GetWhetherUnitDead())
            {
                continue;
            }

            hitTargets.Add(u);
        }

        // 统一结算伤害（遍历快照）
        for (int i = 0; i < hitTargets.Count; i++)
        {
            Unit target = hitTargets[i];
            if (target == null)
            {
                continue;
            }

            UnitStats targetStats = target.GetComponent<UnitStats>();
            if (targetStats == null || targetStats.GetWhetherUnitDead())
            {
                continue;
            }

            casterStats.DoDamage(targetStats, damageCategory, magicDamageType, applyElementalAilment: false);

            // 毒球命中后施加腐蚀 Debuff（无条件，每个受到伤害的敌人均生效）
            if (casterUnit != null)
            {
                BuffManager targetBuffManager = target.GetComponent<BuffManager>();
                if (targetBuffManager != null)
                {
                    targetBuffManager.ApplyBuff(BuffType.Corrosion, -1f, casterUnit);
                }
            }
        }

        // 对范围内可破坏物造成伤害
        ApplyAreaDestructibleDamage(impactCoords);

        return hitTargets;
    }

    /// <summary>
    /// 对落点周围 damageRange 格内所有可破坏物结算伤害。
    /// </summary>
    private void ApplyAreaDestructibleDamage(HexCoordinates _impactCoords)
    {
        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            _impactCoords, damageRange);

        if (cellsInRange == null || cellsInRange.Count == 0)
        {
            return;
        }

        List<Vector3> centers = new List<Vector3>(cellsInRange.Count);
        for (int i = 0; i < cellsInRange.Count; i++)
        {
            HexCell cell = cellsInRange[i];
            if (cell != null)
            {
                centers.Add(cell.worldCenter);
            }
        }

        float perCellRadius = HexGridManager.Instance.hexSize;
        DestructibleDamage.ApplyAtCenters(centers, perCellRadius, casterStats, damageCategory, magicDamageType);
    }
}
