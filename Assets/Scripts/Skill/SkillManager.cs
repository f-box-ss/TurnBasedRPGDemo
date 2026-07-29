using UnityEngine;

public class SkillManager : MonoBehaviour
{
    public static SkillManager Instance { get; private set; }

    [SerializeField]
    private SkillSlotUIContainer skillSlotUIContainer;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("SkillManager: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }
    }

    private void Start()
    {
        // 游戏开始时刷新技能 UI，展示初始选中单位的技能
        RefreshSkillUI();
    }

    /// <summary>
    /// 刷新技能槽 UI，读取当前选中单位的所有技能图标并显示。
    /// </summary>
    public void RefreshSkillUI()
    {
        if (skillSlotUIContainer == null)
        {
            Debug.LogWarning("SkillManager: skillSlotUIContainer 未在 Inspector 中赋值，技能 UI 不会刷新。");
            return;
        }

        skillSlotUIContainer.RefreshAllSlots();
    }
}
