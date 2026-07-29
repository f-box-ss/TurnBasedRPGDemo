using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 单位 unitId 修复工具。
///
/// 背景：所有单位是同一个 Unit.prefab 的多个实例。历史上若 unitId 被写进 prefab 资产，
/// 会导致所有实例继承同一个 id，存档时多个角色的背包互相覆盖
/// （表现：只有个别角色的背包被保存，且落在错误的角色身上）。
///
/// 本工具扫描当前打开场景中的所有 Unit，为 id 为空或重复的实例分配全新唯一 id，
/// 并清空 prefab 资产上残留的 id，从根源杜绝冲突。
/// </summary>
public static class UnitIdFixer
{
    [MenuItem("Tools/存档/修复单位 UnitId（去重）")]
    [System.Obsolete]

    private static void FixUnitIdsInScene()
    {
        // 先清空 prefab 资产上可能残留的 unitId，防止新实例继续继承
        ClearPrefabUnitIds();

        Unit[] units = Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
        if (units == null || units.Length == 0)
        {
            EditorUtility.DisplayDialog("修复 UnitId", "当前场景未找到任何 Unit。", "确定");
            return;
        }

        HashSet<string> usedIds = new HashSet<string>();
        int assignedCount = 0;

        foreach (Unit unit in units)
        {
            // SerializedObject 持有原生内存并实现 IDisposable，用 using 确保释放，消除未释放告警
            using SerializedObject so = new(unit);
            SerializedProperty idProp = so.FindProperty("unitId");
            if (idProp == null)
            {
                continue;
            }

            string current = idProp.stringValue;

            // 为空、或与已见过的 id 重复 → 分配新 id
            bool needNew = string.IsNullOrEmpty(current) || usedIds.Contains(current);
            if (needNew)
            {
                string newId = System.Guid.NewGuid().ToString();
                idProp.stringValue = newId;
                so.ApplyModifiedProperties();
                usedIds.Add(newId);
                assignedCount++;
                EditorUtility.SetDirty(unit);
            }
            else
            {
                usedIds.Add(current);
            }
        }

        // 标记场景为脏并提示保存
        if (assignedCount > 0)
        {
            UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        }

        string msg = $"共扫描 {units.Length} 个单位，重新分配了 {assignedCount} 个唯一 UnitId。\n\n" +
                     "请记得 Ctrl+S 保存场景，并删除旧存档（SaveManager 组件右键 \"Delete Save file\"）后再进 Play 测试。";
        EditorUtility.DisplayDialog("修复 UnitId", msg, "确定");
        Debug.Log("[UnitIdFixer] " + msg);
    }

    /// <summary>清空 Unit / UnitEnemy prefab 资产上残留的 unitId，避免新实例继承。</summary>
    private static void ClearPrefabUnitIds()
    {
        string[] guids = AssetDatabase.FindAssets("t:Prefab");
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null)
            {
                continue;
            }

            Unit unit = go.GetComponent<Unit>();
            if (unit == null)
            {
                continue;
            }

            // 同样用 using 释放 SerializedObject
            using SerializedObject so = new(unit);
            SerializedProperty idProp = so.FindProperty("unitId");
            if (idProp != null && !string.IsNullOrEmpty(idProp.stringValue))
            {
                idProp.stringValue = "";
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(go);
                Debug.Log($"[UnitIdFixer] 已清空 prefab 资产上的 unitId：{path}");
            }
        }

        AssetDatabase.SaveAssets();
    }
}
