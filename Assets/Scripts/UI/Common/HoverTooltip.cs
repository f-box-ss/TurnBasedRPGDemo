using TMPro;
using UnityEngine;

/// <summary>
/// 通用悬浮提示框。挂载到 Canvas 下的工具提示 Panel 上。
/// 由 SkillSlotUI / ItemSlotUI / BuffIconUI 的 OnPointerEnter/Exit 驱动显示/隐藏。
/// 定位在触发槽位上方：面板下边缘对齐槽位上边缘。
/// 不同来源类型使用独立的偏移参数。
/// </summary>
public class HoverTooltip : MonoBehaviour
{
    /// <summary>触发来源类型</summary>
    public enum TooltipType
    {
        Skill,
        Item,
        Buff
    }

    [Header("组件引用")]
    [Tooltip("提示文本组件（TextMeshProUGUI）")]
    [SerializeField] private TextMeshProUGUI descriptionText;

    [Tooltip("背景 Image（用于半透明背景 + 自适应大小）")]
    [SerializeField] private RectTransform backgroundRect;

    [Header("技能偏移")]
    [Tooltip("技能提示相对 SkillSlotUI 的偏移（像素）。")]
    [SerializeField] private Vector2 skillOffset = new Vector2(0f, -5f);

    [Header("物品偏移")]
    [Tooltip("物品提示相对 ItemSlotUI 的偏移（像素）。")]
    [SerializeField] private Vector2 itemOffset = new Vector2(0f, -5f);

    [Header("Buff 偏移")]
    [Tooltip("Buff 提示相对 BuffIconUI 的偏移（像素）。")]
    [SerializeField] private Vector2 buffOffset = new Vector2(0f, -5f);

    [Header("通用参数")]
    [Tooltip("悬浮延迟（秒），快速划过时不显示")]
    [SerializeField] private float showDelay = 0.25f;

    /// <summary>静态单例，供动态 Instantiate 的 BuffIconUI 获取引用</summary>
    public static HoverTooltip Instance { get; private set; }

    private Coroutine showCoroutine;
    private bool pendingShow;
    private TooltipType currentType;
    private RectTransform slotRect;
    private RectTransform myRect;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("HoverTooltip: 检测到多个实例，已销毁重复项。");
            Destroy(gameObject);
            return;
        }

        Instance = this;

        myRect = GetComponent<RectTransform>();
        SetContentVisible(false);

        CanvasGroup cg = GetComponent<CanvasGroup>();
        if (cg == null)
        {
            cg = gameObject.AddComponent<CanvasGroup>();
        }
        cg.blocksRaycasts = false;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    public void Show(string _text, RectTransform _slotRect, TooltipType _type)
    {
        if (string.IsNullOrEmpty(_text) || _slotRect == null)
        {
            return;
        }

        slotRect = _slotRect;
        currentType = _type;

        if (descriptionText != null)
        {
            descriptionText.text = _text;
        }

        PositionBelowSlot();

        pendingShow = true;

        if (showCoroutine != null)
        {
            StopCoroutine(showCoroutine);
        }
        showCoroutine = StartCoroutine(ShowAfterDelay());
    }

    public void Hide()
    {
        pendingShow = false;

        if (showCoroutine != null)
        {
            StopCoroutine(showCoroutine);
            showCoroutine = null;
        }

        slotRect = null;
        SetContentVisible(false);
    }

    private System.Collections.IEnumerator ShowAfterDelay()
    {
        yield return new WaitForSeconds(showDelay);

        if (!pendingShow)
        {
            yield break;
        }

        PositionBelowSlot();
        SetContentVisible(true);
        showCoroutine = null;
    }

    private void PositionBelowSlot()
    {
        if (slotRect == null || myRect == null)
        {
            return;
        }

        Vector3[] corners = new Vector3[4];
        slotRect.GetWorldCorners(corners);

        float slotTopY = corners[1].y;
        float slotCenterX = (corners[0].x + corners[2].x) * 0.5f;
        float halfHeight = myRect.rect.height * 0.5f;

        Vector2 offset = currentType switch
        {
            TooltipType.Item => itemOffset,
            TooltipType.Buff => buffOffset,
            _ => skillOffset,
        };

        float posY = slotTopY + halfHeight + offset.y;
        float posX = slotCenterX + offset.x;

        myRect.position = new Vector2(posX, posY);
    }

    private void SetContentVisible(bool _visible)
    {
        if (descriptionText != null)
        {
            descriptionText.enabled = _visible;
        }

        if (backgroundRect != null)
        {
            backgroundRect.localScale = _visible ? Vector3.one : Vector3.zero;
        }
    }
}
