using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System;

/// <summary>
/// 仓库面板头像组件：点击切换左侧面板显示对应角色数据，不改变全局选中单位、
/// 不移动摄像机。拥有独立的高亮状态（与 SelectedUnit 解耦）。
///
/// 与 UnitToggleItemInWorld 的区别：
/// - 不移摄像机
/// - 不调用 SetSelectedUnit（即时制/回合制均不切换）
/// - 高亮单向同步：WorldUI 选中变化 → Inventory 高亮跟随；反方向不影响
/// - 点击后切换 PartyInventoryUI 左侧面板显示对应角色装备/属性
/// </summary>
public class UnitToggleItemInInventory : MonoBehaviour, IPointerDownHandler
{
    [Header("绑定")]
    [SerializeField] private Unit belongedUnit;
    [SerializeField] private Image backgroundImg;
    [SerializeField] private Image unitAvatar;

    [Header("高亮颜色")]
    [Tooltip("点击选中时的背景色（与 SelectedUnit 绿色区分开）")]
    [SerializeField] private Color highlightColor = new Color(1f, 0.85f, 0.3f);

    [Tooltip("未选中时的背景色")]
    [SerializeField] private Color defaultColor = Color.white;

    /// <summary>当任意 UnitToggleItemInInventory 被点击时触发，参数为被点击单位</summary>
    private static event Action<Unit> OnAnyInventoryToggleClicked;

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
        OnAnyInventoryToggleClicked += OnOtherToggleClicked;

        // 单向同步：WorldUI 选中变化时，Inventory 高亮跟随
        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged += OnWorldSelectionChanged;

            // 立即同步当前状态
            OnWorldSelectionChanged(UnitSelectedSystem.Instance.selectedUnit);
        }
    }

    private void OnDisable()
    {
        OnAnyInventoryToggleClicked -= OnOtherToggleClicked;

        if (UnitSelectedSystem.Instance != null)
        {
            UnitSelectedSystem.Instance.OnSelectedUnitChanged -= OnWorldSelectionChanged;
        }
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (belongedUnit == null)
        {
            return;
        }

        // 通知其他 Toggle 取消高亮
        OnAnyInventoryToggleClicked?.Invoke(belongedUnit);

        // 高亮自身
        SetHighlighted(true);

        // 切换仓库面板显示该角色数据（不改变全局 SelectedUnit）
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.ShowUnitPanel(belongedUnit);
        }
    }

    /// <summary>
    /// 其他 Toggle 被点击时回调：若点击的不是自己，取消高亮。
    /// </summary>
    private void OnOtherToggleClicked(Unit _clickedUnit)
    {
        if (_clickedUnit != belongedUnit)
        {
            SetHighlighted(false);
        }
    }

    /// <summary>
    /// WorldUI 选中变化回调：Inventory 高亮单向跟随 WorldUI 的 SelectedUnit。
    /// 反之不成立——点击 Inventory Toggle 不会改变 SelectedUnit。
    /// </summary>
    private void OnWorldSelectionChanged(Unit _selectedUnit)
    {
        SetHighlighted(_selectedUnit == belongedUnit);
    }

    /// <summary>
    /// 切换自身高亮状态。
    /// </summary>
    private void SetHighlighted(bool _highlighted)
    {
        if (backgroundImg != null)
        {
            backgroundImg.color = _highlighted ? highlightColor : defaultColor;
        }
    }
}
