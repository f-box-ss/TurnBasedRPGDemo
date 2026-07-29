using UnityEngine;

/// <summary>
/// 消耗品物品数据（治疗药水、Buff药水等）。
/// 继承自 ItemData，增加消耗品特有的恢复/增益字段。
/// </summary>
[CreateAssetMenu(fileName = "New Consumable", menuName = "Data/Consumable")]
public class ItemData_Consumable : ItemData
{
    [Header("恢复效果")]
    [Tooltip("HP 恢复量（直接加在当前 HP 上，不超过最大值）")]
    public int healthRecovery;

    [Tooltip("护甲恢复量（不超过最大值）")]
    public int armorRecovery;

    [Tooltip("魔抗恢复量（不超过最大值）")]
    public int magicResistanceRecovery;

    [Header("Buff 效果")]
    [Tooltip("勾选后使用时会施加指定 Buff")]
    public bool applyBuff;

    [Tooltip("使用后施加的 Buff 类型")]
    public BuffType buffToApply;

    [Tooltip("Buff 持续时间（秒），-1 = 使用 BuffEffects 默认值")]
    public float buffDuration = -1f;

    /// <summary>
    /// 获取消耗品描述：自定义描述 + 自动生成的恢复/Buff 效果列表。
    /// </summary>
    public override string GetItemDescription()
    {
        string desc = base.GetItemDescription();
        string effects = BuildEffectsString();

        if (string.IsNullOrEmpty(desc))
        {
            return effects;
        }

        if (string.IsNullOrEmpty(effects))
        {
            return desc;
        }

        return $"{desc}\n\n{effects}";
    }

    /// <summary>构建恢复与 Buff 效果列表字符串</summary>
    private string BuildEffectsString()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();

        if (healthRecovery > 0)
        {
            sb.AppendLine($"HP 恢复: +{healthRecovery}");
        }

        if (armorRecovery > 0)
        {
            sb.AppendLine($"护甲恢复: +{armorRecovery}");
        }

        if (magicResistanceRecovery > 0)
        {
            sb.AppendLine($"魔抗恢复: +{magicResistanceRecovery}");
        }

        if (applyBuff && buffToApply != BuffType.None)
        {
            string buffName = BuffEffects.GetBuffName(buffToApply);
            string durationStr = buffDuration > 0
                ? $"{buffDuration:F0}秒"
                : (buffDuration < 0 ? "默认时长" : "永久");
            sb.AppendLine($"施加 {buffName}（{durationStr}）");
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
    /// 对指定单位使用此消耗品。
    /// 依次应用 HP/护甲/魔抗恢复，然后施加 Buff（如有）。
    /// </summary>
    /// <param name="_targetUnit">使用目标（通常是物品所属单位自身）</param>
    public void Use(Unit _targetUnit)
    {
        if (_targetUnit == null)
        {
            return;
        }

        UnitStats stats = _targetUnit.GetComponent<UnitStats>();
        BuffManager buffManager = _targetUnit.GetComponent<BuffManager>();

        // 1. HP 恢复
        if (healthRecovery > 0 && stats != null)
        {
            stats.Heal(healthRecovery);
        }

        // 2. 护甲恢复
        if (armorRecovery > 0 && stats != null)
        {
            stats.RestoreArmor(armorRecovery);
        }

        // 3. 魔抗恢复
        if (magicResistanceRecovery > 0 && stats != null)
        {
            stats.RestoreMagicResistance(magicResistanceRecovery);
        }

        // 4. 施加 Buff
        if (applyBuff && buffToApply != BuffType.None && buffManager != null)
        {
            buffManager.ApplyBuff(buffToApply, buffDuration, _targetUnit);
        }
    }
}
