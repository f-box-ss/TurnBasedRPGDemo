using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人移动评分与执行（静态辅助类）。
/// 从 EnemyAI 中抽取出来，负责回合制下移动目标评分、路径执行和回退逻辑。
/// </summary>
public static class EnemyAIMoveEvaluator
{
    /// <summary>
    /// 遍历所有移动范围内的可达网格，返回评分最高的移动行动。
    ///
    /// 评分策略：
    /// - 候选格已在技能射程内 → 选移动距离最短的格子（避免浪费移动力冲脸）
    /// - 候选格尚未进入射程 → 向敌人推进越多分越高
    /// </summary>
    /// <param name="_unit">执行移动的敌人 Unit</param>
    /// <param name="_ap">行动点组件</param>
    /// <param name="_targetEnemyBonus">（保留参数，当前未使用）</param>
    /// <param name="_distancePenalty">每格距离的扣分值</param>
    /// <param name="_moveBaseScore">移动评分的基础分值</param>
    /// <returns>评分最高的移动候选行动；无合法目标时返回 null</returns>
    public static ScoredAction? EvaluateBestMove(
        Unit _unit,
        UnitActionPoints _ap,
        int _targetEnemyBonus,
        int _distancePenalty,
        int _moveBaseScore)
    {
        if (_unit == null || HexGridManager.Instance == null)
        {
            return null;
        }

        if (_ap == null || _ap.IsExhausted())
        {
            return null;
        }

        int moveRange = _ap.MoveDistance;
        if (moveRange <= 0)
        {
            return null;
        }

        HexCoordinates unitPos = _unit.currentGridPos;

        // 起点到最近敌人的距离（用于计算推进进度）
        int startDistToEnemy = FindNearestEnemyDistance(_unit, unitPos);

        // 没有找到任何存活友方单位，无需移动
        if (startDistToEnemy == int.MaxValue)
        {
            return null;
        }

        // 获取最短可用技能射程（用于判断"进入射程即可，不必冲脸"）
        int shortestCastRange = GetShortestUsableCastRange(_unit, _ap);

        int bestScore = int.MinValue;
        ScoredAction bestAction = new ScoredAction();

        // 获取移动范围内的所有可通行格子
        List<HexCell> candidateCells = HexGridManager.Instance.GetCellsInRange(
            unitPos, moveRange, walkableOnly: true);

        for (int i = 0; i < candidateCells.Count; i++)
        {
            HexCell cell = candidateCells[i];
            if (cell == null)
            {
                continue;
            }

            // 跳过当前所在格
            if (cell.Coordinates == unitPos)
            {
                continue;
            }

            // 检查是否被其他存活单位占据
            if (UnitManager.Instance != null
                && UnitManager.Instance.IsCellOccupied(cell.Coordinates))
            {
                continue;
            }

            // A* 寻路计算实际移动距离
            List<HexCoordinates> path = _unit.pathfinding.FindPath(
                unitPos, cell.Coordinates);

            if (!_unit.pathfinding.HasPath())
            {
                continue;
            }

            int pathDist = path.Count - 1;
            if (pathDist > moveRange)
            {
                continue;
            }

            if (pathDist <= 0)
            {
                continue;
            }

            // 计算从候选格到最近敌人的距离
            int nearestEnemyDist = FindNearestEnemyDistance(_unit, cell.Coordinates);
            int progressTowardEnemy = startDistToEnemy - nearestEnemyDist;
            int score;

            if (shortestCastRange < int.MaxValue && nearestEnemyDist <= shortestCastRange)
            {
                // 已在技能射程内：选移动距离最短的格子，避免浪费移动力冲脸
                score = 1000 - pathDist;
            }
            else
            {
                // 尚未进入射程（或无可用技能）：向敌人推进，推进越多分越高
                score = _moveBaseScore + (progressTowardEnemy * 100) - (pathDist * _distancePenalty);
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestAction.skill = null;
                bestAction.moveDestination = cell.Coordinates;
                bestAction.score = score;
                bestAction.isSkillAction = false;
                bestAction.pathDistance = pathDist;
            }
        }

        if (bestScore == int.MinValue)
        {
            return null;
        }

        return bestAction;
    }

    /// <summary>
    /// 执行移动：寻路到目标格，消耗移动距离和 AP，切换到 MoveState。
    /// </summary>
    /// <param name="_unit">执行移动的敌人 Unit</param>
    /// <param name="_destination">目标网格坐标</param>
    public static void ExecuteMove(Unit _unit, HexCoordinates _destination)
    {
        if (_unit == null || _unit.pathfinding == null || HexGridManager.Instance == null)
        {
            return;
        }

        List<HexCoordinates> path = _unit.pathfinding.FindPath(
            _unit.currentGridPos, _destination);

        if (!_unit.pathfinding.HasPath() || path.Count <= 1)
        {
            return;
        }

        int moveSteps = path.Count - 1;
        UnitActionPoints ap = _unit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            ap.ConsumeMove(moveSteps);
        }

        _unit.currentPath = path;
        _unit.pathIndex = 1;

        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            _unit.targetPosition = firstWaypoint.worldCenter;
        }

        _unit.stateMachine.ChangeState(_unit.moveState);
    }

    /// <summary>
    /// 回退移动逻辑：直接走向最近存活的友方单位。
    /// 沿 A* 路径部分移动（最多 moveRange 步），不要求完整路径在移动范围内。
    /// 当 EvaluateBestMove 找不到评分合适的格子时调用。
    /// </summary>
    /// <param name="_unit">执行移动的敌人 Unit</param>
    /// <param name="_ap">行动点组件</param>
    public static void MoveTowardNearestEnemy(Unit _unit, UnitActionPoints _ap)
    {
        if (_unit == null || _unit.pathfinding == null || HexGridManager.Instance == null)
        {
            return;
        }

        Unit nearestFriendly = FindNearestFriendlyUnit(_unit);
        if (nearestFriendly == null)
        {
            return;
        }

        // 寻路到最近友方的位置
        List<HexCoordinates> path = _unit.pathfinding.FindPath(
            _unit.currentGridPos, nearestFriendly.currentGridPos);

        if (!_unit.pathfinding.HasPath() || path.Count <= 1)
        {
            return;
        }

        // 部分移动：最多走 moveRange 步
        int maxSteps = (_ap != null) ? _ap.MoveDistance : int.MaxValue;
        int actualSteps = Mathf.Min(path.Count - 1, maxSteps);
        if (actualSteps <= 0)
        {
            return;
        }

        // 消耗移动距离和 AP
        if (_ap != null)
        {
            _ap.ConsumeMove(actualSteps);
        }

        // 设置路径：只走 actualSteps 步
        _unit.currentPath = path;
        _unit.pathIndex = 1;

        // 找到第 actualSteps 步的格子作为实际目标
        HexCell targetCell = HexGridManager.Instance.GetCell(path[actualSteps]);
        if (targetCell != null)
        {
            _unit.targetPosition = targetCell.worldCenter;
        }

        _unit.stateMachine.ChangeState(_unit.moveState);
    }

    /// <summary>
    /// 在指定世界坐标上查找存活的敌方单位（与当前单位阵营对立）。
    /// </summary>
    /// <param name="_unit">查询方 Unit</param>
    /// <param name="_worldPosition">世界坐标</param>
    /// <returns>找到的敌对 Unit；未找到时返回 null</returns>
    public static Unit FindEnemyAtPosition(Unit _unit, Vector3 _worldPosition)
    {
        if (HexGridManager.Instance == null || UnitManager.Instance == null)
        {
            return null;
        }

        if (_unit == null)
        {
            return null;
        }

        HexCoordinates targetCoords = HexGridManager.Instance.GetGridPosition(_worldPosition);

        bool unitIsEnemy = _unit.GetIsEnemy();
        List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        if (aliveUnits == null)
        {
            return null;
        }

        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit u = aliveUnits[i];
            if (u == null)
            {
                continue;
            }

            // 阵营不同且在同一格子上
            if (u.GetIsEnemy() != unitIsEnemy && u.currentGridPos == targetCoords)
            {
                return u;
            }
        }

        return null;
    }

    #region 私有辅助方法

    /// <summary>
    /// 获取指定单位所有可用技能中的最短施法射程。
    /// </summary>
    /// <param name="_unit">查询单位</param>
    /// <param name="_ap">行动点组件</param>
    /// <returns>最短射程（格数）；无可用技能时返回 int.MaxValue</returns>
    private static int GetShortestUsableCastRange(Unit _unit, UnitActionPoints _ap)
    {
        if (_unit == null)
        {
            return int.MaxValue;
        }

        int shortest = int.MaxValue;
        Skill[] skills = _unit.GetComponents<Skill>();
        if (skills == null)
        {
            return shortest;
        }

        for (int i = 0; i < skills.Length; i++)
        {
            Skill skill = skills[i];
            if (skill == null)
            {
                continue;
            }

            if (skill.CurrentCooldown > 0)
            {
                continue;
            }

            if (_ap != null && !_ap.CanAfford(skill.ActionPointCost))
            {
                continue;
            }

            if (skill.SkillCastDistance < shortest)
            {
                shortest = skill.SkillCastDistance;
            }
        }

        return shortest;
    }

    /// <summary>
    /// 计算从指定坐标到最近存活友方单位的距离。
    /// </summary>
    /// <param name="_unit">执行查询的敌方 Unit</param>
    /// <param name="_from">起点坐标</param>
    /// <returns>到最近友方单位的距离（格数）；无友方时返回 int.MaxValue</returns>
    private static int FindNearestEnemyDistance(Unit _unit, HexCoordinates _from)
    {
        if (UnitManager.Instance == null)
        {
            return int.MaxValue;
        }

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0)
        {
            return int.MaxValue;
        }

        int minDist = int.MaxValue;
        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit f = friendlies[i];
            if (f == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = f.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            int dist = _from.DistanceTo(f.currentGridPos);
            if (dist < minDist)
            {
                minDist = dist;
            }
        }

        return minDist;
    }

    /// <summary>
    /// 寻找最近存活的友方单位。
    /// </summary>
    /// <param name="_unit">执行查询的敌方 Unit</param>
    private static Unit FindNearestFriendlyUnit(Unit _unit)
    {
        if (_unit == null || UnitManager.Instance == null)
        {
            return null;
        }

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0)
        {
            return null;
        }

        Unit nearest = null;
        int minDistance = int.MaxValue;

        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit friendly = friendlies[i];
            if (friendly == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = friendly.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            int dist = _unit.currentGridPos.DistanceTo(friendly.currentGridPos);
            if (dist < minDistance)
            {
                minDistance = dist;
                nearest = friendly;
            }
        }

        return nearest;
    }

    #endregion
}
