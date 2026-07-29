using System.Collections.Generic;
using UnityEngine;

/// <summary>伤害类别：Physic = 物理伤害（仅 PhysicalDamage + Strength），Magic = 魔法伤害（仅对应元素 + Intelligence）</summary>
public enum DamageCategory
{
    Physic,
    Magic
}

/// <summary>魔法伤害子类型：决定使用哪个元素伤害属性（fireDamage / iceDamage / poisonDamage / arcaneDamage）</summary>
public enum MagicDamageType
{
    Fire,
    Ice,
    Poison,
    Arcane
}

[RequireComponent(typeof(Unit))]
public class Skill : MonoBehaviour
{
    [SerializeField] protected int cooldownRound;
    [SerializeField] protected int skillCastDistance;
    [SerializeField] protected Sprite skillUI;
    [SerializeField] protected int actionPointCost;

    [Header("施法时间")]
    [Tooltip("技能施法总时长（秒）。AI 使用此时间控制行动节奏，防止过快循环导致卡死。")]
    [SerializeField] protected float skillCastDuration = 4f;

    [Header("伤害类型")]
    [Tooltip("Physic = 物理伤害（仅 PhysicalDamage + Strength）。Magic = 魔法伤害（仅对应元素 + Intelligence）。")]
    [SerializeField] protected DamageCategory damageCategory = DamageCategory.Physic;

    [Tooltip("仅当 DamageCategory 为 Magic 时生效，决定使用哪个元素伤害属性（Fire/Ice/Poison）。")]
    [SerializeField] protected MagicDamageType magicDamageType = MagicDamageType.Fire;

    /// <summary>技能伤害类别（公开只读）</summary>
    public DamageCategory SkillDamageCategory => damageCategory;

    /// <summary>技能魔法子类型（公开只读）</summary>
    public MagicDamageType SkillMagicDamageType => magicDamageType;

    [Header("UI 排序")]
    [Tooltip("技能槽排序优先级（越小越靠前）。初始技能在 Inspector 中设定，技能书习得的技能自动排在末尾。")]
    [SerializeField] public int slotOrder;

    [Header("技能描述")]
    [TextArea(3, 6)]
    [Tooltip("技能描述文本（支持 TMP 富文本标签如 <b>、<color>）。鼠标悬浮 SkillSlotUI 时显示。\nAP/冷却/距离 由下方序列化字段自动追加，无需手写。")]
    [SerializeField] protected string skillDescription;

    [Header("AI 评分")]
    [Tooltip("AI 技能评分基础值。数值越高越优先使用。\n子类可重写 GetSkillValue() 实现动态评分（如 Adrenaline、FakeHealth 等），\n纯静态评分的技能直接使用此字段值，在 Inspector 中自由调整即可。")]
    [SerializeField] protected int aiSkillValue = 100;

    /// <summary>即时制下 1 回合冷却 = 6 秒（公开常量，供 UI 等外部参考）</summary>
    public const float RealTimeCooldownPerRound = 6f;

    /// <summary>当前剩余冷却回合数（运行时追踪）</summary>
    private int currentCooldown;

    /// <summary>即时制下冷却计时器（累计 deltaTime，达到 6 秒减 1 回合冷却）</summary>
    private float cooldownTimer;

    /// <summary>当前剩余冷却回合数（公开只读）</summary>
    public int CurrentCooldown
    {
        get { return currentCooldown; }
    }

    /// <summary>技能 UI 图标（公开只读）</summary>
    public Sprite SkillUI => skillUI;

    /// <summary>技能施法距离（公开只读）</summary>
    public int SkillCastDistance => skillCastDistance;

    /// <summary>技能行动点消耗（公开只读）</summary>
    public int ActionPointCost => actionPointCost;

    /// <summary>技能施法总时长（秒），供 CastState 读取以控制动画/计时器节奏</summary>
    public float SkillCastDuration => skillCastDuration;

    protected virtual void Start()
    {
        currentCooldown = 0;
    }

    /// <summary>
    /// 判断技能是否可以对指定世界位置施放。
    /// 检查冷却状态、AP 是否足够、目标位置是否在技能施法范围内。
    /// </summary>
    /// <param name="_castPosition">施放目标的世界坐标</param>
    /// <returns>true 表示可以施放</returns>
    public virtual bool CanUseSkill(Vector3 _castPosition)
    {
        // 冷却中不可施放
        if (currentCooldown > 0)
        {
            return false;
        }

        // 检查 AP 是否足够（回合制下）
        if (actionPointCost > 0)
        {
            Unit unit = GetComponent<Unit>();
            if (unit != null)
            {
                UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
                if (ap != null && !ap.CanAfford(actionPointCost))
                {
                    return false;
                }
            }
        }

        // 检查目标位置是否在施法范围内
        if (!IsValidCastGridPosition(_castPosition))
        {
            return false;
        }

        return true;
    }

    public virtual void UseSkill(Vector3 _castPosition)
    {
        if (!CanUseSkill(_castPosition))
        {
            return;
        }

        // 消耗 AP
        if (actionPointCost > 0)
        {
            Unit unit = GetComponent<Unit>();
            if (unit != null)
            {
                UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
                if (ap != null)
                {
                    ap.ConsumeAP(actionPointCost);
                }
            }
        }

        // 进入冷却
        currentCooldown = cooldownRound;
    }

    /// <summary>
    /// 获取冷却进度（0~1），用于 UI 冷却遮罩的 FillAmount。
    /// 回合制：当前冷却回合 / 总冷却回合，回合边界跳变。
    /// 即时制：在 6s 窗口内平滑插值（与 Buff 倒计时圆环逻辑一致）。
    /// </summary>
    /// <returns>0 = 冷却完毕/无冷却，1 = 刚进入冷却</returns>
    public float GetCooldownProgress()
    {
        if (currentCooldown <= 0 || cooldownRound <= 0)
        {
            return 0f;
        }

        // 即时制：扣除 6s 窗口内已流逝的时间，使遮罩平滑减少
        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.RealTime)
        {
            float effectiveRemaining = currentCooldown * RealTimeCooldownPerRound - cooldownTimer;
            float total = cooldownRound * RealTimeCooldownPerRound;
            return Mathf.Clamp01(effectiveRemaining / total);
        }

        // 回合制
        return (float)currentCooldown / cooldownRound;
    }

    /// <summary>
    /// 获取冷却剩余回合文字（如 "2"）。无冷却时返回空串。
    /// </summary>
    public string GetCooldownText()
    {
        if (currentCooldown <= 0)
        {
            return "";
        }

        return currentCooldown.ToString();
    }

    /// <summary>
    /// 每回合开始时调用：冷却回合数 -1。
    /// 由 TurnManager 在单位回合开始时调用（回合制）。
    /// </summary>
    public void DecrementCooldown()
    {
        if (currentCooldown > 0)
        {
            currentCooldown--;
        }
    }

    /// <summary>
    /// 即时制下每帧调用：累计时间，每满 6 秒冷却回合数 -1。
    /// 由 GameModeManager.Update() 在即时制下驱动。
    /// </summary>
    /// <param name="_deltaTime">本帧时间增量</param>
    public void UpdateCooldownRealTime(float _deltaTime)
    {
        if (currentCooldown <= 0)
        {
            cooldownTimer = 0f;
            return;
        }

        cooldownTimer += _deltaTime;
        while (cooldownTimer >= RealTimeCooldownPerRound)
        {
            cooldownTimer -= RealTimeCooldownPerRound;
            currentCooldown--;
            if (currentCooldown <= 0)
            {
                currentCooldown = 0;
                cooldownTimer = 0f;
                break;
            }
        }
    }

    /// <summary>
    /// 获取技能的基础评分值。子类可重写以设定不同优先级或动态评分。
    /// AI 评分系统中的基础分，默认读取 Inspector 中 aiSkillValue 字段（可在编辑器自由调整）。
    /// </summary>
    public virtual int GetSkillValue()
    {
        return aiSkillValue;
    }

    /// <summary>
    /// 获取技能效果半径（格数）。
    /// 0 = 单目标（默认），>0 = AoE 范围。
    /// AI 评分系统使用此值统计施法位置周围的敌人数量。
    /// </summary>
    public virtual int GetEffectRadius()
    {
        return 0;
    }

    /// <summary>
    /// 获取 AOE 施法预览半径（格数），用于在吟唱时于鼠标落点显示范围高亮。
    /// 返回 &lt; 0 表示该技能非 AOE、无需范围预览（默认）。
    /// 子类若使用带 Projectile_AOE 的弹体，应重写此方法返回弹体的 DamageRange。
    /// </summary>
    public virtual int GetAoePreviewRadius()
    {
        return -1;
    }

    /// <summary>
    /// 技能是否需要吟唱阶段（ChantState）。
    /// 远程技能默认需要吟唱以选择目标；近战技能覆写为 false，
    /// 在 IdleState 中直接选目标，然后移动到目标旁施放。
    /// </summary>
    public virtual bool RequiresChanting
    {
        get { return true; }
    }

    #region 施法范围高亮

    /// <summary>当前高亮的格子列表，用于清除时还原。子类可扩展以追加额外高亮。</summary>
    protected List<HexCell> highlightedCells = new List<HexCell>();

    /// <summary>
    /// 由 UnitChantState 在基础高亮完成后调用的钩子。
    /// 子类可重写以追加技能特有的范围预览层（如弹体范围伤害的黄色预览）。
    /// 子类应将额外高亮的格子加入 _extraCells，由 UnitChantState 统一清理。
    /// 注意：格子已在基础高亮中启用 Outline，此处只需设置材质。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    /// <param name="_extraCells">将额外高亮格添加到此列表，供 UnitChantState 退出时清理</param>
    public virtual void OnHighlightExtraCells(Unit _caster, List<HexCell> _extraCells) { }

    /// <summary>
    /// 显示技能施法范围高亮。
    /// 范围内有敌人的格子标红，无线人的格子标紫。
    /// 同时启用格子的 Outline（默认隐藏状态），确保高亮可见。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    public virtual void ShowCastRange(Unit _caster)
    {
        ClearCastRange();

        if (HexGridManager.Instance == null)
        {
            return;
        }

        if (_caster == null)
        {
            return;
        }

        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            _caster.currentGridPos, skillCastDistance);

        for (int i = 0; i < cellsInRange.Count; i++)
        {
            HexCell cell = cellsInRange[i];
            if (cell == null)
            {
                continue;
            }

            bool hasEnemy = HasEnemyAtCell(cell.Coordinates, _caster);
            if (hasEnemy)
            {
                cell.SetOutlineMaterial(HexCell.GetRedOutlineMaterial());
            }
            else
            {
                cell.SetOutlineMaterial(HexCell.GetPurpleOutlineMaterial());
            }

            // 启用 Outline（默认网格边框已被隐藏）
            cell.SetOutlineVisible(true);

            highlightedCells.Add(cell);
        }
    }

    /// <summary>
    /// 清除施法范围高亮，还原所有格子的边框材质并隐藏 Outline。
    /// </summary>
    public virtual void ClearCastRange()
    {
        for (int i = 0; i < highlightedCells.Count; i++)
        {
            HexCell cell = highlightedCells[i];
            if (cell != null)
            {
                cell.ResetOutlineMaterial();
                // 隐藏 Outline，回到无默认边框的状态
                cell.SetOutlineVisible(false);
            }
        }

        highlightedCells.Clear();
    }

    /// <summary>
    /// 判断指定网格坐标上是否存在与施法者对立的存活单位。
    /// </summary>
    /// <param name="_coords">网格坐标</param>
    /// <param name="_caster">施法者 Unit</param>
    /// <returns>true 表示该格子上有敌方单位</returns>
    protected bool HasEnemyAtCell(HexCoordinates _coords, Unit _caster)
    {
        if (UnitManager.Instance == null)
        {
            return false;
        }

        if (_caster == null)
        {
            return false;
        }

        bool casterIsEnemy = _caster.GetIsEnemy();

        for (int i = 0; i < UnitManager.Instance.units.Count; i++)
        {
            Unit u = UnitManager.Instance.units[i];
            if (u == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            // 阵营不同且在同一格子上
            if (u.GetIsEnemy() != casterIsEnemy && u.currentGridPos == _coords)
            {
                return true;
            }
        }

        return false;
    }

    #endregion

    /// <summary>
    /// 获取施放此技能后应进入的 UnitState。
    /// 子类重写以关联各自的 CastState。
    /// </summary>
    /// <returns>对应的施法状态，默认返回 null</returns>
    public virtual UnitState GetCastState()
    {
        return null;
    }

    public virtual bool IsValidCastGridPosition(Vector3 _castPosition)
    {
        // 获取技能所属的单位
        Unit unit = GetComponent<Unit>();
        if (unit == null)
        {
            Debug.LogWarning("Skill: 未找到所属 Unit 组件。");
            return false;
        }

        if (HexGridManager.Instance == null)
        {
            return false;
        }

        // 将世界坐标转换为六边形网格坐标
        HexCoordinates castCoords = HexGridManager.Instance.GetGridPosition(_castPosition);
        HexCoordinates unitCoords = unit.currentGridPos;

        // 六边形切比雪夫距离 = 环数（0=同格, 1=相邻一圈, 2=两圈 ...）
        int distance = castCoords.DistanceTo(unitCoords);
        if (distance > skillCastDistance)
        {
            return false;
        }

        return true;
    }

    #region AI 寻敌

    /// <summary>
    /// AI 评估该技能对施法者的最佳施法目标。
    /// 默认实现适用于圆形范围技能（MagicMissile、FireBall 等）：
    /// 遍历施法范围内的所有格子，统计效果半径内敌人数量，
    /// 优先命中敌人最多的格子，平局时选距离最近的。
    ///
    /// 子类可重写以实现自定义寻敌逻辑（如 JumpStun 的矩形波束）。
    /// </summary>
    /// <param name="_caster">施法者 Unit</param>
    /// <returns>最佳施法目标信息；无合法目标时 isValid = false</returns>
    public virtual EnemyAISkillTarget EvaluateBestAITarget(Unit _caster)
    {
        if (_caster == null || HexGridManager.Instance == null)
        {
            return EnemyAISkillTarget.Invalid;
        }

        HexCoordinates casterPos = _caster.currentGridPos;
        int effectRadius = GetEffectRadius();

        // 获取施法范围内的所有网格
        List<HexCell> candidateCells = HexGridManager.Instance.GetCellsInRange(
            casterPos, skillCastDistance);

        int bestEnemyCount = 0;
        int bestDist = int.MaxValue;
        Vector3 bestWorldPos = Vector3.zero;
        Unit bestTargetUnit = null;

        for (int i = 0; i < candidateCells.Count; i++)
        {
            HexCell cell = candidateCells[i];
            if (cell == null)
            {
                continue;
            }

            Vector3 worldPos = cell.worldCenter;

            // 技能合法性检查（距离 + 目标存在性）
            if (!CanUseSkill(worldPos))
            {
                continue;
            }

            // 统计该位置技能效果范围内的敌人数量
            int enemyCount = CountEnemyUnitsInRange(cell.Coordinates, effectRadius, _caster);

            if (enemyCount <= 0)
            {
                continue;
            }

            int dist = casterPos.DistanceTo(cell.Coordinates);

            // 优先命中敌人多，平局选距离近
            bool isBetter = (enemyCount > bestEnemyCount)
                || (enemyCount == bestEnemyCount && dist < bestDist);

            if (isBetter)
            {
                bestEnemyCount = enemyCount;
                bestDist = dist;
                bestWorldPos = worldPos;
                // 单目标技能（effectRadius = 0）：记录目标单位
                bestTargetUnit = FindEnemyUnitAtCell(cell.Coordinates, _caster);
            }
        }

        if (bestEnemyCount <= 0)
        {
            return EnemyAISkillTarget.Invalid;
        }

        return new EnemyAISkillTarget
        {
            castWorldPosition = bestWorldPos,
            enemyTargetCount = bestEnemyCount,
            pathDistance = bestDist,
            targetUnit = bestTargetUnit,
            isValid = true
        };
    }

    /// <summary>
    /// 统计以 _center 为中心、_radius 范围内的敌对阵营存活单位数量。
    /// </summary>
    /// <param name="_center">中心网格坐标</param>
    /// <param name="_radius">效果半径（格数），0 = 仅检查该格</param>
    /// <param name="_caster">施法者 Unit（用于判断阵营）</param>
    /// <returns>范围内的敌对阵营存活单位数量</returns>
    protected int CountEnemyUnitsInRange(HexCoordinates _center, int _radius, Unit _caster)
    {
        if (UnitManager.Instance == null || _caster == null)
        {
            return 0;
        }

        List<Unit> allUnits = UnitManager.Instance.units;
        if (allUnits == null || allUnits.Count == 0)
        {
            return 0;
        }

        bool casterIsEnemy = _caster.GetIsEnemy();
        int count = 0;

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit u = allUnits[i];
            if (u == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            // 同阵营跳过
            if (u.GetIsEnemy() == casterIsEnemy)
            {
                continue;
            }

            if (u.currentGridPos.DistanceTo(_center) <= _radius)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 统计按行分组的六边形坐标中有多少个格子存在敌对阵营存活单位。
    /// 用于方向性技能（如 JumpStun 矩形波束）的命中数评估。
    /// </summary>
    /// <param name="_cellRows">按行分组的格子坐标</param>
    /// <param name="_caster">施法者 Unit（用于判断阵营）</param>
    /// <returns>存在敌对阵营存活单位的格子数量</returns>
    protected int CountEnemiesInCells(List<List<HexCoordinates>> _cellRows, Unit _caster)
    {
        if (_cellRows == null || _cellRows.Count == 0) return 0;
        if (UnitManager.Instance == null || _caster == null) return 0;

        List<Unit> allUnits = UnitManager.Instance.units;
        if (allUnits == null || allUnits.Count == 0) return 0;

        bool casterIsEnemy = _caster.GetIsEnemy();
        int count = 0;
        HashSet<HexCoordinates> counted = new HashSet<HexCoordinates>();

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit u = allUnits[i];
            if (u == null) continue;

            // 跳过死亡的
            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            // 同阵营跳过
            if (u.GetIsEnemy() == casterIsEnemy) continue;

            if (counted.Contains(u.currentGridPos)) continue;

            for (int r = 0; r < _cellRows.Count; r++)
            {
                var row = _cellRows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    if (row[c] == u.currentGridPos)
                    {
                        count++;
                        counted.Add(u.currentGridPos);
                        r = _cellRows.Count; // break outer loop
                        break;
                    }
                }
            }
        }

        return count;
    }

    /// <summary>
    /// 在指定网格坐标上查找与施法者阵营对立的存活单位。
    /// </summary>
    /// <param name="_coords">网格坐标</param>
    /// <param name="_caster">施法者 Unit</param>
    /// <returns>找到的敌对 Unit；未找到时返回 null</returns>
    private Unit FindEnemyUnitAtCell(HexCoordinates _coords, Unit _caster)
    {
        if (UnitManager.Instance == null || _caster == null)
        {
            return null;
        }

        bool casterIsEnemy = _caster.GetIsEnemy();

        for (int i = 0; i < UnitManager.Instance.units.Count; i++)
        {
            Unit u = UnitManager.Instance.units[i];
            if (u == null) continue;

            UnitStats stats = u.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            if (u.GetIsEnemy() != casterIsEnemy && u.currentGridPos == _coords)
            {
                return u;
            }
        }

        return null;
    }

    /// <summary>
    /// AI 执行阶段：该技能在 ReadyToAttackState 中是否需要先移动到目标旁才能施放。
    /// 默认 false（方向/远程技能直接施放）。近战技能（SwordSlash）重写为 true。
    /// </summary>
    public virtual bool RequiresMoveToTarget
    {
        get { return false; }
    }

    /// <summary>
    /// 技能是否以友方单位为目标（Buff/治疗类）。
    /// 影响 ChantState 的高亮色（绿=友方，而非默认的红=敌方）和点击判定逻辑。
    /// 默认 false。
    /// </summary>
    public virtual bool TargetsFriendlies
    {
        get { return false; }
    }

    /// <summary>
    /// 是否为被动技能。被动技能不显示在技能槽 UI 中，由事件驱动自动触发。
    /// 默认 false。
    /// </summary>
    public virtual bool IsPassive
    {
        get { return false; }
    }

    #endregion

    #region 技能描述（悬浮提示）

    /// <summary>
    /// 技能描述文本。鼠标悬浮 SkillSlotUI 时由 HoverTooltip 显示。
    ///
    /// 默认实现：取 Inspector 中 skillDescription 字段的内容（支持 TMP 富文本），
    /// 然后自动追加 AP/冷却/距离统计行。若 skillDescription 为空则仅显示统计行。
    ///
    /// 子类可重写以在描述与统计行之间插入动态信息（如 AOE 半径）。
    /// 子类应调用 base.GetSkillDescription() 或 GetStatLine() 保留统计行。
    /// </summary>
    public virtual string GetSkillDescription()
    {
        string desc = string.IsNullOrEmpty(skillDescription) ? "" : skillDescription;
        string stats = GetStatLine();

        if (string.IsNullOrEmpty(desc))
        {
            return stats;
        }

        return $"{desc}\n\n{stats}";
    }

    /// <summary>
    /// 自动生成的统计行（AP / 冷却 / 距离）。
    /// 子类可在 override 中调用此方法获取统计文本。
    /// </summary>
    protected string GetStatLine()
    {
        string cd = cooldownRound > 0 ? $"{cooldownRound} 回合" : "无冷却";
        string ap = actionPointCost > 0 ? actionPointCost.ToString() : "无消耗";
        string range = skillCastDistance > 0 ? $"{skillCastDistance} 格" : "自身";

        return $"AP: {ap}  冷却: {cd}\n距离: {range}";
    }

    #endregion
}
