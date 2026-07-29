using TMPro;
using UnityEngine;

/// <summary>
/// 通用飘字组件：伤害数值、升级提示等。
/// Show/ShowText() 启动后自动上浮渐隐，动画结束后回池。
/// </summary>
public class FloatingText : MonoBehaviour
{
    [SerializeField] private float duration = 0.8f;
    [SerializeField] private float floatHeight = 2f;
    [SerializeField] private float fontSize = 6f;
    [Tooltip("描边宽度（0~1，越大越粗）")]
    [SerializeField] private float outlineWidth = 0.3f;

    private TextMeshPro textMesh;
    private float elapsed;
    private Vector3 startPos;
    private Transform camTransform;

    private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");
    private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");
    private static readonly int UnderlaySoftnessId = Shader.PropertyToID("_UnderlaySoftness");
    private static readonly int UnderlayDilateId = Shader.PropertyToID("_UnderlayDilate");
    private static readonly int FaceDilateId = Shader.PropertyToID("_FaceDilate");

    private void Awake()
    {
        textMesh = GetComponent<TextMeshPro>();
        if (textMesh == null)
        {
            textMesh = gameObject.AddComponent<TextMeshPro>();
            textMesh.fontSize = fontSize;
            textMesh.alignment = TextAlignmentOptions.Center;
            textMesh.fontStyle = FontStyles.Bold;
            textMesh.sortingOrder = 100;
        }

        // 获取材质实例（fontMaterial 自动实例化，不会污染共享材质）
        Material mat = textMesh.fontMaterial;

        // 启用 Outline，关闭 Underlay（投影/内阴影等导致模糊的效果）
        mat.EnableKeyword("OUTLINE_ON");
        mat.DisableKeyword("UNDERLAY_ON");

        // Outline 设置
        mat.SetFloat(OutlineWidthId, outlineWidth);
        mat.SetColor(OutlineColorId, Color.black);

        // 清除 Underlay 模糊参数（防止残留）
        mat.SetFloat(UnderlaySoftnessId, 0f);
        mat.SetFloat(UnderlayDilateId, 0f);

        // 字面轻微扩张，配合 Outline 使边缘更锐利清晰
        mat.SetFloat(FaceDilateId, 0.4f);
    }

    private void Start()
    {
        if (Camera.main != null)
        {
            camTransform = Camera.main.transform;
        }
    }

    /// <summary>初始化伤害飘字</summary>
    public void Show(int damage, Color color, Vector3 worldPos)
    {
        ShowText(damage.ToString(), color, worldPos);
    }

    /// <summary>初始化自定义文字飘字</summary>
    public void ShowText(string text, Color color, Vector3 worldPos)
    {
        textMesh.text = text;
        textMesh.color = color;
        transform.position = worldPos;
        startPos = worldPos;
        elapsed = 0f;
        gameObject.SetActive(true);
    }

    private void Update()
    {
        elapsed += Time.deltaTime;
        float t = elapsed / duration;

        transform.position = startPos + Vector3.up * (floatHeight * t);

        if (camTransform != null)
        {
            transform.rotation = camTransform.rotation;
        }

        Color c = textMesh.color;
        c.a = 1f - t;
        textMesh.color = c;

        if (t >= 1f)
        {
            gameObject.SetActive(false);
            FloatingTextManager.Instance?.ReturnToPool(this);
        }
    }
}
