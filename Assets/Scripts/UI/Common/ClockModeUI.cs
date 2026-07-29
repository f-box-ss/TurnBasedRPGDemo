using UnityEngine;

/// <summary>
/// 模式切换时钟 UI 组件。
/// 挂载在 ClockUI GameObject 上，子级 SwitchModeButton 点击功能保持不变。
///
/// 行为：
/// - 即时制：ClockUI 持续旋转（Z 轴递减，仿时钟转动），子级 Button 逆旋转保持不转
/// - 回合制：ClockUI 沿原方向快速旋转到 0°/360° 后静止，子级 Button 逆旋转保持不转
/// </summary>
public class ClockModeUI : MonoBehaviour
{
    [Header("子级按钮")]
    [Tooltip("SwitchModeButton（ClockUI 的直接子级），每帧逆旋转以保持不随父级转动")]
    [SerializeField] private Transform switchModeButton;

    [Header("旋转参数")]
    [Tooltip("即时制下每秒旋转角度（负值 = 逆时针）")]
    [SerializeField] private float rotationSpeed = -60f;

    [Tooltip("切换到回合制时，快速归位旋转速度（角度/秒）")]
    [SerializeField] private float snapSpeed = 900f;

    [Tooltip("归位判定的角度容差")]
    [SerializeField] private float snapThreshold = 0.5f;

    private GameMode currentMode;
    private bool isSnapping;
    private float accumulatedAngle;

    // ──── 生命周期 ────

    private void Start()
    {
        if (GameModeManager.Instance != null)
        {
            currentMode = GameModeManager.Instance.CurrentMode;
            GameModeManager.Instance.OnModeChanged += OnModeChanged;
        }
    }

    private void OnDestroy()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged;
        }
    }

    private void Update()
    {
        if (currentMode == GameMode.RealTime)
        {
            // 即时制：持续旋转（Z 轴递减）
            float deltaAngle = rotationSpeed * Time.deltaTime;
            transform.localRotation *= Quaternion.Euler(0f, 0f, deltaAngle);
            accumulatedAngle += deltaAngle;
            isSnapping = false;
        }
        else if (isSnapping)
        {
            // 回合制：快速旋转到最近的 0°/360° 位置（沿原负方向）
            SnapTowardTarget();
        }

        // 子级 Button 逆旋转：抵消父级旋转，保持世界空间内不转动
        if (switchModeButton != null)
        {
            switchModeButton.localRotation = Quaternion.Inverse(transform.localRotation);
        }
    }

    // ──── 回合制归位 ────

    /// <summary>
    /// 沿累积旋转方向，快速旋转到下一个 360° 整数倍位置后停止。
    /// 例如 accumulatedAngle = -47° → 目标 -360°，需再转 -313°。
    /// </summary>
    private void SnapTowardTarget()
    {
        // 目标：accumulatedAngle 之下的最近一个 360° 整数倍
        float targetAngle = Mathf.Floor(accumulatedAngle / 360f) * 360f;
        float remaining = targetAngle - accumulatedAngle; // ≤ 0

        if (Mathf.Abs(remaining) < snapThreshold)
        {
            // 到达目标：精确定位并停止
            accumulatedAngle = targetAngle;
            transform.localRotation = Quaternion.Euler(0f, 0f, targetAngle);
            isSnapping = false;
            return;
        }

        // 沿负方向移动（不超调）
        float step = -snapSpeed * Time.deltaTime; // < 0
        float moveAmount = Mathf.Max(step, remaining); // 两者都是负数，取较大值（更接近 0）
        accumulatedAngle += moveAmount;
        transform.localRotation = Quaternion.Euler(0f, 0f, accumulatedAngle);
    }

    // ──── 模式切换 ────

    private void OnModeChanged(GameMode _oldMode, GameMode _newMode)
    {
        currentMode = _newMode;

        if (_newMode == GameMode.TurnBased)
        {
            isSnapping = true;
        }
        // 切回即时制：立即恢复旋转（Update 中自动处理）
    }
}
