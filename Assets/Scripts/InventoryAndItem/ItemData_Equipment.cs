using System.Collections.Generic;
using UnityEngine;

public enum EquipmentType
{
    Weapon,//武器
    Helmet,//头盔
    Shoes,//鞋子
    Armor,//护甲
    Glove,//手套
    Amulet,//护符
    Ring,//戒指
    Flask,//药瓶
}

[CreateAssetMenu(fileName = "New Item Data", menuName = "Data/Equipment")]
public class ItemData_Equipment : ItemData
{
    [Header("Mojor Stats")]
    public int strength;//力量 — 伤害与爆伤
    public int agility;//敏捷 — 闪避与爆率
    public int intelligence;//智力 — 魔伤与魔抗
    public int vitality; //生命力 — 生命值

    [Header("Offensive Stats")]
    public int physicalDamage;//物理伤害
    public int critPower;//爆伤
    public int critChance;//爆率

    [Header("Defensive Stats")]
    public int maxHealth;//最大生命值
    public int armor;//护甲
    public int evasion;//闪避率
    public int magicResistance;//魔抗

    [Header("Magic Stats")]
    public int fireDamage;
    public int iceDamage;
    [UnityEngine.Serialization.FormerlySerializedAs("lightingDamage")]
    public int poisonDamage;
    public int arcaneDamage;


    public EquipmentType equipmentType;

    /// <summary>
    /// 获取指定装备类型在同一个人身上最多可装备的数量。
    /// 例如：戒指 2 个，其他类型默认 1 个。
    /// </summary>
    public static int GetMaxSlotsForType(EquipmentType _type)
    {
        switch (_type)
        {
            case EquipmentType.Ring:
                return 2;
            default:
                return 1;
        }
    }
    

    /// <summary>
    /// 获取装备描述：自定义描述 + 自动生成的非零属性列表。
    /// </summary>
    public override string GetItemDescription()
    {
        string desc = base.GetItemDescription();
        string stats = BuildStatsString();

        if (string.IsNullOrEmpty(desc))
        {
            return stats;
        }

        if (string.IsNullOrEmpty(stats))
        {
            return desc;
        }

        return $"{desc}\n\n{stats}";
    }

    /// <summary>构建非零属性列表字符串</summary>
    private string BuildStatsString()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();

        AppendIfNonZero(sb, "力量", strength);
        AppendIfNonZero(sb, "敏捷", agility);
        AppendIfNonZero(sb, "智力", intelligence);
        AppendIfNonZero(sb, "生命力", vitality);
        AppendIfNonZero(sb, "物理伤害", physicalDamage);
        AppendIfNonZero(sb, "爆伤", critPower);
        AppendIfNonZero(sb, "爆率", critChance);
        AppendIfNonZero(sb, "最大生命值", maxHealth);
        AppendIfNonZero(sb, "护甲", armor);
        AppendIfNonZero(sb, "闪避", evasion);
        AppendIfNonZero(sb, "魔抗", magicResistance);
        AppendIfNonZero(sb, "火伤", fireDamage);
        AppendIfNonZero(sb, "冰伤", iceDamage);
        AppendIfNonZero(sb, "毒伤", poisonDamage);
        AppendIfNonZero(sb, "奥术伤害", arcaneDamage);

        if (sb.Length == 0)
        {
            return "";
        }

        // 去掉末尾换行
        if (sb.Length >= 2 && sb[sb.Length - 2] == '\n')
        {
            sb.Length -= 2;
        }

        return sb.ToString();
    }

    /// <summary>若值非零则追加 "名称: +值" 行</summary>
    private void AppendIfNonZero(System.Text.StringBuilder _sb, string _label, int _value)
    {
        if (_value != 0)
        {
            string sign = _value > 0 ? "+" : "";
            _sb.AppendLine($"{_label}: {sign}{_value}");
        }
    }

    public void AddModifiers(InventoryData inventoryData)
    {
        UnitStats unitStats = inventoryData.owner.GetComponent<UnitStats>();

        unitStats.strength.AddModifier(strength);
        unitStats.agility.AddModifier(agility);
        unitStats.intelligence.AddModifier(intelligence);
        unitStats.vitality.AddModifier(vitality);

        unitStats.physicalDamage.AddModifier(physicalDamage);
        unitStats.critChance.AddModifier(critChance);
        unitStats.critPower.AddModifier(critPower);

        unitStats.maxHealth.AddModifier(maxHealth);
        unitStats.armor.AddModifier(armor);
        unitStats.evasion.AddModifier(evasion);
        unitStats.magicResistance.AddModifier(magicResistance);

        unitStats.fireDamage.AddModifier(fireDamage);
        unitStats.iceDamage.AddModifier(iceDamage);
        unitStats.poisonDamage.AddModifier(poisonDamage);
        unitStats.arcaneDamage.AddModifier(arcaneDamage);
    }

    public void RemoveModifiers(InventoryData inventoryData)
    {
        UnitStats unitStats = inventoryData.owner.GetComponent<UnitStats>();

        unitStats.strength.RemoveModifier(strength);
        unitStats.agility.RemoveModifier(agility);
        unitStats.intelligence.RemoveModifier(intelligence);
        unitStats.vitality.RemoveModifier(vitality);

        unitStats.physicalDamage.RemoveModifier(physicalDamage);
        unitStats.critChance.RemoveModifier(critChance);
        unitStats.critPower.RemoveModifier(critPower);

        unitStats.maxHealth.RemoveModifier(maxHealth);
        unitStats.armor.RemoveModifier(armor);
        unitStats.evasion.RemoveModifier(evasion);
        unitStats.magicResistance.RemoveModifier(magicResistance);

        unitStats.fireDamage.RemoveModifier(fireDamage);
        unitStats.iceDamage.RemoveModifier(iceDamage);
        unitStats.poisonDamage.RemoveModifier(poisonDamage);
        unitStats.arcaneDamage.RemoveModifier(arcaneDamage);
    }
}
