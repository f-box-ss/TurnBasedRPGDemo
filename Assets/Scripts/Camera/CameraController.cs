using System;
using System.Collections;
using UnityEngine;
using Cinemachine;
public class CameraController : MonoBehaviour
{
    private const float MIN_FOLLOW_Y_OFFSET = 0f;
    private const float MAX_FOLLOW_Y_OFFSET = 15f;

    public static CameraController Instance { get; private set; }

    [Header("旋转")]
    [SerializeField]
    private float rotationSpeed = 90f; // 固定旋转速度（度/秒）

    [SerializeField] private CinemachineVirtualCamera cinemachineVirtualCamera;

    private CinemachineTransposer cinemachineTransposer;
    private Vector3 targetFollowOffset;

    /// <summary>初始 Z/Y 比值，缩放时保持俯角不变</summary>
    private float zToYRatio;

    private float targetVerticalFOV;

    /// <summary>独立追踪的 Y 轴旋转角度，避免 Transform.Rotate 在 90°/ -90°
    /// 因 Euler 角表示翻转导致的旋转停滞（阻尼假象）</summary>
    private float _rotationY;

    /// <summary>缩放开关：面板打开时禁用滚轮缩放，关闭后恢复</summary>
    public bool zoomEnabled = true;

    [Header("角色跟随")]
    [Tooltip("相机跟随的目标（通常为当前选中/行动的单位）。XZ + Y 全轴跟随，WASD 按下时自动解除。")]
    [SerializeField] private Transform followTarget;

    [Tooltip("Y 轴跟随速度（值越大跟得越紧）")]
    [SerializeField] private float yFollowSpeed = 5f;

    [Tooltip("XZ 轴跟随速度（值越大跟得越紧）")]
    [SerializeField] private float xzFollowSpeed = 5f;

    [Tooltip("跟随偏移量：摄像机沿视线反方向后退的距离（正值 = 角色在屏幕中偏上方），等价于按下 S 键")]
    [SerializeField] private float followBackOffset = 3f;

    /// <summary>设置跟随目标。传 null 则停止跟随。</summary>
    public void SetFollowTarget(Transform _target)
    {
        followTarget = _target;
    }

    private void Awake()
    {
        // 重复实例守卫：与 UnitManager / UnitSelectedSystem 等单例保持一致，
        // 避免第二个 CameraController 静默覆盖 Instance
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("CameraController: 检测到多个实例，已销毁重复项。");
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void Start()
    {
        if (cinemachineVirtualCamera == null)
        {
            Debug.LogError("CameraController: cinemachineVirtualCamera 未在 Inspector 中赋值，摄像机将无法正常工作。");
            return;
        }

        cinemachineTransposer = cinemachineVirtualCamera.GetCinemachineComponent<CinemachineTransposer>();
        if (cinemachineTransposer == null)
        {
            Debug.LogError("CameraController: CinemachineVirtualCamera 上缺少 CinemachineTransposer 组件，摄像机将无法正常工作。");
            return;
        }

        targetFollowOffset = cinemachineTransposer.m_FollowOffset;
        targetVerticalFOV = cinemachineVirtualCamera.m_Lens.FieldOfView;

        // 记录初始 Z/Y 比值，缩放时等比调整保持俯角
        if (targetFollowOffset.y != 0f)
        {
            zToYRatio = targetFollowOffset.z / targetFollowOffset.y;
        }

        // 将 Transposer 阻尼全部归零，确保 VCam 即时跟随 CameraRig 的旋转，
        // 避免阻尼造成的 VCam 位置滞后 → Composer 大幅修正 → 180° 跳跃
        cinemachineTransposer.m_XDamping = 0f;
        cinemachineTransposer.m_YDamping = 0f;
        cinemachineTransposer.m_ZDamping = 0f;

        // 从当前变换读取初始 Y 角度
        _rotationY = transform.eulerAngles.y;

        // 初始跟随当前选中单位
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnSelectedUnitChanged_Follow;

            if (UnitSelectedSystem.Instance.selectedUnit != null)
            {
                followTarget = UnitSelectedSystem.Instance.selectedUnit.transform;
            }
        }
    }

    private void OnDestroy()
    {
        // 停止正在运行的平滑移动协程（访问 transform/followTarget，销毁后会导致错误）
        if (moveCoroutine != null)
        {
            StopCoroutine(moveCoroutine);
            moveCoroutine = null;
        }

        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnSelectedUnitChanged_Follow;
        }
    }

    /// <summary>
    /// 选中单位变化回调：更新相机跟随目标并平滑移动到单位位置。
    /// 仅在即时制下生效（回合制由 TurnManager 控制跟随）。
    /// </summary>
    private void OnSelectedUnitChanged_Follow(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        // 即时制下跟随选中单位；回合制由 TurnManager 控制，此处跳过避免冲突
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
        {
            return;
        }

        SetFollowTarget(_unit.transform);
        MoveToWorldPosition(_unit.transform.position);
    }

    private void Update()
    {
        if (InputManager.Instance == null)
        {
            return;
        }

        HandleMovement();

        HandleRotation();

        HandleZoom();

        HandleFollow();
    }   

    private void HandleMovement()
    {
        if (InputManager.Instance == null)
        {
            return;
        }

        Vector2 inputMoveDir = InputManager.Instance.GetCameraMoveVector();

        // 玩家按下 WASD 手动移动摄像机时，停止跟随角色
        if (followTarget != null && inputMoveDir.sqrMagnitude > 0.01f)
        {
            followTarget = null;
        }

        float moveSpeed = 10f;

        //强制水平向前
        Vector3 flatForward = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
        //强制水平向右
        Vector3 flatRight = new Vector3(transform.right.x, 0f, transform.right.z).normalized;

        //完全水平移动
        Vector3 moveVector = flatForward * inputMoveDir.y + flatRight * inputMoveDir.x;

        transform.position += moveVector * moveSpeed * Time.deltaTime;
    }

    private void HandleRotation()
    {
        float mouseX = InputManager.Instance.GetCameraRotateAmount();

        // 只取鼠标移动方向，忽略移动幅度，实现固定速度的平滑旋转
        float direction = 0f;
        if (mouseX > 0.01f)
        {
            direction = 1f;
        }
        else if (mouseX < -0.01f)
        {
            direction = -1f;
        }

        // 在独立 float 上累积角度，通过 Quaternion.Euler 直接设置绕世界 Y 轴的
        // 绝对旋转。避免 Transform.Rotate 在 Euler 角 Y ≈ ±90° 时因 Unity 内部
        // Euler → Quaternion 表示翻转（如 (0,90,0) ↔ (180,90,180)）导致单帧旋转
        // 失效，表现为"阻尼陡增"的假象。
        _rotationY += direction * rotationSpeed * Time.deltaTime;

        // 根据当前 FollowOffset 计算俯角：使相机视线对准目标高度，角色始终在屏幕中心
        Vector3 offset = cinemachineTransposer.m_FollowOffset;
        float pitch = -Mathf.Atan2(offset.y, Mathf.Abs(offset.z)) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(pitch, _rotationY, 0f);
    }

    private void HandleZoom()
    {
        // 面板打开时禁用所有缩放操作
        if (!zoomEnabled)
        {
            return;
        }

        bool forbidFollowOffset = InputManager.Instance.GetForbidFollowOffset();

        if (!forbidFollowOffset)
        {
            // YZ 等比缩放，保持 BG3 风格俯角不变
            float zoomAmount = InputManager.Instance.GetCameraZoomAmount();
            targetFollowOffset.y += zoomAmount;
            targetFollowOffset.z += zoomAmount * zToYRatio;
        }

        targetFollowOffset.y = Mathf.Clamp(targetFollowOffset.y, MIN_FOLLOW_Y_OFFSET, MAX_FOLLOW_Y_OFFSET);
        targetFollowOffset.z = targetFollowOffset.y * zToYRatio; // 钳制后保持比例

        float zoomSpeed = 5f;
        cinemachineTransposer.m_FollowOffset = Vector3.Lerp(cinemachineTransposer.m_FollowOffset, targetFollowOffset, Time.deltaTime * zoomSpeed);

        targetVerticalFOV += InputManager.Instance.GetCameraFOVZoomAmount();
        targetVerticalFOV = Mathf.Clamp(targetVerticalFOV, 5, 50);  
        cinemachineVirtualCamera.m_Lens.FieldOfView = targetVerticalFOV;



    }

    public float GetCameraHeight()
    {
        return targetFollowOffset.y;
    }

    /// <summary>
    /// 跟随目标：XZ 平滑移动到角色位置，Y 轴保持角色高度。
    /// 当角色移动时相机自动跟随，直到玩家按下 WASD 手动移动相机。
    /// </summary>
    private void HandleFollow()
    {
        if (followTarget == null)
        {
            return;
        }

        Vector3 targetPos = GetFollowTargetPosition();
        Vector3 pos = transform.position;

        // XZ 平滑跟随
        float xzTarget = Mathf.Lerp(pos.x, targetPos.x, xzFollowSpeed * Time.deltaTime);
        float zTarget = Mathf.Lerp(pos.z, targetPos.z, xzFollowSpeed * Time.deltaTime);

        // Y 轴跟随（角色爬上高台或走入低地时相机自动升降）
        float yTarget = Mathf.Lerp(pos.y, targetPos.y, yFollowSpeed * Time.deltaTime);

        transform.position = new Vector3(xzTarget, yTarget, zTarget);
    }

    /// <summary>
    /// 计算跟随目标的实际世界位置（角色位置 + 后退偏移）。
    /// 沿摄像机水平反方向偏移，使角色在屏幕中偏上方而非位于正中心。
    /// </summary>
    private Vector3 GetFollowTargetPosition()
    {
        Vector3 pos = followTarget.position;
        // 摄像机水平反方向（等价于按 S 的方向）
        Vector3 flatBack = -new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
        return pos + flatBack * followBackOffset;
    }

    /// <summary>摄像机平滑移动协程引用（用于中断上一次移动）</summary>
    private Coroutine moveCoroutine;

    /// <summary>
    /// 将摄像机平滑移动到目标世界位置（保持当前高度，类似 UnitToggle 点击时的平移效果）。
    /// </summary>
    public void MoveToWorldPosition(Vector3 _targetWorldPos)
    {
        if (moveCoroutine != null)
        {
            StopCoroutine(moveCoroutine);
        }
        moveCoroutine = StartCoroutine(SmoothMoveCoroutine(_targetWorldPos));
    }

    /// <summary>
    /// 摄像机平滑移动到目标位置的协程（0.25 秒 Lerp）。
    /// XZ 移动到目标位置（含后退偏移），Y 跟随目标高度（若设置了 followTarget）。
    /// </summary>
    private IEnumerator SmoothMoveCoroutine(Vector3 _targetPos)
    {
        Vector3 startPos = transform.position;
        // 有跟随目标时：应用后退偏移 + Y 跟随目标；否则保持当前高度
        if (followTarget != null)
        {
            _targetPos = GetFollowTargetPosition();
        }
        else
        {
            _targetPos.y = startPos.y;
        }

        const float duration = 0.25f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            // 有跟随目标时：每帧刷新目标位置（角色可能在移动中，偏移方向随摄像机旋转变化）
            if (followTarget != null)
            {
                _targetPos = GetFollowTargetPosition();
            }
            transform.position = Vector3.Lerp(startPos, _targetPos, elapsed / duration);
            yield return null;
        }

        // 结束时再做一次刷新，保证准确
        if (followTarget != null)
        {
            _targetPos = GetFollowTargetPosition();
        }
        transform.position = _targetPos;
        moveCoroutine = null;
    }

}
