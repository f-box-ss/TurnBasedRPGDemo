using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class Stat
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

    [SerializeField] private int baseValue;//基础值

    public List<int> modifiers = new List<int>();//修正值列表

    public StatType type;

    /// <summary>
    /// 修正值变化回调（int = 变化量，正=增加，负=减少）。
    /// 订阅此回调以在属性修正变化时同步调整依赖该属性的其他值
    /// （如 maxHealth 变化时同步调整 currentHealth）。
    /// </summary>
    public System.Action<int> onModifierChanged;

    public int GetValue()
    {
        int finalValue = baseValue;
        foreach(int modifier in modifiers)
        {
            finalValue += modifier;
        }

        return finalValue;
    }

    /// <summary>获取基础值（不含临时修正 modifiers）。供 FalseLife 等百分比 Buff 计算基准。</summary>
    public int GetBaseValue()
    {
        return baseValue;
    }

    public void SetDefaultValue(int value)
    {
        baseValue = value;
    }

    public void AddModifier(int modifier)
    {
        modifiers.Add(modifier);
        onModifierChanged?.Invoke(modifier);
    }

    public void RemoveModifier(int modifier)
    {
        modifiers.Remove(modifier);
        onModifierChanged?.Invoke(-modifier);
    }

    /// <summary>
    /// 永久增加基础值（用于升级属性点分配）。
    /// 与 AddModifier（临时修正）不同，此方法直接修改 baseValue，
    /// 不会触发 onModifierChanged（baseValue 变化不由 modifier 系统管理）。
    /// </summary>
    public void IncreaseBaseValue(int amount)
    {
        baseValue += amount;
    }
}

