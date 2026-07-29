using System.Collections;
using UnityEngine;

/// <summary>
/// Buff 视觉特效组件（挂载在 VFX Prefab 上）。
///
/// 功能：
/// 1. 生成后从 Scale 0 缩放到目标大小（targetScale）
/// 2. 挂载为 Unit 子级，自动跟随单位移动
/// 3. 监听父级 BuffManager 的 OnBuffRemoved 事件，指定 Buff 被移除时自毁
/// 4. 超时兜底：若因配置错误等原因永远收不到移除事件，maxLifetime 秒后自毁
///
/// 使用方式：将 VFX Prefab 挂上本组件，设置 buffType 与 targetScale，
/// 在技能中 Instantiate 为目标 Unit 的子级即可。
/// </summary>
public class BuffVFX : MonoBehaviour
{
    [Header("Buff 绑定")]
    [Tooltip("监听哪个 Buff 类型的移除事件")]
    [SerializeField] private BuffType buffType;

    [Header("缩放动画")]
    [Tooltip("缩放到目标大小所需时间（秒）")]
    [SerializeField] private float scaleUpDuration = 0.3f;

    [Tooltip("目标 Scale（均匀缩放）")]
    [SerializeField] private float targetScale = 0.3f;

    [Header("超时保护")]
    [Tooltip("最大存活时间（秒），防止因配置错误导致 VFX 永不销毁。设为 0 则根据 BuffType 自动计算。")]
    [SerializeField] private float maxLifetime = 0f;

    /// <summary>缩放协程引用</summary>
    private Coroutine scaleCoroutine;

    /// <summary>超时自毁协程引用</summary>
    private Coroutine timeoutCoroutine;

    /// <summary>是否已进入销毁流程（防止重复销毁）</summary>
    private bool isDestroying;

    /// <summary>缓存的 BuffManager 引用（OnDestroy 时 GetComponentInParent 可能已失效）</summary>
    private BuffManager cachedBuffManager;

    /// <summary>缓存的超时时间（用于模式切换时重启超时保护）</summary>
    private float cachedTimeoutLifetime;

    /// <summary>超时协程已消耗的时间（用于模式切换时恢复剩余时间）</summary>
    private float timeoutElapsed;

#if UNITY_EDITOR
    private void OnValidate()
    {
        // Editor 中提醒：buffType 必须配置
        if (buffType == (BuffType)(-1) || System.Enum.IsDefined(typeof(BuffType), buffType) == false)
        {
            Debug.LogWarning($"[BuffVFX] {name}: BuffType 未配置，VFX 将永远不会被 Buff 移除事件触发销毁。", this);
        }
    }
#endif

    private void Start()
    {
        // 强制从 0 开始（无论 Prefab 默认 Scale 是多少）
        transform.localScale = Vector3.zero;

        // 查找父级 BuffManager 并缓存
        cachedBuffManager = GetComponentInParent<BuffManager>();
        if (cachedBuffManager != null)
        {
            cachedBuffManager.OnBuffRemoved += OnBuffRemoved;
        }
        else
        {
            Debug.LogWarning($"[BuffVFX] {name}: 父级未找到 BuffManager 组件，VFX 将依赖超时自毁（{maxLifetime}s）或永不销毁。", this);
        }

        // 启动入场动画
        scaleCoroutine = StartCoroutine(ScaleUpRoutine());

        // 启动超时保护
        StartTimeoutProtection();

        // 订阅模式切换：切回合制时取消超时（Buff 生命周期由回合精确管理），
        // 切回即时制时重启超时兜底。防止即时制施加 Buff 后进入战斗，
        // 超时协程在回合制下继续倒数导致 VFX 提前销毁。
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnGameModeChanged;
        }
    }

    /// <summary>
    /// 计算并启动超时保护。
    ///
    /// 若 maxLifetime 由 Inspector 手动指定（> 0）则直接用；
    /// 若为 0，则根据 BuffType 的 maxDuration 自动计算：
    ///   maxLifetime = GetMaxDuration(buffType) × 10（游戏秒 → 真实秒，含充足裕度）
    /// 永久 Buff（maxDuration = 0）则跳过超时保护。
    /// </summary>
    private void StartTimeoutProtection()
    {
        float lifetime = maxLifetime;

        if (lifetime <= 0f)
        {
            float maxDuration = BuffEffects.GetMaxDuration(buffType);
            if (maxDuration > 0f)
            {
                lifetime = maxDuration * 10f;
                if (lifetime < 60f)
                {
                    lifetime = 60f;
                }
            }
        }

        cachedTimeoutLifetime = lifetime;

        if (lifetime > 0f)
        {
            timeoutElapsed = 0f;
            timeoutCoroutine = StartCoroutine(TimeoutRoutine(lifetime));
        }
    }

    /// <summary>
    /// 游戏模式切换回调。
    /// 切到回合制：取消超时协程（Buff 生命周期由回合精确管理，不需要超时兜底）。
    /// 切回即时制：用剩余时间重启超时协程。
    /// 解决即时制施加 Buff 后进入战斗 → 超时协程继续倒数 → VFX 提前销毁的问题。
    /// </summary>
    private void OnGameModeChanged(GameMode _oldMode, GameMode _newMode)
    {
        if (isDestroying)
        {
            return;
        }

        if (_newMode == GameMode.TurnBased)
        {
            // 切到回合制：取消超时，记录已消耗时间
            if (timeoutCoroutine != null)
            {
                StopCoroutine(timeoutCoroutine);
                timeoutCoroutine = null;
            }
        }
        else if (_newMode == GameMode.RealTime && cachedTimeoutLifetime > 0f)
        {
            // 切回即时制：用剩余时间重启超时
            float remaining = cachedTimeoutLifetime - timeoutElapsed;
            if (remaining > 1f) // 至少 1 秒余量
            {
                timeoutCoroutine = StartCoroutine(TimeoutRoutine(remaining));
            }
        }
    }

    /// <summary>
    /// 缩放协程：从 0 平滑缩放到 targetScale，用时 scaleUpDuration 秒。
    /// </summary>
    private IEnumerator ScaleUpRoutine()
    {
        float elapsed = 0f;
        while (elapsed < scaleUpDuration)
        {
            // 销毁过程中跳过动画
            if (isDestroying)
            {
                yield break;
            }

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / scaleUpDuration);
            float smoothT = t * t * (3f - 2f * t);
            transform.localScale = Vector3.one * Mathf.Lerp(0f, targetScale, smoothT);
            yield return null;
        }

        if (!isDestroying)
        {
            transform.localScale = Vector3.one * targetScale;
        }

        scaleCoroutine = null;
    }

    /// <summary>
    /// 超时自毁协程：_lifetime 秒后强制销毁。
    /// 仅在 BuffManager 未找到或 OnBuffRemoved 一直未触发时兜底。
    /// 每帧累加已消耗时间，供模式切换时计算剩余时间。
    /// </summary>
    private IEnumerator TimeoutRoutine(float _lifetime)
    {
        float elapsed = 0f;
        while (elapsed < _lifetime)
        {
            if (isDestroying)
            {
                yield break;
            }

            elapsed += Time.deltaTime;
            timeoutElapsed += Time.deltaTime;
            yield return null;
        }

        if (!isDestroying)
        {
            Debug.LogWarning($"[BuffVFX] {name}: 超时 {_lifetime:F0}s 未收到 Buff 移除事件，强制自毁。请检查 buffType ({buffType}) 配置是否与施加的 Buff 一致。", this);
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// BuffManager 移除 Buff 时回调。
    /// 若移除的 Buff 类型匹配，立即销毁自身。
    /// 提前设置 isDestroying 防止超时协程在 Destroy（帧末）与
    /// OnDestroy 回调之间也触发销毁/警告。
    /// </summary>
    private void OnBuffRemoved(BuffType _type)
    {
        if (isDestroying)
        {
            return;
        }

        if (_type == buffType)
        {
            isDestroying = true;
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        isDestroying = true;

        // 停止协程
        if (scaleCoroutine != null)
        {
            StopCoroutine(scaleCoroutine);
            scaleCoroutine = null;
        }

        if (timeoutCoroutine != null)
        {
            StopCoroutine(timeoutCoroutine);
            timeoutCoroutine = null;
        }

        // 取消事件订阅
        if (cachedBuffManager != null)
        {
            cachedBuffManager.OnBuffRemoved -= OnBuffRemoved;
            cachedBuffManager = null;
        }

        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnGameModeChanged;
        }
    }
}
