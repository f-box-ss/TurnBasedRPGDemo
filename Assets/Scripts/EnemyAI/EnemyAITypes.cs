using UnityEngine;

/// <summary>
/// 技能 AI 寻敌结果：描述技能对施法者的最佳目标位置及命中数据。
/// 由 Skill.EvaluateBestAITarget() 返回，EnemyAI 在此基础上应用评分公式。
/// </summary>
public struct EnemyAISkillTarget
{
    /// <summary>施法目标世界坐标</summary>
    public Vector3 castWorldPosition;

    /// <summary>技能可命中的敌方单位数量</summary>
    public int enemyTargetCount;

    /// <summary>施法者到目标格的距离（格数）</summary>
    public int pathDistance;

    /// <summary>预设目标单位（近战技能需攻击的敌人；远程/aoe 为 null）</summary>
    public Unit targetUnit;

    /// <summary>是否为合法目标</summary>
    public bool isValid;

    /// <summary>创建一个无效结果（isValid = false）</summary>
    public static EnemyAISkillTarget Invalid => new EnemyAISkillTarget
    {
        castWorldPosition = Vector3.zero,
        enemyTargetCount = 0,
        pathDistance = 0,
        targetUnit = null,
        isValid = false
    };
}

/// <summary>
/// AI 评分后的候选行动（技能或移动）。
/// 由 EnemyAI 的评分流程填充，选出最佳行动后执行。
/// </summary>
public struct ScoredAction
{
    /// <summary>使用的技能（null 表示移动行动）</summary>
    public Skill skill;

    /// <summary>技能施放目标世界位置</summary>
    public Vector3 castWorldPosition;

    /// <summary>移动目标坐标</summary>
    public HexCoordinates moveDestination;

    /// <summary>综合评分</summary>
    public int score;

    /// <summary>true = 技能行动，false = 移动行动</summary>
    public bool isSkillAction;

    /// <summary>技能可命中的敌人数量</summary>
    public int enemyTargetCount;

    /// <summary>到目标格的路径距离（格数）</summary>
    public int pathDistance;

    /// <summary>预设目标单位（仅近战技能使用）</summary>
    public Unit targetUnit;
}
