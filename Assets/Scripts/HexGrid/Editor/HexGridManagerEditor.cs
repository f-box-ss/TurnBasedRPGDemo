using UnityEditor;
using UnityEngine;

/// <summary>
/// HexGridManager 的自定义 Inspector 面板。
///
/// 功能：
/// - "Scan Terrain" 按钮：扫描地形并生成六边形网格（支持 Undo）
/// - "Clear Grid" 按钮：清除所有格子（支持 Undo）
/// - "Refresh Outlines" 按钮：刷新边框可见性
/// - 实时显示网格统计信息
/// - 便捷的网格尺寸快捷设置
/// </summary>
[CustomEditor(typeof(HexGridManager))]
public class HexGridManagerEditor : Editor
{
    private HexGridManager _manager;

    private bool _showStats = true;

    private void OnEnable()
    {
        _manager = (HexGridManager)target;
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        // === 标题 ===
        EditorGUILayout.Space(5);
        EditorGUILayout.LabelField("六边形网格系统", EditorStyles.boldLabel);
        EditorGUILayout.Space(5);

        // 运行模式警告
        if (Application.isPlaying)
        {
            EditorGUILayout.HelpBox(
                "Play Mode：网格查询 API 可用。如需修改网格参数，请退出 Play Mode 后重新扫描。",
                MessageType.Info);
        }

        // === 网格统计（如果有格子） ===
        if (_manager.AllCells != null && _manager.AllCells.Count > 0)
        {
            _showStats = EditorGUILayout.Foldout(_showStats, "网格统计", true);
            if (_showStats)
            {
                EditorGUI.indentLevel++;
                int totalCount = _manager.AllCells.Count;
                int walkableCount = 0;
                foreach (var c in _manager.AllCells)
                {
                    if (c != null && c.walkable)
                    {
                        walkableCount++;
                    }
                }
                int blockedCount = totalCount - walkableCount;
                int edgeCount = _manager.GetEdgeCells().Count;

                EditorGUILayout.LabelField("格子总数", totalCount.ToString());
                EditorGUILayout.LabelField("可通行", $"{walkableCount} ({(float)walkableCount / totalCount * 100f:F1}%)");
                EditorGUILayout.LabelField("不可通行", $"{blockedCount} ({(float)blockedCount / totalCount * 100f:F1}%)");
                EditorGUILayout.LabelField("边缘格子", edgeCount.ToString());
                EditorGUILayout.LabelField("六边形半径", $"{_manager.hexSize:F2}");

                // 获取网格的实际边界
                if (_manager.AllCells.Count > 0)
                {
                    int minQ = int.MaxValue, maxQ = int.MinValue;
                    int minR = int.MaxValue, maxR = int.MinValue;
                    foreach (var cell in _manager.AllCells)
                    {
                        if (cell == null)
                        {
                            continue;
                        }
                        var c = cell.Coordinates;
                        if (c.q < minQ)
                        {
                            minQ = c.q;
                        }
                        if (c.q > maxQ)
                        {
                            maxQ = c.q;
                        }
                        if (c.r < minR)
                        {
                            minR = c.r;
                        }
                        if (c.r > maxR)
                        {
                            maxR = c.r;
                        }
                    }
                    EditorGUILayout.LabelField("坐标范围 Q", string.Format("[{0}, {1}]", minQ, maxQ));
                    EditorGUILayout.LabelField("坐标范围 R", string.Format("[{0}, {1}]", minR, maxR));
                }

                EditorGUI.indentLevel--;
            }
            EditorGUILayout.Space(5);
        }

        // === 主要操作按钮 ===
        EditorGUILayout.BeginHorizontal();

        GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f);
        if (GUILayout.Button("🔍 Scan Terrain", GUILayout.Height(35)))
        {
            if (CheckGroundLayerExists())
            {
                Undo.RecordObject(_manager, "Scan Hex Grid");
                _manager.ScanTerrain();
            }
        }

        GUI.backgroundColor = new Color(0.9f, 0.4f, 0.4f);
        if (GUILayout.Button("🗑 Clear Grid", GUILayout.Height(35)))
        {
            if (EditorUtility.DisplayDialog("Clear Grid",
                $"确定要清除所有 {_manager.AllCells.Count} 个格子吗？\n此操作可以通过 Undo 撤销。",
                "确定", "取消"))
            {
                Undo.RecordObject(_manager, "Clear Hex Grid");
                _manager.ClearGrid();
            }
        }

        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();

        // 辅助按钮
        EditorGUILayout.BeginHorizontal();

        if (GUILayout.Button("↻ Refresh Outlines"))
        {
            _manager.ApplyOutlineVisibilityToAll();
        }

        if (_manager.AllCells.Count > 0 && GUILayout.Button("📋 Select All Cells"))
        {
            GameObject[] cellGOs = new GameObject[_manager.AllCells.Count];
            for (int i = 0; i < _manager.AllCells.Count; i++)
            {
                if (_manager.AllCells[i] != null)
                {
                    cellGOs[i] = _manager.AllCells[i].gameObject;
                }
            }
            Selection.objects = cellGOs;
        }

        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(10);

        // === 快捷网格尺寸 ===
        EditorGUILayout.LabelField("快捷网格尺寸", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        int[] presetSizes = { 5, 10, 15, 20, 30, 50 };
        foreach (int size in presetSizes)
        {
            GUI.backgroundColor = new Color(0.7f, 0.8f, 1f);
            if (GUILayout.Button($"{size}×{size}"))
            {
                Undo.RecordObject(_manager, "Set Grid Size");
                _manager.gridCols = size;
                _manager.gridRows = size;
                EditorUtility.SetDirty(_manager);
            }
        }
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(10);

        // === 默认 Inspector 属性 ===
        EditorGUILayout.LabelField("参数配置", EditorStyles.boldLabel);
        DrawDefaultInspector();

        EditorGUILayout.Space(10);

        // === 提示信息 ===
        EditorGUILayout.HelpBox(
            "使用说明：\n" +
            "1. 确保场景中存在 Ground 图层的对象\n" +
            "2. 设置六边形大小和网格尺寸\n" +
            "3. 点击「Scan Terrain」生成网格\n" +
            "4. 在 Scene 视图中查看生成的六边形网格\n" +
            "5. 选中单个格子可在 Inspector 中查看详细信息",
            MessageType.Info);

        // === 应用修改 ===
        serializedObject.ApplyModifiedProperties();

        if (GUI.changed)
        {
            EditorUtility.SetDirty(_manager);
        }
    }

    /// <summary>
    /// 检查 Ground 图层是否存在
    /// </summary>
    private bool CheckGroundLayerExists()
    {
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0)
        {
            EditorUtility.DisplayDialog("缺少 Ground 图层",
                "未找到 'Ground' 图层！\n\n" +
                "请执行以下步骤：\n" +
                "1. 选择任意 GameObject\n" +
                "2. 在 Inspector 中点击 Layer 下拉菜单\n" +
                "3. 选择 'Add Layer...'\n" +
                "4. 在空白的 User Layer 中填写 'Ground'\n" +
                "5. 将地形对象的 Layer 设置为 'Ground'\n\n" +
                "或者，在 HexGridManager 的 Ground Layer Mask 中手动指定包含地形的层。",
                "确定");
            return false;
        }
        return true;
    }

    /// <summary>
    /// 场景视图中的额外 GUI
    /// </summary>
    private void OnSceneGUI()
    {
        if (_manager == null || _manager.AllCells == null || _manager.AllCells.Count == 0)
        {
            return;
        }

        // 在 Scene 视图中显示网格原点标签
        Handles.BeginGUI();
        Vector3 originScreenPos = HandleUtility.WorldToGUIPoint(_manager.gridOrigin);
        if (originScreenPos.z > 0)
        {
            GUI.Label(new Rect(originScreenPos.x - 50, originScreenPos.y - 20, 100, 20),
                "Grid Origin", EditorStyles.miniLabel);
        }
        Handles.EndGUI();

        // 显示选中的格子信息
        if (Selection.activeGameObject != null)
        {
            HexCell selectedCell = Selection.activeGameObject.GetComponent<HexCell>();
            if (selectedCell != null)
            {
                Handles.BeginGUI();
                Vector3 cellScreenPos = HandleUtility.WorldToGUIPoint(selectedCell.worldCenter);
                if (cellScreenPos.z > 0)
                {
                    string info = $"({selectedCell.Coordinates.q}, {selectedCell.Coordinates.r})\n" +
                                  $"Walkable: {selectedCell.walkable}\n" +
                                  $"Slope: {selectedCell.slopeAngle:F1}°";
                    GUI.Box(new Rect(cellScreenPos.x - 60, cellScreenPos.y - 40, 120, 45),
                        info, EditorStyles.helpBox);
                }
                Handles.EndGUI();
            }
        }
    }
}
