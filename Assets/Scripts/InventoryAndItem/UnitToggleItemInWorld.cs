using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 屏幕左侧头像组件：点击切换选中单位 + 移动摄像机 + 右侧 Buff 图标行。
/// </summary>
public class UnitToggleItemInWorld : MonoBehaviour, IPointerDownHandler
{
    [SerializeField] private Unit belongedUnit;
    [SerializeField] private Image backgroundImg;
    [SerializeField] private Image unitAvatar;

    [Header("Buff 图标行")]
    [Tooltip("头像右侧的 BuffIconDisplay，持续显示该角色所有 Buff 图标和剩余回合")]
    [SerializeField] private BuffIconDisplay buffIconDisplay;

    private void Awake()
    {
        if (belongedUnit != null)
        {
            if (unitAvatar != null && belongedUnit.Avatar != null)
            {
                unitAvatar.sprite = belongedUnit.Avatar;
            }
        }
    }

    private void OnEnable()
    {
        // 在 OnEnable 中订阅：此时所有 Awake 已执行完毕，UnitSelectedSystem.Instance 保证存在
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnSelectedUnitChanged;

            // 订阅后立即同步当前选中状态
            OnSelectedUnitChanged(UnitSelectedSystem.Instance.selectedUnit);
        }

        // BuffIconDisplay 绑定：持续显示该角色 Buff（与 UnitStatWorldUI 悬浮逻辑相同，但持久化）
        BindBuffDisplay();
    }

    private void OnDisable()
    {
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnSelectedUnitChanged;
        }

        UnbindBuffDisplay();
    }

    private void OnDestroy()
    {
        UnbindBuffDisplay();
    }

    /// <summary>
    /// 绑定 BuffIconDisplay 到所属单位的 BuffManager。
    /// </summary>
    private void BindBuffDisplay()
    {
        if (buffIconDisplay == null || belongedUnit == null)
        {
            return;
        }

        BuffManager bm = belongedUnit.GetComponent<BuffManager>();
        if (bm == null)
        {
            Debug.LogWarning($"[UnitToggleItemInWorld] {belongedUnit.name} 上未找到 BuffManager 组件，" +
                             $"Buff 图标行将不可用。请确保 Unit 预制体包含 BuffManager。", this);
            return;
        }

        buffIconDisplay.SetTarget(bm, belongedUnit);
    }

    /// <summary>
    /// 解绑 BuffIconDisplay。
    /// </summary>
    private void UnbindBuffDisplay()
    {
        if (buffIconDisplay != null)
        {
            buffIconDisplay.Clear();
        }
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (belongedUnit == null)
        {
            return;
        }

        // 回合制下：只有当前行动单位可被选中
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased
            && TurnManager.Instance != null)
        {
            // 点击当前已选中的行动单位：仅移动摄像机
            if (belongedUnit == TurnManager.Instance.CurrentTurnUnit
                && UnitSelectedSystem.Instance != null
                && belongedUnit == UnitSelectedSystem.Instance.selectedUnit)
            {
                FocusCameraOnUnit(belongedUnit);
                return;
            }

            // 点击其他单位：仅移动摄像机，不切换选中
            if (belongedUnit != TurnManager.Instance.CurrentTurnUnit)
            {
                FocusCameraOnUnit(belongedUnit);
                return;
            }
        }

        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.SetSelectedUnit(belongedUnit);
        }

        // 即时制/非回合制：选中后移动摄像机到目标单位
        FocusCameraOnUnit(belongedUnit);
    }

    /// <summary>
    /// 选中单位变化回调：当前单位高亮绿色，其余白色。
    /// </summary>
    private void OnSelectedUnitChanged(Unit _unit)
    {
        if (belongedUnit == _unit)
        {
            backgroundImg.color = Color.green;
        }
        else
        {
            backgroundImg.color = Color.white;
        }
    }

    /// <summary>
    /// 将摄像机平滑移动到目标单位位置，移动完成后跟随该角色移动。
    /// 跟随持续到玩家按下 WASD 手动移动摄像机为止。
    /// </summary>
    private void FocusCameraOnUnit(Unit _unit)
    {
        if (CameraController.Instance == null || _unit == null)
        {
            return;
        }

        // 设置跟随目标，摄像机移动到位后将持续跟随角色 XZ + Y
        CameraController.Instance.SetFollowTarget(_unit.transform);

        // 使用 CameraController 的平滑移动（已包含 followTarget 感知）
        CameraController.Instance.MoveToWorldPosition(_unit.transform.position);
    }
}
