using System.Collections.Generic;
using UnityEngine;

public class SkillSlotUIContainer : MonoBehaviour
{
    public static SkillSlotUIContainer Instance { get; private set; }

    /// <summary>存储所有子组件中的 SkillSlotUI</summary>
    public List<SkillSlotUI> skillSlots { get; private set; }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("SkillSlotUIContainer: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }

        // 自动收集所有子对象上的 SkillSlotUI 组件
        skillSlots = new List<SkillSlotUI>();
        GetComponentsInChildren<SkillSlotUI>(true, skillSlots);

        if (skillSlots.Count == 0)
        {
            Debug.LogWarning("SkillSlotUIContainer: 未在子对象中找到任何 SkillSlotUI 组件，请检查层级结构。");
        }
    }

    private void Start()
    {
        // 启动时尝试刷新一次 UI
        RefreshAllSlots();
    }

    /// <summary>
    /// 遍历当前选中单位的所有技能，依次将 skillUI 图标填入子槽位中。
    /// 技能不足时清空多余槽位。
    /// </summary>
    public void RefreshAllSlots()
    {
        if (UnitManager.Instance == null)
        {
            return;
        }

        Unit selectedUnit = UnitManager.Instance.GetSelectedUnit();
        if (selectedUnit == null)
        {
            // 没有选中单位：清空所有槽位
            for (int i = 0; i < skillSlots.Count; i++)
            {
                if (skillSlots[i] != null)
                {
                    skillSlots[i].SetSkill(null);
                }
            }
            return;
        }

        Skill[] allSkills = selectedUnit.GetComponents<Skill>();

        // 过滤：只显示已启用且非被动的技能
        List<Skill> activeSkills = new List<Skill>();
        for (int i = 0; i < allSkills.Length; i++)
        {
            if (allSkills[i].enabled && !allSkills[i].IsPassive)
            {
                activeSkills.Add(allSkills[i]);
            }
        }

        // 按 slotOrder 升序排列（数值越小越靠前）
        activeSkills.Sort((a, b) => a.slotOrder.CompareTo(b.slotOrder));

        for (int i = 0; i < skillSlots.Count; i++)
        {
            if (skillSlots[i] == null)
            {
                continue;
            }

            if (i < activeSkills.Count)
            {
                skillSlots[i].SetSkill(activeSkills[i]);
            }
            else
            {
                skillSlots[i].SetSkill(null);
            }
        }
    }
}
