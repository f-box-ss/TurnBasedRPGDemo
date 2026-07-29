using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单个六边形格子的存档记录。
///
/// 同时保存两类数据：
/// 1. Transform（position / eulerAngles / localScale）——用户要求持久化的格子变换；
/// 2. 重建网格所需的最小地形数据（heightSamples / vertexHitFlags / 通行属性）——
///    因为格子的 Mesh 是由 HexCell.GenerateMesh 从 worldCenter + heightSamples
///    程序化生成的，仅存 Transform 无法还原出可见、可点击的网格。
///
/// 全部字段均为 JsonUtility 可序列化类型（Vector3 / float[] / bool[] / 基元）。
/// </summary>
[System.Serializable]
public class HexCellSaveData
{
    // ---- 坐标标识 ----
    public int q;
    public int r;
    public int heightLevel;
    public int cellId;

    // ---- Transform（世界空间）----
    public Vector3 position;
    public Vector3 eulerAngles;
    public Vector3 localScale;

    // ---- 网格重建所需地形数据 ----
    /// <summary>中心 + 6 顶点高度采样，长度应为 7</summary>
    public float[] heightSamples;
    /// <summary>6 个顶点是否命中地形，长度应为 6</summary>
    public bool[] vertexHitFlags;

    // ---- 通行 / 显示属性 ----
    public bool walkable;
    public bool slopeLimit;
    public float moveCost;
    public float slopeAngle;
}

/// <summary>
/// 整张六边形网格的存档数据（HexGridManager 生成的网格）。
/// 作为 GameData 的一个字段随存档系统一并写入 persistentDataPath 下的存档文件。
/// </summary>
[System.Serializable]
public class HexGridSaveData
{
    /// <summary>是否包含有效网格数据（无数据时读档不重建，保留场景现有网格）</summary>
    public bool hasData;

    // ---- 网格级参数（重建时用于计算网格尺寸）----
    public float hexSize = 1.0f;
    public float cellSpacing = 0.03f;
    public Vector3 gridOrigin;

    /// <summary>所有格子的存档记录</summary>
    public List<HexCellSaveData> cells = new List<HexCellSaveData>();
}
