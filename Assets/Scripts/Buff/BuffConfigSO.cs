using UnityEngine;

/// <summary>
/// Buff/Debuff 数值配置 ScriptableObject。
/// 每种 BuffType 对应一个资产文件，放在 Resources/BuffConfigs/ 下。
/// Inspector 中可编辑所有数值字段，无需修改代码。
/// </summary>
[CreateAssetMenu(fileName = "Buff_New", menuName = "Data/Buff Config")]
public class BuffConfigSO : ScriptableObject
{
    [Header("基础")]
    [Tooltip("对应的 Buff 类型")]
    public BuffType type;

    [Header("时间")]
    [Tooltip("默认持续时间（秒），1 回合 = 6s")]
    public float defaultDuration = 6f;

    [Tooltip("最大堆叠时间（秒），超出后 clamp 到此值")]
    public float maxDuration = 18f;

    [Tooltip("是否为永久 Buff（不受回合/时间影响，仅在死亡时移除）")]
    public bool isPermanent;

    [Header("描述")]
    [TextArea(2, 6)]
    [Tooltip("Buff 悬浮提示描述文本（支持 TMP 富文本标签）")]
    public string description;

    [Tooltip("是否为负面效果（Debuff）。会被群体治疗等技能清除")]
    public bool isDebuff;

    [Header("互斥")]
    [Tooltip("与该 Buff 互斥的类型列表（施加时会移除冲突 Buff）")]
    public BuffType[] conflictsWith;

    [Header("属性修正")]
    [Tooltip("护甲有效性（0~1）。1 = 全效，0.8 = 仅 80% 有效。多重时取最小值")]
    [Range(0f, 1f)]
    public float armorEffectiveness = 1f;

    [Tooltip("闪避数值加成（可正可负）。多重时取总和")]
    public int evasionBonus;

    [Tooltip("移动距离惩罚（格数）。正值扣减 MoveDistance。多重时取最大值")]
    public int moveDistancePenalty;

    [Header("增益/Buff 数值")]
    [Tooltip("最大生命值加成（FalseLife 使用）")]
    public int healthBonus;

    [Tooltip("护甲加成（StoneShield 固定值，与百分比同时存在时百分比优先）")]
    public int armorBonus;

    [Tooltip("魔抗加成（StoneShield 固定值，与百分比同时存在时百分比优先）")]
    public int magicResistanceBonus;

    [Tooltip("护甲加成百分比（0~1）。StoneShield 使用，> 0 时优先于固定值，基于目标最大护甲计算")]
    [Range(0f, 1f)]
    public float armorBonusPercent;

    [Tooltip("魔抗加成百分比（0~1）。StoneShield 使用，> 0 时优先于固定值，基于目标最大魔抗计算")]
    [Range(0f, 1f)]
    public float magicResistanceBonusPercent;

    [Header("减益/Debuff 数值")]
    [Tooltip("每回合削减当前护甲的百分比（0~1）。Corrosion 使用")]
    [Range(0f, 1f)]
    public float armorReductionPercent;

    [Tooltip("每回合削减当前魔抗的百分比（0~1）。Corrosion 使用")]
    [Range(0f, 1f)]
    public float magicResistanceReductionPercent;

    [Tooltip("灼烧伤害 = 施加者 FireDamage × 此百分比。1.0 = 100%。Burning 使用")]
    [Range(0f, 5f)]
    public float fireDamagePercent = 1f;
}
