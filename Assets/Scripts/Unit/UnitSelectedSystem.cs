using System;
using System.Collections.Generic;
using HighlightPlus;
using TMPro;
using UnityEngine;

public class UnitSelectedSystem : MonoBehaviour
{
    public static UnitSelectedSystem Instance;
    [SerializeField] private LayerMask unitLayerMask;
    public Unit selectedUnit;

    /// <summary>选中单位变化事件。参数为新选中的 Unit（可能为 null）</summary>
    public event Action<Unit> OnSelectedUnitChanged;


    [Header("行动点 UI")]
    [SerializeField] private TMP_Text actionPointText;
    [SerializeField] private string actionPointPrefix = "ActionPoint : ";

    /// <summary>当前订阅了 OnAPChanged 事件的 UnitActionPoints（用于取消订阅）</summary>
    private UnitActionPoints currentSubscribedAP;

    [Header("选中高亮")]
    [Tooltip("选中单位时的高亮颜色（覆盖其默认绿/红色）")]
    [SerializeField] private Color selectedHighlightColor = Color.blue;

    /// <summary>当前选中单位的 HighlightEffect 组件引用</summary>
    private HighlightEffect selectedHighlightEffect;

    /// <summary>选中前该单位的原始轮廓颜色（取消选中时恢复）</summary>
    private Color selectedUnitOriginalOutlineColor;

    /// <summary>供外部（如 UnitIdleState）查询 Unit 所在层，用于判断点击是否在单位上</summary>
    public LayerMask UnitLayerMask
    {
        get { return unitLayerMask; }
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("UnitSelectedSystem: Multiple instances detected. Destroying duplicate.");
            DestroyImmediate(gameObject);
            return;
        }
    }

    private void Start()
    {
        // 若已在 Inspector 中预设了初始选中单位，则应用选中状态
        if (selectedUnit != null)
        {
            SetSelectedUnit(selectedUnit);
        }
        else
        {
            // 无预设选中：自动选中第一个存活友方单位
            if (UnitManager.Instance != null)
            {
                List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
                if (friendlies != null && friendlies.Count > 0)
                {
                    SetSelectedUnit(friendlies[0]);
                }
            }
        }

        // 订阅模式切换事件，即时制/回合制切换时刷新 AP 显示
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnModeChanged_RefreshAP;
        }

        // 订阅回合开始事件，敌方回合时隐藏选中视觉
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnStarted += OnTurnStarted_HideSelectionVisual;
        }
    }

    private void OnDestroy()
    {
        // 恢复选中高亮为默认色（避免残留蓝色）
        RestoreSelectedHighlight();

        // 取消模式切换订阅
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged_RefreshAP;
        }

        // 取消回合开始订阅
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnStarted -= OnTurnStarted_HideSelectionVisual;
        }

        // 取消 AP 变化订阅
        UnsubscribeFromAP();
    }

    /// <summary>
    /// 设置当前选中的单位。
    /// 将所有单位的 isSelected 置为 false，再将传入单位的 isSelected 置为 true。
    /// 传入 null 时取消所有选中。
    /// </summary>
    public void SetSelectedUnit(Unit _selectedUnit)
    {
        // 恢复旧选中单位的高亮颜色（还原为其默认绿/红色）
        RestoreSelectedHighlight();

        // 先隐藏旧选中单位的选中视觉 UI
        if (selectedUnit != null)
        {
            selectedUnit.isSelected = false;
            ToggleUnitSelectedUI(selectedUnit, false);
        }

        // 再通过 UnitManager 遍历所有单位清除状态（额外保险，覆盖所有单位）
        if (UnitManager.Instance != null)
        {
            for (int i = 0; i < UnitManager.Instance.units.Count; i++)
            {
                Unit u = UnitManager.Instance.units[i];
                if (u != null)
                {
                    u.isSelected = false;
                    ToggleUnitSelectedUI(u, false);
                }
            }
        }

        selectedUnit = _selectedUnit;

        if (selectedUnit != null)
        {
            selectedUnit.isSelected = true;
            ToggleUnitSelectedUI(selectedUnit, true);

            // 选中高亮：切换为蓝色（GetComponentInChildren 因为 HighlightEffect 在子节点）
            selectedHighlightEffect = selectedUnit.GetComponentInChildren<HighlightEffect>();
            if (selectedHighlightEffect != null)
            {
                selectedUnitOriginalOutlineColor = selectedHighlightEffect.outlineColor;
                selectedHighlightEffect.outlineColor = selectedHighlightColor;
                selectedHighlightEffect.UpdateMaterialProperties();
            }
        }

        // 订阅新选中单位的 AP 变化事件
        SubscribeToAP(selectedUnit);

        // 刷新行动点 UI
        RefreshActionPointUI();

        // 单位切换后刷新技能 UI
        if (SkillSlotUIContainer.Instance != null)
        {
            SkillSlotUIContainer.Instance.RefreshAllSlots();
        }

        // 通知订阅者：选中单位已变化
        OnSelectedUnitChanged?.Invoke(selectedUnit);
    }

    /// <summary>
    /// 切换指定单位上的选中视觉 UI 的激活状态。
    /// </summary>
    private void ToggleUnitSelectedUI(Unit _unit, bool _active)
    {
        if (_unit == null || _unit.UnitSelectedUI == null)
        {
            return;
        }

        _unit.UnitSelectedUI.SetActive(_active);
    }

    /// <summary>
    /// 取消当前选中的单位，将所有单位的 isSelected 置为 false。
    /// </summary>
    private void DeselectCurrentUnit()
    {
        if (selectedUnit != null)
        {
            selectedUnit.isSelected = false;
        }
    }

    /// <summary>
    /// 恢复旧选中单位的高亮颜色为默认值（友方绿/敌方红）。
    /// 在切换选中或取消选中时调用。
    /// </summary>
    private void RestoreSelectedHighlight()
    {
        if (selectedHighlightEffect != null)
        {
            selectedHighlightEffect.outlineColor = selectedUnitOriginalOutlineColor;
            selectedHighlightEffect.UpdateMaterialProperties();
            selectedHighlightEffect = null;
        }
    }
    
    #region 行动点 UI

    /// <summary>
    /// 订阅指定单位的 AP 变化事件。自动取消旧订阅。
    /// </summary>
    private void SubscribeToAP(Unit _unit)
    {
        // 取消旧订阅
        UnsubscribeFromAP();

        if (_unit == null)
        {
            return;
        }

        UnitActionPoints ap = _unit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            ap.OnAPChanged += OnAPChanged_RefreshUI;
            currentSubscribedAP = ap;
        }
    }

    /// <summary>
    /// 取消当前 AP 变化订阅。
    /// </summary>
    private void UnsubscribeFromAP()
    {
        if (currentSubscribedAP != null)
        {
            currentSubscribedAP.OnAPChanged -= OnAPChanged_RefreshUI;
            currentSubscribedAP = null;
        }
    }

    /// <summary>
    /// OnAPChanged 回调：刷新行动点 UI。
    /// </summary>
    private void OnAPChanged_RefreshUI(int _current, int _max)
    {
        RefreshActionPointUI();
    }

    /// <summary>
    /// 游戏模式切换时刷新 AP 显示。
    /// 即时制始终显示最大值，回合制显示当前值。
    /// </summary>
    private void OnModeChanged_RefreshAP(GameMode _oldMode, GameMode _newMode)
    {
        RefreshActionPointUI();
    }

    /// <summary>
    /// 回合开始回调：敌方回合时隐藏当前选中单位的选中视觉。
    /// 友方回合时由 TurnManager.StartCurrentTurnUnit → SetSelectedUnit 自动恢复。
    /// </summary>
    private void OnTurnStarted_HideSelectionVisual(Unit _turnUnit)
    {
        if (_turnUnit == null || selectedUnit == null)
        {
            return;
        }

        if (_turnUnit.GetIsEnemy())
        {
            ToggleUnitSelectedUI(selectedUnit, false);
        }
    }

    /// <summary>
    /// 刷新行动点 UI 文本。
    /// 即时制：始终显示最大行动点（AP 不消耗）。
    /// 回合制：显示当前选中单位的实时 AP。
    /// 无选中单位时清空文本。
    /// </summary>
    private void RefreshActionPointUI()
    {
        if (actionPointText == null)
        {
            return;
        }

        if (selectedUnit == null)
        {
            actionPointText.text = "";
            return;
        }

        UnitActionPoints ap = selectedUnit.GetComponent<UnitActionPoints>();
        if (ap == null)
        {
            actionPointText.text = "";
            return;
        }

        int displayAP;
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime)
        {
            // 即时制下行动点固定为最大值
            displayAP = ap.MaxActionPoints;
        }
        else
        {
            // 回合制下显示当前实际行动点
            displayAP = ap.CurrentActionPoints;
        }

        actionPointText.text = actionPointPrefix + displayAP;
    }

    #endregion
}
