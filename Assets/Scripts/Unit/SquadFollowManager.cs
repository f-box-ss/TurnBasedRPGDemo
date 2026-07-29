using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 即时制下小队跟随管理者（单例）。
///
/// 功能：即时制模式下，非选中的友好单位自动跟随选中角色移动，
/// 围绕领导者形成 1 圈范围内的松散跟随阵型，使用 A* 寻路绕过障碍物。
///
/// 约束：
/// - 仅即时制（RealTime）生效，回合制下不跟随
/// - 跟随者不能与领导者或其他跟随者站在同一格
/// - 跟随者保持在领导者 1 格范围内
/// </summary>
public class SquadFollowManager : MonoBehaviour
{
    #region 单例

    public static SquadFollowManager Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError($"[SquadFollowManager] 存在多个实例！{transform} - {Instance}");
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    #endregion

    #region Inspector

    [Header("移动参数")]
    [Tooltip("跟随者的移动速度（世界单位/秒），建议略快于领导者防止掉队")]
    [SerializeField] private float followMoveSpeed = 6f;

    [Tooltip("跟随者围绕领导者的搜索半径（格数）。1 = 仅相邻一圈")]
    [SerializeField] private int searchRadius = 1;

    [Tooltip("路径重算间隔（秒）。平衡响应速度与性能")]
    [SerializeField] private float updateInterval = 0.3f;

    #endregion

    #region 内部状态

    /// <summary>领导者上一帧所在的六边形坐标</summary>
    private HexCoordinates leaderPrevCoords;

    /// <summary>帧内计时器（秒）</summary>
    private float updateTimer;

    /// <summary>跟随者 → 当前分配的目标格（用于判断是否已到达）</summary>
    private readonly Dictionary<Unit, HexCoordinates> followerTargets = new Dictionary<Unit, HexCoordinates>();

    /// <summary>本帧已分配的格子（防止多个跟随者抢同一格）</summary>
    private readonly HashSet<HexCoordinates> assignedCells = new HashSet<HexCoordinates>();

    /// <summary>跟随者列表缓存（避免每帧重新查询）</summary>
    private readonly List<Unit> followerCache = new List<Unit>();

    /// <summary>缓存的存活单位列表引用（每帧刷新）</summary>
    private List<Unit> aliveUnits;

    #endregion

    #region Unity 生命周期

    private void Start()
    {
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnLeaderChanged;
        }

        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnModeChanged;
        }
    }

    private void OnDestroy()
    {
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnLeaderChanged;
        }

        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged;
        }

        followerTargets.Clear();
    }

    private void Update()
    {
        // 仅即时制生效
        if (GameModeManager.Instance == null
            || GameModeManager.Instance.CurrentMode != GameMode.RealTime)
        {
            return;
        }

        Unit leader = GetLeader();
        if (leader == null)
        {
            return;
        }

        HexCoordinates leaderCoords = leader.currentGridPos;

        // 领导者移动 或 定时器到期 → 重新分配目标
        bool leaderMoved = (leaderCoords != leaderPrevCoords);

        updateTimer += Time.deltaTime;
        bool timerExpired = (updateTimer >= updateInterval);

        if (!leaderMoved && !timerExpired)
        {
            return;
        }

        updateTimer = 0f;
        leaderPrevCoords = leaderCoords;

        if (leaderMoved || timerExpired)
        {
            UpdateFollowers(leaderCoords);
        }
    }

    #endregion

    #region 核心逻辑

    /// <summary>
    /// 为所有跟随者重新分配目标并触发移动。
    /// 先清掉过期目标，再为无有效目标的跟随者分配新格。
    /// </summary>
    private void UpdateFollowers(HexCoordinates _leaderCoords)
    {
        UnitManager um = UnitManager.Instance;
        if (um == null)
        {
            return;
        }

        aliveUnits = um.GetAliveUnitList();
        if (aliveUnits == null || aliveUnits.Count == 0)
        {
            return;
        }

        // 收集跟随者：存活的友好单位中排除领导者
        followerCache.Clear();
        Unit leader = GetLeader();
        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit u = aliveUnits[i];
            if (u == null || u == leader)
            {
                continue;
            }

            if (u.GetIsEnemy())
            {
                continue;
            }

            followerCache.Add(u);
        }

        if (followerCache.Count == 0)
        {
            return;
        }

        // ── 初始化 assignedCells ──
        // 把所有"不可用"的格子一次性标记，后续分配时统一检查：
        // 1. 领导者位置
        // 2. 所有存活单位的当前位置（包括跟随者自身——他们的格子不能被别人抢）
        // 3. 所有跟随者已有的待到达目标（正在路上还没走到）
        assignedCells.Clear();
        assignedCells.Add(_leaderCoords);

        if (aliveUnits != null)
        {
            for (int i = 0; i < aliveUnits.Count; i++)
            {
                Unit u = aliveUnits[i];
                if (u != null)
                {
                    assignedCells.Add(u.currentGridPos);
                }
            }
        }

        foreach (HexCoordinates pendingTarget in followerTargets.Values)
        {
            assignedCells.Add(pendingTarget);
        }

        // ── 重叠检测：将站在同一格的单位强制疏散 ──
        ResolveOverlaps();

        // ── 第一遍：保留仍然有效的已有目标 ──
        // 关键优化：正在移动（MoveState）的跟随者不验证目标合法性，
        // 让他们先走到站再判断。避免"目标被判定无效→继续走向旧目标→
        // 到达后被重新分配→走回原点"的震荡。
        for (int i = 0; i < followerCache.Count; i++)
        {
            Unit follower = followerCache[i];
            if (!followerTargets.TryGetValue(follower, out HexCoordinates existingTarget))
            {
                continue;
            }

            bool isMoving = (follower.stateMachine != null
                && follower.stateMachine.currentState == follower.moveState);

            bool keepTarget;
            if (isMoving)
            {
                // 移动中：仅检查硬性无效条件（格子不可通行、被领导者占据），
                // 距离/被其他跟随者占据等软条件不检查，避免中途改道导致震荡
                keepTarget = IsTargetWalkableAndNotLeader(existingTarget, _leaderCoords);
            }
            else
            {
                // 闲置中：全量验证
                keepTarget = IsTargetStillValid(existingTarget, _leaderCoords, follower);
            }

            if (keepTarget)
            {
                assignedCells.Add(existingTarget);
            }
            else
            {
                followerTargets.Remove(follower);
            }
        }

        // ── 第二遍：为无有效目标的跟随者分配新目标 ──
        for (int i = 0; i < followerCache.Count; i++)
        {
            Unit follower = followerCache[i];
            if (!followerTargets.ContainsKey(follower))
            {
                AssignAndMove(follower, _leaderCoords);
            }
        }
    }

    /// <summary>
    /// 检查跟随者已有的目标格是否仍然有效：
    /// 可通行、未被其他单位占据、距领导者未超出搜索半径。
    /// </summary>
    private bool IsTargetStillValid(HexCoordinates _target, HexCoordinates _leaderCoords, Unit _follower)
    {
        HexGridManager grid = HexGridManager.Instance;
        if (grid == null)
        {
            return false;
        }

        HexCell cell = grid.GetCell(_target);
        if (cell == null || !cell.walkable)
        {
            return false;
        }

        // 目标格不能离领导者太远（防止跟随者走向过时的远处目标）
        if (_target.DistanceTo(_leaderCoords) > searchRadius)
        {
            return false;
        }

        // 被其他单位占据（排除跟随者自身，因为跟随者可能已站在目标附近）
        if (IsCellOccupiedByOther(_target, _follower))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 移动中跟随者的目标宽松验证：仅检查格子是否可通行 + 是否被领导者占据。
    /// 距离和是否被其他跟随者占据不检查，避免中途频繁改道造成震荡。
    /// </summary>
    private bool IsTargetWalkableAndNotLeader(HexCoordinates _target, HexCoordinates _leaderCoords)
    {
        HexGridManager grid = HexGridManager.Instance;
        if (grid == null)
        {
            return false;
        }

        HexCell cell = grid.GetCell(_target);
        if (cell == null || !cell.walkable)
        {
            return false;
        }

        // 目标格不能是领导者当前所在格（否则会踩到领导者头上）
        if (_target == _leaderCoords)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 重叠检测与疏散：扫描所有存活单位，若两个或以上单位站在同一格，
    /// 则保留领导者（若其中一人是领导者）或第一个单位，其余强制疏散到 ring-1。
    /// </summary>
    private void ResolveOverlaps()
    {
        if (aliveUnits == null || aliveUnits.Count < 2)
        {
            return;
        }

        Unit leader = GetLeader();

        // 按格子坐标分组
        Dictionary<HexCoordinates, List<Unit>> cellOccupants
            = new Dictionary<HexCoordinates, List<Unit>>();

        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit u = aliveUnits[i];
            if (u == null)
            {
                continue;
            }

            HexCoordinates pos = u.currentGridPos;
            if (!cellOccupants.ContainsKey(pos))
            {
                cellOccupants[pos] = new List<Unit>();
            }
            cellOccupants[pos].Add(u);
        }

        // 处理每个有多人的格子
        foreach (var kvp in cellOccupants)
        {
            List<Unit> occupants = kvp.Value;
            if (occupants.Count <= 1)
            {
                continue;
            }

            // 保留领导者（若在其中），否则保留第一个
            Unit keeper = null;
            for (int i = 0; i < occupants.Count; i++)
            {
                if (occupants[i] == leader)
                {
                    keeper = occupants[i];
                    break;
                }
            }
            if (keeper == null)
            {
                keeper = occupants[0];
            }

            // 其他人强制疏散
            for (int i = 0; i < occupants.Count; i++)
            {
                Unit u = occupants[i];
                if (u == keeper)
                {
                    continue;
                }

                // 仅在即时制对友好单位疏散
                if (u.GetIsEnemy())
                {
                    continue;
                }

                // 跳过非空闲/移动状态的单位（施法中不打断）
                UnitStateMachine sm = u.stateMachine;
                if (sm == null)
                {
                    continue;
                }

                bool isIdle = (sm.currentState == u.idleState);
                bool isMoving = (sm.currentState == u.moveState);
                if (!isIdle && !isMoving)
                {
                    continue;
                }

                // 疏散到旁边空位
                HexCoordinates safeCell = FindEvacuateCell(kvp.Key);
                if (safeCell != kvp.Key)
                {
                    assignedCells.Add(safeCell);
                    followerTargets[u] = safeCell;
                    StartMoveToward(u, safeCell);
                }
            }
        }
    }

    /// <summary>
    /// 为单个跟随者分配目标格并开始移动。
    /// </summary>
    private void AssignAndMove(Unit _follower, HexCoordinates _leaderCoords)
    {
        if (_follower == null || HexGridManager.Instance == null)
        {
            return;
        }

        // 跳过非 Idle 状态的单位（正在施法、攻击等）。MoveState 的单位已在路上，
        // 等他们到达当前目标后下一帧会自动重新分配。
        UnitStateMachine sm = _follower.stateMachine;
        if (sm == null)
        {
            return;
        }

        bool isIdle = (sm.currentState == _follower.idleState);
        bool isMoving = (sm.currentState == _follower.moveState);

        if (!isIdle && !isMoving)
        {
            return;
        }

        // 正在移动的单位：不到达不重算
        if (isMoving)
        {
            return;
        }

        // ── 仅 Idle 状态执行以下逻辑 ──

        int distToLeader = _follower.currentGridPos.DistanceTo(_leaderCoords);

        // 情况 1：跟随者站在领导者格子上 → 必须让出
        if (distToLeader == 0)
        {
            HexCoordinates evacuateTarget = FindEvacuateCell(_leaderCoords);
            if (evacuateTarget != _follower.currentGridPos)
            {
                assignedCells.Add(evacuateTarget);
                followerTargets[_follower] = evacuateTarget;
                StartMoveToward(_follower, evacuateTarget);
            }
            return;
        }

        // 情况 2：跟随者已在领导者 1 圈范围内 → 站稳，不需要移动
        if (distToLeader <= searchRadius)
        {
            followerTargets[_follower] = _follower.currentGridPos;
            return;
        }

        // 情况 3：跟随者离领导者太远 → 在领导者周围找最近的空位
        HexCoordinates targetCoords = FindNearestAvailableCell(_leaderCoords, _follower.currentGridPos);

        if (targetCoords == _follower.currentGridPos)
        {
            // 无可用格：留在原地
            followerTargets[_follower] = _follower.currentGridPos;
            return;
        }

        assignedCells.Add(targetCoords);
        followerTargets[_follower] = targetCoords;
        StartMoveToward(_follower, targetCoords);
    }

    /// <summary>
    /// 寻找挤压疏散目标：当跟随者与领导者站在同一格时，
    /// 在领导者 ring-1 中找最近的可行走空位。
    /// 若 ring-1 全满则返回当前位置（避免乱走）。
    /// </summary>
    private HexCoordinates FindEvacuateCell(HexCoordinates _leaderCoords)
    {
        HexGridManager grid = HexGridManager.Instance;
        if (grid == null)
        {
            return _leaderCoords;
        }

        List<HexCoordinates> ring = HexGridUtility.GetRing(_leaderCoords, 1);
        if (ring == null || ring.Count == 0)
        {
            return _leaderCoords;
        }

        HexCoordinates bestCoords = _leaderCoords;
        int bestDistance = int.MaxValue;

        for (int i = 0; i < ring.Count; i++)
        {
            HexCoordinates coords = ring[i];

            if (assignedCells.Contains(coords))
            {
                continue;
            }

            HexCell cell = grid.GetCell(coords);
            if (cell == null || !cell.walkable)
            {
                continue;
            }

            if (IsCellOccupiedByOther(coords))
            {
                continue;
            }

            // 取最近的一个（所有 ring-1 格距离相同，不过保持兼容性）
            int dist = coords.DistanceTo(_leaderCoords);
            if (dist < bestDistance)
            {
                bestDistance = dist;
                bestCoords = coords;
            }
        }

        return bestCoords;
    }

    /// <summary>
    /// 在领导者周围螺旋搜索最近的可用空位。
    /// 优先中心（领导者所在格），其次 ring-1 … ring-N。
    /// </summary>
    private HexCoordinates FindNearestAvailableCell(HexCoordinates _center, HexCoordinates _currentPos)
    {
        HexGridManager grid = HexGridManager.Instance;
        if (grid == null)
        {
            return _currentPos;
        }

        // 中心格不可分配给跟随者（领导者专属），直接跳过

        // 螺旋展开搜索（从内圈到外圈）
        for (int radius = 1; radius <= searchRadius; radius++)
        {
            List<HexCoordinates> ring = HexGridUtility.GetRing(_center, radius);
            if (ring == null)
            {
                continue;
            }

            HexCoordinates bestCoords = _currentPos;
            int bestDistance = int.MaxValue;

            for (int i = 0; i < ring.Count; i++)
            {
                HexCoordinates coords = ring[i];

                // 已在本帧分配给其他跟随者（或已被占据）
                if (assignedCells.Contains(coords))
                {
                    continue;
                }

                HexCell cell = grid.GetCell(coords);
                if (cell == null || !cell.walkable)
                {
                    continue;
                }

                // 被其他单位占据（非跟随者自身）
                if (IsCellOccupiedByOther(coords))
                {
                    continue;
                }

                // 取距离当前跟随者最近的可用格（减少移动距离）
                int dist = coords.DistanceTo(_currentPos);
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    bestCoords = coords;
                }
            }

            // 若本圈找到可用格，立即返回
            if (bestDistance < int.MaxValue)
            {
                return bestCoords;
            }
        }

        // 搜索半径内无可用格：留在原地
        return _currentPos;
    }

    /// <summary>
    /// 检查指定格子是否被其他单位占据。
    /// 同时检查：1) 存活单位的当前位置  2) 其他跟随者的待到达目标。
    /// </summary>
    /// <param name="_excludeUnit">排除此单位（如跟随者自身），null 时不排除</param>
    private bool IsCellOccupiedByOther(HexCoordinates _coords, Unit _excludeUnit = null)
    {
        // 1. 检查存活单位的当前位置
        if (aliveUnits != null)
        {
            for (int i = 0; i < aliveUnits.Count; i++)
            {
                Unit u = aliveUnits[i];
                if (u != null && u != _excludeUnit && u.currentGridPos == _coords)
                {
                    return true;
                }
            }
        }

        // 2. 检查其他跟随者的待到达目标格
        foreach (var kvp in followerTargets)
        {
            if (kvp.Key != _excludeUnit && kvp.Value == _coords)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 用 A* 寻路找到从跟随者当前位置到目标的路径，设置 Unit 数据并切换 MoveState。
    /// </summary>
    private void StartMoveToward(Unit _follower, HexCoordinates _targetCoords)
    {
        if (_follower == null || HexGridManager.Instance == null)
        {
            return;
        }

        // 确保寻路引擎已初始化
        if (_follower.pathfinding == null)
        {
            _follower.pathfinding = new HexPathfinding();
        }
        _follower.pathfinding.Setup(HexGridManager.Instance);

        // A* 寻路
        List<HexCoordinates> path = _follower.pathfinding.FindPath(_follower.currentGridPos, _targetCoords);

        if (!_follower.pathfinding.HasPath() || path == null || path.Count < 2)
        {
            return;
        }

        // 设置路径并启动移动（与 UnitIdleState 相同的流程）
        _follower.currentPath = path;
        _follower.pathIndex = 1;

        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            _follower.targetPosition = firstWaypoint.worldCenter;
        }

        // 临时提速（移动完成后恢复）并链式调用已有回调防止覆盖
        float originalSpeed = _follower.moveSpeed;
        _follower.moveSpeed = followMoveSpeed;

        System.Action previousCallback = _follower.onMoveComplete;
        _follower.onMoveComplete = () =>
        {
            _follower.moveSpeed = originalSpeed;
            previousCallback?.Invoke();
        };

        // 触发移动
        _follower.postMoveState = null;
        _follower.stateMachine.ChangeState(_follower.moveState);
    }

    #endregion

    #region 事件回调

    /// <summary>
    /// 领导者切换时：立即重置跟随目标，让跟随者向新领导者靠拢。
    /// </summary>
    private void OnLeaderChanged(Unit _newLeader)
    {
        followerTargets.Clear();
        updateTimer = updateInterval; // 立即触发

        if (_newLeader != null)
        {
            leaderPrevCoords = _newLeader.currentGridPos;
        }
    }

    /// <summary>
    /// 游戏模式切换：切换回即时制时重置状态。
    /// </summary>
    private void OnModeChanged(GameMode _old, GameMode _new)
    {
        if (_new == GameMode.RealTime)
        {
            followerTargets.Clear();
            updateTimer = updateInterval;

            Unit leader = GetLeader();
            if (leader != null)
            {
                leaderPrevCoords = leader.currentGridPos;
            }
        }
    }

    #endregion

    #region 辅助

    /// <summary>获取当前领导者（选中的友好单位）</summary>
    private Unit GetLeader()
    {
        if (UnitSelectedSystem.Instance == null)
        {
            return null;
        }

        Unit leader = UnitSelectedSystem.Instance.selectedUnit;
        if (leader == null)
        {
            return null;
        }

        if (leader.GetIsEnemy())
        {
            return null;
        }

        return leader;
    }

    #endregion
}
