using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 相机视野遮挡处理器。
/// 从相机位置向地面投射球形射线，检测位于相机与地面之间的遮挡物（如建筑），
/// 自动将其材质切换为半透明模式并淡出，在遮挡物不再阻挡视野后还原。
/// 与 CameraController 挂载在同一相机上配合使用。
/// </summary>
[RequireComponent(typeof(Camera))]
public class CameraOcclusionHandler : MonoBehaviour
{
    #region 序列化字段

    [Header("检测设置")]
    [Tooltip("哪些层的物体会遮挡相机视野（例如 Building 层）")]
    [SerializeField]
    private LayerMask occlusionLayer;

    [Tooltip("球形检测半径（增大可在更广范围内捕获遮挡物）")]
    [SerializeField]
    private float checkRadius = 0.5f;

    [Tooltip("地面所在的层，射线打到该层后停止检测")]
    [SerializeField]
    private LayerMask groundLayer;

    [Header("透明效果")]
    [Tooltip("被遮挡时的目标透明度（0 = 完全透明，1 = 完全不透明）")]
    [Range(0f, 1f)]
    [SerializeField]
    private float targetAlpha = 0.25f;

    [Tooltip("透明度渐变速度（值越大淡入淡出越快）")]
    [SerializeField]
    private float fadeSpeed = 8f;

    #endregion

    #region 内部状态

    /// <summary>当前处于淡出/透明状态的渲染器及其材质信息</summary>
    private readonly Dictionary<Renderer, FadeState> _fadeStates = new Dictionary<Renderer, FadeState>();

    /// <summary>本帧正在遮挡相机的渲染器集合（用于区分需要恢复的）</summary>
    private readonly HashSet<Renderer> _currentOccluding = new HashSet<Renderer>();

    /// <summary>已销毁渲染器的临时列表（避免在遍历时修改字典）</summary>
    private readonly List<Renderer> _destroyedRenderers = new List<Renderer>();

    /// <summary>地面距离缓存，避免同一帧内多次计算</summary>
    private float _cachedGroundDistance;

    /// <summary>地面检测射线方向（固定向下）</summary>
    private static readonly Vector3 RayDirection = Vector3.down;

    #endregion

    #region Unity 生命周期

    private void Update()
    {
        DetectOcclusion();
        UpdateFading();
    }

    private void OnDisable()
    {
        // 组件被禁用时，强制还原所有正在淡出的渲染器
        RestoreAllRenderers();
    }

    private void OnDestroy()
    {
        RestoreAllRenderers();
    }

    #endregion

    #region 遮挡检测

    /// <summary>
    /// 从相机位置向下投射球形射线，收集所有处于相机与地面之间的遮挡物渲染器。
    /// </summary>
    private void DetectOcclusion()
    {
        _currentOccluding.Clear();

        Vector3 origin = transform.position;

        // 计算从相机到地面的距离
        _cachedGroundDistance = GetGroundDistance(origin);

        if (occlusionLayer.value == 0)
        {
            return;
        }

        // 球形投射检测所有遮挡层物体
        RaycastHit[] hits = Physics.SphereCastAll(
            origin, checkRadius, RayDirection,
            _cachedGroundDistance, occlusionLayer, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits.Length; i++)
        {
            // 仅处理距离小于地面距离的命中（在相机与地面之间）
            if (hits[i].distance >= _cachedGroundDistance)
            {
                continue;
            }

            Renderer renderer = hits[i].collider.GetComponentInParent<Renderer>();
            if (renderer == null)
            {
                continue;
            }

            _currentOccluding.Add(renderer);

            // 新检测到的遮挡渲染器：初始化淡出状态
            if (!_fadeStates.ContainsKey(renderer))
            {
                StartFade(renderer);
            }
        }
    }

    /// <summary>
    /// 获取从指定位置向下到地面的距离。
    /// 使用地面层做射线检测，未命中时返回一个较大的默认值。
    /// </summary>
    private float GetGroundDistance(Vector3 origin)
    {
        if (groundLayer.value != 0)
        {
            if (Physics.Raycast(origin, RayDirection, out RaycastHit hit,
                    float.MaxValue, groundLayer, QueryTriggerInteraction.Ignore))
            {
                return hit.distance;
            }
        }

        // 未设置地面层或未命中：使用相机高度作为默认检测距离
        return origin.y;
    }

    #endregion

    #region 透明度管理

    /// <summary>
    /// 每帧更新所有被追踪渲染器的透明度。
    /// 当前正在遮挡的渲染器向 targetAlpha 淡出，
    /// 不再遮挡的渲染器向 1.0 淡入，完全还原后从字典中移除。
    /// </summary>
    private void UpdateFading()
    {
        _destroyedRenderers.Clear();

        foreach (KeyValuePair<Renderer, FadeState> kvp in _fadeStates)
        {
            Renderer renderer = kvp.Key;

            // 渲染器可能已在外部被销毁
            if (renderer == null)
            {
                _destroyedRenderers.Add(kvp.Key);
                continue;
            }

            FadeState state = kvp.Value;
            bool isOccluding = _currentOccluding.Contains(renderer);

            // 后备方案（无有效材质，直接禁用）：不做透明度过渡，
            // 遮挡时保持禁用，不再遮挡时重新启用并移除追踪。
            if (state.disabledFallback)
            {
                if (!isOccluding)
                {
                    RestoreRenderer(renderer, state);
                    _destroyedRenderers.Add(renderer);
                }
                continue;
            }

            float desiredAlpha = isOccluding ? targetAlpha : 1f;

            // 平滑过渡当前透明度到目标透明度
            state.currentAlpha = Mathf.MoveTowards(
                state.currentAlpha, desiredAlpha, fadeSpeed * Time.deltaTime);

            ApplyAlpha(renderer, state);

            // 已完全还原且不再遮挡 → 恢复原始材质并从字典中移除
            if (!isOccluding && state.currentAlpha >= 0.99f)
            {
                RestoreRenderer(renderer, state);
                _destroyedRenderers.Add(renderer);
            }
        }

        // 清理已还原或已销毁的渲染器
        for (int i = 0; i < _destroyedRenderers.Count; i++)
        {
            _fadeStates.Remove(_destroyedRenderers[i]);
        }
    }

    /// <summary>
    /// 开始对指定渲染器执行淡出。
    /// 为每个材质创建实例并切换为透明渲染模式，保留原始材质用于后续还原。
    /// </summary>
    private void StartFade(Renderer renderer)
    {
        Material[] sharedMaterials = renderer.sharedMaterials;
        Material[] fadeMaterials = new Material[sharedMaterials.Length];

        for (int i = 0; i < sharedMaterials.Length; i++)
        {
            Material original = sharedMaterials[i];
            if (original == null)
            {
                fadeMaterials[i] = null;
                continue;
            }

            // 创建材质实例以避免修改共享材质资源
            Material instance = new Material(original);
            fadeMaterials[i] = instance;

            // 切换到 URP 透明渲染模式
            SetupMaterialForTransparent(instance);
        }

        // 仅当至少有 1 个有效材质实例时才替换
        bool hasValidMaterial = false;
        for (int i = 0; i < fadeMaterials.Length; i++)
        {
            if (fadeMaterials[i] != null)
            {
                hasValidMaterial = true;
                break;
            }
        }

        if (!hasValidMaterial)
        {
            // 无可处理的材质：直接禁用渲染器作为后备方案。
            // 关键：仍需登记 FadeState（标记 disabledFallback），否则 UpdateFading 不会追踪它，
            // 该渲染器在不再遮挡后将永远无法重新启用（一直隐身）。
            renderer.enabled = false;

            FadeState fallbackState = new FadeState
            {
                originalMaterials = sharedMaterials,
                fadeMaterials = null,
                currentAlpha = 0f,
                disabledFallback = true,
            };
            _fadeStates[renderer] = fallbackState;
            return;
        }

        renderer.materials = fadeMaterials;

        FadeState state = new FadeState
        {
            originalMaterials = sharedMaterials,
            fadeMaterials = fadeMaterials,
            currentAlpha = 1f,
        };

        _fadeStates[renderer] = state;
    }

    /// <summary>
    /// 将 URP 材质设置为透明渲染模式。
    /// 设置表面类型、混合模式、深度写入等属性以支持 Alpha 混合。
    /// </summary>
    /// <param name="material">需要设置的材质实例</param>
    private static void SetupMaterialForTransparent(Material material)
    {
        // 将表面类型从"不透明"切换为"透明"
        material.SetFloat("_Surface", 1f);

        // 设置 Alpha 混合模式
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);

        // 关闭深度写入（透明物体不应写入深度缓冲区）
        material.SetFloat("_ZWrite", 0f);

        // 关闭 Alpha 裁剪
        material.SetFloat("_AlphaClip", 0f);

        // 启用透明表面类型关键字，关闭 Alpha 测试关键字
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");

        // 设置 Shader 的渲染标签和渲染队列
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    /// <summary>
    /// 将透明度应用到渲染器的所有材质上。
    /// </summary>
    private static void ApplyAlpha(Renderer renderer, FadeState state)
    {
        float alpha = state.currentAlpha;

        for (int i = 0; i < state.fadeMaterials.Length; i++)
        {
            Material mat = state.fadeMaterials[i];
            if (mat == null)
            {
                continue;
            }

            Color baseColor = mat.GetColor("_BaseColor");
            baseColor.a = alpha;
            mat.SetColor("_BaseColor", baseColor);
        }
    }

    /// <summary>
    /// 还原单个渲染器的原始材质。
    /// 将 sharedMaterials 替换回去并销毁临时创建的透明材质实例。
    /// </summary>
    private static void RestoreRenderer(Renderer renderer, FadeState state)
    {
        if (renderer == null)
        {
            return;
        }

        // 如果之前禁用了渲染器（后备方案），重新启用即可，无材质需还原
        if (state.disabledFallback)
        {
            renderer.enabled = true;
            return;
        }

        // 还原原始材质
        renderer.sharedMaterials = state.originalMaterials;

        // 销毁临时材质实例
        if (state.fadeMaterials != null)
        {
            for (int i = 0; i < state.fadeMaterials.Length; i++)
            {
                if (state.fadeMaterials[i] != null)
                {
                    Destroy(state.fadeMaterials[i]);
                }
            }
        }
    }

    /// <summary>
    /// 强制还原所有正在淡出的渲染器。
    /// 在组件禁用或销毁时调用，防止材质泄漏和视觉残留。
    /// </summary>
    private void RestoreAllRenderers()
    {
        foreach (KeyValuePair<Renderer, FadeState> kvp in _fadeStates)
        {
            if (kvp.Key != null)
            {
                RestoreRenderer(kvp.Key, kvp.Value);
            }
        }
        _fadeStates.Clear();
        _currentOccluding.Clear();
    }

    #endregion

    #region 内部类型

    /// <summary>
    /// 单个渲染器的淡入淡出状态。
    /// </summary>
    private class FadeState
    {
        /// <summary>原始共享材质（用于还原）</summary>
        public Material[] originalMaterials;

        /// <summary>用于淡入淡出的临时材质实例</summary>
        public Material[] fadeMaterials;

        /// <summary>当前透明度（1 = 完全不透明，0 = 完全透明）</summary>
        public float currentAlpha;

        /// <summary>是否为"无有效材质→直接禁用渲染器"的后备方案（还原时只需重新启用）</summary>
        public bool disabledFallback;
    }

    #endregion
}
