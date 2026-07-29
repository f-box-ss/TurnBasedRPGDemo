using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// 六边形网格系统主控制器。
///
/// 功能：
/// - 通过射线检测自动扫描地形（LayerMask "Ground"）生成六边形网格
/// - 每个格子程序化生成坡度适应网格（顶点贴合地形高度）
/// - 自动计算邻居关系和边缘检测
/// - Edit Mode 下实时预览和交互
/// - 提供运行时查询 API（坐标查找、范围查询等）
///
/// 使用步骤：
/// 1. 在场景中创建空 GameObject，挂载此组件
/// 2. 确保地形对象的 Layer 设置为 "Ground"
/// 3. 在 Inspector 中配置六边形大小、网格尺寸、斜率限制
/// 4. 点击 "Scan Terrain" 生成网格
/// 5. 使用 "Clear Grid" 清除所有格子
/// </summary>
[ExecuteAlways]
public class HexGridManager : MonoBehaviour, ISaveManager
{
    #region 单例

    public static HexGridManager Instance { get; private set; }

    #endregion

    #region Inspector 配置参数

    [Header("网格布局")]
    [Tooltip("六边形外接圆半径（中心到顶点距离）")]
    [Range(0.1f, 10f)]
    public float hexSize = 1.0f;

    [Header("间距")]
    [Tooltip("格子之间的间距（世界单位）。每个格子等比缩小此值，留出可见边缝。")]
    [Range(0f, 0.5f)]
    public float cellSpacing = 0.03f;

    [Tooltip("网格行数（Z方向）")]
    [Min(1)]
    public int gridRows = 10;

    [Tooltip("网格列数（X方向）")]
    [Min(1)]
    public int gridCols = 10;

    [Tooltip("网格原点位置（第一行第一列）")]
    public Vector3 gridOrigin = Vector3.zero;

    [Header("地形检测")]
    [Tooltip("地形所在的 LayerMask（需要将地形对象设置为对应 Layer）")]
    public LayerMask groundLayerMask = -1; // 默认检测所有层

    [Tooltip("障碍物所在的 LayerMask。扫描时中心点命中障碍物则跳过该格子（不生成）。")]
    public LayerMask obstacleLayerMask;

    [Tooltip("射线起始高度（从多高处向下投射线）")]
    [Range(10f, 500f)]
    public float rayStartHeight = 100f;

    [Tooltip("射线最大检测距离")]
    [Range(10f, 500f)]
    public float rayMaxDistance = 200f;

    [Header("斜率限制")]
    [Tooltip("最大允许坡度角（度），超过此角度的格子标记为不可通行")]
    [Range(10f, 90f)]
    public float maxSlopeAngle = 45f;

    [Tooltip("最大允许高度差（米），顶点间高度差超过此值的格子标记为不可通行")]
    [Range(0f, 10f)]
    public float maxHeightDifference = 3f;

    [Header("多层地形")]
    [Tooltip("顶点高度与中心高度的最大允许偏差（米）。多层 Ground 叠放时，顶点射线落在不同层上的高度差超过此值则回退到中心高度，避免边沿格子被误判为不可通行。")]
    [Range(0.1f, 10f)]
    public float vertexHeightMatchTolerance = 2f;

    [Header("显示选项")]
    [Tooltip("格子整体Y轴向上偏移量（避免网格与地形重叠）")]
    [Range(0f, 2f)]
    public float gridYOffset = 0.2f;

    [Tooltip("是否显示格子的白色边框")]
    public bool showGridOutline = true;

    [Header("性能")]
    [Tooltip("是否为每个格子生成 MeshCollider（需要点击检测时必须开启）")]
    public bool generateColliders = true;

    [Tooltip("扫描时自动禁用新建格子的碰撞体，完成后统一启用（避免干扰射线检测）")]
    public bool autoDisableCollidersDuringScan = true;

    [Header("材质")]
    [Tooltip("可行走格子的材质（留空则自动创建）")]
    public Material walkableMaterial;

    [Tooltip("不可通行格子的材质（留空则自动创建）")]
    public Material blockedMaterial;

    #endregion

    #region 运行时状态

    /// <summary>所有生成的格子列表（序列化，在场景中持久化）</summary>
    [SerializeField]
    private List<HexCell> _allCells = new List<HexCell>();
    public List<HexCell> AllCells => _allCells;

    /// <summary>网格是否已初始化</summary>
    [SerializeField]
    private bool _gridInitialized;

    /// <summary>坐标 → 格子 快速查找字典</summary>
    private Dictionary<HexCoordinates, HexCell> _cellLookup = new Dictionary<HexCoordinates, HexCell>();

    /// <summary>边缘格子列表（至少有一个方向无邻居）</summary>
    private List<HexCell> _edgeCells = new List<HexCell>();

    /// <summary>格子父节点 Transform（层级管理）</summary>
    [SerializeField]
    private Transform _cellsParent;

    #endregion

    #region Unity 生命周期

    private void OnEnable()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("HexGridManager: Multiple instances detected. Destroying duplicate.");
            DestroyImmediate(gameObject);
            return;
        }

        // 确保子节点存在
        EnsureHierarchy();

        // 如果已有格子数据，重建查找字典
        if (_allCells.Count > 0 && _cellLookup.Count == 0)
        {
            RebuildLookupAndNeighbors();
        }

#if UNITY_EDITOR
        // 编辑器中延迟刷新
        EditorApplication.delayCall += OnEditorDelayCall;
#endif
    }

    private void OnDisable()
    {
        if (Instance == this)
        {
            Instance = null;
        }

#if UNITY_EDITOR
        EditorApplication.delayCall -= OnEditorDelayCall;
#endif
    }

    /// <summary>首次 Update 时是否已应用初始可见性。</summary>
    private bool _initialVisibilityApplied;

    private void Start()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnGameModeChanged;
        }
    }

    private void Update()
    {
        if (!_initialVisibilityApplied)
        {
            _initialVisibilityApplied = true;

            if (GameModeManager.Instance != null && _allCells.Count > 0)
            {
                ApplyGridVisibilityForMode();
            }
        }
    }

    private void OnDestroy()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnGameModeChanged;
        }
    }

    #endregion

    #region 网格显隐（即时制/回合制）— Outline 切换

    /// <summary>
    /// 当前是否为回合制模式。
    /// 直接从 GameModeManager 查询，避免缓存不一致。
    /// </summary>
    public bool IsGridVisible
    {
        get
        {
            if (GameModeManager.Instance != null)
            {
                return GameModeManager.Instance.CurrentMode == GameMode.TurnBased;
            }
            return true;
        }
    }

    /// <summary>
    /// 模式切换回调：两模式均隐藏默认 Outline。
    /// 寻路预览（回合制）和技能范围高亮通过 HexPathPreview / Skill.ShowCastRange 自行控制 Outline。
    /// </summary>
    private void OnGameModeChanged(GameMode _oldMode, GameMode _newMode)
    {
        ApplyGridVisibilityForMode();
    }

    /// <summary>
    /// 按模式批量设置所有格子的 Outline 可见性。
    /// 两模式均隐藏默认边框，仅寻路/技能范围按需启用。
    /// </summary>
    private void ApplyGridVisibilityForMode()
    {
        // 两模式均隐藏默认网格边框；寻路预览和技能范围自行控制 Outline 可见性
        SetAllOutlinesVisible(false);
    }

    /// <summary>
    /// 设置所有格子的 Outline 子对象的 SetActive 状态。
    /// 即时制=false（全部隐藏），回合制=true（全部显示）。
    /// 主网格 MeshRenderer 不受影响，MeshCollider 始终有效。
    /// </summary>
    public void SetAllOutlinesVisible(bool _visible)
    {
        if (_allCells.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _allCells.Count; i++)
        {
            HexCell cell = _allCells[i];
            if (cell != null)
            {
                cell.SetOutlineVisible(_visible);
            }
        }
    }

    #endregion

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (this != null && _gridInitialized)
        {
            EditorApplication.delayCall += () =>
            {
                // 禁止在 Play Mode 下执行：delayCall 可能在进入 Play Mode 的过渡期触发，
                // 此时 HexGridManager.Update 已经按游戏模式设置了正确的 Outline 可见性，
                // ApplyOutlineVisibilityToAll 会用 showGridOutline=true 覆盖掉正确状态。
                if (this == null || Application.isPlaying)
                {
                    return;
                }

                ApplyOutlineVisibilityToAll();
            };
        }
    }

    private void OnEditorDelayCall()
    {
        if (this == null)
        {
            return;
        }

        // 域重载后恢复
        if (!_gridInitialized && _allCells.Count > 0 && _cellLookup.Count == 0)
        {
            RebuildLookupAndNeighbors();
            _gridInitialized = true;
        }
    }
#endif

    /// <summary>
    /// 确保层级结构存在
    /// </summary>
    private void EnsureHierarchy()
    {
        if (_cellsParent == null)
        {
            Transform existing = transform.Find("Cells");
            if (existing != null)
            {
                _cellsParent = existing;
            }
            else
            {
                GameObject go = new GameObject("Cells");
                go.transform.SetParent(transform);
                go.transform.localPosition = Vector3.zero;
                _cellsParent = go.transform;
            }
        }
    }

    #region 公共 API — 扫描与清除

    /// <summary>
    /// 扫描地形，生成六边形网格。
    /// 在 Edit Mode 和 Play Mode 均可调用。
    /// </summary>
    public void ScanTerrain()
    {
        // 检查 Ground Layer
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0)
        {
            Debug.LogError("HexGridManager: Layer 'Ground' not found! " +
                "Please create a layer named 'Ground' and assign it to your terrain objects.");
            return;
        }

        // 清除旧网格
        ClearGridInternal();

        // 确保层级结构
        EnsureHierarchy();

        // 确保材质
        EnsureMaterials();

        // 准备射线检测参数
        float hSpacing = HexGridUtility.HorizontalSpacing(hexSize);
        float vSpacing = HexGridUtility.VerticalSpacing(hexSize);
        int layerMask = groundLayerMask.value != 0 ? groundLayerMask.value : (1 << groundLayer);

        int cellId = 0;
        int totalCells = gridRows * gridCols;
        int qStart, rStart;

        // 计算初始坐标（以原点为中心）
        // 第一行的 q 起始值
        qStart = -(gridCols / 2);
        rStart = -(gridRows / 2);

#if UNITY_EDITOR
        string progressTitle = "Scanning Hex Grid";
#endif

        for (int row = 0; row < gridRows; row++)
        {
            int r = rStart + row;

            // 偏移行：奇数行（r为奇数时）向右偏移半个水平间距，与 HexToWorld 保持一致
            float xOffset = ((r & 1) == 1) ? hSpacing * 0.5f : 0f;

            for (int col = 0; col < gridCols; col++)
            {
                int q = qStart + col;

                // 计算世界 XZ 位置（使用 q,r 而非 col,row，确保与 HexToWorld 一致）
                float worldX = gridOrigin.x + q * hSpacing + xOffset;
                float worldZ = gridOrigin.z + r * vSpacing;

                // === 中心点射线 ===
                Vector3 centerRayOrigin = new Vector3(worldX, rayStartHeight, worldZ);
                if (!Physics.Raycast(centerRayOrigin, Vector3.down, out RaycastHit centerHit,
                    rayMaxDistance, layerMask))
                {
                    continue;
                }
                float centerHeight = centerHit.point.y;

                // 障碍物检测
                if (obstacleLayerMask.value != 0)
                {
                    if (Physics.Raycast(centerRayOrigin, Vector3.down, out RaycastHit obstacleHit,
                        rayMaxDistance, obstacleLayerMask))
                    {
                        if (obstacleHit.point.y > centerHeight)
                        {
                            continue;
                        }
                    }
                }

                // 预计算顶点 XZ 位置
                Vector3[] vertexXZPositions = HexGridUtility.GetVertexXZPositions(
                    new Vector3(worldX, rayStartHeight, worldZ), hexSize);

                float[] heights = new float[7];
                heights[0] = centerHeight;

                // 顶点射线
                bool[] hitFlags = new bool[6];
                for (int v = 0; v < 6; v++)
                {
                    float vertexHeight;
                    bool vertexHit = RaycastTerrainPoint(vertexXZPositions[v], out vertexHeight, layerMask, centerHeight);
                    if (vertexHit)
                    {
                        heights[v + 1] = vertexHeight;
                        hitFlags[v] = Mathf.Abs(vertexHeight - centerHeight) <= vertexHeightMatchTolerance;
                    }
                    else
                    {
                        heights[v + 1] = centerHeight;
                        hitFlags[v] = false;
                    }
                }

                // 应用 Y 轴偏移
                for (int i = 0; i < 7; i++)
                {
                    heights[i] += gridYOffset;
                }

                float offsetCenterY = heights[0];

                // === 创建格子 GameObject ===
                HexCoordinates coords = new HexCoordinates(q, r);
                Vector3 worldCenter = new Vector3(worldX, offsetCenterY, worldZ);
                GameObject cellGO = CreateCellGameObject(worldCenter);
                if (cellGO == null) { continue; }

                HexCell cell = cellGO.GetComponent<HexCell>();
                if (cell == null) { DestroyImmediate(cellGO); continue; }

                cell.Coordinates = coords;
                cell.cellId = cellId++;
                cell.worldCenter = worldCenter;
                cell.heightSamples = heights;
                cell.vertexHitFlags = hitFlags;
                cell.walkable = true;
                cell.slopeLimit = false;

                // 验证斜率
                bool isSlopeExceeded = HexGridUtility.IsSlopeLimit(
                    heights, hexSize, maxSlopeAngle, maxHeightDifference);
                if (isSlopeExceeded)
                {
                    cell.walkable = false;
                    cell.slopeLimit = true;
                }

                cell.slopeAngle = CalculateMaxSlopeAngle(heights, hexSize);

                float meshHexSize = hexSize - cellSpacing;
                if (meshHexSize < 0.05f) { meshHexSize = 0.05f; }
                cell.GenerateMesh(meshHexSize);

                if (!generateColliders || autoDisableCollidersDuringScan)
                {
                    MeshCollider mc = cell.CachedMeshCollider;
                    if (mc != null) mc.enabled = false;
                }

                MeshRenderer mr = cell.CachedMeshRenderer;
                if (mr != null)
                {
                    mr.sharedMaterial = cell.walkable ? walkableMaterial : blockedMaterial;
                }

                cellGO.name = $"Hex_{q}_{r}";

                _allCells.Add(cell);
                _cellLookup[coords] = cell;

                // 报告进度
#if UNITY_EDITOR
                float progress = (row * gridCols + col + 1) / (float)totalCells;
                if (EditorUtility.DisplayCancelableProgressBar(progressTitle,
                    $"Scanning cell ({q}, {r}) — {_allCells.Count} cells created",
                    progress))
                {
                    EditorUtility.ClearProgressBar();
                    Debug.Log($"HexGridManager: Scan cancelled. Created {_allCells.Count} cells.");
                    goto scanComplete;
                }
#endif
            }
        }

    scanComplete:

#if UNITY_EDITOR
        EditorUtility.ClearProgressBar();
#endif

        // 构建邻居关系
        BuildNeighborReferences();

        // 启用碰撞体
        if (autoDisableCollidersDuringScan && generateColliders)
        {
            foreach (var cell in _allCells)
            {
                MeshCollider mc = cell.CachedMeshCollider;
                if (mc != null) mc.enabled = true;
            }
        }

        ApplyOutlineVisibilityToAll();

        // 网格生成完成后应用当前模式的可见性
        if (Application.isPlaying && GameModeManager.Instance != null)
        {
            ApplyGridVisibilityForMode();
        }

        _gridInitialized = true;

        int walkableCount = 0;
        foreach (var c in _allCells) { if (c.walkable) walkableCount++; }
        Debug.Log($"HexGridManager: Scan complete! Created {_allCells.Count} hex cells. " +
                  $"Walkable: {walkableCount}, Blocked: {_allCells.Count - walkableCount}");
    }

    /// <summary>
    /// 清除所有生成的格子
    /// </summary>
    public void ClearGrid()
    {
        ClearGridInternal();
        Debug.Log("HexGridManager: Grid cleared.");
    }

    /// <summary>
    /// 内部清除逻辑
    /// </summary>
    private void ClearGridInternal()
    {
        // 清除所有子对象
        if (_cellsParent != null)
        {
            while (_cellsParent.childCount > 0)
            {
                Transform child = _cellsParent.GetChild(0);
                child.SetParent(null);
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    DestroyImmediate(child.gameObject);
                }
                else
                {
                    Destroy(child.gameObject);
                }
#else
                Destroy(child.gameObject);
#endif
            }
        }

        _allCells.Clear();
        _cellLookup.Clear();
        _edgeCells.Clear();
        _gridInitialized = false;
    }

    #endregion

    #region 存档系统（ISaveManager）

    /// <summary>
    /// 读档：用存档中的网格数据重建整张网格。
    /// 无存档数据（首次运行或存档未包含网格）时直接返回，保留场景中已有的网格。
    /// 由 SaveManager 在 Start → LoadGame 时调用（早于本组件的首个 Update，
    /// 因此 Update 中按模式应用 Outline 可见性时读到的已是重建后的格子）。
    /// </summary>
    public void LoadData(GameData _data)
    {
        if (_data == null || _data.hexGrid == null)
        {
            return;
        }

        // 无有效网格数据 → 不动场景现有网格（首次运行的关键分支）
        if (!_data.hexGrid.hasData || _data.hexGrid.cells == null || _data.hexGrid.cells.Count == 0)
        {
            return;
        }

        RebuildFromSaveData(_data.hexGrid);
        Debug.Log($"HexGridManager: 已从存档重建网格，共 {_allCells.Count} 个格子。");
    }

    /// <summary>
    /// 存档：把当前网格的每个格子（Transform + 重建所需地形数据）写入 GameData。
    /// 由 SaveManager 在 SaveGame（OnApplicationQuit）时调用。
    /// </summary>
    public void SaveData(ref GameData _data)
    {
        if (_data == null)
        {
            return;
        }

        HexGridSaveData grid = new HexGridSaveData
        {
            hexSize = hexSize,
            cellSpacing = cellSpacing,
            gridOrigin = gridOrigin,
            cells = new List<HexCellSaveData>(_allCells.Count),
        };

        for (int i = 0; i < _allCells.Count; i++)
        {
            HexCell cell = _allCells[i];
            if (cell == null)
            {
                continue;
            }

            Transform t = cell.transform;

            // 高度/命中数组做防御性拷贝并保证长度合法，确保读档时能重建出正确网格
            float[] heights = (cell.heightSamples != null && cell.heightSamples.Length == 7)
                ? (float[])cell.heightSamples.Clone()
                : new float[7];
            bool[] hits = (cell.vertexHitFlags != null && cell.vertexHitFlags.Length == 6)
                ? (bool[])cell.vertexHitFlags.Clone()
                : new bool[6];

            grid.cells.Add(new HexCellSaveData
            {
                q = cell.Coordinates.q,
                r = cell.Coordinates.r,
                heightLevel = cell.Coordinates.heightLevel,
                cellId = cell.cellId,
                position = t.position,
                eulerAngles = t.eulerAngles,
                localScale = t.localScale,
                heightSamples = heights,
                vertexHitFlags = hits,
                walkable = cell.walkable,
                slopeLimit = cell.slopeLimit,
                moveCost = cell.moveCost,
                slopeAngle = cell.slopeAngle,
            });
        }

        grid.hasData = grid.cells.Count > 0;
        _data.hexGrid = grid;

        Debug.Log($"HexGridManager: 已写入网格存档，共 {grid.cells.Count} 个格子。");
    }

    /// <summary>
    /// 依据存档数据重建网格：重新创建格子 GameObject、还原其 Transform 与地形数据、
    /// 程序化重建网格与边框、重建邻居关系。逻辑对齐 ScanTerrain 的逐格配置，
    /// 但数据来源为存档记录而非地形射线。
    /// </summary>
    private void RebuildFromSaveData(HexGridSaveData _data)
    {
        // 清除现有网格并准备层级/材质
        ClearGridInternal();
        EnsureHierarchy();
        EnsureMaterials();

        // 还原网格级参数（对损坏/手改存档做防御：hexSize 必须 > 0，
        // 否则后续 WorldToHex 的 HorizontalSpacing(hexSize) 除零会产生 Infinity/NaN 坐标）
        hexSize = (_data.hexSize > 0.01f) ? _data.hexSize : 1.0f;
        cellSpacing = Mathf.Max(0f, _data.cellSpacing);
        gridOrigin = _data.gridOrigin;

        float meshHexSize = hexSize - cellSpacing;
        if (meshHexSize < 0.05f)
        {
            meshHexSize = 0.05f;
        }

        for (int i = 0; i < _data.cells.Count; i++)
        {
            HexCellSaveData rec = _data.cells[i];
            if (rec == null)
            {
                continue;
            }

            HexCoordinates coords = new HexCoordinates(rec.q, rec.r, rec.heightLevel);

            // 去重：存档损坏/手改可能出现重复坐标（含 heightLevel），
            // 否则会产生 _allCells 与 _cellLookup 数量不一致的"孤儿格子"
            if (_cellLookup.ContainsKey(coords))
            {
                Debug.LogWarning($"HexGridManager: 存档含重复坐标 ({rec.q},{rec.r},L{rec.heightLevel})，已跳过重复记录。");
                continue;
            }

            GameObject cellGO = CreateCellGameObject(rec.position);
            if (cellGO == null)
            {
                continue;
            }

            // 还原 Transform（CreateCellGameObject 已设 position，这里补全旋转/缩放）
            cellGO.transform.position = rec.position;
            cellGO.transform.eulerAngles = rec.eulerAngles;
            // 缩放做防御：损坏/字段缺失存档的 localScale 可能为 (0,0,0)，
            // 会把网格顶点全部塌到原点导致格子不可见/不可点击
            cellGO.transform.localScale =
                (rec.localScale == Vector3.zero) ? Vector3.one : rec.localScale;

            HexCell cell = cellGO.GetComponent<HexCell>();
            if (cell == null)
            {
                DestroyCellGameObject(cellGO);
                continue;
            }

            // 还原格子数据（worldCenter 必须先于 GenerateMesh 赋值，网格顶点相对它生成）
            cell.Coordinates = coords;
            cell.cellId = rec.cellId;
            cell.worldCenter = rec.position;

            // 高度采样：长度合法则直接用；非法（损坏/字段缺失）时用中心高度填平，
            // 生成平面格子而非塌陷漏斗（若填 0，GenerateMesh 会误走坡度分支把顶点拉到 -worldCenter.y）
            if (rec.heightSamples != null && rec.heightSamples.Length == 7)
            {
                cell.heightSamples = rec.heightSamples;
            }
            else
            {
                float[] flat = new float[7];
                for (int h = 0; h < 7; h++)
                {
                    flat[h] = rec.position.y;
                }
                cell.heightSamples = flat;
            }

            cell.vertexHitFlags = (rec.vertexHitFlags != null && rec.vertexHitFlags.Length == 6)
                ? rec.vertexHitFlags
                : new bool[6] { true, true, true, true, true, true };
            cell.walkable = rec.walkable;
            cell.slopeLimit = rec.slopeLimit;
            cell.moveCost = rec.moveCost;
            cell.slopeAngle = rec.slopeAngle;

            // 程序化重建网格与白色边框
            cell.GenerateMesh(meshHexSize);

            // 碰撞体：按当前配置启用（点击检测需要）
            MeshCollider mc = cell.CachedMeshCollider;
            if (mc != null)
            {
                mc.enabled = generateColliders;
            }

            // 材质
            MeshRenderer mr = cell.CachedMeshRenderer;
            if (mr != null)
            {
                mr.sharedMaterial = cell.walkable ? walkableMaterial : blockedMaterial;
            }

            cellGO.name = $"Hex_{rec.q}_{rec.r}";

            _allCells.Add(cell);
            _cellLookup[coords] = cell;
        }

        // 重建邻居关系与显隐
        BuildNeighborReferences();
        ApplyOutlineVisibilityToAll();

        if (Application.isPlaying && GameModeManager.Instance != null)
        {
            ApplyGridVisibilityForMode();
        }

        _gridInitialized = true;
    }

    /// <summary>
    /// 销毁一个格子 GameObject，兼容 Play/Edit 两种模式（与 ClearGridInternal 一致）。
    /// </summary>
    private void DestroyCellGameObject(GameObject _go)
    {
        if (_go == null)
        {
            return;
        }
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            DestroyImmediate(_go);
        }
        else
        {
            Destroy(_go);
        }
#else
        Destroy(_go);
#endif
    }

    #endregion

    #region 公共 API — 查询

    /// <summary>
    /// 通过坐标查找格子
    /// </summary>
    public HexCell GetCell(HexCoordinates coords)
    {
        _cellLookup.TryGetValue(coords, out HexCell cell);
        return cell;
    }

    /// <summary>
    /// 通过轴向坐标查找格子
    /// </summary>
    public HexCell GetCell(int q, int r)
    {
        return GetCell(new HexCoordinates(q, r));
    }

    /// <summary>
    /// 通过世界位置查找最近的格子。
    /// </summary>
    public HexCell GetCellAtWorldPosition(Vector3 worldPos)
    {
        HexCoordinates coords = HexGridUtility.WorldToHex(worldPos, hexSize, gridOrigin);
        _cellLookup.TryGetValue(coords, out HexCell cell);
        return cell;
    }

    /// <summary>
    /// 将世界坐标转换为六边形网格坐标。
    /// 该位置无格子时回退到纯 2D 坐标转换（heightLevel=0）。
    /// </summary>
    public HexCoordinates GetGridPosition(Vector3 worldPosition)
    {
        HexCell cell = GetCellAtWorldPosition(worldPosition);
        if (cell != null)
        {
            return cell.Coordinates;
        }
        return HexGridUtility.WorldToHex(worldPosition, hexSize, gridOrigin);
    }

    /// <summary>
    /// 获取指定格子的所有邻居
    /// </summary>
    public List<HexCell> GetNeighbors(HexCell cell)
    {
        return cell.neighbors;
    }

    /// <summary>
    /// 获取指定中心范围内所有格子（BFS，不考虑移动消耗）。
    /// 用于显示移动范围、攻击范围等。
    /// </summary>
    /// <param name="center">中心格子坐标</param>
    /// <param name="range">范围半径（格子数）</param>
    /// <param name="walkableOnly">是否只返回可通行格子</param>
    public List<HexCell> GetCellsInRange(HexCoordinates center, int range, bool walkableOnly = false)
    {
        List<HexCell> results = new List<HexCell>();
        HashSet<HexCoordinates> visited = new HashSet<HexCoordinates>();
        Queue<HexCoordinates> queue = new Queue<HexCoordinates>();

        visited.Add(center);
        queue.Enqueue(center);

        int currentDistance = 0;
        while (queue.Count > 0 && currentDistance <= range)
        {
            int levelSize = queue.Count;
            for (int i = 0; i < levelSize; i++)
            {
                HexCoordinates current = queue.Dequeue();
                HexCell cell = GetCell(current);

                if (cell != null)
                {
                    if (!walkableOnly || cell.walkable)
                    {
                        results.Add(cell);
                    }
                }

                if (currentDistance < range)
                {
                    for (int dir = 0; dir < 6; dir++)
                    {
                        HexCoordinates neighbor = current.GetNeighbor(dir);
                        if (!visited.Contains(neighbor))
                        {
                            visited.Add(neighbor);
                            queue.Enqueue(neighbor);
                        }
                    }
                }
            }
            currentDistance++;
        }

        return results;
    }

    /// <summary>
    /// 获取网格中所有边缘格子（至少一个方向无邻居）
    /// </summary>
    public List<HexCell> GetEdgeCells()
    {
        return new List<HexCell>(_edgeCells);
    }

    /// <summary>
    /// 判断指定坐标（含高度层级）是否在网格范围内。
    /// 若传入坐标的 heightLevel 为默认值 0 且无匹配，则遍历所有层查找。
    /// </summary>
    public bool IsInGrid(HexCoordinates coords)
    {
        if (_cellLookup.ContainsKey(coords))
        {
            return true;
        }

        // 若指定的 heightLevel 无格子，遍历其他层（最多 100 层）
        for (int level = 0; level < 100; level++)
        {
            if (level == coords.heightLevel) continue;
            if (_cellLookup.ContainsKey(new HexCoordinates(coords.q, coords.r, level)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 是否可通行（若指定 heightLevel 无格子，则遍历所有层检测）。
    /// </summary>
    public bool IsWalkable(HexCoordinates coords)
    {
        HexCell cell = GetCell(coords);
        if (cell != null)
        {
            return cell.walkable;
        }

        // 指定层无格子时，遍历其他层
        for (int level = 0; level < 100; level++)
        {
            if (level == coords.heightLevel) continue;
            HexCoordinates searchCoords = new HexCoordinates(coords.q, coords.r, level);
            if (_cellLookup.TryGetValue(searchCoords, out cell))
            {
                return cell.walkable;
            }
        }

        return false;
    }

    #endregion

    #region 内部 — 射线检测

    /// <summary>
    /// 从指定位置向下投射线检测地形高度。
    /// 使用 RaycastAll 获取所有命中点，解决多层 Ground 叠放问题。
    /// </summary>
    /// <param name="source">射线起点（使用其 X 和 Z）</param>
    /// <param name="hitHeight">输出：命中点的高度（Y坐标）</param>
    /// <param name="layerMask">检测层</param>
    /// <param name="preferredHeight">
    /// 首选高度。传入 float.NaN 时返回最高命中点；
    /// 传入有效值时返回最接近 preferredHeight 的命中点（偏差 ≤ vertexHeightMatchTolerance），
    /// 无匹配时返回 preferredHeight 作为回退值。
    /// </param>
    /// <returns>true=命中地形；false=无命中（或回退到 preferredHeight）</returns>
    private bool RaycastTerrainPoint(Vector3 source, out float hitHeight, int layerMask, float preferredHeight = float.NaN)
    {
        Vector3 rayOrigin = new Vector3(source.x, rayStartHeight, source.z);
        RaycastHit[] hits = Physics.RaycastAll(rayOrigin, Vector3.down, rayMaxDistance, layerMask);

        if (hits.Length == 0)
        {
            if (!float.IsNaN(preferredHeight))
            {
                hitHeight = preferredHeight;
                return true;
            }
            hitHeight = 0f;
            return false;
        }

        // 按距离升序排列（最近的 = 最高的先）
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        if (float.IsNaN(preferredHeight))
        {
            // 无偏好：返回第一个命中点（最近的表面）
            hitHeight = hits[0].point.y;
            return true;
        }

        // 有偏好高度：在 hits 中查找最接近 preferredHeight 的命中点
        int bestIndex = 0;
        float bestDiff = Mathf.Abs(hits[0].point.y - preferredHeight);
        for (int i = 1; i < hits.Length; i++)
        {
            float diff = Mathf.Abs(hits[i].point.y - preferredHeight);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIndex = i;
            }
        }

        // 偏差在容差内 → 使用命中点；否则回退到首选高度
        if (bestDiff <= vertexHeightMatchTolerance)
        {
            hitHeight = hits[bestIndex].point.y;
            return true;
        }
        hitHeight = preferredHeight;
        return true;
    }

    #endregion

    #region 内部 — 格子创建

    /// <summary>
    /// 创建一个格子 GameObject（包含 MeshFilter、MeshRenderer、MeshCollider、HexCell）
    /// </summary>
    private GameObject CreateCellGameObject(Vector3 worldCenter)
    {
        GameObject go = new GameObject();
        go.transform.SetParent(_cellsParent);
        go.transform.position = worldCenter;
        go.transform.localRotation = Quaternion.identity;

        go.AddComponent<MeshFilter>();
        go.AddComponent<MeshRenderer>();
        if (generateColliders)
        {
            go.AddComponent<MeshCollider>();
        }
        go.AddComponent<HexCell>();

        int gridLayer = LayerMask.NameToLayer("Grid");
        if (gridLayer >= 0)
        {
            go.layer = gridLayer;
        }

        return go;
    }

    #endregion

    #region 内部 — 邻居关系

    /// <summary>
    /// 为所有格子构建6方向邻居引用。
    /// </summary>
    private void BuildNeighborReferences()
    {
        _edgeCells.Clear();

        foreach (var cell in _allCells)
        {
            cell.neighbors.Clear();
            bool isEdge = false;

            // 6 方向邻居
            for (int dir = 0; dir < 6; dir++)
            {
                HexCoordinates neighborCoords = cell.Coordinates.GetNeighbor(dir);

                if (_cellLookup.TryGetValue(neighborCoords, out HexCell neighbor))
                {
                    // 检查高度差是否可接受
                    float heightDiff = Mathf.Abs(cell.worldCenter.y - neighbor.worldCenter.y);
                    if (heightDiff < maxHeightDifference * 2f)
                    {
                        cell.neighbors.Add(neighbor);
                    }
                    else
                    {
                        // 高度差太大，视为不可达
                        cell.neighbors.Add(null);
                        isEdge = true;
                    }
                }
                else
                {
                    cell.neighbors.Add(null);
                    isEdge = true;
                }
            }

            if (isEdge)
            {
                _edgeCells.Add(cell);
            }
        }

        Debug.Log($"HexGridManager: Built neighbor references. Edge cells: {_edgeCells.Count}");
    }

    /// <summary>
    /// 重建查找字典和邻居关系（域重载后恢复）
    /// </summary>
    private void RebuildLookupAndNeighbors()
    {
        _cellLookup.Clear();
        foreach (var cell in _allCells)
        {
            if (cell != null)
            {
                _cellLookup[cell.Coordinates] = cell;
            }
        }
        BuildNeighborReferences();
        _gridInitialized = true;
    }

    #endregion

    #region 内部 — 材质

    /// <summary>
    /// 确保材质存在，如果未指定则自动创建 URP 兼容材质
    /// </summary>
    private void EnsureMaterials()
    {
        // 使用 URP 的 Lit Shader（兼容 Unity 6 URP）
        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null)
        {
            // 回退到标准着色器
            urpLit = Shader.Find("Standard");
        }

        if (walkableMaterial == null)
        {
            walkableMaterial = new Material(urpLit);
            walkableMaterial.name = "Hex_Walkable";
            walkableMaterial.color = new Color(0.45f, 0.55f, 0.35f); // 草绿色
            walkableMaterial.SetFloat("_Smoothness", 0.2f);
            walkableMaterial.SetFloat("_Metallic", 0f);
        }

        if (blockedMaterial == null)
        {
            blockedMaterial = new Material(urpLit);
            blockedMaterial.name = "Hex_Blocked";
            blockedMaterial.color = new Color(0.55f, 0.3f, 0.25f); // 暗红色
            blockedMaterial.SetFloat("_Smoothness", 0.1f);
            blockedMaterial.SetFloat("_Metallic", 0f);
        }
    }

    #endregion

    #region 内部 — 坡度计算

    /// <summary>
    /// 计算格子的最大坡度角（用于调试显示）
    /// </summary>
    private float CalculateMaxSlopeAngle(float[] heights, float hexSize)
    {
        float maxSlope = 0f;

        // 中心到顶点
        for (int i = 1; i <= 6; i++)
        {
            float h = Mathf.Abs(heights[0] - heights[i]);
            float slope = Mathf.Atan2(h, hexSize) * Mathf.Rad2Deg;
            maxSlope = Mathf.Max(maxSlope, slope);
        }

        // 相邻顶点之间
        float vertexDist = hexSize * HexGridUtility.Sqrt3;
        for (int i = 1; i <= 6; i++)
        {
            int next = (i % 6) + 1;
            float h = Mathf.Abs(heights[i] - heights[next]);
            float slope = Mathf.Atan2(h, vertexDist) * Mathf.Rad2Deg;
            maxSlope = Mathf.Max(maxSlope, slope);
        }

        return maxSlope;
    }

    #endregion

    #region 边框可见性

    /// <summary>
    /// 将所有格子的白色边框可见性同步到 showGridOutline 设置。
    /// 白色边框由每个 HexCell 的 "Outline" 子对象实现
    /// （独立坡度适应环网格 + 白色 Unlit 材质，跟随地形高度）。
    /// </summary>
    public void ApplyOutlineVisibilityToAll()
    {
        foreach (var cell in _allCells)
        {
            if (cell != null)
            {
                cell.SetOutlineVisible(showGridOutline);
            }
        }
    }

    #endregion

    #region 调试

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        // 绘制网格原点（cell (0,0) 的位置）
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(gridOrigin, 0.3f);

        // 绘制扫描范围预览
        if (!_gridInitialized)
        {
            float hSpacing = HexGridUtility.HorizontalSpacing(hexSize);
            float vSpacing = HexGridUtility.VerticalSpacing(hexSize);

            int qStart = -(gridCols / 2);
            int qEnd = gridCols - 1 - (gridCols / 2);
            int rStart = -(gridRows / 2);
            int rEnd = gridRows - 1 - (gridRows / 2);

            // 计算网格的实际世界空间边界
            float minX = gridOrigin.x + qStart * hSpacing;
            float maxX = gridOrigin.x + qEnd * hSpacing + hSpacing * 0.5f;
            float minZ = gridOrigin.z + rStart * vSpacing;
            float maxZ = gridOrigin.z + rEnd * vSpacing;

            Vector3 center = new Vector3((minX + maxX) * 0.5f, gridOrigin.y, (minZ + maxZ) * 0.5f);
            Vector3 size = new Vector3(maxX - minX + hSpacing, 0.05f, maxZ - minZ + vSpacing);

            Gizmos.color = new Color(0, 1, 0, 0.15f);
            Gizmos.DrawCube(center, size);
            Gizmos.color = new Color(0, 1, 0, 0.5f);
            Gizmos.DrawWireCube(center, size);
        }
    }
#endif

    #endregion
}
