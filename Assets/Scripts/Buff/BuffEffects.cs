using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Buff 效果静态注册表。
///
/// 每种 BuffType 在此注册其效果委托，BuffManager / UnitStats 通过此类查询效果。
/// 新增 Buff 步骤：
/// 1. BuffType 枚举添加值
/// 2. 创建 BuffConfigSO 资产（Resources/BuffConfigs/ 下）
/// 3. 在此注册代码层回调（onTick/onApply/onRemove）
/// </summary>
public static class BuffEffects
{
    /// <summary>Buff 效果配置</summary>
    public class Config
    {
        /// <summary>默认持续时间（秒），1 回合 = 6s</summary>
        public float defaultDuration;

        /// <summary>最大堆叠时间（秒），超出 clamp 到此值</summary>
        public float maxDuration;

        /// <summary>与该 Buff 互斥的类型列表（施加新 Buff 时会移除冲突 Buff）</summary>
        public BuffType[] conflictsWith;

        /// <summary>
        /// 回合开始时执行的 Tick 效果。用于 DOT / HOT / 持续伤害等。
        /// 接收 UnitStats 引用用于直接操作属性。
        /// 仅在回合制下触发（即时制只计时，不触发 Tick）。
        /// </summary>
        public System.Action<UnitStats, BuffInstance> onTick;

        /// <summary>
        /// Buff 首次施加时执行的效果（仅新 Buff，刷新时长不重复触发）。
        /// 用于属性修正等一次性效果（如 FalseLife 提高生命上限）。
        /// </summary>
        public System.Action<UnitStats, BuffInstance> onApply;

        /// <summary>
        /// Buff 被移除时执行的效果（过期 / 冲突 / 手动移除均触发）。
        /// 与 onApply 配对使用（如恢复被 onApply 修改的属性）。
        /// </summary>
        public System.Action<UnitStats, BuffInstance> onRemove;

        /// <summary>
        /// 护甲有效性修正（1.0 = 全效，0.8 = 仅 80% 有效）。
        /// 多重 Buff 时取最小值（最差效果优先）。
        /// </summary>
        public float armorEffectiveness;

        /// <summary>
        /// 闪避数值加成（可正可负）。
        /// 多重 Buff 时取总和。
        /// </summary>
        public int evasionBonus;

        /// <summary>
        /// 是否为永久 Buff（持续时间不受回合/时间影响，仅在死亡或手动移除时消失）。
        /// 默认 false。
        /// </summary>
        public bool isPermanent;

        /// <summary>Buff 描述文本（支持 TMP 富文本标签），鼠标悬浮 BuffIconUI 时由 HoverTooltip 显示</summary>
        public string description;

        /// <summary>
        /// 是否为负面效果（Debuff）。true 时会被群体治疗等技能清除。
        /// 默认 false。
        /// </summary>
        public bool isDebuff;

        /// <summary>
        /// 移动距离惩罚（格数）。正值会从 MoveDistance 中扣减。
        /// 多重 Buff 时取最大值（最差效果优先）。
        /// </summary>
        public int moveDistancePenalty;

        // ══════════════════════════════════════════════
        //  以下字段从 BuffConfigSO 读取，供 delegate 运行时使用
        // ══════════════════════════════════════════════

        /// <summary>最大生命值加成（FalseLife 使用）</summary>
        public int healthBonus;

        /// <summary>护甲加成（StoneShield 固定值）</summary>
        public int armorBonus;

        /// <summary>魔抗加成（StoneShield 固定值）</summary>
        public int magicResistanceBonus;

        /// <summary>护甲加成百分比（0~1）。> 0 时优先于固定值，基于目标最大护甲计算</summary>
        public float armorBonusPercent;

        /// <summary>魔抗加成百分比（0~1）。> 0 时优先于固定值，基于目标最大魔抗计算</summary>
        public float magicResistanceBonusPercent;

        /// <summary>每回合削减护甲的百分比（Corrosion 使用）</summary>
        public float armorReductionPercent;

        /// <summary>每回合削减魔抗的百分比（Corrosion 使用）</summary>
        public float magicResistanceReductionPercent;

        /// <summary>灼烧伤害 = 施加者 FireDamage × 此百分比（Burning 使用）</summary>
        public float fireDamagePercent;
    }

    /// <summary>所有已注册的 Buff 效果配置</summary>
    private static readonly Dictionary<BuffType, Config> registry = new Dictionary<BuffType, Config>();

    /// <summary>Resources 目录下 Buff 配置资产的路径前缀</summary>
    private const string ConfigResourcePath = "BuffConfigs/";

    static BuffEffects()
    {
        // ══════════════════════════════════════════════
        //  元素异常（Debuff）
        // ══════════════════════════════════════════════

        {
            BuffConfigSO so = LoadBuffConfig(BuffType.Burning);
            Config config = ConfigFromSO(so);
            config.onTick = (stats, buff) =>
            {
                // 每回合受到灼烧伤害 = 施加者的 fireDamage × 配置百分比
                if (stats != null && buff.sourceUnit != null)
                {
                    UnitStats casterStats = buff.sourceUnit.GetComponent<UnitStats>();
                    if (casterStats != null)
                    {
                        int damage = Mathf.RoundToInt(
                            casterStats.fireDamage.GetValue() * config.fireDamagePercent);
                        if (damage > 0)
                        {
                            stats.TakeDamage(damage);
                        }
                    }
                }
            };
            Register(BuffType.Burning, config);
        }

        {
            BuffConfigSO so = LoadBuffConfig(BuffType.Chilled);
            Register(BuffType.Chilled, ConfigFromSO(so));
        }

        {
            BuffConfigSO so = LoadBuffConfig(BuffType.Shocked);
            Register(BuffType.Shocked, ConfigFromSO(so));
        }

        {
            BuffConfigSO so = LoadBuffConfig(BuffType.Corrosion);
            Config config = ConfigFromSO(so);
            config.onTick = (stats, buff) =>
            {
                if (stats == null) return;

                int armorLoss = Mathf.RoundToInt(stats.GetMaxArmor() * config.armorReductionPercent);
                int mrLoss = Mathf.RoundToInt(stats.GetMaxMagicResistance() * config.magicResistanceReductionPercent);

                stats.ReduceArmor(armorLoss);
                stats.ReduceMagicResistance(mrLoss);
            };
            Register(BuffType.Corrosion, config);
        }

        // ══════════════════════════════════════════════
        //  增益 Buff
        // ══════════════════════════════════════════════

        {
            BuffConfigSO so = LoadBuffConfig(BuffType.FalseLife);
            Config config = ConfigFromSO(so);
            // 虚假生命不再是永久 Buff，持续时间由 Skill_FakeHealth.fakeHealthDuration 控制
            config.isPermanent = false;
            config.onApply = (stats, buff) =>
            {
                if (stats == null) return;

                // 从 customData 读取技能传入的百分比（默认 30%），基于最大生命值计算加成量
                float percent = buff.customData.TryGetValue("fakeHealthPercent", out object pct)
                    ? (float)pct : 0.3f;
                int healthBonus = Mathf.RoundToInt(stats.maxHealth.GetBaseValue() * percent);

                // 存入 customData 供 onRemove 精确还原
                buff.customData["healthBonusAdded"] = healthBonus;

                stats.maxHealth.AddModifier(healthBonus);
            };
            config.onRemove = (stats, buff) =>
            {
                if (stats == null) return;

                int healthBonus = buff.customData.TryGetValue("healthBonusAdded", out object hb)
                    ? (int)hb : config.healthBonus;

                // RemoveModifier 触发 onModifierChanged(delta=-healthBonus)，
                // currentHealth 先全额扣除，恢复到施加前的生命值。
                stats.maxHealth.RemoveModifier(healthBonus);

                // 再扣除加成量的一半（如 +20 → 扣 10），使净损失 = 加成 HP 的 50%。
                // vitality 系数与 onModifierChanged 中保持一致。
                int halfLost = Mathf.RoundToInt(
                    healthBonus * (1f + stats.vitality.GetValue() * 0.10f) / 2f);
                if (halfLost > 0)
                {
                    stats.ModifyHealthRaw(-halfLost);
                }
            };
            Register(BuffType.FalseLife, config);
        }

        {
            BuffConfigSO so = LoadBuffConfig(BuffType.StoneShield);
            Config config = ConfigFromSO(so);
            config.onApply = (stats, buff) =>
            {
                if (stats == null) return;

                // customData 中可能有技能实例传入的百分比覆盖值，优先使用；
                // 否则回退到 BuffConfigSO 的默认值
                float armorPct = buff.customData.TryGetValue("armorBonusPercent", out object ap)
                    ? (float)ap : config.armorBonusPercent;
                float mrPct = buff.customData.TryGetValue("magicResistanceBonusPercent", out object mp)
                    ? (float)mp : config.magicResistanceBonusPercent;

                // 双抗加成最小值（默认 0，可由技能实例覆盖）
                int minBonus = buff.customData.TryGetValue("minArmorMRBonus", out object mb)
                    ? (int)mb : 0;

                // 百分比优先：> 0 时基于目标最大双抗计算加成值，否则使用固定值
                int armorToAdd = armorPct > 0f
                    ? Mathf.Max(Mathf.RoundToInt(stats.GetMaxArmor() * armorPct), minBonus)
                    : Mathf.Max(config.armorBonus, minBonus);
                int mrToAdd = mrPct > 0f
                    ? Mathf.Max(Mathf.RoundToInt(stats.GetMaxMagicResistance() * mrPct), minBonus)
                    : Mathf.Max(config.magicResistanceBonus, minBonus);

                stats.armor.AddModifier(armorToAdd);
                stats.magicResistance.AddModifier(mrToAdd);

                // 将实际加成值存入 customData，供 onRemove / CheckStoneShieldDepletion 精确还原
                buff.customData["armorAdded"] = armorToAdd;
                buff.customData["mrAdded"] = mrToAdd;
            };
            config.onRemove = (stats, buff) =>
            {
                if (stats == null) return;

                int armorToRemove = buff.customData.TryGetValue("armorAdded", out object a)
                    ? (int)a : config.armorBonus;
                int mrToRemove = buff.customData.TryGetValue("mrAdded", out object m)
                    ? (int)m : config.magicResistanceBonus;

                stats.armor.RemoveModifier(armorToRemove);
                stats.magicResistance.RemoveModifier(mrToRemove);
            };
            Register(BuffType.StoneShield, config);
        }
    }

    /// <summary>
    /// 从 BuffConfigSO 创建运行时 Config（纯数据部分，不含 delegate）。
    /// delegate 由调用方在 Register 前手动设置。
    /// </summary>
    private static Config ConfigFromSO(BuffConfigSO _so)
    {
        return new Config
        {
            defaultDuration = _so.defaultDuration,
            maxDuration = _so.maxDuration,
            conflictsWith = _so.conflictsWith,
            armorEffectiveness = _so.armorEffectiveness,
            evasionBonus = _so.evasionBonus,
            isPermanent = _so.isPermanent,
            description = _so.description,
            isDebuff = _so.isDebuff,
            moveDistancePenalty = _so.moveDistancePenalty,
            healthBonus = _so.healthBonus,
            armorBonus = _so.armorBonus,
            magicResistanceBonus = _so.magicResistanceBonus,
            armorBonusPercent = _so.armorBonusPercent,
            magicResistanceBonusPercent = _so.magicResistanceBonusPercent,
            armorReductionPercent = _so.armorReductionPercent,
            magicResistanceReductionPercent = _so.magicResistanceReductionPercent,
            fireDamagePercent = _so.fireDamagePercent,
        };
    }

    /// <summary>
    /// 从 Resources/BuffConfigs/ 加载指定 BuffType 的配置 SO。
    /// 资源不存在时创建默认 SO 作为回退（使用字段默认值，与原硬编码行为一致）。
    /// </summary>
    private static BuffConfigSO LoadBuffConfig(BuffType _type)
    {
        string path = ConfigResourcePath + _type.ToString();
        BuffConfigSO so = Resources.Load<BuffConfigSO>(path);

        if (so == null)
        {
            Debug.LogWarning($"[BuffEffects] Resources/{path} 未找到，使用默认值。请在 Resources/BuffConfigs/ 下创建 {_type} 的 BuffConfigSO 资产。");
            so = ScriptableObject.CreateInstance<BuffConfigSO>();
            so.type = _type;
        }

        return so;
    }

    /// <summary>注册一个 Buff 效果配置</summary>
    private static void Register(BuffType _type, Config _config)
    {
        registry[_type] = _config;
    }

    /// <summary>获取指定 Buff 的效果配置（未注册时返回 null）</summary>
    public static Config GetConfig(BuffType _type)
    {
        registry.TryGetValue(_type, out Config config);
        return config;
    }

    /// <summary>获取默认持续时间（秒）</summary>
    public static float GetDefaultDuration(BuffType _type)
    {
        Config config = GetConfig(_type);
        return config != null ? config.defaultDuration : 6f;
    }

    /// <summary>获取最大堆叠时间（秒）</summary>
    public static float GetMaxDuration(BuffType _type)
    {
        Config config = GetConfig(_type);
        return config != null ? config.maxDuration : 18f;
    }

    /// <summary>获取与该 Buff 互斥的类型列表</summary>
    public static BuffType[] GetConflicts(BuffType _type)
    {
        Config config = GetConfig(_type);
        return config != null ? config.conflictsWith : null;
    }

    /// <summary>执行 Tick 效果（回合制下由 BuffManager 调用）</summary>
    public static void ExecuteTick(BuffType _type, UnitStats _stats, BuffInstance _buff)
    {
        Config config = GetConfig(_type);
        config?.onTick?.Invoke(_stats, _buff);
    }

    /// <summary>执行 Apply 效果（首次施加 Buff 时由 BuffManager 调用）</summary>
    public static void ExecuteApply(BuffType _type, UnitStats _stats, BuffInstance _buff)
    {
        Config config = GetConfig(_type);
        config?.onApply?.Invoke(_stats, _buff);
    }

    /// <summary>执行 Remove 效果（Buff 移除时由 BuffManager 调用）</summary>
    public static void ExecuteRemove(BuffType _type, UnitStats _stats, BuffInstance _buff)
    {
        Config config = GetConfig(_type);
        config?.onRemove?.Invoke(_stats, _buff);
    }

    /// <summary>判断指定 Buff 类型是否为永久（不受回合/时间影响）</summary>
    public static bool IsPermanent(BuffType _type)
    {
        Config config = GetConfig(_type);
        return config != null && config.isPermanent;
    }

    /// <summary>判断指定 Buff 类型是否为负面效果</summary>
    public static bool IsDebuff(BuffType _type)
    {
        Config config = GetConfig(_type);
        return config != null && config.isDebuff;
    }

    /// <summary>获取 Buff 类型的中文显示名称</summary>
    public static string GetBuffName(BuffType _type)
    {
        switch (_type)
        {
            case BuffType.Burning:    return "燃烧";
            case BuffType.Chilled:    return "冰冻";
            case BuffType.Shocked:    return "感电";
            case BuffType.Corrosion:  return "腐蚀";
            case BuffType.FalseLife:  return "虚假生命";
            case BuffType.StoneShield: return "岩石护盾";
            case BuffType.None:
            default: return _type.ToString();
        }
    }

    /// <summary>
    /// 获取 Buff 的完整描述文本（含自动生成的属性信息）。
    /// 鼠标悬浮 BuffIconUI 时由 HoverTooltip 显示。
    /// </summary>
    public static string GetBuffDescription(BuffType _type)
    {
        Config config = GetConfig(_type);
        if (config == null)
        {
            return _type.ToString();
        }

        string name = GetBuffName(_type);
        string desc = string.IsNullOrEmpty(config.description) ? "" : config.description;
        string stats = BuildBuffStatsString(config, _type);

        string header = $"<b>{name}</b>";
        if (config.isDebuff)
        {
            header += " <color=#FF6666>(Debuff)</color>";
        }

        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.AppendLine(header);

        if (!string.IsNullOrEmpty(desc))
        {
            sb.AppendLine();
            sb.AppendLine(desc);
        }

        if (!string.IsNullOrEmpty(stats))
        {
            sb.AppendLine();
            sb.Append(stats);
        }

        return sb.ToString();
    }

    /// <summary>根据 Config 自动生成属性信息行</summary>
    private static string BuildBuffStatsString(Config _config, BuffType _type)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();

        if (_config.isPermanent)
        {
            sb.AppendLine("持续: 永久");
        }
        else if (_config.defaultDuration > 0f)
        {
            int turns = Mathf.RoundToInt(_config.defaultDuration / 6f);
            sb.AppendLine($"持续: {turns} 回合 ({_config.defaultDuration:F0}s)");
        }

        // 增益数值
        if (_config.healthBonus != 0)
        {
            string sign = _config.healthBonus > 0 ? "+" : "";
            sb.AppendLine($"最大生命值: {sign}{_config.healthBonus}");
        }

        if (_config.armorBonusPercent > 0f)
        {
            int pct = Mathf.RoundToInt(_config.armorBonusPercent * 100f);
            sb.AppendLine($"护甲: +{pct}%");
        }
        else if (_config.armorBonus != 0)
        {
            string sign = _config.armorBonus > 0 ? "+" : "";
            sb.AppendLine($"护甲: {sign}{_config.armorBonus}");
        }

        if (_config.magicResistanceBonusPercent > 0f)
        {
            int pct = Mathf.RoundToInt(_config.magicResistanceBonusPercent * 100f);
            sb.AppendLine($"魔抗: +{pct}%");
        }
        else if (_config.magicResistanceBonus != 0)
        {
            string sign = _config.magicResistanceBonus > 0 ? "+" : "";
            sb.AppendLine($"魔抗: {sign}{_config.magicResistanceBonus}");
        }

        // 减益数值
        if (_config.armorReductionPercent > 0f)
        {
            int pct = Mathf.RoundToInt(_config.armorReductionPercent * 100f);
            sb.AppendLine($"每回合护甲削减: {pct}%");
        }

        if (_config.magicResistanceReductionPercent > 0f)
        {
            int pct = Mathf.RoundToInt(_config.magicResistanceReductionPercent * 100f);
            sb.AppendLine($"每回合魔抗削减: {pct}%");
        }

        if (_config.fireDamagePercent > 0f && _type == BuffType.Burning)
        {
            int pct = Mathf.RoundToInt(_config.fireDamagePercent * 100f);
            sb.AppendLine($"灼烧伤害: {pct}% FireDamage");
        }

        // 属性修正
        if (_config.armorEffectiveness < 1.0f)
        {
            int pct = Mathf.RoundToInt((1f - _config.armorEffectiveness) * 100f);
            sb.AppendLine($"护甲穿透: {pct}%");
        }

        if (_config.evasionBonus != 0)
        {
            string sign = _config.evasionBonus > 0 ? "+" : "";
            sb.AppendLine($"闪避: {sign}{_config.evasionBonus}");
        }

        if (_config.moveDistancePenalty != 0)
        {
            sb.AppendLine($"移动距离: -{_config.moveDistancePenalty}");
        }

        if (_config.conflictsWith != null && _config.conflictsWith.Length > 0)
        {
            System.Text.StringBuilder conflicts = new System.Text.StringBuilder();
            for (int i = 0; i < _config.conflictsWith.Length; i++)
            {
                if (i > 0) conflicts.Append("、");
                conflicts.Append(GetBuffName(_config.conflictsWith[i]));
            }
            sb.AppendLine($"互斥: {conflicts}");
        }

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

    /// <summary>
    /// 计算护甲有效性倍率。
    /// 遍历所有活跃 Buff，取最不利的 armorEffectiveness。
    /// </summary>
    public static float CalculateArmorEffectiveness(IReadOnlyList<BuffInstance> _activeBuffs)
    {
        float result = 1.0f;
        if (_activeBuffs == null) return result;

        for (int i = 0; i < _activeBuffs.Count; i++)
        {
            Config config = GetConfig(_activeBuffs[i].type);
            if (config != null && config.armorEffectiveness < result)
            {
                result = config.armorEffectiveness;
            }
        }
        return result;
    }

    /// <summary>
    /// 计算移动距离惩罚。
    /// 遍历所有活跃 Buff，取 moveDistancePenalty 最大值（最差优先）。
    /// </summary>
    public static int CalculateMoveDistancePenalty(IReadOnlyList<BuffInstance> _activeBuffs)
    {
        int maxPenalty = 0;
        if (_activeBuffs == null) return maxPenalty;

        for (int i = 0; i < _activeBuffs.Count; i++)
        {
            Config config = GetConfig(_activeBuffs[i].type);
            if (config != null && config.moveDistancePenalty > maxPenalty)
            {
                maxPenalty = config.moveDistancePenalty;
            }
        }
        return maxPenalty;
    }

    /// <summary>
    /// 计算闪避加成。
    /// 遍历所有活跃 Buff，取 evasionBonus 总和。
    /// </summary>
    public static int CalculateEvasionBonus(IReadOnlyList<BuffInstance> _activeBuffs)
    {
        int total = 0;
        if (_activeBuffs == null) return total;

        for (int i = 0; i < _activeBuffs.Count; i++)
        {
            Config config = GetConfig(_activeBuffs[i].type);
            if (config != null)
            {
                total += config.evasionBonus;
            }
        }
        return total;
    }
}
