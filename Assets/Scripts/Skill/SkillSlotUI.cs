using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[RequireComponent(typeof(Image))]
public class SkillSlotUI : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    /// <summary>在容器中的槽位索引，对应技能列表中的第 N 个技能</summary>
    [SerializeField]
    private int slotIndex;

    [Header("悬浮提示")]
    [Tooltip("场景中的 HoverTooltip 组件（通常挂在 Canvas 下的 TooltipPanel 上）")]
    [SerializeField] private HoverTooltip tooltip;

    [Header("冷却显示")]
    [Tooltip("半透明黑色冷却遮罩 Image（Fill Method 建议设为 Radial 360，Fill Origin = Top）")]
    [SerializeField] private Image cooldownImage;

    [Tooltip("冷却剩余回合文字（CoolDownImage 的子级 TMP 文本）")]
    [SerializeField] private TextMeshProUGUI cooldownText;

    /// <summary>缓存的 Image 组件</summary>
    private Image _image;

    /// <summary>当前槽位所表示的技能来源（例如 MagicMissileSkill）</summary>
    private Skill _currentSkill;

    private void Awake()
    {
        _image = GetComponent<Image>();

        // 确保 Image 可接收射线检测，使点击事件生效
        if (_image != null)
        {
            _image.raycastTarget = true;
        }
    }

    /// <summary>
    /// 每帧刷新冷却遮罩和文字。
    /// 即时制下 FillAmount 随时间平滑减少（类似 Buff 倒计时圆环）；
    /// 回合制下仅在回合边界跳变（由 DecrementCooldown 驱动）。
    /// </summary>
    private void Update()
    {
        if (_currentSkill == null)
        {
            SetCooldownVisible(false);
            return;
        }

        int cd = _currentSkill.CurrentCooldown;
        if (cd <= 0)
        {
            SetCooldownVisible(false);
            return;
        }

        if (cooldownImage != null)
        {
            cooldownImage.gameObject.SetActive(true);
            cooldownImage.fillAmount = _currentSkill.GetCooldownProgress();
        }

        if (cooldownText != null)
        {
            cooldownText.gameObject.SetActive(true);
            cooldownText.text = _currentSkill.GetCooldownText();
        }
    }

    /// <summary>切换冷却遮罩和文字的可见性</summary>
    private void SetCooldownVisible(bool _visible)
    {
        if (cooldownImage != null)
        {
            cooldownImage.gameObject.SetActive(_visible);
        }

        if (cooldownText != null)
        {
            cooldownText.gameObject.SetActive(_visible);
        }
    }

    /// <summary>
    /// 设置技能槽显示的图标。
    /// </summary>
    public void SetSprite(Sprite sprite)
    {
        if (_image != null)
        {
            _image.sprite = sprite;
        }
    }

    /// <summary>
    /// 绑定技能到槽位，存储技能来源并设置对应图标。
    /// 传入 null 时清空槽位。
    /// </summary>
    public void SetSkill(Skill skill)
    {
        _currentSkill = skill;

        if (skill != null)
        {
            SetSprite(skill.SkillUI);
            // 技能图标设为完全不透明
            if (_image != null)
            {
                Color c = _image.color;
                c.a = 1f;
                _image.color = c;
            }
        }
        else
        {
            SetSprite(null);
            if (_image != null)
            {
                Color c = _image.color;
                c.a = 0f;
                _image.color = c;
            }
        }
    }

    /// <summary>
    /// 点击技能图标：若当前选中单位处于 IdleState，则进入 ChantState 准备施法。
    /// 回合制下额外检查：必须是当前回合单位 + AP 足够。
    /// </summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (_currentSkill == null)
        {
            return;
        }

        if (UnitManager.Instance == null)
        {
            return;
        }

        Unit selectedUnit = UnitManager.Instance.GetSelectedUnit();
        if (selectedUnit == null)
        {
            return;
        }

        // 冷却检查：技能冷却中不可使用
        if (_currentSkill.CurrentCooldown > 0)
        {
            Debug.Log($"技能 [{_currentSkill.name}] 冷却中，剩余 {_currentSkill.CurrentCooldown} 回合");
            return;
        }

        // 回合制门控：只有当前回合单位才能使用技能
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
        {
            if (TurnManager.Instance == null
                || TurnManager.Instance.CurrentTurnUnit != selectedUnit)
            {
                return;
            }

            // 检查 AP 是否足够
            UnitActionPoints ap = selectedUnit.GetComponent<UnitActionPoints>();
            if (ap != null && !ap.CanAfford(_currentSkill.ActionPointCost))
            {
                return;
            }
        }

        // 只有 IdleState 下才能使用技能
        if (selectedUnit.stateMachine == null
            || !(selectedUnit.stateMachine.currentState is UnitIdleState))
        {
            return;
        }

        // 记录待施放的技能，供 ChantState / CastState 或近战索敌使用
        selectedUnit.pendingSkill = _currentSkill;

        // 非吟唱技能（近战）：进入 ReadyToAttackState 索敌
        if (!_currentSkill.RequiresChanting)
        {
            if (selectedUnit.readyToAttackState != null)
            {
                selectedUnit.stateMachine.ChangeState(selectedUnit.readyToAttackState);
            }
            return;
        }

        // 切换到吟唱状态
        if (selectedUnit.chantState != null)
        {
            selectedUnit.stateMachine.ChangeState(selectedUnit.chantState);
        }
    }

    #region 悬浮提示

    /// <summary>鼠标进入：显示技能描述悬浮框（面板下边缘对齐槽位上边缘）</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_currentSkill == null || tooltip == null)
        {
            return;
        }

        string desc = _currentSkill.GetSkillDescription();
        if (string.IsNullOrEmpty(desc))
        {
            return;
        }

        tooltip.Show(desc, GetComponent<RectTransform>(), HoverTooltip.TooltipType.Skill);
    }

    /// <summary>鼠标离开：隐藏悬浮框</summary>
    public void OnPointerExit(PointerEventData eventData)
    {
        if (tooltip != null)
        {
            tooltip.Hide();
        }
    }

    #endregion

    /// <summary>
    /// 从当前选中单位的技能列表中，按槽位索引取出对应的 skillUI 并显示。
    /// 没有选中单位或技能不足时清空图标。
    /// </summary>
    public void RefreshFromSelectedUnit()
    {
        if (_image == null)
        {
            return;
        }

        if (UnitManager.Instance == null)
        {
            SetSkill(null);
            return;
        }

        Unit selectedUnit = UnitManager.Instance.GetSelectedUnit();
        if (selectedUnit == null)
        {
            SetSkill(null);
            return;
        }

        Skill[] skills = selectedUnit.GetComponents<Skill>();
        if (slotIndex >= 0 && slotIndex < skills.Length)
        {
            SetSkill(skills[slotIndex]);
        }
        else
        {
            SetSkill(null);
        }
    }
}
