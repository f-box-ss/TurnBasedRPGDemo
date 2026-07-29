using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 范围伤害（AOE）飞行弹道组件。
/// 继承 Projectile 的全部飞行 / 到达 / 消失特效 / 自我销毁能力，
/// 额外在到达目标后，对落点周围 DamageRange（六边形格数）内的所有单位（不论敌我）造成伤害。
///
/// 解耦设计：
/// - 弹体不含伤害公式实现，伤害统一委托给 UnitStats.DoDamage；
/// - 施法者信息由技能脚本通过 SetCaster 注入，弹体不假设自己挂在谁身上；
/// - 目标查找依赖 HexGridManager / UnitManager 单例，缺失时安全降级（不报错、不造成伤害）；
/// - 额外提供 OnAreaArrival(命中单位列表) 回调，供特效 / 减益等非伤害逻辑独立监听。
/// </summary>
public class Projectile_AOE : Projectile
{
    [Header("伤害范围")]
    [Tooltip("伤害范围半径（六边形格数）。0 = 仅落点单格，1 = 落点及相邻一圈，以此类推")]
    [SerializeField]
    private int damageRange = 1;

    /// <summary>伤害范围半径（六边形格数，公开只读）。技能可据此显示范围预览。</summary>
    public int DamageRange => damageRange;

    /// <summary>施法者单位（用于排除自身），由技能通过 SetCaster 注入</summary>
    private Unit casterUnit;

    /// <summary>施法者的属性组件（伤害来源），由技能通过 SetCaster 注入</summary>
    private UnitStats casterStats;

    /// <summary>伤害类别，由技能通过 SetDamageInfo 注入</summary>
    private DamageCategory damageCategory = DamageCategory.Physic;

    /// <summary>魔法伤害子类型，由技能通过 SetDamageInfo 注入</summary>
    private MagicDamageType magicDamageType = MagicDamageType.Fire;

    /// <summary>
    /// 到达并结算范围伤害后触发，参数为本次实际命中的单位列表。
    /// 供特效 / 减益等非伤害逻辑监听，与伤害结算解耦。
    /// </summary>
    public Action<List<Unit>> OnAreaArrival;

    /// <summary>
    /// 注入施法者信息。由技能脚本在 Instantiate 弹体后调用。
    /// </summary>
    /// <param name="_casterUnit">施法单位（决定阵营与伤害来源）</param>
    public void SetCaster(Unit _casterUnit)
    {
        casterUnit = _casterUnit;
        casterStats = (_casterUnit != null) ? _casterUnit.GetComponent<UnitStats>() : null;
    }

    /// <summary>
    /// 注入伤害类型信息。由技能脚本在 Instantiate 弹体后调用。
    /// 决定该弹体结算时使用物理伤害还是哪种元素魔法伤害。
    /// </summary>
    public void SetDamageInfo(DamageCategory _category, MagicDamageType _magicType)
    {
        damageCategory = _category;
        magicDamageType = _magicType;
    }

    /// <summary>
    /// 设置伤害范围半径（可选，用于实例化后覆盖预制体默认值）。
    /// 负值会被钳制为 0。
    /// </summary>
    public void SetDamageRange(int _range)
    {
        damageRange = Mathf.Max(0, _range);
    }

    /// <summary>
    /// 重写到达逻辑：先结算范围伤害，再复用基类的单体回调 / 消失特效 / 自我销毁。
    /// </summary>
    protected override void OnArrived()
    {
        // 落点即当前弹体位置（基类在到达时已将 transform 对齐到目标）
        ApplyAreaDamage(transform.position);

        // 复用基类：触发 OnArrival 单体回调、生成 endVFX、销毁自身
        base.OnArrived();
    }

    /// <summary>
    /// 对落点世界坐标周围 damageRange 格内的所有存活单位（不论敌我）结算伤害。
    /// </summary>
    /// <param name="_impactWorldPosition">落点世界坐标</param>
    private void ApplyAreaDamage(Vector3 _impactWorldPosition)
    {
        // 缺少施法者信息时无法确定伤害来源，直接跳过
        if (casterUnit == null || casterStats == null)
        {
            return;
        }

        // 依赖的单例缺失时安全降级
        if (HexGridManager.Instance == null || UnitManager.Instance == null)
        {
            return;
        }

        List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        if (aliveUnits == null || aliveUnits.Count == 0)
        {
            return;
        }

        HexCoordinates impactCoords = HexGridManager.Instance.GetGridPosition(_impactWorldPosition);

        // 先收集命中目标到独立列表（快照）：
        // 结算伤害时 DoDamage 可能触发 OnDead 从 aliveUnitsList 移除单位，
        // 提前快照可避免"遍历中原集合被修改"，同时保证一次命中只结算一次。
        List<Unit> targets = new List<Unit>();
        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit other = aliveUnits[i];
            if (other == null)
            {
                continue;
            }


            // 落点范围判定（六边形格距离）—— 不论敌我，范围内全部命中
            if (other.currentGridPos.DistanceTo(impactCoords) <= damageRange)
            {
                targets.Add(other);
            }
        }

        // 统一结算伤害（遍历快照，与原存活列表的增删互不影响）
        for (int i = 0; i < targets.Count; i++)
        {
            Unit target = targets[i];
            if (target == null)
            {
                continue;
            }

            UnitStats targetStats = target.GetComponent<UnitStats>();
            if (targetStats == null || targetStats.GetWhetherUnitDead())
            {
                continue;
            }

            casterStats.DoDamage(targetStats, damageCategory, magicDamageType);
        }

        // 同时对范围内所有网格上的可破坏物造成伤害。
        // 用与单位相同的 damageRange 覆盖范围（与红色施法预览一致），
        // 逐格中心检测 + 跨格去重，避免边界可破坏物被重复结算。
        ApplyAreaDestructibleDamage(impactCoords);

        // 通知监听者（特效 / 减益等非伤害逻辑）
        OnAreaArrival?.Invoke(targets);
    }

    /// <summary>
    /// 对落点周围 damageRange 格内所有网格上的可破坏物结算伤害。
    /// </summary>
    /// <param name="_impactCoords">落点网格坐标</param>
    private void ApplyAreaDestructibleDamage(HexCoordinates _impactCoords)
    {
        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            _impactCoords, damageRange);

        if (cellsInRange == null || cellsInRange.Count == 0)
        {
            return;
        }

        // 收集各格世界中心作为伤害中心
        List<Vector3> centers = new List<Vector3>(cellsInRange.Count);
        for (int i = 0; i < cellsInRange.Count; i++)
        {
            HexCell cell = cellsInRange[i];
            if (cell != null)
            {
                centers.Add(cell.worldCenter);
            }
        }

        // 每格检测半径取单格大小（外接圆半径）
        float perCellRadius = HexGridManager.Instance.hexSize;
        DestructibleDamage.ApplyAtCenters(centers, perCellRadius, casterStats, damageCategory, magicDamageType);
    }
}
