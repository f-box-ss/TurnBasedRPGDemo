using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 单个 Buff 图标 UI：图标 + 剩余回合文字 + 悬浮提示。
/// 由 BuffIconDisplay 的对象池管理创建/回收。
/// </summary>
public class BuffIconUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI turnsText;

    [Header("倒计时圆环")]
    [Tooltip("Radial 360 填充的倒计时圆环 Image（Fill Method = Radial 360, Fill Origin = Top）")]
    [SerializeField] private Image cooldownImage;

    [Header("悬浮提示")]
    [Tooltip("场景中的 HoverTooltip 组件。预制体跨场景引用在 Instantiate 时可能失效，运行时优先走 HoverTooltip.Instance 单例。")]
    [SerializeField] private HoverTooltip tooltip;

    private BuffType currentBuffType;
    private HoverTooltip _activeTooltip;

    private void Awake()
    {
        // 确保根 GameObject 有 Graphic 可接收射线。
        // 若 iconImage 挂在子级，根节点无 Graphic → 射线穿透 → OnPointerEnter 不触发。
        Image rootGraphic = GetComponent<Image>();
        if (rootGraphic == null)
        {
            rootGraphic = gameObject.AddComponent<Image>();
            rootGraphic.color = new Color(0f, 0f, 0f, 0f);
        }
        rootGraphic.raycastTarget = true;

        // 子级图形关闭射线拦截，确保事件只到达根节点
        if (cooldownImage != null && cooldownImage.transform != transform)
        {
            cooldownImage.raycastTarget = false;
        }

        if (turnsText != null && turnsText.transform != transform)
        {
            turnsText.raycastTarget = false;
        }

        if (iconImage != null && iconImage.transform != transform)
        {
            iconImage.raycastTarget = false;
        }
    }

    private void Start()
    {
        // 优先走静态单例，规避预制体跨场景引用在 Instantiate 时的解析问题
        if (HoverTooltip.Instance != null)
        {
            _activeTooltip = HoverTooltip.Instance;
        }
        else if (tooltip != null)
        {
            _activeTooltip = tooltip;
        }
    }

    public void SetData(Sprite _icon, string _turnsText, float _fillAmount = 1f, BuffType _buffType = BuffType.None)
    {
        currentBuffType = _buffType;

        if (iconImage != null)
        {
            iconImage.sprite = _icon;
        }

        if (turnsText != null)
        {
            if (string.IsNullOrEmpty(_turnsText))
            {
                turnsText.text = "";
                turnsText.gameObject.SetActive(false);
            }
            else
            {
                turnsText.text = _turnsText;
                turnsText.gameObject.SetActive(true);
            }
        }

        if (cooldownImage != null)
        {
            cooldownImage.fillAmount = _fillAmount;
        }
    }

    #region 悬浮提示

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_activeTooltip == null || currentBuffType == BuffType.None)
        {
            return;
        }

        string desc = BuffEffects.GetBuffDescription(currentBuffType);
        if (string.IsNullOrEmpty(desc))
        {
            return;
        }

        _activeTooltip.Show(desc, GetComponent<RectTransform>(), HoverTooltip.TooltipType.Buff);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (_activeTooltip != null)
        {
            _activeTooltip.Hide();
        }
    }

    #endregion
}
