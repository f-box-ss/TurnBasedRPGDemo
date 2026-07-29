using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 六边形单元的视觉状态枚举。
/// </summary>
public enum HexCellVisualState
{
    Default,
    Hovered,
    Selected,
    Reachable,
    Attackable,
    PathHighlight,
    Blocked
}

/// <summary>
/// 六边形网格单元组件。
/// 挂载在每个生成的格子 GameObject 上。
///
/// 边框实现：每个格子有一个 "Outline" 子对象，
/// 使用独立生成的坡度适应环网格（12顶点 / 12三角形），
/// 内圈顶点跟随格子的周长地形高度，外圈沿径向向外延伸形成白色边框。
/// </summary>
[ExecuteAlways]
public class HexCell : MonoBehaviour
{
    #region 序列化数据

    [Header("坐标")]
    [SerializeField] private HexCoordinates _coordinates;
    public HexCoordinates Coordinates
    {
        get => _coordinates;
        set => _coordinates = value;
    }

    [SerializeField] public int cellId;

    [Header("地形数据")]
    [SerializeField] public Vector3 worldCenter;
    [SerializeField] public Vector3[] vertexWorldPositions = new Vector3[6];
    [SerializeField] public float[] heightSamples = new float[7];
    [SerializeField] public bool[] vertexHitFlags = new bool[6];
    [SerializeField] public float slopeAngle;

    [Header("通行属性")]
    [SerializeField] public bool walkable = true;
    [SerializeField] public bool slopeLimit;
    [SerializeField] public float moveCost = 1.0f;

    [Header("视觉状态")]
    [SerializeField] private HexCellVisualState _visualState = HexCellVisualState.Default;
    public HexCellVisualState VisualState
    {
        get => _visualState;
        set
        {
            if (_visualState != value)
            {
                _visualState = value;
                ApplyVisualState();
            }
        }
    }

    #endregion

    #region 运行时数据

    [System.NonSerialized]
    public List<HexCell> neighbors = new List<HexCell>();

    #endregion

    #region 组件缓存

    private MeshFilter _meshFilter;
    private MeshRenderer _meshRenderer;
    private MeshCollider _meshCollider;
    private MaterialPropertyBlock _propertyBlock;

    private Transform _outlineChild;
    private MeshFilter _outlineMeshFilter;
    private Mesh _outlineMesh; // 每个格子独立的坡度适应环网格
    private bool _outlineVisible = true;

    private static Material _sharedOutlineMaterial;

    /// <summary>边框宽度占六边形半径的比例</summary>
    private const float OutlineWidthRatio = 0.05f;
    /// <summary>边框最小宽度（世界单位）</summary>
    private const float MinOutlineWidth = 0.03f;
    /// <summary>边框 Y 轴微小偏移（防止与主网格深度冲突）</summary>
    private const float OutlineYOffset = 0.002f;

    public MeshFilter CachedMeshFilter
    {
        get
        {
            if (_meshFilter == null)
            {
                _meshFilter = GetComponent<MeshFilter>();
            }
            return _meshFilter;
        }
    }

    public MeshRenderer CachedMeshRenderer
    {
        get
        {
            if (_meshRenderer == null)
            {
                _meshRenderer = GetComponent<MeshRenderer>();
            }
            return _meshRenderer;
        }
    }

    public MeshCollider CachedMeshCollider
    {
        get
        {
            if (_meshCollider == null)
            {
                _meshCollider = GetComponent<MeshCollider>();
            }
            return _meshCollider;
        }
    }

    #endregion

    #region Unity 生命周期

    private void Awake() => EnsureComponents();
    private void OnEnable() => EnsureComponents();

    private void OnDestroy()
    {
        // 清理每个格子独立的坡度适应边框环网格
        if (_outlineMesh != null)
        {
            if (Application.isPlaying)
            {
                Destroy(_outlineMesh);
            }
            else
            {
                DestroyImmediate(_outlineMesh);
            }
            _outlineMesh = null;
        }
    }

    private void EnsureComponents()
    {
        if (_meshFilter == null)
        {
            _meshFilter = GetComponent<MeshFilter>();
        }
        if (_meshRenderer == null)
        {
            _meshRenderer = GetComponent<MeshRenderer>();
        }
        if (_meshCollider == null)
        {
            _meshCollider = GetComponent<MeshCollider>();
        }
    }

    #endregion

    #region 网格生成

    /// <summary>
    /// 从高度采样数据生成坡度适应网格，并创建白色边框子对象。
    /// </summary>
    public void GenerateMesh(float _hexSize)
    {
        if (heightSamples == null || heightSamples.Length != 7)
        {
            Mesh flatMesh = HexMeshGenerator.GenerateFlatMesh(_hexSize, $"Hex_{Coordinates}");
            CachedMeshFilter.sharedMesh = flatMesh;
            if (CachedMeshCollider != null)
            {
                CachedMeshCollider.sharedMesh = null;
                CachedMeshCollider.sharedMesh = flatMesh;
            }
            CreateOrUpdateOutline(_hexSize);
            ApplyVisualState();
            return;
        }

        Vector3 center = worldCenter;
        Vector3[] vertexPoints = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            vertexPoints[i] = new Vector3(
                center.x + Mathf.Cos(angle) * _hexSize,
                heightSamples[i + 1],
                center.z + Mathf.Sin(angle) * _hexSize
            );
        }
        vertexWorldPositions = vertexPoints;

        Mesh mesh = HexMeshGenerator.GenerateSlopeMesh(center, vertexPoints, _hexSize, $"Hex_{Coordinates}");
        CachedMeshFilter.sharedMesh = mesh;

        if (CachedMeshCollider != null)
        {
            CachedMeshCollider.sharedMesh = null;
            CachedMeshCollider.sharedMesh = mesh;
        }

        // 创建/更新白色边框子对象
        CreateOrUpdateOutline(_hexSize);

        ApplyVisualState();
    }

    public void RefreshMesh(float _hexSize)
    {
        if (heightSamples == null || heightSamples.Length != 7)
        {
            return;
        }

        Vector3 center = worldCenter;
        Vector3[] vertexPoints = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            vertexPoints[i] = new Vector3(
                center.x + Mathf.Cos(angle) * _hexSize,
                heightSamples[i + 1],
                center.z + Mathf.Sin(angle) * _hexSize
            );
        }
        vertexWorldPositions = vertexPoints;

        Mesh mesh = CachedMeshFilter.sharedMesh;
        if (mesh != null)
        {
            HexMeshGenerator.UpdateMeshVertices(mesh, center, vertexPoints);
            if (CachedMeshCollider != null)
            {
                CachedMeshCollider.sharedMesh = null;
                CachedMeshCollider.sharedMesh = mesh;
            }
        }
        else
        {
            GenerateMesh(_hexSize);
        }

        CreateOrUpdateOutline(_hexSize);
    }

    #endregion

    #region 白色边框（Outline 子对象）

    /// <summary>
    /// 创建或更新 "Outline" 子对象。
    ///
    /// 为每个格子生成独立的坡度适应环网格（12顶点 + 12三角形）。
    /// 内圈顶点跟随格子的周长顶点高度（贴合地形），外圈顶点沿径向向外延伸。
    /// 这样边框环会跟随地形坡度，不会悬空或埋入地下。
    ///
    /// Y 轴微小正偏移（OutlineYOffset）使边框略高于主网格，防止深度冲突。
    /// </summary>
    private void CreateOrUpdateOutline(float _hexSize)
    {
        float outlineWidth = Mathf.Max(_hexSize * OutlineWidthRatio, MinOutlineWidth);

        // 计算6个顶点的世界位置（用于环网格生成）
        Vector3[] vertexWorldPos = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            float h = (heightSamples != null && heightSamples.Length == 7)
                ? heightSamples[i + 1]
                : worldCenter.y;
            vertexWorldPos[i] = new Vector3(
                worldCenter.x + Mathf.Cos(angle) * _hexSize,
                h,
                worldCenter.z + Mathf.Sin(angle) * _hexSize
            );
        }

        // 查找已有 Outline 子对象
        if (_outlineChild == null)
        {
            Transform existing = transform.Find("Outline");
            if (existing != null)
            {
                _outlineChild = existing;
                _outlineMeshFilter = existing.GetComponent<MeshFilter>();
            }
        }

        if (_outlineChild == null)
        {
            GameObject go = new GameObject("Outline");
            go.transform.SetParent(transform);
            go.transform.localPosition = new Vector3(0f, OutlineYOffset, 0f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            _outlineMeshFilter = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GetSharedOutlineMaterial();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            _outlineChild = go.transform;
        }
        else
        {
            // 确保已有 outline 的配置正确
            _outlineChild.localPosition = new Vector3(0f, OutlineYOffset, 0f);
            _outlineChild.localRotation = Quaternion.identity;
            _outlineChild.localScale = Vector3.one;
        }

        // 销毁旧网格，生成新的坡度适应环网格（传入 vertexHitFlags 隐藏悬空边）
        if (_outlineMesh != null)
        {
            if (Application.isPlaying)
            {
                Destroy(_outlineMesh);
            }
            else
            {
                DestroyImmediate(_outlineMesh);
            }
        }

        _outlineMesh = HexMeshGenerator.GenerateOutlineRingMesh(
            worldCenter, vertexWorldPos, _hexSize, outlineWidth,
            vertexHitFlags, // 只有端点命中地形的边才会生成三角形
            $"OutlineRing_{Coordinates.q}_{Coordinates.r}");

        if (_outlineMeshFilter != null)
        {
            _outlineMeshFilter.sharedMesh = _outlineMesh;
        }

        // 如果没有有效边（所有顶点都悬空），自动隐藏边框
        bool hasAnyEdge = _outlineMesh.triangles.Length > 0;
        _outlineChild.gameObject.SetActive(_outlineVisible && hasAnyEdge);
    }

    /// <summary>获取所有格子共享的白色边框材质</summary>
    private static Material GetSharedOutlineMaterial()
    {
        if (_sharedOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Color");
            if (shader == null)
            {
                Debug.LogError("HexCell: No Unlit shader found. Outline will not render.");
                return null;
            }
            _sharedOutlineMaterial = new Material(shader);
            _sharedOutlineMaterial.name = "HexOutline";
            _sharedOutlineMaterial.color = Color.white;
        }
        return _sharedOutlineMaterial;
    }

    /// <summary>设置边框子对象的可见性</summary>
    public void SetOutlineVisible(bool _visible)
    {
        _outlineVisible = _visible;

        if (_outlineChild == null)
        {
            Transform existing = transform.Find("Outline");
            if (existing != null)
            {
                _outlineChild = existing;
                _outlineMeshFilter = existing.GetComponent<MeshFilter>();
            }
        }

        if (_outlineChild != null)
        {
            if (_outlineMesh == null && _outlineMeshFilter != null)
            {
                _outlineMesh = _outlineMeshFilter.sharedMesh;
            }

            bool hasAnyEdge = _outlineMesh != null && _outlineMesh.triangles.Length > 0;
            _outlineChild.gameObject.SetActive(_visible && hasAnyEdge);

            MeshRenderer outlineMR = CachedOutlineRenderer;
            if (outlineMR != null)
            {
                outlineMR.enabled = _visible;
            }
        }
    }

    #endregion

    #region 高亮材质

    /// <summary>吟唱范围紫色边框材质（静态共享）</summary>
    private static Material purpleOutlineMaterial;

    /// <summary>吟唱范围内有敌人的红色边框材质（静态共享）</summary>
    private static Material redOutlineMaterial;

    /// <summary>吟唱范围内有友方的绿色边框材质（静态共享，Buff/治疗类技能）</summary>
    private static Material greenOutlineMaterial;

    /// <summary>弹体范围伤害预览黄色边框材质（静态共享）</summary>
    private static Material yellowOutlineMaterial;

    /// <summary>缓存 Outline 子对象上的 MeshRenderer</summary>
    public MeshRenderer CachedOutlineRenderer
    {
        get
        {
            if (_outlineChild == null)
            {
                Transform existing = transform.Find("Outline");
                if (existing != null)
                {
                    _outlineChild = existing;
                    _outlineMeshFilter = existing.GetComponent<MeshFilter>();
                }
            }
            if (_outlineChild != null)
            {
                return _outlineChild.GetComponent<MeshRenderer>();
            }
            return null;
        }
    }

    /// <summary>获取紫色高亮材质（吟唱范围），懒加载</summary>
    public static Material GetPurpleOutlineMaterial()
    {
        if (purpleOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                purpleOutlineMaterial = new Material(shader);
                purpleOutlineMaterial.name = "HexOutlinePurple";
                purpleOutlineMaterial.color = new Color(0.55f, 0.3f, 0.85f, 1f);
            }
        }
        return purpleOutlineMaterial;
    }

    /// <summary>获取绿色高亮材质（吟唱范围内有友方单位，Buff/治疗类技能），懒加载</summary>
    public static Material GetGreenOutlineMaterial()
    {
        if (greenOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                greenOutlineMaterial = new Material(shader);
                greenOutlineMaterial.name = "HexOutlineGreen";
                greenOutlineMaterial.color = new Color(0.2f, 0.85f, 0.3f, 1f);
            }
        }
        return greenOutlineMaterial;
    }

    /// <summary>获取黄色高亮材质（弹体范围伤害预览），懒加载</summary>
    public static Material GetYellowOutlineMaterial()
    {
        if (yellowOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                yellowOutlineMaterial = new Material(shader);
                yellowOutlineMaterial.name = "HexOutlineYellow";
                yellowOutlineMaterial.color = new Color(0.95f, 0.85f, 0.15f, 1f);
            }
        }
        return yellowOutlineMaterial;
    }

    /// <summary>获取红色高亮材质（吟唱范围内有敌人），懒加载</summary>
    public static Material GetRedOutlineMaterial()
    {
        if (redOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                redOutlineMaterial = new Material(shader);
                redOutlineMaterial.name = "HexOutlineRed";
                redOutlineMaterial.color = new Color(0.9f, 0.2f, 0.2f, 1f);
            }
        }
        return redOutlineMaterial;
    }

    /// <summary>
    /// 将 Outline 子对象的材质替换为指定材质。
    /// 用于吟唱范围高亮等临时视觉效果。
    /// </summary>
    public void SetOutlineMaterial(Material _mat)
    {
        MeshRenderer mr = CachedOutlineRenderer;
        if (mr != null && _mat != null)
        {
            mr.sharedMaterial = _mat;
        }
    }

    /// <summary>
    /// 将 Outline 子对象的材质还原为默认白色边框材质。
    /// </summary>
    public void ResetOutlineMaterial()
    {
        MeshRenderer mr = CachedOutlineRenderer;
        if (mr != null)
        {
            mr.sharedMaterial = GetSharedOutlineMaterial();
        }
    }

    #endregion

    #region 视觉状态

    public void ApplyVisualState()
    {
        if (CachedMeshRenderer == null)
        {
            return;
        }

        if (_propertyBlock == null)
        {
            _propertyBlock = new MaterialPropertyBlock();
        }

        CachedMeshRenderer.GetPropertyBlock(_propertyBlock);

        Color color;
        if (!walkable || slopeLimit)
        {
            color = new Color(0.35f, 0.35f, 0.35f, 1f);
        }
        else switch (_visualState)
        {
            case HexCellVisualState.Hovered:       color = new Color(1f, 1f, 0.6f); break;
            case HexCellVisualState.Selected:      color = new Color(0.4f, 1f, 0.4f); break;
            case HexCellVisualState.Reachable:     color = new Color(0.5f, 0.7f, 1f); break;
            case HexCellVisualState.Attackable:    color = new Color(1f, 0.5f, 0.5f); break;
            case HexCellVisualState.PathHighlight: color = new Color(0.3f, 1f, 1f); break;
            case HexCellVisualState.Blocked:       color = new Color(0.5f, 0.2f, 0.2f); break;
            default:                               color = Color.white; break;
        }

        string colorProp = CachedMeshRenderer.sharedMaterial != null &&
                           CachedMeshRenderer.sharedMaterial.HasProperty("_BaseColor")
            ? "_BaseColor" : "_Color";
        _propertyBlock.SetColor(colorProp, color);
        CachedMeshRenderer.SetPropertyBlock(_propertyBlock);
    }

    #endregion

    #region 邻居查询

    public bool HasNeighbor(int _directionIndex)
    {
        _directionIndex = ((_directionIndex % 6) + 6) % 6;
        return _directionIndex < neighbors.Count && neighbors[_directionIndex] != null;
    }

    public HexCell GetNeighbor(int _directionIndex)
    {
        _directionIndex = ((_directionIndex % 6) + 6) % 6;
        if (_directionIndex < neighbors.Count)
        {
            return neighbors[_directionIndex];
        }
        return null;
    }

    #endregion

    #region 调试

    private void OnDrawGizmosSelected()
    {
        if (!walkable)
        {
            Gizmos.color = new Color(1f, 0f, 0f, 0.3f);
            Gizmos.DrawCube(worldCenter, new Vector3(0.5f, 0.1f, 0.5f));
        }
    }

    #endregion
}
