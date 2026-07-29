using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 立方体坐标结构体 - 用于六边形网格的坐标系统。
/// 使用轴向坐标 (q, r) 存储，第三个坐标 s = -q - r 始终自动计算。
/// 点顶朝向 (Pointy-Top) 六边形。
/// </summary>
[Serializable]
public struct HexCoordinates : IEquatable<HexCoordinates>
{
    public int q;
    public int r;
    /// <summary>高度层级（0=最低层, 1=上一层, ...）。多层 Ground 叠放时区分不同高度的格子。</summary>
    public int heightLevel;

    /// <summary>
    /// 立方体坐标第三分量，始终满足 q + r + s = 0
    /// </summary>
    public int s => -q - r;

    public HexCoordinates(int q, int r, int heightLevel = 0)
    {
        this.q = q;
        this.r = r;
        this.heightLevel = heightLevel;
    }

    /// <summary>
    /// 偶数行的6个邻居方向偏移量（odd-r offset 布局）。
    /// </summary>
    private static readonly (int dq, int dr)[] EvenRowOffsets = new (int, int)[]
    {
        ( 1,  0), // 右
        ( 0, -1), // 上右
        (-1, -1), // 上左
        (-1,  0), // 左
        (-1,  1), // 下左
        ( 0,  1), // 下右
    };

    /// <summary>
    /// 奇数行的6个邻居方向偏移量（odd-r offset 布局）。
    /// </summary>
    private static readonly (int dq, int dr)[] OddRowOffsets = new (int, int)[]
    {
        ( 1,  0), // 右
        ( 1, -1), // 上右
        ( 0, -1), // 上左
        (-1,  0), // 左
        ( 0,  1), // 下左
        ( 1,  1), // 下右
    };

    /// <summary>
    /// 获取指定方向的邻居坐标（odd-r offset 布局，奇偶行感知）。
    /// </summary>
    public HexCoordinates GetNeighbor(int directionIndex)
    {
        directionIndex = ((directionIndex % 6) + 6) % 6;
        var offsets = (r & 1) == 0 ? EvenRowOffsets : OddRowOffsets;
        var (dq, dr) = offsets[directionIndex];
        return new HexCoordinates(q + dq, r + dr, heightLevel);
    }

    /// <summary>
    /// 计算两个六边形坐标之间的格子距离。
    /// 存储坐标为 odd-r 偏移坐标（奇数行右移半格），立方体距离公式只对
    /// 轴向/立方体坐标成立，因此必须先将两点由偏移坐标转换为立方体坐标，
    /// 否则会高估部分方向的距离（导致范围查询漏格）。
    /// </summary>
    public int DistanceTo(HexCoordinates other)
    {
        // odd-r 偏移坐标 → 立方体坐标（r - (r&1) 恒为偶数，整数除法对负数也精确）
        int aq = q - (r - (r & 1)) / 2;
        int ar = r;

        int bq = other.q - (other.r - (other.r & 1)) / 2;
        int br = other.r;

        int dq = Mathf.Abs(aq - bq);
        int dr = Mathf.Abs(ar - br);
        int ds = Mathf.Abs((-aq - ar) - (-bq - br));

        return Mathf.Max(dq, dr, ds);
    }

    public override bool Equals(object obj)
    {
        return obj is HexCoordinates other && Equals(other);
    }

    public bool Equals(HexCoordinates other)
    {
        return q == other.q && r == other.r && heightLevel == other.heightLevel;
    }

    public override int GetHashCode()
    {
        // 使用质数哈希减少碰撞
        unchecked
        {
            return (q * 397) ^ (r * 7919) ^ (heightLevel * 17389);
        }
    }

    public static bool operator ==(HexCoordinates a, HexCoordinates b) => a.Equals(b);
    public static bool operator !=(HexCoordinates a, HexCoordinates b) => !a.Equals(b);
    public static HexCoordinates operator +(HexCoordinates a, HexCoordinates b)
        => new HexCoordinates(a.q + b.q, a.r + b.r, a.heightLevel);
    public static HexCoordinates operator -(HexCoordinates a, HexCoordinates b)
        => new HexCoordinates(a.q - b.q, a.r - b.r, a.heightLevel);

    public override string ToString()
    {
        return heightLevel > 0 ? $"({q}, {r}, L{heightLevel})" : $"({q}, {r})";
    }

    /// <summary>
    /// 隐式转换到 Vector3Int，方便用作 Dictionary 键（与参考代码兼容）
    /// </summary>
    public static implicit operator Vector3Int(HexCoordinates c)
        => new Vector3Int(c.q, c.r, c.s);
}

/// <summary>
/// 六边形网格静态数学工具类。
/// 包含坐标转换、顶点计算、邻居查找、范围查询等纯函数。
/// 所有几何运算基于点顶朝向 (Pointy-Top) 六边形。
/// </summary>
public static class HexGridUtility
{
    public const float Sqrt3 = 1.7320508075688772f;

    /// <summary>
    /// 六边形外接圆半径 → 内切圆半径（中心到边的垂直距离）
    /// Pointy-top 点顶朝向：水平方向的平边距离 = sqrt(3) * 外接圆半径
    /// </summary>
    public static float InnerRadius(float hexSize) => hexSize * Sqrt3 * 0.5f;

    /// <summary>
    /// 六边形网格的水平间距（同行相邻六边形中心距离）= sqrt(3) * hexSize
    /// </summary>
    public static float HorizontalSpacing(float hexSize) => hexSize * Sqrt3;

    /// <summary>
    /// 六边形网格的垂直间距（相邻行中心距离）= 1.5 * hexSize
    /// </summary>
    public static float VerticalSpacing(float hexSize) => hexSize * 1.5f;

    /// <summary>
    /// 将六边形网格坐标转换为世界空间位置（XZ平面）。
    /// 使用偏移行布局（奇数行偏移）：偶数行左对齐，奇数行右偏移半个水平间距。
    /// </summary>
    /// <param name="q">轴向列坐标</param>
    /// <param name="r">轴向行坐标</param>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <param name="origin">网格原点世界坐标</param>
    /// <returns>世界空间中的 XZ 位置（Y = origin.y）</returns>
    public static Vector3 HexToWorld(int q, int r, float hexSize, Vector3 origin)
    {
        float hSpacing = HorizontalSpacing(hexSize);
        float vSpacing = VerticalSpacing(hexSize);

        // 偏移行：奇数行向右偏移半个水平间距
        float xOffset = (r & 1) == 1 ? hSpacing * 0.5f : 0f;

        float x = origin.x + q * hSpacing + xOffset;
        float z = origin.z + r * vSpacing;

        return new Vector3(x, origin.y, z);
    }

    /// <summary>
    /// 将世界空间位置（XZ平面）转换为最近的六边形网格坐标。
    /// 使用立方体坐标取整算法。
    /// </summary>
    public static HexCoordinates WorldToHex(Vector3 worldPos, float hexSize, Vector3 origin)
    {
        float hSpacing = HorizontalSpacing(hexSize);
        float vSpacing = VerticalSpacing(hexSize);

        // 先转换到相对于原点的位置
        float relX = worldPos.x - origin.x;
        float relZ = worldPos.z - origin.z;

        // 估算行号
        float rFloat = relZ / vSpacing;
        int rEst = Mathf.RoundToInt(rFloat);

        // 奇数行的 X 偏移
        float xOffset = ((rEst & 1) == 1) ? hSpacing * 0.5f : 0f;

        // 估算列号
        float qFloat = (relX - xOffset) / hSpacing;

        // 立方体坐标取整：(q, r, s) = (q, r, -q-r)
        return CubeRound(qFloat, rFloat, -qFloat - rFloat);
    }

    /// <summary>
    /// 立方体坐标取整算法。
    /// 将浮点立方体坐标四舍五入到最近的整数立方体坐标（保持 q+r+s=0）。
    /// </summary>
    /// <param name="heightLevel">高度层级（默认 0，调用方可通过 from/to 坐标传入以保留层级信息）</param>
    public static HexCoordinates CubeRound(float qFloat, float rFloat, float sFloat, int heightLevel = 0)
    {
        int qRound = Mathf.RoundToInt(qFloat);
        int rRound = Mathf.RoundToInt(rFloat);
        int sRound = Mathf.RoundToInt(sFloat);

        float qDiff = Mathf.Abs(qRound - qFloat);
        float rDiff = Mathf.Abs(rRound - rFloat);
        float sDiff = Mathf.Abs(sRound - sFloat);

        // 修正误差最大的分量，保持 q+r+s=0
        if (qDiff > rDiff && qDiff > sDiff)
        {
            qRound = -rRound - sRound;
        }
        else if (rDiff > sDiff)
        {
            rRound = -qRound - sRound;
        }
        // 否则 s 误差最大，不需要修正（s = -q - r 自动满足）

        return new HexCoordinates(qRound, rRound, heightLevel);
    }

    /// <summary>
    /// 获取六边形6个顶点在 XZ 平面上的位置（Y=0，用于射线检测）。
    /// 点顶朝向：顶点0在 +Z 方向（前方），逆时针排列。
    /// </summary>
    /// <param name="centerXZ">中心点在 XZ 平面的位置</param>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <returns>6个顶点在 XZ 平面的 Vector3 数组（Y=0）</returns>
    public static Vector3[] GetVertexXZPositions(Vector3 centerXZ, float hexSize)
    {
        Vector3[] vertices = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            // 匹配参考代码的角度计算：角度偏移 π/6 使顶点0在 +Z 方向
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            vertices[i] = new Vector3(
                centerXZ.x + Mathf.Cos(angle) * hexSize,
                centerXZ.y, // Y=0，仅用于 XZ 定位
                centerXZ.z + Mathf.Sin(angle) * hexSize
            );
        }
        return vertices;
    }

    /// <summary>
    /// 获取六边形6个顶点的世界空间位置（包含高度）。
    /// 点顶朝向：顶点0在 +Z 方向，逆时针排列。
    /// 每个顶点的 Y 坐标独立设置（用于斜率适应网格生成）。
    /// </summary>
    /// <param name="center">中心点世界位置</param>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <param name="vertexHeights">6个顶点各自的高度（Y坐标）</param>
    public static Vector3[] GetVertexWorldPositions(Vector3 center, float hexSize, float[] vertexHeights)
    {
        Vector3[] vertices = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.PI / 3f * i) + Mathf.PI / 6f;
            float h = (vertexHeights != null && i < vertexHeights.Length) ? vertexHeights[i] : center.y;
            vertices[i] = new Vector3(
                center.x + Mathf.Cos(angle) * hexSize,
                h,
                center.z + Mathf.Sin(angle) * hexSize
            );
        }
        return vertices;
    }

    /// <summary>
    /// 获取从中心出发，指定半径范围内的所有六边形坐标（螺旋顺序，从内到外）。
    /// 用于生成六边形形状的网格。
    /// </summary>
    public static List<HexCoordinates> GetSpiral(HexCoordinates center, int radius)
    {
        List<HexCoordinates> results = new List<HexCoordinates>();
        if (radius < 0)
        {
            return results;
        }

        for (int q = -radius; q <= radius; q++)
        {
            int rMin = Mathf.Max(-radius, -q - radius);
            int rMax = Mathf.Min(radius, -q + radius);
            for (int r = rMin; r <= rMax; r++)
            {
                results.Add(new HexCoordinates(center.q + q, center.r + r, center.heightLevel));
            }
        }
        return results;
    }

    /// <summary>
    /// 获取距离中心恰好为 radius 的环形坐标。
    /// </summary>
    public static List<HexCoordinates> GetRing(HexCoordinates center, int radius)
    {
        List<HexCoordinates> results = new List<HexCoordinates>();
        if (radius <= 0)
        {
            if (radius == 0)
            {
                results.Add(center);
            }
            return results;
        }

        // 从环形的最右侧开始
        HexCoordinates hex = center + new HexCoordinates(radius, -radius);
        // 6个方向，每个方向走 radius 步
        for (int dir = 0; dir < 6; dir++)
        {
            for (int step = 0; step < radius; step++)
            {
                results.Add(hex);
                hex = hex.GetNeighbor(dir);
            }
        }
        return results;
    }

    /// <summary>
    /// 计算从 from 到 to 的直线路径经过的所有六边形坐标（布雷森汉姆风格线性插值）。
    /// </summary>
    public static List<HexCoordinates> GetLinePoints(HexCoordinates from, HexCoordinates to)
    {
        List<HexCoordinates> results = new List<HexCoordinates>();
        int distance = from.DistanceTo(to);

        if (distance == 0)
        {
            results.Add(from);
            return results;
        }

        // 使用 N+1 个采样点进行线性插值
        for (int i = 0; i <= distance; i++)
        {
            float t = distance == 0 ? 0f : (float)i / distance;
            // 立方体坐标的线性插值
            float qFloat = Mathf.Lerp(from.q, to.q, t);
            float rFloat = Mathf.Lerp(from.r, to.r, t);
            float sFloat = Mathf.Lerp(from.s, to.s, t);
            results.Add(CubeRound(qFloat, rFloat, sFloat, from.heightLevel));
        }
        return results;
    }

    /// <summary>
    /// 验证六边形单元的斜率是否超过限制（无分配版本）。
    /// 直接传入7元素高度数组：[0]=中心高度, [1-6]=6个顶点高度。
    /// 检查中心→顶点和顶点→相邻顶点的高度差与水平距离之比。
    /// </summary>
    /// <param name="heights">7个高度采样：[0]=中心, [1-6]=6个顶点</param>
    /// <param name="hexSize">六边形外接圆半径</param>
    /// <param name="maxSlopeAngle">最大允许坡度角（度）</param>
    /// <param name="maxHeightDiff">最大允许高度差</param>
    /// <returns>true = 斜率超过限制，该格不可行走</returns>
    public static bool IsSlopeLimit(
        float[] heights,
        float hexSize,
        float maxSlopeAngle,
        float maxHeightDiff)
    {
        float centerHeight = heights[0];
        float tanMaxSlope = Mathf.Tan(Mathf.Deg2Rad * maxSlopeAngle);
        float adjacentVertexDist = hexSize; // 中心到顶点距离
        float vertexToVertexNear = hexSize * Sqrt3; // 相邻顶点距离（弦长）

        // 检查中心到每个顶点
        for (int i = 1; i <= 6; i++)
        {
            float height = Mathf.Abs(centerHeight - heights[i]);
            if (height / adjacentVertexDist > tanMaxSlope && height > maxHeightDiff)
            {
                return true;
            }
        }

        // 检查相邻顶点对
        for (int i = 1; i <= 6; i++)
        {
            int next = (i % 6) + 1;
            float height = Mathf.Abs(heights[i] - heights[next]);
            if (height / vertexToVertexNear > tanMaxSlope && height > maxHeightDiff)
            {
                return true;
            }
        }

        // 检查对角顶点对（距离2倍半径的顶点对）
        for (int i = 1; i <= 3; i++)
        {
            int opposite = i + 3;
            float height = Mathf.Abs(heights[i] - heights[opposite]);
            float dist = 2f * hexSize;
            if (height / dist > tanMaxSlope && height > maxHeightDiff)
            {
                return true;
            }
        }

        // 检查间隔1个顶点的顶点对
        for (int i = 1; i <= 6; i++)
        {
            int next2 = (i + 1) % 6 + 1;
            float height = Mathf.Abs(heights[i] - heights[next2]);
            if (height / adjacentVertexDist > tanMaxSlope && height > maxHeightDiff)
            {
                return true;
            }
        }

        return false;
    }
}
