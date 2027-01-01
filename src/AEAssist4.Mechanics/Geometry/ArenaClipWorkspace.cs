using System.Numerics;

namespace AEAssist4.Mechanics;

/// <summary>
/// 预分配的场地几何裁切复用工作区（实例级持有，热路径零堆分配，禁止静态可变共享）。
/// </summary>
public sealed class ArenaClipWorkspace
{
    /// <summary>单个工作区缓冲可容纳的最大多边形顶点数。</summary>
    public const int MaxPolygonVertices = 128;

    /// <summary>单个乒乓池可同时容纳的最大凸多边形片数。</summary>
    public const int MaxPoolPolygons = 96;

    /// <summary>单次多边形池容量上限（每片按最大顶点数独立切槽）。</summary>
    internal const int PoolSlotStride = MaxPolygonVertices;

    internal readonly Vector2[] UnitCircle64;
    internal readonly Vector2[] UnitCircle36;

    internal readonly Vector2[] TempA = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] TempB = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] TempC = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] Subject = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] ClipPoly = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] RemA = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] RemB = new Vector2[MaxPolygonVertices];
    internal readonly Vector2[] CutOut = new Vector2[MaxPolygonVertices];

    internal readonly Vector2[] RingOuter = new Vector2[ArenaShapeClipper.HazardCircleSegments + 1];
    internal readonly Vector2[] RingInner = new Vector2[ArenaShapeClipper.HazardCircleSegments + 1];

    internal readonly Vector2[] PoolAVerts = new Vector2[MaxPoolPolygons * PoolSlotStride];
    internal readonly int[] PoolACounts = new int[MaxPoolPolygons];
    internal int PoolACount;

    internal readonly Vector2[] PoolBVerts = new Vector2[MaxPoolPolygons * PoolSlotStride];
    internal readonly int[] PoolBCounts = new int[MaxPoolPolygons];
    internal int PoolBCount;

    /// <summary>初始化固定容量裁切工作区并预计算 CCW 单位圆顶点表。</summary>
    public ArenaClipWorkspace()
    {
        UnitCircle64 = BuildUnitCircle(ArenaShapeClipper.ArenaCircleSegments);
        UnitCircle36 = BuildUnitCircle(ArenaShapeClipper.HazardCircleSegments);
    }

    internal void ResetPoolA() => PoolACount = 0;

    internal void ResetPoolB() => PoolBCount = 0;

    internal bool TryAddToPoolA(ReadOnlySpan<Vector2> poly)
        => TryAddToPool(PoolAVerts, PoolACounts, ref PoolACount, poly);

    internal bool TryAddToPoolB(ReadOnlySpan<Vector2> poly)
        => TryAddToPool(PoolBVerts, PoolBCounts, ref PoolBCount, poly);

    internal ReadOnlySpan<Vector2> GetPoolAPolygon(int index)
        => PoolAVerts.AsSpan(index * PoolSlotStride, PoolACounts[index]);

    internal ReadOnlySpan<Vector2> GetPoolBPolygon(int index)
        => PoolBVerts.AsSpan(index * PoolSlotStride, PoolBCounts[index]);

    private static bool TryAddToPool(Vector2[] verts, int[] counts, ref int polyCount, ReadOnlySpan<Vector2> poly)
    {
        if (polyCount >= MaxPoolPolygons || poly.Length < 3 || poly.Length > MaxPolygonVertices)
            return false;

        var offset = polyCount * PoolSlotStride;
        poly.CopyTo(verts.AsSpan(offset, poly.Length));
        counts[polyCount] = poly.Length;
        polyCount++;
        return true;
    }

    private static Vector2[] BuildUnitCircle(int segments)
    {
        var table = new Vector2[segments];
        var step = MathF.Tau / segments;
        for (var i = 0; i < segments; i++)
        {
            var (sin, cos) = MathF.SinCos(i * step);
            table[i] = new Vector2(cos, sin);
        }
        return table;
    }
}
