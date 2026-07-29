using UnityEngine;

/// <summary>
/// 单位边缘发光控制器。挂到 Unit GameObject 上即自动永久发光。
/// 通过 MaterialPropertyBlock 设置 _RimColor / _RimIntensity / _RimPower，
/// 配合 Custom/URP_RimLit Shader 使用。
/// </summary>
public class UnitRimGlow : MonoBehaviour
{
    [Header("发光参数")]
    [SerializeField] private Color glowColor = Color.white;
    [SerializeField] private float glowIntensity = 1.5f;
    [SerializeField] private float rimPower = 3f;

    private static readonly int RimColorID = Shader.PropertyToID("_RimColor");
    private static readonly int RimIntensityID = Shader.PropertyToID("_RimIntensity");
    private static readonly int RimPowerID = Shader.PropertyToID("_RimPower");

    private void Start()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(includeInactive: true);
        MaterialPropertyBlock propertyBlock = new MaterialPropertyBlock();

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null)
            {
                continue;
            }

            r.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(RimColorID, glowColor);
            propertyBlock.SetFloat(RimIntensityID, glowIntensity);
            propertyBlock.SetFloat(RimPowerID, rimPower);
            r.SetPropertyBlock(propertyBlock);
        }
    }
}
