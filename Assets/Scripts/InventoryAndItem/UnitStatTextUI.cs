using TMPro;
using UnityEngine;

public class UnitStatTextUI : MonoBehaviour
{
    public enum StatType
    {
        UnitName,

        [Header("Mojor Stats")]
        Strength,//力量 — 伤害与爆伤
        Agility,//敏捷 — 闪避与爆率
        Intelligence,//智力 — 魔伤与魔抗
        Vitality,//生命力 — 生命值

        [Header("Offensive Stats")]
        PhysicalDamage,//物理伤害
        CritPower,//爆伤
        CritChance,//爆率

        [Header("Defensive Stats")]
        MaxHealth,//最大生命值
        Armor,//护甲
        Evasion,//闪避率
        MagicResistance,//魔抗

        [Header("Magic Stats")]
        FireDamage,
        IceDamage,
        PoisonDamage,
        ArcaneDamage,

        [Header("Level")]
        Level
    }

    public StatType statType;
    public TextMeshProUGUI textMesh;

    private void Awake()
    {
        textMesh = GetComponent<TextMeshProUGUI>();
    }
}
