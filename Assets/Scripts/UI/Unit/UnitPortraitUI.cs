using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 回合顺序头像 UI 组件。
/// 挂载在 TurnPortraitUI 预制体上，管理单个单位头像的显示与高亮。
///
/// 预制体结构：
/// TurnPortraitUI (本脚本 + CanvasGroup)
/// ├── Background (Image — 轮到该角色时 Color 变绿)
/// │   └── Portrait (Image — 头像图片)
/// └── CanvasGroup (控制整体透明度)
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class UnitPortraitUI : MonoBehaviour
{
    [Header("子组件")]
    [SerializeField] private Image background;
    [SerializeField] private Image portrait;

    /// <summary>头像对应的单位引用</summary>
    public Unit Unit { get; private set; }

    /// <summary>布局所需宽度（RectTransform.width）</summary>
    public float Width
    {
        get
        {
            RectTransform rt = (RectTransform)transform;
            return rt.rect.width;
        }
    }

    /// <summary>透明度控制组件</summary>
    public CanvasGroup CanvasGroup { get; private set; }

    /// <summary>动画目标本地位置（外部动画协程设置）</summary>
    public Vector3 AnimatedLocalPosition
    {
        get { return ((RectTransform)transform).localPosition; }
        set { ((RectTransform)transform).localPosition = value; }
    }

    private bool isHighlighted;

    private void Awake()
    {
        CanvasGroup = GetComponent<CanvasGroup>();
        if (CanvasGroup == null)
        {
            CanvasGroup = gameObject.AddComponent<CanvasGroup>();
        }
    }

    /// <summary>
    /// 绑定到指定单位，更新头像显示。
    /// </summary>
    /// <param name="_unit">单位引用</param>
    /// <param name="_avatar">头像 Sprite（来自 Unit.Avatar）</param>
    public void Setup(Unit _unit, Sprite _avatar)
    {
        Unit = _unit;

        if (_unit == null)
        {
            return;
        }

        // 命名方便调试
        gameObject.name = $"TurnPortrait_{_unit.name}";

        // 根据阵营设置背景默认颜色
        if (background != null)
        {
            background.color = _unit.GetIsEnemy()
                ? new Color(0.6f, 0.15f, 0.15f)  // 敌方：暗红色
                : new Color(0.2f, 0.35f, 0.55f);  // 友方：暗蓝色
        }

        // 设置头像 Sprite（第二子级 Image：Background → Portrait）
        if (portrait != null && _avatar != null)
        {
            portrait.sprite = _avatar;
        }
    }

    /// <summary>
    /// 设置高亮状态。
    /// 高亮时背景变为绿色，可选加微缩放动画。
    /// </summary>
    /// <param name="_highlighted">true = 当前行动单位，背景变绿</param>
    public void SetHighlighted(bool _highlighted)
    {
        isHighlighted = _highlighted;

        if (background != null)
        {
            if (_highlighted)
            {
                background.color = new Color(0.2f, 0.75f, 0.3f); // 绿色高亮
            }
            else
            {
                // 还原阵营颜色
                if (Unit != null)
                {
                    background.color = Unit.GetIsEnemy()
                        ? new Color(0.6f, 0.15f, 0.15f)
                        : new Color(0.2f, 0.35f, 0.55f);
                }
            }
        }

        // 高亮缩放效果
        if (_highlighted)
        {
            transform.localScale = Vector3.one * 1.1f;
        }
        else
        {
            transform.localScale = Vector3.one;
        }
    }

    /// <summary>
    /// 设置透明度（0=全透明, 1=不透明）。
    /// </summary>
    public void SetAlpha(float _alpha)
    {
        if (CanvasGroup != null)
        {
            CanvasGroup.alpha = Mathf.Clamp01(_alpha);
        }
    }

    /// <summary>
    /// 重置到默认状态（白色背景，不透明，正常缩放）。
    /// </summary>
    public void ResetToDefault()
    {
        SetHighlighted(false);
        SetAlpha(1f);
        transform.localScale = Vector3.one;
    }
}
