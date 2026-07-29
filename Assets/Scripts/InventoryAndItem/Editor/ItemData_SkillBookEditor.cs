using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// ItemData_SkillBook 的自定义 Inspector：
/// 将 skillClassName 从手写字符串替换为下拉列表，列出项目中所有 Skill 子类供选择。
/// </summary>
[CustomEditor(typeof(ItemData_SkillBook))]
public class ItemData_SkillBookEditor : Editor
{
    /// <summary>缓存的全类型名列表（如 "Skill_FireBall"）</summary>
    private static List<string> cachedTypeNames;

    /// <summary>缓存的下拉显示名列表（同上，仅用类名）</summary>
    private static List<string> cachedDisplayNames;

    private static bool cacheBuilt;

    private void OnEnable()
    {
        BuildCache();
    }

    /// <summary>使用 TypeCache 扫描所有 Skill 非抽象子类，构建下拉选项列表。</summary>
    private static void BuildCache()
    {
        if (cacheBuilt)
        {
            return;
        }

        cachedTypeNames = new List<string>();
        cachedDisplayNames = new List<string>();

        // TypeCache 扫描所有程序集中的 Skill 子类
        System.Type[] derivedTypes = TypeCache.GetTypesDerivedFrom<Skill>()
            .Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition)
            .OrderBy(t => t.Name)
            .ToArray();

        foreach (System.Type t in derivedTypes)
        {
            cachedTypeNames.Add(t.Name);
            cachedDisplayNames.Add(t.Name);
        }

        cacheBuilt = true;
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        // 遍历所有序列化属性，将 skillClassName 替换为下拉框
        SerializedProperty prop = serializedObject.GetIterator();
        prop.NextVisible(true); // 跳过 Script 引用行

        while (prop.NextVisible(false))
        {
            if (prop.name == "skillClassName")
            {
                DrawSkillClassPopup(prop);
            }
            else
            {
                EditorGUILayout.PropertyField(prop, true);
            }
        }

        serializedObject.ApplyModifiedProperties();
    }

    private static void DrawSkillClassPopup(SerializedProperty _prop)
    {
        int currentIndex = cachedTypeNames.IndexOf(_prop.stringValue);

        // 当前值为空或不在列表中 → 显示 "（未选择）"
        if (currentIndex < 0)
        {
            // 在列表头部插入一个空选项
            List<string> options = new List<string>(cachedDisplayNames.Count + 1);
            options.Add("（未选择）");
            options.AddRange(cachedDisplayNames);

            int newIndex = EditorGUILayout.Popup("技能类型", 0, options.ToArray());
            _prop.stringValue = newIndex > 0 ? cachedTypeNames[newIndex - 1] : "";
        }
        else
        {
            int newIndex = EditorGUILayout.Popup("技能类型", currentIndex, cachedDisplayNames.ToArray());
            if (newIndex != currentIndex)
            {
                _prop.stringValue = cachedTypeNames[newIndex];
            }
        }
    }

    /// <summary>
    /// 当 Inspector 中的值变更后，强制重新构建缓存（热重载等场景）。
    /// </summary>
    [UnityEditor.Callbacks.DidReloadScripts]
    private static void OnScriptsReloaded()
    {
        cacheBuilt = false;
    }
}
