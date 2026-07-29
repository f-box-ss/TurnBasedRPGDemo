using UnityEngine;

/// <summary>
/// 六边形网格静态生成器。
/// 支持三种模式：
/// 1. GenerateSlopeMesh()       — 坡度适应网格：每个顶点独立高度，贴合地形斜面
/// 2. GenerateFlatMesh()        — 平面网格：所有顶点在同一高度
/// 3. GenerateOutlineRingMesh() — 坡度适应边框环：用于格子白色边框
///
/// 顶点布局（点顶朝向，7顶点扇三角化）：
///   v0 = 中心点
///   v1 = 前方顶点 (+Z)，角度 π/2
///   v2 = 前左顶点，角度 5π/6
///   v3 = 后左顶点，角度 7π/6
///   v4 = 后方顶点，角度 3π/2
///   v5 = 后右顶点，角度 11π/6
///   v6 = 前右顶点，角度 13π/6
///
/// 三角形索引（逆时针，18个）：(0,1,2), (0,2,3), (0,3,4), (0,4,5), (0,5,6), (0,6,1)
/// </summary>
public static class HexMeshGenerator
{
    /// <summary>
    /// 生成适应坡度的六边形网格。
    /// 中心点和6个外围顶点各自拥有独立的高度（Y坐标），
    /// 生成的网格会在斜面上倾斜，贴合地形。
    /// </summary>
    /// <param name="centerPoint">中心点世界位置（包含地形高度）</param>
    /// <param name="vertexPoints">6个顶点世界位置（各自包含地形高度）</param>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <param name="name">网格名称（用于调试）</param>
    /// <returns>生成的 Mesh 对象</returns>
    public static Mesh GenerateSlopeMesh(
        Vector3 centerPoint,
        Vector3[] vertexPoints,
        float hexSize,
        string name = "HexSlopeMesh")
    {
        Mesh mesh = new Mesh();
        mesh.name = name;

        if (vertexPoints == null || vertexPoints.Length != 6)
        {
            Debug.LogError("HexMeshGenerator: vertexPoints must be an array of exactly 6 Vector3 values.");
            return mesh;
        }

        // 7个顶点：中心 + 6个外围顶点
        Vector3[] vertices = new Vector3[7];
        // 全部转换为相对于中心点的本地坐标（用于 Mesh 顶点数组）
        vertices[0] = Vector3.zero; // 中心

        for (int i = 0; i < 6; i++)
        {
            vertices[i + 1] = vertexPoints[i] - centerPoint;
        }

        // 18个三角形索引（6个三角形 × 3个索引）
        // 扇三角化：从中心向外围顶点
        int[] triangles = new int[18];
        for (int i = 0; i < 6; i++)
        {
            int current = i + 1;
            int next = (i + 1) % 6 + 1;
            triangles[i * 3] = 0;          // 中心
            triangles[i * 3 + 1] = current;   // 当前顶点
            triangles[i * 3 + 2] = next;      // 下一个顶点（逆时针，从上方可见）
        }

        // UV映射：XZ平面投影，归一化到 [0, 1] 范围
        Vector2[] uvs = new Vector2[7];
        uvs[0] = new Vector2(0.5f, 0.5f); // 中心UV
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            float u = Mathf.Cos(angle) * 0.5f + 0.5f;
            float v = Mathf.Sin(angle) * 0.5f + 0.5f;
            uvs[i + 1] = new Vector2(u, v);
        }

        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.uv = uvs;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        return mesh;
    }

    /// <summary>
    /// 生成平面（无坡度）六边形网格。
    /// 所有顶点在同一高度，中心在原点。
    /// </summary>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <param name="name">网格名称</param>
    public static Mesh GenerateFlatMesh(float hexSize, string name = "HexFlatMesh")
    {
        Mesh mesh = new Mesh();
        mesh.name = name;

        Vector3[] vertices = new Vector3[7];
        int[] triangles = new int[18];

        // 中心点
        vertices[0] = Vector3.zero;

        // 6个外围顶点（在XZ平面）
        for (int i = 1; i <= 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            vertices[i] = new Vector3(
                Mathf.Cos(angle) * hexSize,
                0f,
                Mathf.Sin(angle) * hexSize
            );
        }

        // 扇三角化（逆时针，从+Y可见）
        for (int i = 0; i < 6; i++)
        {
            int current = i + 1;
            int next = (i + 1) % 6 + 1;
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = current;
            triangles[i * 3 + 2] = next;
        }

        // UV
        Vector2[] uvs = new Vector2[7];
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            uvs[i + 1] = new Vector2(
                Mathf.Cos(angle) * 0.5f + 0.5f,
                Mathf.Sin(angle) * 0.5f + 0.5f
            );
        }

        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.uv = uvs;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        return mesh;
    }

    /// <summary>
    /// 生成坡度适应的六边形边框环网格（跟随地形）。
    ///
    /// 内圈顶点（6个）位于六边形格子的实际周长顶点位置（跟随地形高度）。
    /// 外圈顶点（6个）从对应内圈顶点沿径向向外延伸 outlineWidth，保持相同高度。
    ///
    /// 通过 vertexHits 参数控制每条边是否生成三角形：
    /// 边 i（连接顶点 i 和 i+1）只在 vertexHits[i] 和 vertexHits[i+1]
    /// 均为 true（都命中地形）时才生成，否则该边框段隐藏。
    /// 这解决了桥边缘格子边框悬空的问题。
    ///
    /// 12个顶点（6个外圈 + 6个内圈），最多12个三角形（6条边 × 2个三角形）。
    /// </summary>
    /// <param name="centerPoint">格子中心世界位置</param>
    /// <param name="vertexPoints">6个周长顶点的世界位置（含地形高度）</param>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <param name="outlineWidth">边框宽度（世界单位）</param>
    /// <param name="vertexHits">6个顶点的地形命中标志。为 null 时所有边均可见</param>
    /// <param name="name">网格名称</param>
    /// <returns>坡度适应边框环 Mesh。若没有有效边则返回空网格</returns>
    public static Mesh GenerateOutlineRingMesh(
        Vector3 centerPoint,
        Vector3[] vertexPoints,
        float hexSize,
        float outlineWidth,
        bool[] vertexHits = null,
        string name = "HexOutlineRing")
    {
        Mesh mesh = new Mesh();
        mesh.name = name;

        if (vertexPoints == null || vertexPoints.Length != 6)
        {
            Debug.LogError("HexMeshGenerator: vertexPoints must be an array of exactly 6 Vector3 values.");
            return mesh;
        }

        // 12个顶点：外圈 [0-5] + 内圈 [6-11]（始终生成全部顶点）
        Vector3[] vertices = new Vector3[12];
        for (int i = 0; i < 6; i++)
        {
            Vector3 innerLocal = vertexPoints[i] - centerPoint;
            vertices[i + 6] = innerLocal;

            Vector3 dirXZ = new Vector3(innerLocal.x, 0f, innerLocal.z);
            float len = dirXZ.magnitude;
            if (len > 0.0001f)
            {
                dirXZ /= len;
            }

            vertices[i] = innerLocal + dirXZ * outlineWidth;
        }

        // 确定每条边是否有效：两个端点都必须命中地形
        int validEdges = 0;
        bool[] edgeValid = new bool[6];
        if (vertexHits != null && vertexHits.Length == 6)
        {
            for (int i = 0; i < 6; i++)
            {
                int next = (i + 1) % 6;
                if (vertexHits[i] && vertexHits[next])
                {
                    edgeValid[i] = true;
                    validEdges++;
                }
            }
        }
        else
        {
            // 无命中数据 → 所有边可见
            for (int i = 0; i < 6; i++)
            {
                edgeValid[i] = true;
            }
            validEdges = 6;
        }

        // 只为有效边生成三角形
        int[] triangles = new int[validEdges * 6];
        int triIdx = 0;
        for (int i = 0; i < 6; i++)
        {
            if (!edgeValid[i])
            {
                continue;
            }

            int outer_i = i;
            int outer_next = (i + 1) % 6;
            int inner_i = i + 6;
            int inner_next = (i + 1) % 6 + 6;

            int t = triIdx;
            triangles[t] = outer_i;
            triangles[t + 1] = inner_i;
            triangles[t + 2] = outer_next;

            triangles[t + 3] = inner_i;
            triangles[t + 4] = inner_next;
            triangles[t + 5] = outer_next;
            triIdx += 6;
        }

        // UV
        Vector2[] uvs = new Vector2[12];
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            float u = Mathf.Cos(angle) * 0.5f + 0.5f;
            float v = Mathf.Sin(angle) * 0.5f + 0.5f;
            uvs[i] = new Vector2(u, v);
            uvs[i + 6] = new Vector2(u, v);
        }

        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.uv = uvs;

        if (validEdges > 0)
        {
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
        }

        return mesh;
    }

    /// <summary>
    /// 原地更新已有网格的顶点位置（避免分配新网格对象）。
    /// 用于编辑器中快速刷新，不产生 GC 分配。
    /// </summary>
    /// <param name="mesh">要更新的已存在网格</param>
    /// <param name="centerPoint">中心点世界位置</param>
    /// <param name="vertexPoints">6个顶点世界位置</param>
    public static void UpdateMeshVertices(
        Mesh mesh,
        Vector3 centerPoint,
        Vector3[] vertexPoints)
    {
        if (mesh == null || vertexPoints == null || vertexPoints.Length != 6)
        {
            return;
        }

        Vector3[] vertices = mesh.vertices;
        if (vertices.Length != 7)
        {
            // 顶点数不匹配，重建
            vertices = new Vector3[7];
        }

        vertices[0] = Vector3.zero;
        for (int i = 0; i < 6; i++)
        {
            vertices[i + 1] = vertexPoints[i] - centerPoint;
        }

        mesh.vertices = vertices;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

}
