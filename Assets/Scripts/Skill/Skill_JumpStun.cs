using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 跳跃眩晕技能：直线矩形范围伤害。
/// 非吟唱技能，点击技能图标后进入 ReadyToAttackState，
/// 鼠标悬停时显示朝向鼠标方向的红色矩形预览（2 列宽 × SkillCastDistance 长），
/// 左键确认后进入 JumpStunState 播放动画，在动画关键帧触发生成地刺，
/// 地刺逐行生成（基于世界空间矩形，行间隔 0.05s，每行 scale +0.5），
/// 地刺命中格子上的敌方单位/可破坏物时结算伤害。
/// </summary>
public class Skill_JumpStun : Skill
{
    [Header("地刺")]
    [Tooltip("地刺预制体（需挂载 JumpStunSpike 组件）")]
    [SerializeField] private GameObject spikePrefab;

    [Tooltip("地刺存活时间（秒），到期自动销毁")]
    [SerializeField] private float spikeLifetime = 1.5f;

    [Tooltip("每行生成间隔（秒）")]
    [SerializeField] private float rowSpawnInterval = 0.1f;

    [Tooltip("每行地刺 scale 增量")]
    [SerializeField] private float scalePerRow = 0.01f; 

    /// <summary>方向技能不需要吟唱阶段，直接在 ReadyToAttackState 中索敌</summary>
    public override bool RequiresChanting
    {
        get { return false; }
    }

    /// <summary>方向技能无需移动到目标旁，直接施放</summary>
    public override bool RequiresMoveToTarget
    {
        get { return false; }
    }

    /// <summary>
    /// AI 寻敌：遍历施法范围内所有格子作为方向锚点，
    /// 计算矩形波束覆盖的敌人数量，返回命中敌人最多的方向。
    /// </summary>
    public override EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
        {
            return EnemyAISkillTarget.Invalid;
        }

        HexCoordinates casterPos = _caster.currentGridPos;

        // 获取施法范围内的所有网格作为候选方向锚点
        List<HexCell> candidateCells = HexGridManager.Instance.GetCellsInRange(
            casterPos, SkillCastDistance);

        int bestEnemyCount = 0;
        int bestDist = int.MaxValue;
        Vector3 bestWorldPos = Vector3.zero;

        for (int i = 0; i < candidateCells.Count; i++)
        {
            HexCell cell = candidateCells[i];
            if (cell == null || cell.Coordinates == casterPos)
            {
                continue;
            }

            // 计算该方向的矩形波束
            List<List<HexCoordinates>> beamRows = GetRectangularBeam(_caster, cell.Coordinates);
            if (beamRows == null || beamRows.Count == 0)
            {
                continue;
            }

            // 统计波束范围内的敌对阵营存活单位数量
            int enemyCount = CountEnemiesInCells(beamRows, _caster);

            if (enemyCount <= 0)
            {
                continue;
            }

            int dist = casterPos.DistanceTo(cell.Coordinates);

            // 优先命中敌人多，平局选距离近
            bool isBetter = (enemyCount > bestEnemyCount)
                || (enemyCount == bestEnemyCount && dist < bestDist);

            if (isBetter)
            {
                bestEnemyCount = enemyCount;
                bestDist = dist;
                bestWorldPos = cell.worldCenter;
            }
        }

        if (bestEnemyCount <= 0)
        {
            return EnemyAISkillTarget.Invalid;
        }

        return new EnemyAISkillTarget
        {
            castWorldPosition = bestWorldPos,
            enemyTargetCount = bestEnemyCount,
            pathDistance = bestDist,
            targetUnit = null, // 方向技能无需预设目标单位
            isValid = true
        };
    }

    /// <summary>
    /// AI 效果半径取施法距离，让评分系统能统计到矩形波束方向上的敌人。
    /// 虽为圆形近似（实际为直线矩形），但足以让 AI 合理决策。
    /// </summary>
    public override int GetEffectRadius()
    {
        return SkillCastDistance;
    }

    public override UnitState GetCastState()
    {
        Unit unit = GetComponent<Unit>();
        if (unit != null)
        {
            return unit.jumpStunState;
        }

        return null;
    }

    public override bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        // 方向技能：只要点击位置在施法距离内即可（不要求格子上有敌人）
        return base.IsValidCastGridPosition(_castPosition);
    }

    public override void UseSkill(Vector3 _castPosition)
    {
        base.UseSkill(_castPosition);
        // AP 和冷却由 base.UseSkill 消耗。
        // 伤害由地刺生成时结算（见 SpawnSpikeBeam）。
    }

    #region 矩形打击区域计算（世界空间矩形）

    /// <summary>
    /// 获取以施法者为锚点、朝向目标方向的矩形打击区域。
    /// 在施法者与目标之间构建世界空间矩形：
    /// - 施法者位于矩形近边中点，远端向目标方向延伸 SkillCastDistance 步
    /// - 矩形宽 = 2 个六边形大小（hexSize × 2），施法者/远端均位于宽的中点
    /// - 所有世界坐标中心落在矩形内的格子即为施法范围（不含施法者所在格）
    /// 结果按行排列（沿施法者→远端方向排序分组）：[row0], [row1], ...
    /// </summary>
    public List<List<HexCoordinates>> GetRectangularBeam(Unit _caster, HexCoordinates _targetCoords)
    {
        List<List<HexCoordinates>> rows = new List<List<HexCoordinates>>();

        if (_caster == null || HexGridManager.Instance == null)
            return rows;

        HexCoordinates casterCoords = _caster.currentGridPos;
        if (casterCoords.DistanceTo(_targetCoords) == 0)
            return rows;

        HexCell casterCell = HexGridManager.Instance.GetCell(casterCoords);
        if (casterCell == null) return rows;
        Vector3 casterPos = casterCell.worldCenter;

        // —— 远端：沿着施法者→目标方向，在世界空间线性外推 SkillCastDistance 步 ——
        HexCell targetCell = HexGridManager.Instance.GetCell(_targetCoords);
        if (targetCell == null) return rows;
        Vector3 targetPos = targetCell.worldCenter;

        Vector3 forward = (targetPos - casterPos).normalized;
        if (forward.sqrMagnitude < 0.0001f) return rows;

        // 计算每 hex 步对应的世界距离（用施法者→目标的实际距离 / hex 距离）
        int hexDist = casterCoords.DistanceTo(_targetCoords);
        float worldDist = Vector3.Distance(casterPos, targetPos);
        float stepDist = worldDist / hexDist;
        Vector3 farPos = casterPos + forward * SkillCastDistance * stepDist;

        // —— 构建矩形 ——
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        float halfWidth = HexGridManager.Instance.hexSize * 2f; // 全宽 = 4 个六边形

        // 矩形四角：近左、近右、远右、远左
        Vector3 nearLeft  = casterPos - right * halfWidth;
        Vector3 nearRight = casterPos + right * halfWidth;
        Vector3 farRight  = farPos + right * halfWidth;
        Vector3 farLeft   = farPos - right * halfWidth;

        // —— 收集矩形内所有格子（不含施法者所在格） ——
        if (stepDist < 0.001f) return rows;

        // 搜索范围：施法距离 + 宽度的安全裕度
        int searchRange = SkillCastDistance + 3;
        List<HexCell> candidates = HexGridManager.Instance.GetCellsInRange(
            casterCoords, searchRange);

        HashSet<HexCoordinates> added = new HashSet<HexCoordinates>();
        Dictionary<int, List<HexCoordinates>> rowMap = new Dictionary<int, List<HexCoordinates>>();

        foreach (HexCell cell in candidates)
        {
            if (cell == null) continue;
            if (cell.Coordinates == casterCoords) continue; // 不含施法者
            if (!added.Add(cell.Coordinates)) continue;

            if (!IsPointInRectangle(cell.worldCenter, nearLeft, nearRight, farRight, farLeft))
                continue;

            // 投影到 forward 方向，计算所在行索引
            float proj = Vector3.Dot(cell.worldCenter - casterPos, forward);
            int rowIndex = Mathf.FloorToInt(proj / stepDist);
            rowIndex = Mathf.Clamp(rowIndex, 0, SkillCastDistance - 1);

            if (!rowMap.ContainsKey(rowIndex))
                rowMap[rowIndex] = new List<HexCoordinates>();
            rowMap[rowIndex].Add(cell.Coordinates);
        }

        // —— 按行索引排序输出 ——
        List<int> sortedRowIndices = new List<int>(rowMap.Keys);
        sortedRowIndices.Sort();
        foreach (int ri in sortedRowIndices)
        {
            rows.Add(rowMap[ri]);
        }

        return rows;
    }

    /// <summary>
    /// 判断世界坐标点是否在由四个角定义的世界空间矩形内（XZ 平面）。
    /// 使用叉积法：点在四条边的同侧即在矩形内。
    /// </summary>
    private static bool IsPointInRectangle(Vector3 _p, Vector3 _c1, Vector3 _c2, Vector3 _c3, Vector3 _c4)
    {
        return IsOnSameSide(_p, _c1, _c2, _c4) &&
               IsOnSameSide(_p, _c2, _c3, _c1) &&
               IsOnSameSide(_p, _c3, _c4, _c2) &&
               IsOnSameSide(_p, _c4, _c1, _c3);
    }

    /// <summary>
    /// 判断点 p 和参考点 ref 是否在边 a→b 的同侧（XZ 平面）。
    /// </summary>
    private static bool IsOnSameSide(Vector3 _p, Vector3 _a, Vector3 _b, Vector3 _ref)
    {
        Vector3 edge = _b - _a;
        // XZ 平面的叉积取其 Y 分量
        float crossP = edge.x * (_p.z - _a.z) - edge.z * (_p.x - _a.x);
        float crossRef = edge.x * (_ref.z - _a.z) - edge.z * (_ref.x - _a.x);
        return crossP * crossRef >= 0f;
    }

    #endregion

    #region 地刺生成（逐行动画）

    /// <summary>
    /// 开始逐行生成地刺（协程入口）。
    /// 由 UnitJumpStunState 在动画关键帧调用。
    /// </summary>
    public void SpawnSpikeBeam(Unit _caster, HexCoordinates _targetCoords)
    {
        if (_caster == null || spikePrefab == null)
            return;

        List<List<HexCoordinates>> rows = GetRectangularBeam(_caster, _targetCoords);
        if (rows.Count == 0)
            return;

        StartCoroutine(SpawnSpikeRowsCoroutine(_caster, rows));
    }

    /// <summary>
    /// 协程：逐行生成地刺。每行地刺同时生成，行间隔 rowSpawnInterval 秒。
    /// 每行 scale 递增 scalePerRow。
    /// </summary>
    private IEnumerator SpawnSpikeRowsCoroutine(Unit _caster, List<List<HexCoordinates>> _rows)
    {
        UnitStats casterStats = _caster.GetComponent<UnitStats>();
        if (casterStats == null) yield break;

        bool casterIsEnemy = _caster.GetIsEnemy();

        for (int row = 0; row < _rows.Count; row++)
        {
            List<HexCoordinates> rowCells = _rows[row];

            for (int col = 0; col < rowCells.Count; col++)
            {
                HexCoordinates coords = rowCells[col];
                HexCell cell = HexGridManager.Instance.GetCell(coords);
                if (cell == null) continue;

                Vector3 spawnPos = cell.worldCenter;
                GameObject spike = Instantiate(spikePrefab, spawnPos, Quaternion.Euler(-90f, 0f, 0f));

                Vector3 prefabBaseScale = spikePrefab.transform.localScale;
                float rowMultiplier = 1f + row * scalePerRow;
                spike.transform.localScale = prefabBaseScale * rowMultiplier;

                JumpStunSpike spikeScript = spike.GetComponent<JumpStunSpike>();
                if (spikeScript != null)
                    spikeScript.Initialize(casterStats, casterIsEnemy, coords,
                        damageCategory, magicDamageType);

                Destroy(spike, spikeLifetime);
            }

            // 行间隔（最后一行无需等待）
            if (row < _rows.Count - 1)
                yield return new WaitForSeconds(rowSpawnInterval);
        }
    }

    #endregion
}
