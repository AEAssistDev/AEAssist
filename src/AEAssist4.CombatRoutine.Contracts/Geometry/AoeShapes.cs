using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 世界空间里的一个封闭范围（"这一发 AoE 打在哪儿"）。形状自带原点与朝向，是冻结后的值，
/// 可以做成 <c>static readonly</c> 常量、可以丢进 <c>switch</c>、可以直接传给别人。
/// <para>
/// 唯一成员是到边界的有符号距离，其余语义（点是否命中、带 hitbox 的命中）由
/// <see cref="AoeShapeExtensions"/> 对全族声明一次。
/// </para>
/// <b>不要</b>把形状当接口字段或集合元素存（<c>IAoeShape shape = cone;</c> 会装箱）。泛型方法
/// <c>CountHostileHits&lt;TShape&gt;</c> / <c>Contains&lt;TShape&gt;</c> 走的是约束调用，不装箱，可以放心用在每帧的热路径上。
/// </summary>
public interface IAoeShape
{
    /// <summary>点到形状边界的有符号距离（负 = 在形状内）；不含实体 hitbox。
    /// 尺寸参数非法或点非有限时返回 <see cref="float.NaN"/>（此时判定一律为"没命中"，不瞎猜）。
    /// <b>正值在拐角区域是保守下界</b>（会偏小），详见各形状的 remarks。</summary>
    float Distance(Vector3 point);
}

/// <summary>圆形范围。半径从 <paramref name="Origin"/> 算起，不含原点自己的 hitbox。</summary>
public readonly record struct AoeCircle(
    // 圆心（只用 X/Z；Y 被忽略）。
    Vector3 Origin,
    // 半径（yalms，非负）。
    float RadiusYalms) : IAoeShape
{
    /// <summary>点到圆边界的有符号距离：负 = 在圆内。这是精确 SDF，不是下界。</summary>
    public float Distance(Vector3 point)
    {
        if (!AoeShapeMath.ValidSize(RadiusYalms) || !Geometry.IsFinite(point)) return float.NaN;
        var dx = point.X - Origin.X;
        var dz = point.Z - Origin.Z;
        return AoeShapeMath.Length(dx, dz) - RadiusYalms;
    }
}

/// <summary>圆环。内边界也算命中（闭区间），与"站在圈里不算被圈边打中"的直觉不同——这是游戏判定口径。</summary>
public readonly record struct AoeDonut(
    // 圆心（只用 X/Z）。
    Vector3 Origin,
    // 内半径（yalms，必须小于外半径）。
    float InnerRadiusYalms,
    // 外半径（yalms，非负）。
    float OuterRadiusYalms) : IAoeShape
{
    /// <summary>点到环边界的有符号距离：负 = 在环的实心部分；在中间的洞里或环外都是正。</summary>
    public float Distance(Vector3 point)
    {
        if (!AoeShapeMath.ValidSize(InnerRadiusYalms) || !AoeShapeMath.ValidSize(OuterRadiusYalms)
            || InnerRadiusYalms > OuterRadiusYalms || !Geometry.IsFinite(point))
            return float.NaN;
        var distance = AoeShapeMath.Length(point.X - Origin.X, point.Z - Origin.Z);
        // 两条边界各取一侧：外边界之外为正，内边界之内也为正，取较大者。
        return MathF.Max(distance - OuterRadiusYalms, InnerRadiusYalms - distance);
    }
}

/// <summary>以朝向定向的扇形（圆 ∩ 两侧边界）。这是最常用的一种：游戏里绝大多数 "正前方一片" 的技能都是它。</summary>
public readonly record struct AoeCone(
    // 顶点（只用 X/Z）。
    Vector3 Origin,
    // 中心朝向（弧度，游戏约定：方向 = (sin f, 0, cos f)）。
    float FacingRadians,
    // 半径（yalms，非负）。
    float RadiusYalms,
    // 半角（弧度，[0, π]；0 退化成一条射线，π 退化成整个圆）。
    float HalfAngleRadians) : IAoeShape
{
    /// <summary>点到扇形边界的有符号距离：负 = 在扇形内。</summary>
    public float Distance(Vector3 point)
    {
        if (!AoeShapeMath.ValidSize(RadiusYalms) || !AoeShapeMath.ValidHalfAngle(HalfAngleRadians)
            || !AoeShapeMath.ValidFacing(FacingRadians) || !Geometry.IsFinite(point))
            return float.NaN;

        var dx = point.X - Origin.X;
        var dz = point.Z - Origin.Z;
        var circleDistance = AoeShapeMath.Length(dx, dz) - RadiusYalms;

        // 两条边界线都过顶点，各自取"朝外"的法线：中心轴上的点对这两个法线的点积都是负的，
        // 所以点积为负 = 在这一侧的内侧。
        var left = AoeShapeMath.WedgeSide(dx, dz, FacingRadians + HalfAngleRadians, leftEdge: true);
        var right = AoeShapeMath.WedgeSide(dx, dz, FacingRadians - HalfAngleRadians, leftEdge: false);

        // 半角 ≤ 90° 时扇形是这两个半平面的交集，取 max；超过 90° 扇形宽过 180°，
        // 半平面的交集反而变成中间被挖掉的那块，这时要改成并集（min）。
        // 90° 处两个分支取值相同，所以这条切换是连续的。
        var wedge = HalfAngleRadians <= MathF.PI / 2 ? MathF.Max(left, right) : MathF.Min(left, right);
        return MathF.Max(circleDistance, wedge);
    }
}

/// <summary>以朝向定向的环形扇区（圆环 ∩ 扇形）：近战打不到、远一点才吃到的扇形攻击。</summary>
public readonly record struct AoeDonutSector(
    // 顶点（只用 X/Z）。
    Vector3 Origin,
    // 中心朝向（弧度，游戏约定）。
    float FacingRadians,
    // 内半径（yalms，必须小于外半径）。
    float InnerRadiusYalms,
    // 外半径（yalms，非负）。
    float OuterRadiusYalms,
    // 半角（弧度，[0, π]）。
    float HalfAngleRadians) : IAoeShape
{
    /// <summary>点到环形扇区边界的有符号距离：负 = 在里面。等于"圆环"与"扇形"两个判定的交集。</summary>
    public float Distance(Vector3 point)
    {
        var donut = new AoeDonut(Origin, InnerRadiusYalms, OuterRadiusYalms).Distance(point);
        var cone = new AoeCone(Origin, FacingRadians, OuterRadiusYalms, HalfAngleRadians).Distance(point);
        // 交集取 max；任一侧是 NaN（参数非法）就整体是 NaN。
        return float.IsNaN(donut) || float.IsNaN(cone) ? float.NaN : MathF.Max(donut, cone);
    }
}

/// <summary>以朝向定向的矩形。<paramref name="BackLengthYalms"/> 为 0 时只向朝向一侧延伸（游戏里最常见的线形）。</summary>
public readonly record struct AoeRect(
    // 原点（只用 X/Z）。
    Vector3 Origin,
    // 朝向（弧度，游戏约定；正长度沿此方向）。
    float FacingRadians,
    // 前向长度（yalms，非负）。
    float LengthYalms,
    // 半宽（yalms，非负）。
    float HalfWidthYalms,
    // 反向长度（yalms，非负，默认 0 = 不向后延伸）。
    float BackLengthYalms = 0) : IAoeShape
{
    /// <summary>点到矩形边界的有符号距离：负 = 在矩形内。
    /// <b>正值在四个拐角外会偏小</b>（"离拐角还有 1.4" 会报成 "还有 1.0"），因为两侧边界各按无限直线算。
    /// 这是保守方向——不会把不安全说成安全——但别拿它当精确余量去做"再走 N yalms 就安全"的规划。</summary>
    public float Distance(Vector3 point)
    {
        if (!AoeShapeMath.ValidSize(LengthYalms) || !AoeShapeMath.ValidSize(HalfWidthYalms) || !AoeShapeMath.ValidSize(BackLengthYalms)
            || !AoeShapeMath.ValidFacing(FacingRadians) || !Geometry.IsFinite(point))
            return float.NaN;

        AoeShapeMath.Project(Origin, FacingRadians, point, out var forward, out var side);
        return MathF.Max(
            MathF.Max(forward - LengthYalms, -forward - BackLengthYalms),
            MathF.Abs(side) - HalfWidthYalms);
    }
}

/// <summary>十字：两条互相垂直、共原点的矩形臂。游戏里 "以自身为心的十字" 类机制用得上。</summary>
public readonly record struct AoeCross(
    // 原点（只用 X/Z）。
    Vector3 Origin,
    // 朝向（弧度，游戏约定；一条臂沿此方向，另一条与之垂直）。
    float FacingRadians,
    // 臂长（yalms，非负）。
    float LengthYalms,
    // 臂的半宽（yalms，非负）。
    float HalfWidthYalms) : IAoeShape
{
    /// <summary>点到十字边界的有符号距离：负 = 在任一条臂内。
    /// 拐角区域同样偏小（见 <see cref="AoeRect.Distance"/> 的说明）。</summary>
    public float Distance(Vector3 point)
    {
        if (!AoeShapeMath.ValidSize(LengthYalms) || !AoeShapeMath.ValidSize(HalfWidthYalms)
            || !AoeShapeMath.ValidFacing(FacingRadians) || !Geometry.IsFinite(point))
            return float.NaN;

        AoeShapeMath.Project(Origin, FacingRadians, point, out var forward, out var side);
        // 两条臂各是一个矩形；并集取 min。
        var alongForward = MathF.Max(MathF.Abs(forward) - LengthYalms, MathF.Abs(side) - HalfWidthYalms);
        var alongSide = MathF.Max(MathF.Abs(side) - LengthYalms, MathF.Abs(forward) - HalfWidthYalms);
        return MathF.Min(alongForward, alongSide);
    }
}

/// <summary>线段胶囊（线段外扩一个半径）。直线型机制、以及"从 A 到 B 这条走廊"都用它。</summary>
public readonly record struct AoeCapsule(
    // 线段起点（只用 X/Z）。
    Vector3 Start,
    // 线段终点（只用 X/Z）；与起点重合时退化成圆。
    Vector3 End,
    // 半径（yalms，非负）。
    float HalfWidthYalms) : IAoeShape
{
    /// <summary>点到胶囊边界的有符号距离：负 = 在胶囊内。这是精确 SDF（到线段的距离减去半径）。</summary>
    public float Distance(Vector3 point)
    {
        if (!AoeShapeMath.ValidSize(HalfWidthYalms) || !Geometry.IsFinite(point)
            || !Geometry.IsFinite(Start) || !Geometry.IsFinite(End))
            return float.NaN;

        var abx = End.X - Start.X;
        var abz = End.Z - Start.Z;
        var lengthSquared = (abx * abx) + (abz * abz);
        var px = point.X - Start.X;
        var pz = point.Z - Start.Z;
        // 退化成一个点（起点终点重合）时 lengthSquared 为 0，直接按到该点的距离算。
        var t = lengthSquared > 0 ? Math.Clamp(((px * abx) + (pz * abz)) / lengthSquared, 0f, 1f) : 0f;
        return AoeShapeMath.Length(px - (t * abx), pz - (t * abz)) - HalfWidthYalms;
    }
}

/// <summary>形状内部的共用算式与参数校验。参数非法一律让 <c>Distance</c> 返回 NaN，
/// 由 <see cref="AoeShapeExtensions.Contains{TShape}(TShape, Vector3)"/> 体现为"没命中"——不猜、不静默取默认值。</summary>
internal static class AoeShapeMath
{
    /// <summary>尺寸类参数（半径/长度/半宽）：有限且非负。</summary>
    internal static bool ValidSize(float value) => float.IsFinite(value) && value >= 0f;

    /// <summary>朝向：有限。</summary>
    internal static bool ValidFacing(float radians) => float.IsFinite(radians);

    /// <summary>半角：有限且落在 [0, π]。</summary>
    internal static bool ValidHalfAngle(float radians) => float.IsFinite(radians) && radians >= 0f && radians <= MathF.PI;

    /// <summary>X/Z 平面上的向量长度。</summary>
    internal static float Length(float dx, float dz) => MathF.Sqrt((dx * dx) + (dz * dz));

    /// <summary>把点投到以朝向定向的局部坐标；与 <see cref="Geometry"/> 的投影同一套游戏约定。</summary>
    internal static void Project(Vector3 origin, float facing, Vector3 point, out float forward, out float side)
    {
        var dx = point.X - origin.X;
        var dz = point.Z - origin.Z;
        forward = (dx * MathF.Sin(facing)) + (dz * MathF.Cos(facing));
        side = (dx * MathF.Cos(facing)) - (dz * MathF.Sin(facing));
    }

    /// <summary>扇形某一条边界线的带符号侧距：负 = 在这条边界的内侧。
    /// 边界线过顶点、方向为 <paramref name="edgeRadians"/>；两侧法线取哪一条由 <paramref name="leftEdge"/> 决定，
    /// 取错会让扇形整体镜像——这也是只保留一处实现、不让调用方自己算的原因。</summary>
    internal static float WedgeSide(float dx, float dz, float edgeRadians, bool leftEdge)
        => leftEdge
            ? (dx * MathF.Cos(edgeRadians)) - (dz * MathF.Sin(edgeRadians))
            : (dz * MathF.Sin(edgeRadians)) - (dx * MathF.Cos(edgeRadians));
}
