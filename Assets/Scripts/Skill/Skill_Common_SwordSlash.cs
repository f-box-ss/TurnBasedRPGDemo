using System.Collections.Generic;
using UnityEngine;

public class Skill_Common_SwordSlash : Skill
{
    protected override void Start()
    {
        base.Start();
    }

    /// <summary>近战技能不需要吟唱阶段，直接在 IdleState 中索敌</summary>
    public override bool RequiresChanting
    {
        get { return false; }
    }

    /// <summary>近战技能需移动到目标相邻格后才能施放</summary>
    public override bool RequiresMoveToTarget
    {
        get { return true; }
    }

    /// <summary>
    /// 获取近战技能的有效施法距离 = MoveDistance（移动力）。
    /// 近战需要先移动到目标相邻格再攻击，因此最大可打击范围
    /// 受限于本回合能走的距离，而非 Inspector 中配置的 skillCastDistance。
    /// 无论敌我，强制一致。
    /// </summary>
    private int GetEffectiveCastRange()
    {
        Unit caster = GetComponent<Unit>();
        if (caster == null) return skillCastDistance;

        UnitActionPoints ap = caster.GetComponent<UnitActionPoints>();
        if (ap != null && GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
        {
            return ap.MoveDistance;
        }

        // 即时制下移动无限制，回退到配置值
        return skillCastDistance;
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.swordSlashState;
        }

        return null;
    }

    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        Unit caster = GetComponent<Unit>();
        if (caster == null) return false;

        if (HexGridManager.Instance == null) return false;

        // 使用移动距离作为有效施法距离（而非 skillCastDistance）
        HexCoordinates castCoords = HexGridManager.Instance.GetGridPosition(_castPosition);
        HexCoordinates unitCoords = caster.currentGridPos;
        int effectiveRange = GetEffectiveCastRange();
        int distance = castCoords.DistanceTo(unitCoords);
        if (distance > effectiveRange) return false;

        // 目标格上有存活敌方单位 → 合法
        if (HasEnemyAtCell(castCoords, caster)) return true;

        // 目标格上有可破坏物 → 同样合法（近战可劈砍可破坏物）
        float destructibleRadius = HexGridManager.Instance.hexSize;
        if (DestructibleDamage.HasDestructibleAt(_castPosition, destructibleRadius)) return true;

        return false;
    }

    /// <summary>
    /// 显示近战施法范围：以移动距离为有效范围（而非 skillCastDistance）。
    /// </summary>
    public override void ShowCastRange(Unit _caster)
    {
        ClearCastRange();

        if (HexGridManager.Instance == null || _caster == null) return;

        int effectiveRange = GetEffectiveCastRange();
        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            _caster.currentGridPos, effectiveRange);

        for (int i = 0; i < cellsInRange.Count; i++)
        {
            HexCell cell = cellsInRange[i];
            if (cell == null) continue;

            bool hasEnemy = HasEnemyAtCell(cell.Coordinates, _caster);
            if (hasEnemy)
                cell.SetOutlineMaterial(HexCell.GetRedOutlineMaterial());
            else
                cell.SetOutlineMaterial(HexCell.GetPurpleOutlineMaterial());

            cell.SetOutlineVisible(true);
            highlightedCells.Add(cell);
        }
    }

    /// <summary>
    /// AI 评估：仅在移动距离范围内搜索目标，确保选中的目标一定可达。
    /// </summary>
    public override EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
            return EnemyAISkillTarget.Invalid;

        HexCoordinates casterPos = _caster.currentGridPos;
        int effectRadius = GetEffectRadius(); // 0
        int effectiveRange = GetEffectiveCastRange();

        List<HexCell> candidateCells = HexGridManager.Instance.GetCellsInRange(
            casterPos, effectiveRange);

        int bestEnemyCount = 0;
        int bestDist = int.MaxValue;
        Vector3 bestWorldPos = Vector3.zero;
        Unit bestTargetUnit = null;

        for (int i = 0; i < candidateCells.Count; i++)
        {
            HexCell cell = candidateCells[i];
            if (cell == null) continue;

            Vector3 worldPos = cell.worldCenter;

            if (!CanUseSkill(worldPos)) continue;

            int enemyCount = CountEnemyUnitsInRange(cell.Coordinates, effectRadius, _caster);
            if (enemyCount <= 0) continue;

            int dist = casterPos.DistanceTo(cell.Coordinates);

            bool isBetter = (enemyCount > bestEnemyCount)
                || (enemyCount == bestEnemyCount && dist < bestDist);

            if (isBetter)
            {
                bestEnemyCount = enemyCount;
                bestDist = dist;
                bestWorldPos = worldPos;
                bestTargetUnit = FindEnemyUnitAtCell(cell.Coordinates, _caster);
            }
        }

        if (bestEnemyCount <= 0)
            return EnemyAISkillTarget.Invalid;

        // 验证可达性：能否实际移动到目标相邻格？
        // 避免 AI 选中一个无法到达的敌人 → 进入 ReadyToAttack → 执行失败 → 循环卡死。
        if (bestTargetUnit != null)
        {
            HexCell adjacentCell = FindNearestAdjacentCell(_caster, bestTargetUnit);
            if (adjacentCell == null)
            {
                Debug.Log($"[AI] {_caster.name} SwordSlash.EvaluateBestAITarget: 目标 {bestTargetUnit.name} 周围无可用相邻格，跳过");
                return EnemyAISkillTarget.Invalid;
            }

            List<HexCoordinates> reachPath = _caster.pathfinding.FindPath(
                casterPos, adjacentCell.Coordinates);
            if (!_caster.pathfinding.HasPath())
            {
                Debug.Log($"[AI] {_caster.name} SwordSlash.EvaluateBestAITarget: 无法到达目标 {bestTargetUnit.name} 相邻格 {adjacentCell.Coordinates}，跳过");
                return EnemyAISkillTarget.Invalid;
            }

            // 检查移动距离是否足够（SwordSlash 需要通过移动来到达目标旁）
            int pathSteps = reachPath.Count - 1;
            UnitActionPoints ap = _caster.GetComponent<UnitActionPoints>();
            if (ap != null && pathSteps > ap.MoveDistance)
            {
                Debug.Log($"[AI] {_caster.name} SwordSlash.EvaluateBestAITarget: 移动距离不足（需 {pathSteps} 步，MoveDistance={ap.MoveDistance}），跳过");
                return EnemyAISkillTarget.Invalid;
            }
        }

        return new EnemyAISkillTarget
        {
            castWorldPosition = bestWorldPos,
            enemyTargetCount = bestEnemyCount,
            pathDistance = bestDist,
            targetUnit = bestTargetUnit,
            isValid = true
        };
    }

    /// <summary>
    /// 在指定网格坐标上查找与施法者阵营对立的存活单位。
    /// 复制自基类 private 方法（基类中为 private，子类无法访问）。
    /// </summary>
    private Unit FindEnemyUnitAtCell(HexCoordinates _coords, Unit _caster)
    {
        if (UnitManager.Instance == null || _caster == null) return null;

        bool casterIsEnemy = _caster.GetIsEnemy();
        for (int i = 0; i < UnitManager.Instance.units.Count; i++)
        {
            Unit u = UnitManager.Instance.units[i];
            if (u == null) continue;

            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            if (u.GetIsEnemy() != casterIsEnemy && u.currentGridPos == _coords)
                return u;
        }

        return null;
    }

    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);
        // 伤害在 UnitSwordSlashState 动画事件中通过 ExecuteSlashDamage 结算
    }

    /// <summary>
    /// 对目标单位造成伤害。由 UnitSwordSlashState 在斩击命中帧调用。
    /// 此方法独立于 UseSkill，因为 UseSkill 需要在斩击命中时才调用（消耗 AP/冷却）。
    /// </summary>
    /// <param name="_target">要伤害的目标 Unit（可为 null，仅打击可破坏物时）</param>
    /// <param name="_hitWorldPosition">斩击落点世界坐标，用于对可破坏物造成伤害</param>
    public void ExecuteSlashDamage(Unit _target, Vector3 _hitWorldPosition)
    {
        Unit casterUnit = GetComponent<Unit>();
        if (casterUnit == null)
        {
            return;
        }

        UnitStats casterStats = casterUnit.GetComponent<UnitStats>();
        if (casterStats == null)
        {
            return;
        }

        // 对目标单位造成伤害（走完整管线）
        if (_target != null)
        {
            UnitStats targetStats = _target.GetComponent<UnitStats>();
            if (targetStats != null)
            {
                casterStats.DoDamage(targetStats, damageCategory, magicDamageType);
            }
        }

        // 同时对落点范围内的可破坏物造成伤害（单格）
        float destructibleRadius = (HexGridManager.Instance != null)
            ? HexGridManager.Instance.hexSize
            : 1f;
        DestructibleDamage.ApplyInRadius(_hitWorldPosition, destructibleRadius, casterStats, damageCategory, magicDamageType);
    }

    /// <summary>
    /// 找到目标敌人周围最近的可通行、未被占据的相邻格子。
    /// 遍历目标的 6 个邻居，筛选 walkable + 无存活单位占据，
    /// 返回距离施法者当前坐标最近的格子。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    /// <param name="_target">目标敌人 Unit</param>
    /// <returns>最近的可用相邻格；无可用格时返回 null</returns>
    public HexCell FindNearestAdjacentCell(Unit _caster, Unit _target)
    {
        if (HexGridManager.Instance == null || _target == null || _caster == null)
        {
            return null;
        }

        HexCell targetCell = HexGridManager.Instance.GetCell(_target.currentGridPos);
        if (targetCell == null)
        {
            return null;
        }

        HexCell bestCell = null;
        int bestDist = int.MaxValue;

        for (int i = 0; i < targetCell.neighbors.Count; i++)
        {
            HexCell neighbor = targetCell.neighbors[i];
            if (neighbor == null)
            {
                continue;
            }

            if (!neighbor.walkable)
            {
                continue;
            }

            // 被其他存活单位占据的格子不可选
            if (UnitManager.Instance != null
                && UnitManager.Instance.IsCellOccupied(neighbor.Coordinates))
            {
                continue;
            }

            int dist = _caster.currentGridPos.DistanceTo(neighbor.Coordinates);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestCell = neighbor;
            }
        }

        // 相邻格全部不可用时，尝试目标格本身（少见情况：目标格刚好空出）
        if (bestCell == null && targetCell.walkable)
        {
            if (UnitManager.Instance == null
                || !UnitManager.Instance.IsCellOccupied(targetCell.Coordinates))
            {
                bestCell = targetCell;
            }
        }

        return bestCell;
    }
}
