/// <summary>
/// Buff/Debuff 类型枚举。
/// 新增 Buff 只需在此添加枚举值，然后在 BuffEffects 中注册效果即可。
/// </summary>
public enum BuffType
{
    // ── 元素异常（Debuff）──
    /// <summary>燃烧：每回合受到持续火焰伤害</summary>
    Burning,
    /// <summary>冰冻：护甲仅 80% 有效，20% 被挡伤害穿透</summary>
    Chilled,
    /// <summary>感电：闪避 +20</summary>
    Shocked,

    // ── 其他异常（Debuff）──
    /// <summary>腐蚀：每回合减少 20% 护甲与魔抗</summary>
    Corrosion,

    // ── 增益 Buff ──
    /// <summary>虚假生命：增加最大生命值上限</summary>
    FalseLife,
    /// <summary>岩石护盾：提高 20 点额外护甲与魔抗上限，耗尽或到期后消失</summary>
    StoneShield,

    /// <summary>无 Buff（放在末尾避免影响已有序列化值）</summary>
    None,
}
