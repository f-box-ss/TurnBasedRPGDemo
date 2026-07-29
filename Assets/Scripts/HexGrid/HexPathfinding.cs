using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A* 寻路算法中的临时路径节点。
/// 封装单个六边形格子在寻路过程中的临时状态数据。
/// </summary>
public class PathNode
{
    /// <summary>网格坐标</summary>
    public HexCoordinates coordinates;

    /// <summary>从起点到当前节点的实际移动代价</summary>
    public float G;

    /// <summary>从当前节点到终点的预估代价（启发式）</summary>
    public float H;

    /// <summary>总代价：F = G + H</summary>
    public float F
    {
        get { return G + H; }
    }

    /// <summary>来源节点，用于回溯重建完整路径</summary>
    public PathNode cameFromNode;

    /// <summary>是否可通行</summary>
    public bool isWalkable;
}

/// <summary>
/// 六边形网格 A* 寻路系统。
/// 在 HexGridManager 生成的六边形网格上执行 A* 寻路算法，
/// 返回从起点到终点的最短路径。
///
/// 使用方式：
/// <code>
/// HexPathfinding pf = new HexPathfinding();
/// pf.Setup(HexGridManager.Instance);
/// List&lt;HexCoordinates&gt; path = pf.FindPath(start, end);
/// if (pf.HasPath()) { /* 使用 path */ }
/// </code>
/// </summary>
public class HexPathfinding
{
    /// <summary>网格管理器引用</summary>
    private HexGridManager _grid;

    /// <summary>坐标 → PathNode 快速查找字典</summary>
    private Dictionary<HexCoordinates, PathNode> _nodeLookup;

    /// <summary>待探索节点列表（开放列表，用于遍历取最低 F 值）</summary>
    private List<PathNode> _openList;

    /// <summary>开放列表的 HashSet 索引，O(1) Contains 查询</summary>
    private HashSet<PathNode> _openSet;

    /// <summary>已探索节点集合（关闭列表），O(1) Contains 查询</summary>
    private HashSet<PathNode> _closedSet;

    /// <summary>寻路结果路径</summary>
    private List<HexCoordinates> _path;

    /// <summary>上一次寻路是否成功找到路径</summary>
    private bool _hasPath;

    /// <summary>
    /// 本次寻路内的"格子是否被可破坏物阻挡"缓存，避免同一格被多次物理查询。
    /// 每次 FindPath 开始时清空：单次寻路瞬时完成，期间可破坏物不会被销毁，缓存安全。
    /// </summary>
    private Dictionary<HexCoordinates, bool> _destructibleBlockCache = new Dictionary<HexCoordinates, bool>();

    /// <summary>
    /// 可破坏物阻挡检测半径相对 hexSize 的系数。
    /// 取 0.5 表示只检测"中心落在本格"的可破坏物：相邻格中心相距约 1.73*hexSize，
    /// 用半格半径查询不会误伤相邻格上的可破坏物，避免错误封路。
    /// </summary>
    private const float DestructibleBlockRadiusFactor = 0.5f;

    /// <summary>
    /// 本次寻路的起点坐标（供 tiebreaker 计算用）。
    /// 在 FindPath 中设置，CalculateHeuristicDistance 中引用。
    /// </summary>
    private HexCoordinates _tiebreakerStart;

    /// <summary>
    /// 本次寻路的终点坐标（供 tiebreaker 计算用）。
    /// </summary>
    private HexCoordinates _tiebreakerEnd;

    #region 公共方法

    /// <summary>
    /// 初始化寻路系统，绑定到指定的网格管理器。
    /// 每次寻路前需要调用一次，或在构造后立即调用。
    /// </summary>
    /// <param name="grid">HexGridManager 网格管理器实例</param>
    public void Setup(HexGridManager grid)
    {
        _grid = grid;
        _nodeLookup = new Dictionary<HexCoordinates, PathNode>();
        _openList = new List<PathNode>();
        _openSet = new HashSet<PathNode>();
        _closedSet = new HashSet<PathNode>();
        _path = new List<HexCoordinates>();
        _hasPath = false;
    }

    /// <summary>
    /// 获取指定节点的所有可通行邻居节点。
    /// 遍历格子的 6 个邻居方向，过滤掉空邻居和不可通行格子。
    /// </summary>
    /// <param name="node">当前路径节点</param>
    /// <returns>可通行的邻居 PathNode 列表</returns>
    public List<PathNode> GetNeighbourList(PathNode node)
    {
        List<PathNode> neighbours = new List<PathNode>();

        HexCell cell = _grid.GetCell(node.coordinates);
        if (cell == null)
        {
            return neighbours;
        }

        for (int i = 0; i < cell.neighbors.Count; i++)
        {
            HexCell neighborCell = cell.neighbors[i];
            if (neighborCell == null)
            {
                continue;
            }
            if (!neighborCell.walkable)
            {
                continue;
            }

            // 有存活单位占据的格子不可通行
            if (UnitManager.Instance != null
                && UnitManager.Instance.IsCellOccupied(neighborCell.Coordinates))
            {
                continue;
            }

            // 有可破坏物占据的格子不可通行（与有单位占据同理）
            if (IsBlockedByDestructible(neighborCell))
            {
                continue;
            }

            // 复用已创建的 PathNode，避免重复分配
            if (!_nodeLookup.TryGetValue(neighborCell.Coordinates, out PathNode neighbourNode))
            {
                neighbourNode = new PathNode
                {
                    coordinates = neighborCell.Coordinates,
                    isWalkable = true,
                };
                _nodeLookup[neighborCell.Coordinates] = neighbourNode;
            }

            neighbours.Add(neighbourNode);
        }

        return neighbours;
    }

    /// <summary>
    /// 判断指定格子上是否有可破坏物阻挡通行。
    /// 可破坏物不在网格/UnitManager 中，只能靠物理查询识别（见 DestructibleDamage）。
    /// 结果按坐标缓存至本次寻路结束，避免 A* 反复扩展同一格时重复物理查询。
    ///
    /// 快速路径：若场景中不存在 DestructibleObject 层（掩码为 0），直接返回 false，
    /// 避免每次寻路展开新格时触发无意义的 Physics.OverlapSphereNonAlloc。
    /// </summary>
    /// <param name="_cell">待检测的格子</param>
    /// <returns>该格中心附近存在可破坏物时返回 true</returns>
    private bool IsBlockedByDestructible(HexCell _cell)
    {
        if (_cell == null)
        {
            return false;
        }

        // 场景中无可破坏物层 → 不阻塞任何格子，跳过所有物理查询
        if (!DestructibleDamage.HasDestructibleLayer)
        {
            return false;
        }

        if (_destructibleBlockCache.TryGetValue(_cell.Coordinates, out bool cached))
        {
            return cached;
        }

        float radius = ((_grid != null) ? _grid.hexSize : 1f) * DestructibleBlockRadiusFactor;
        bool blocked = DestructibleDamage.HasDestructibleAt(_cell.worldCenter, radius);

        _destructibleBlockCache[_cell.Coordinates] = blocked;
        return blocked;
    }

    /// <summary>
    /// 从列表中获取 F 值最低的节点。
    /// 若 F 值相等，则优先选择 H 值更小的（更接近终点，减少探索范围）。
    /// </summary>
    /// <param name="list">待搜索的 PathNode 列表</param>
    /// <returns>F 值最低的节点</returns>
    public PathNode GetLowestFCostPathNode(List<PathNode> list)
    {
        PathNode lowest = list[0];

        for (int i = 1; i < list.Count; i++)
        {
            PathNode current = list[i];
            if (current.F < lowest.F)
            {
                lowest = current;
            }
            else if (Mathf.Approximately(current.F, lowest.F) && current.H < lowest.H)
            {
                // F 相同时，选择 H 更小的（离终点更近，通常能更快到达目标）
                lowest = current;
            }
        }

        return lowest;
    }

    /// <summary>
    /// 计算两个六边形坐标之间的预估距离。
    /// 使用六边形网格的切比雪夫距离（立方体坐标最大分量差），
    /// 并附加 cross-product tiebreaker 使结果路径更趋近直线。
    /// </summary>
    /// <param name="a">当前节点坐标</param>
    /// <param name="b">终点坐标</param>
    /// <returns>预估距离 + tiebreaker（格子步数 + 微小偏移）</returns>
    public float CalculateHeuristicDistance(HexCoordinates a, HexCoordinates b)
    {
        float baseH = a.DistanceTo(b);
        float tiebreaker = CalculateCrossProductTiebreaker(a);
        return baseH + tiebreaker;
    }

    /// <summary>
    /// Cross-product tiebreaker：将当前节点偏离起点→终点直线的程度
    /// 以极小权重（0.001）附加到 H 值上，使 A* 在多个等价最短路径中
    /// 优先选择更接近直线的路径，消除 zigzag 大斜线。
    ///
    /// 原理：在立方体坐标空间中计算 (current - start) × (end - start) 的叉积，
    /// 叉积绝对值 = 当前点偏离理想直线的程度（× 方向向量长度）。
    /// </summary>
    /// <param name="current">当前评估节点的坐标</param>
    /// <returns>微小的 tiebreaker 值（0 ~ 几个格子的百万分之一）</returns>
    private float CalculateCrossProductTiebreaker(HexCoordinates current)
    {
        if (_tiebreakerStart == _tiebreakerEnd)
        {
            return 0f;
        }

        // odd-r 偏移坐标 → 立方体坐标（与 DistanceTo 内部公式一致）
        Vector3Int sc = ToCubeCoordinates(_tiebreakerStart);
        Vector3Int cc = ToCubeCoordinates(current);
        Vector3Int ec = ToCubeCoordinates(_tiebreakerEnd);

        // cd = current - start（立方体空间）
        // ed = end - start（立方体空间）
        Vector3Int cd = new Vector3Int(cc.x - sc.x, cc.y - sc.y, cc.z - sc.z);
        Vector3Int ed = new Vector3Int(ec.x - sc.x, ec.y - sc.y, ec.z - sc.z);

        // 三平面叉积绝对值之和：衡量当前点偏离直线 start→end 的程度
        float cross = Mathf.Abs(cd.y * ed.z - cd.z * ed.y)
                    + Mathf.Abs(cd.z * ed.x - cd.x * ed.z)
                    + Mathf.Abs(cd.x * ed.y - cd.y * ed.x);

        // 权重极小（0.001），确保不影响最优路径选择，仅打破平局
        return cross * 0.001f;
    }

    /// <summary>
    /// odd-r 偏移坐标 → 立方体坐标（Vector3Int）。
    /// 公式与 HexCoordinates.DistanceTo() 内部转换一致：
    /// q_cube = q - (r - (r & 1)) / 2,  r_cube = r,  s = -q_cube - r_cube
    /// </summary>
    private static Vector3Int ToCubeCoordinates(HexCoordinates c)
    {
        int qCube = c.q - (c.r - (c.r & 1)) / 2;
        int rCube = c.r;
        int sCube = -qCube - rCube;
        return new Vector3Int(qCube, rCube, sCube);
    }

    /// <summary>
    /// 从终点节点通过 cameFromNode 链回溯生成完整路径。
    /// 回溯后反转得到从起点到终点的有序坐标列表。
    /// </summary>
    /// <param name="endNode">A* 算法找到的终点节点</param>
    /// <returns>从起点到终点的六边形坐标路径（含首尾）</returns>
    public List<HexCoordinates> CalculatePath(PathNode endNode)
    {
        _path.Clear();

        PathNode current = endNode;
        while (current != null)
        {
            _path.Add(current.coordinates);
            current = current.cameFromNode;
        }

        // 回溯得到的是终点→起点，反转得到起点→终点
        _path.Reverse();
        return _path;
    }

    /// <summary>
    /// 判断上一次 FindPath 调用是否成功找到了路径。
    /// </summary>
    /// <returns>true 表示找到了有效路径</returns>
    public bool HasPath()
    {
        return _hasPath;
    }

    /// <summary>
    /// 执行 A* 寻路算法，查找从起点到终点的最短路径。
    ///
    /// 算法步骤：
    /// 1. 验证起点和终点有效
    /// 2. 将起点加入开放列表
    /// 3. 循环：从开放列表取 F 最小的节点 → 若是终点则回溯路径 →
    ///    否则将其移入关闭列表并扩展所有邻居
    /// 4. 若开放列表耗尽则无路径
    /// </summary>
    /// <param name="start">起点六边形坐标</param>
    /// <param name="end">终点六边形坐标</param>
    /// <returns>从起点到终点的坐标列表（含首尾）；若无路径则返回空列表</returns>
    public List<HexCoordinates> FindPath(HexCoordinates start, HexCoordinates end)
    {
        _hasPath = false;
        _path.Clear();
        _openList.Clear();
        _openSet.Clear();
        _closedSet.Clear();
        _nodeLookup.Clear();
        _destructibleBlockCache.Clear();

        // 记录本次寻路的起终点供 tiebreaker 计算
        _tiebreakerStart = start;
        _tiebreakerEnd = end;

        // 验证起点与终点在网格内
        HexCell startCell = _grid.GetCell(start);
        HexCell endCell = _grid.GetCell(end);

        if (startCell == null)
        {
            Debug.LogWarning($"HexPathfinding: 起点 {start} 不在网格范围内。");
            return _path;
        }
        if (endCell == null)
        {
            Debug.LogWarning($"HexPathfinding: 终点 {end} 不在网格范围内。");
            return _path;
        }

        // 终点的可通行性检查（起点即使不可通行也允许从该位置出发寻路）
        if (!endCell.walkable)
        {
            Debug.LogWarning($"HexPathfinding: 终点 {end} 不可通行。");
            return _path;
        }

        // 终点被可破坏物占据 → 不可作为落点（终点不经过 GetNeighbourList，需单独判定）
        if (IsBlockedByDestructible(endCell))
        {
            Debug.LogWarning($"HexPathfinding: 终点 {end} 被可破坏物占据，不可通行。");
            return _path;
        }

        // 起点与终点相同，直接返回
        if (start == end)
        {
            _path.Add(start);
            _hasPath = true;
            return _path;
        }

        // 创建起点节点并加入开放列表
        PathNode startNode = new PathNode
        {
            coordinates = start,
            G = 0f,
            H = CalculateHeuristicDistance(start, end),
            isWalkable = startCell.walkable,
        };
        _nodeLookup[start] = startNode;
        _openList.Add(startNode);
        _openSet.Add(startNode);

        // A* 主循环
        while (_openList.Count > 0)
        {
            PathNode currentNode = GetLowestFCostPathNode(_openList);

            // 到达终点：回溯构建路径
            if (currentNode.coordinates == end)
            {
                _hasPath = true;
                return CalculatePath(currentNode);
            }

            // 将当前节点从开放列表移至关闭集合（List + HashSet 同步）
            _openList.Remove(currentNode);
            _openSet.Remove(currentNode);
            _closedSet.Add(currentNode);

            // 遍历所有邻居
            List<PathNode> neighbours = GetNeighbourList(currentNode);
            for (int i = 0; i < neighbours.Count; i++)
            {
                PathNode neighbour = neighbours[i];

                // 已在关闭集合中，跳过（O(1) HashSet 查询）
                if (_closedSet.Contains(neighbour))
                {
                    continue;
                }

                // 计算经过当前节点到达邻居的 G 值
                HexCell neighborCell = _grid.GetCell(neighbour.coordinates);
                float moveCost = (neighborCell != null) ? neighborCell.moveCost : 1f;
                float tentativeG = currentNode.G + moveCost;

                // O(1) HashSet 查询替代原有 O(n) List.Contains
                if (!_openSet.Contains(neighbour))
                {
                    // 新节点：设置代价并加入开放列表
                    neighbour.G = tentativeG;
                    neighbour.H = CalculateHeuristicDistance(neighbour.coordinates, end);
                    neighbour.cameFromNode = currentNode;
                    _openList.Add(neighbour);
                    _openSet.Add(neighbour);
                }
                else if (tentativeG < neighbour.G)
                {
                    // 已存在但找到更优路径：更新代价
                    neighbour.G = tentativeG;
                    neighbour.cameFromNode = currentNode;
                }
            }
        }

        // 开放列表耗尽，起点与终点之间无可达路径        
        return _path;
    }

    #endregion
}
