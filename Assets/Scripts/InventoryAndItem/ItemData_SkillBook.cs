using UnityEngine;

/// <summary>
/// 技能书物品数据：右键使用后教授目标角色对应技能（启用其 Skill 组件）。
/// 若目标角色已有该技能且已启用，技能书不会被消耗。
/// </summary>
[CreateAssetMenu(fileName = "New Skill Book", menuName = "Data/SkillBook")]
public class ItemData_SkillBook : ItemData
{
    [Header("技能绑定")]
    [Tooltip("目标技能 C# 类名，例如 Skill_FireBall。运行时通过反射查找 Unit 上相同类型的 Skill 组件并启用。")]
    public string skillClassName;

    /// <summary>
    /// 对指定单位使用技能书：启用对应 Skill 组件。
    /// 若单位没有该技能组件、或已有该技能且已启用，返回 false（不消耗书）。
    /// </summary>
    /// <param name="_targetUnit">学习技能的目标单位</param>
    /// <returns>true = 技能已启用，可消耗书；false = 未学习（已有技能或组件缺失）</returns>
    public bool Use(Unit _targetUnit)
    {
        if (_targetUnit == null || string.IsNullOrEmpty(skillClassName))
        {
            return false;
        }

        // 反射查找 Skill 类型。无 .asmdef → 所有脚本同在 Assembly-CSharp，类名即可定位。
        System.Type skillType = System.Type.GetType(skillClassName);
        if (skillType == null)
        {
            // 回退：显式从 Skill 基类所在程序集查找
            skillType = typeof(Skill).Assembly.GetType(skillClassName);
        }

        if (skillType == null)
        {
            Debug.LogWarning($"[ItemData_SkillBook] 找不到类型 [{skillClassName}]，请检查 Inspector 中类名是否正确。");
            return false;
        }

        if (!typeof(Skill).IsAssignableFrom(skillType))
        {
            Debug.LogWarning($"[ItemData_SkillBook] [{skillClassName}] 不是 Skill 的子类，无法作为技能启用。");
            return false;
        }

        Skill skill = (Skill)_targetUnit.GetComponent(skillType);
        if (skill == null)
        {
            Debug.LogWarning($"[ItemData_SkillBook] {_targetUnit.name} 上不存在技能组件 [{skillClassName}]。");
            return false;
        }

        // 已有该技能且已启用 → 不消耗书
        if (skill.enabled)
        {
            Debug.Log($"[ItemData_SkillBook] {(object)_targetUnit.name} 已拥有技能 [{skillClassName}]，技能书未消耗。");
            return false;
        }

        skill.enabled = true;

        // 新习得技能排在末尾：找到当前最大 slotOrder，设为 max + 1
        Skill[] allSkills = _targetUnit.GetComponents<Skill>();
        int maxOrder = 0;
        for (int i = 0; i < allSkills.Length; i++)
        {
            if (allSkills[i] != skill && allSkills[i].slotOrder > maxOrder)
            {
                maxOrder = allSkills[i].slotOrder;
            }
        }
        skill.slotOrder = maxOrder + 1;

        Debug.Log($"[ItemData_SkillBook] {(object)_targetUnit.name} 习得技能 [{skillClassName}]！slotOrder = {skill.slotOrder}");
        return true;
    }

    public override string GetItemDescription()
    {
        string desc = base.GetItemDescription();
        string skillInfo = $"教授技能: {skillClassName}";

        if (string.IsNullOrEmpty(desc))
        {
            return skillInfo;
        }

        return $"{desc}\n\n{skillInfo}";
    }
}
