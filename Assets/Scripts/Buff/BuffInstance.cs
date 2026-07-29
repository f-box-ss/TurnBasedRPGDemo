using System.Collections.Generic;

/// <summary>
/// Buff/Debuff 运行时实例：记录类型、剩余时间与来源。
/// 由 BuffManager 管理生命周期，BuffEffects 负责具体效果逻辑。
/// </summary>
public class BuffInstance
{
    /// <summary>Buff 类型</summary>
    public BuffType type;

    /// <summary>剩余持续时间（秒）。回合制每回合减 6s，即时制每满 6s 减 6s</summary>
    public float remainingDuration;

    /// <summary>施加时的初始总时长（秒），用于计算倒计时圆环 fillAmount = remainingDuration / initialDuration</summary>
    public float initialDuration;

    /// <summary>施加此 Buff 的 Unit（可为 null）</summary>
    public Unit sourceUnit;

    /// <summary>即时制下累计计时器（秒），达到 6s 时减一回合时长 + 触发 Tick 效果</summary>
    public float turnTimer;

    /// <summary>
    /// 自定义数据容器，供 BuffEffects 的 onApply/onTick/onRemove 之间传递状态。
    /// 例如：腐蚀 Buff 用此存储当前护甲/魔抗削减量，以便 Tick 时替换与 Remove 时还原。
    /// </summary>
    public Dictionary<string, object> customData;

    public BuffInstance(BuffType _type, float _duration, Unit _sourceUnit = null)
    {
        type = _type;
        remainingDuration = _duration;
        initialDuration = _duration;
        sourceUnit = _sourceUnit;
        turnTimer = 0f;
        customData = new Dictionary<string, object>();
    }
}
