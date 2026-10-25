using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>仅使用纯值在 X/Z 平面计算范围；所有边界均包含实体 hitbox。
/// <para>
/// 角度一律用<b>游戏约定</b>：朝向 <c>f</c> 对应方向 <c>(sin f, 0, cos f)</c>，也就是
/// <c>Atan2(d.X, d.Z)</c>。这与 <see cref="EntitySnapshot.FacingRadians"/>、
/// <see cref="PlayerSnapshot.FacingRadians"/> 拿到的游戏对象 Rotation 是同一个量，
/// 可以直接互相传递，不需要换算。
/// </para>
/// 注意这和"数学约定"（0 = +X 轴、逆时针为正）差 90°。别把数学课上算出来的角度直接喂进来。
/// </summary>
public static class Geometry
{
    /// <summary>判断三维向量各分量是否都是有限值。</summary>
    public static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    /// <summary>把弧度规范化到 [-π, π) 区间；输入非有限值时返回 false。</summary>
    public static bool TryNormalizeRadians(float radians, out float normalized)
    {
        normalized = 0;
        if (!float.IsFinite(radians)) return false;
        normalized = radians % (2 * MathF.PI);
        if (normalized >= MathF.PI) normalized -= 2 * MathF.PI;
        if (normalized < -MathF.PI) normalized += 2 * MathF.PI;
        return true;
    }

    /// <summary>朝向对应的单位方向向量（游戏约定：<c>(sin f, 0, cos f)</c>）。
    /// 不校验输入：朝向非有限值时结果也非有限，调用方需要时自行用 <see cref="IsFinite"/> 挡。</summary>
    public static Vector3 Direction(float facingRadians) =>
        new(MathF.Sin(facingRadians), 0f, MathF.Cos(facingRadians));

    /// <summary>从 <paramref name="from"/> 指向 <paramref name="to"/> 的方位角（游戏约定，落在 [-π, π)）。
    /// 两点在 X/Z 平面上重合时方位没有意义，返回 false 而不是假装是 0。</summary>
    public static bool TryBearing(Vector3 from, Vector3 to, out float bearingRadians)
    {
        bearingRadians = 0;
        if (!IsFinite(from) || !IsFinite(to)) return false;
        var dx = to.X - from.X;
        var dz = to.Z - from.Z;
        if (dx == 0 && dz == 0) return false;
        return TryNormalizeRadians(MathF.Atan2(dx, dz), out bearingRadians);
    }

    /// <summary>从 <paramref name="fromRadians"/> 转到 <paramref name="toRadians"/> 的最短带符号转角，
    /// 落在 [-π, π)：正数表示沿增角方向转，负数表示反向转。用来决定"往哪边转更近"。</summary>
    public static bool TryShortestTurn(float fromRadians, float toRadians, out float deltaRadians) =>
        TryNormalizeRadians(toRadians - fromRadians, out deltaRadians);

    /// <summary>角度相对区间 <c>[min, max]</c> 的带符号距离（弧度）：区间内为 0，
    /// 偏向 <paramref name="minRadians"/> 一侧为正、偏向 <paramref name="maxRadians"/> 一侧为负，
    /// 取更近的那一侧。区间按增角方向从 min 扫到 max，跨 ±π 由实现负责绕。</summary>
    public static bool TryDistanceToRange(float radians, float minRadians, float maxRadians, out float distanceRadians)
    {
        distanceRadians = 0;
        if (!TryNormalizeRadians(radians, out var angle) || !TryNormalizeRadians(minRadians, out var min) || !TryNormalizeRadians(maxRadians, out var max))
            return false;

        // 区间长度与"从 min 出发已经走了多远"，两者都折到 [0, 2π) 才有可比性。
        if (!TryNormalizeRadians(max - min, out var rawSpan) || !TryNormalizeRadians(angle - min, out var rawOffset))
            return false;
        var span = rawSpan < 0 ? rawSpan + (2 * MathF.PI) : rawSpan;
        var offset = rawOffset < 0 ? rawOffset + (2 * MathF.PI) : rawOffset;

        if (offset <= span) return true; // 落在区间内（含两端）
        var toMin = (2 * MathF.PI) - offset; // 沿增角方向绕到 min 的距离
        var toMax = offset - span;           // 沿减角方向退到 max 的距离
        distanceRadians = toMin <= toMax ? toMin : -toMax;
        return true;
    }

    /// <summary>区间 <c>[min, max]</c> 内离给定角度最近的合法角度；本来就在区间内时原样返回（规范化后）。
    /// 与 <see cref="TryDistanceToRange"/> 同一套区间语义。</summary>
    public static bool TryClosestInRange(float radians, float minRadians, float maxRadians, out float closestRadians)
    {
        closestRadians = 0;
        if (!TryDistanceToRange(radians, minRadians, maxRadians, out var distance)
            || !TryNormalizeRadians(radians, out var angle)
            || !TryNormalizeRadians(minRadians, out var min)
            || !TryNormalizeRadians(maxRadians, out var max))
            return false;

        closestRadians = distance > 0 ? min : distance < 0 ? max : angle;
        return true;
    }

    /// <summary>返回按 ObjectId 稳定排序的命中实体，不选择执行目标。
    /// 形状类判定请用 <see cref="AoeShapeExtensions.Contains{TShape}(TShape, in EntitySnapshot)"/>——那个不分配，
    /// 这个会建 List 和数组，别放进每帧热路径。</summary>
    public static EntitySnapshot[] StableHits(ReadOnlySpan<EntitySnapshot> entities, Func<EntitySnapshot, bool> membership)
    {
        ArgumentNullException.ThrowIfNull(membership);
        var hits = new List<EntitySnapshot>();
        foreach (var entity in entities) if (membership(entity)) hits.Add(entity);
        hits.Sort(static (left, right) => left.ObjectId.CompareTo(right.ObjectId));
        return hits.ToArray();
    }
}
