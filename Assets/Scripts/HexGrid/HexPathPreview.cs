using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class HexPathPreview : MonoBehaviour
{
    [Header("预览材质")]
    [SerializeField] private Material reachableMaterial;
    [SerializeField] private Material unreachableMaterial;

    [Header("射线检测")]
    [SerializeField] private LayerMask groundLayerMask;

    [Header("延迟启动")]
    [Tooltip("游戏开始后延迟多少秒才开始寻路预览（避免干扰基础视觉效果）")]
    [SerializeField] private float startDelay = 0.5f;

    private HexCell lastHoveredCell;
    private Unit lastSelectedUnit;
    private HexCoordinates lastUnitGridPos;

    /// <summary>上一次已预览的路径坐标（用于 diff 更新，避免全量材质重设）</summary>
    private List<HexCoordinates> lastPreviewedPath = new List<HexCoordinates>();

    /// <summary>上一次已预览的最大可到达索引（避免重复设置 unreachable 材质）</summary>
    private int lastReachableIndex;

    private readonly List<HexCell> coloredCells = new List<HexCell>();

    private HexPathfinding previewPathfinding;

    private MaterialPropertyBlock emptyBlock;

    /// <summary>游戏开始后的实际启动时间（Time.time + startDelay）</summary>
    private float readyTime;

    /// <summary>上一次预览更新的实际时间（用于时间节流）</summary>
    private float lastPreviewTime;

    [Header("性能")]
    [Tooltip("快速移动鼠标时寻路预览的最小更新间隔（秒）。0 = 每帧更新，建议 0.1~0.2。")]
    [SerializeField] private float minPreviewInterval = 0.15f;

    private void Awake()
    {
        previewPathfinding = new HexPathfinding();
        emptyBlock = new MaterialPropertyBlock();
    }

    private void Start()
    {
        readyTime = Time.time + startDelay;

        if (HexGridManager.Instance != null)
        {
            previewPathfinding.Setup(HexGridManager.Instance);
        }

        // 订阅模式切换：切到即时制时清理预览
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnModeChanged_ClearPreview;
        }
    }

    private void OnDestroy()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged_ClearPreview;
        }
    }

    /// <summary>
    /// 模式切换回调：切换到即时制时清理所有寻路预览高亮。
    /// </summary>
    private void OnModeChanged_ClearPreview(GameMode _oldMode, GameMode _newMode)
    {
        if (_newMode == GameMode.RealTime)
        {
            ClearPreview();
            lastHoveredCell = null;
            lastSelectedUnit = null;
            lastPreviewedPath.Clear();
        }
    }

    private void Update()
    {
        // 延迟启动：避免干扰游戏开始时的基础视觉效果
        if (Time.time < readyTime)
        {
            return;
        }

        // 即时制下不显示寻路预览
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode != GameMode.TurnBased)
        {
            return;
        }

        // 敌人回合时不显示寻路预览
        if (TurnManager.Instance != null && !TurnManager.Instance.IsPlayerTurn)
        {
            ClearPreviewIfNeeded(null);
            lastSelectedUnit = null;
            return;
        }

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            ClearPreviewIfNeeded(null);
            return;
        }

        HexCell hoveredCell = GetCellUnderMouse();
        Unit selectedUnit = UnitSelectedSystem.Instance != null
            ? UnitSelectedSystem.Instance.selectedUnit
            : null;

        // 仅 IdleState 下显示寻路预览（移动/施法中不干扰）
        if (selectedUnit != null
            && !(selectedUnit.stateMachine.currentState is UnitIdleState))
        {
            selectedUnit = null;
        }

        // 近战技能索敌模式下不显示寻路预览，避免 ClearPreview 的
        // ResetOutlineMaterial 把技能范围高亮（红/紫）洗回默认白色
        if (selectedUnit != null && selectedUnit.pendingSkill != null)
        {
            ClearPreviewIfNeeded(null);
            lastSelectedUnit = null;
            return;
        }

        HexCoordinates unitGridPos = (selectedUnit != null)
            ? selectedUnit.currentGridPos
            : default;

        bool cellChanged = (hoveredCell != lastHoveredCell);
        bool unitChanged = (selectedUnit != lastSelectedUnit);
        bool posChanged = !unitGridPos.Equals(lastUnitGridPos);

        if (!cellChanged && !unitChanged && !posChanged)
        {
            return;
        }

        // —— 时间节流：快速移动鼠标时隔 0.4s 更新一次，大幅降低 A* + 材质操作频率 ——
        if (cellChanged && !unitChanged && !posChanged)
        {
            if (Time.time - lastPreviewTime < minPreviewInterval)
            {
                return;
            }
        }
        else
        {
            // 单位切换或位置变化时立即响应（不节流）
        }

        lastPreviewTime = Time.time;

        lastHoveredCell = hoveredCell;
        lastSelectedUnit = selectedUnit;
        lastUnitGridPos = unitGridPos;

        if (hoveredCell == null || selectedUnit == null)
        {
            ClearPreview();
            lastPreviewedPath.Clear();
            return;
        }

        if (!hoveredCell.walkable || hoveredCell.Coordinates.Equals(unitGridPos))
        {
            ClearPreview();
            lastPreviewedPath.Clear();
            return;
        }

        List<HexCoordinates> path = previewPathfinding.FindPath(
            unitGridPos, hoveredCell.Coordinates);

        if (!previewPathfinding.HasPath() || path.Count <= 1)
        {
            ClearPreview();
            lastPreviewedPath.Clear();
            return;
        }

        int moveDistance = int.MaxValue;
        UnitActionPoints ap = selectedUnit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            moveDistance = ap.MoveDistance;
        }

        // —— Diff 更新：只修改新旧路径之间有差异的格子，避免全量材质重设 ——
        int commonLength = Mathf.Min(path.Count, lastPreviewedPath.Count);

        // 1. 逐格对比：找到第一个差异点
        int diffStart = 0;
        while (diffStart < commonLength)
        {
            if (!path[diffStart].Equals(lastPreviewedPath[diffStart]))
            {
                break;
            }

            // 同格但可达性变了（moveDistance 变化）也需要刷新
            bool wasReachable = (diffStart <= lastReachableIndex);
            bool isReachable = (diffStart <= moveDistance);
            if (wasReachable != isReachable)
            {
                break;
            }

            diffStart++;
        }

        // 2. 重置旧路径中从差异点开始的格子
        for (int i = diffStart; i < lastPreviewedPath.Count; i++)
        {
            HexCell cell = HexGridManager.Instance.GetCell(lastPreviewedPath[i]);
            if (cell == null)
            {
                continue;
            }

            RestoreCell(cell);
            coloredCells.Remove(cell);
        }

        // 3. 为旧路径中[0, diffStart)的格子更新可达性材质（如果 moveDistance 变了）
        for (int i = 0; i < diffStart; i++)
        {
            bool wasReachable = (i <= lastReachableIndex);
            bool isReachable = (i <= moveDistance);
            if (wasReachable != isReachable)
            {
                HexCell cell = HexGridManager.Instance.GetCell(path[i]);
                if (cell != null)
                {
                    ApplyPreviewMaterial(cell, isReachable);
                }
            }
        }

        // 4. 为新路径中从差异点开始的格子应用预览材质
        for (int i = diffStart; i < path.Count; i++)
        {
            HexCell cell = HexGridManager.Instance.GetCell(path[i]);
            if (cell == null)
            {
                continue;
            }

            bool inReach = (i <= moveDistance);
            ApplyPreviewMaterial(cell, inReach);
            coloredCells.Add(cell);
        }

        // 记录当前状态用于下次 diff
        lastPreviewedPath.Clear();
        lastPreviewedPath.AddRange(path);
        lastReachableIndex = moveDistance;
    }

    /// <summary>对单个格子应用寻路预览材质</summary>
    private void ApplyPreviewMaterial(HexCell _cell, bool _inReach)
    {
        Material mat = _inReach ? reachableMaterial : unreachableMaterial;
        if (mat == null)
        {
            return;
        }

        // 主网格：仅当材质不同时才设置（避免重复 sharedMaterial 赋值）
        MeshRenderer mainMR = _cell.CachedMeshRenderer;
        if (mainMR != null && mainMR.sharedMaterial != mat)
        {
            mainMR.SetPropertyBlock(emptyBlock);
            mainMR.sharedMaterial = mat;
        }

        // Outline：启用子对象 + 换预览材质
        _cell.SetOutlineVisible(true);
        MeshRenderer outlineMR = _cell.CachedOutlineRenderer;
        if (outlineMR != null && outlineMR.sharedMaterial != mat)
        {
            outlineMR.sharedMaterial = mat;
        }
    }

    /// <summary>恢复单个格子到原始材质</summary>
    private void RestoreCell(HexCell _cell)
    {
        // 恢复主网格材质
        MeshRenderer mainMR = _cell.CachedMeshRenderer;
        if (mainMR != null)
        {
            Material originalMat = _cell.walkable
                ? HexGridManager.Instance.walkableMaterial
                : HexGridManager.Instance.blockedMaterial;
            mainMR.sharedMaterial = originalMat;
            if (_cell.walkable)
            {
                _cell.ApplyVisualState();
            }
        }

        // 恢复 Outline 为默认白色并隐藏
        _cell.ResetOutlineMaterial();
        _cell.SetOutlineVisible(false);
    }

    /// <summary>Ground 层的 LayerMask 缓存（-1 = 未初始化），仅命中六边形格子 Collider</summary>
    private static int cachedGridLayerMask = -1;

    private HexCell GetCellUnderMouse()
    {
        if (HexGridManager.Instance == null)
        {
            return null;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            return null;
        }

        // 延迟初始化：仅包含 Ground 层，彻底排除 Unit / Default / 任何其他层
        // —— Unit 子物体无论在哪一层都不会拦截射线，同时射线交点保持正确的地形高度
        if (cachedGridLayerMask == -1)
        {
            cachedGridLayerMask = LayerMask.GetMask("Ground");
        }

        if (cachedGridLayerMask == 0)
        {
            return null;
        }

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);

        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue, cachedGridLayerMask))
        {
            return null;
        }

        return HexGridManager.Instance.GetCellAtWorldPosition(hit.point);
    }

    private void ClearPreview()
    {
        if (HexGridManager.Instance == null)
        {
            coloredCells.Clear();
            lastPreviewedPath.Clear();
            return;
        }

        for (int i = 0; i < coloredCells.Count; i++)
        {
            HexCell cell = coloredCells[i];
            if (cell == null)
            {
                continue;
            }

            RestoreCell(cell);
        }

        coloredCells.Clear();
        lastPreviewedPath.Clear();
        lastReachableIndex = 0;
    }

    private void ClearPreviewIfNeeded(HexCell _current)
    {
        if (_current != lastHoveredCell || lastHoveredCell != null)
        {
            ClearPreview();
            lastHoveredCell = _current;
        }
    }
}
