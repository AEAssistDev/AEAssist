using System.Collections.Immutable;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 场地边界形状类别。
/// </summary>
public enum ArenaBoundsKind : byte
{
    /// <summary>无固定场地边界（例如迷宫走廊，交由局部可行走缓存判定）。</summary>
    Unbounded = 0,

    /// <summary>圆形场地。</summary>
    Circle = 1,

    /// <summary>可旋转矩形场地。</summary>
    Rect = 2,

    /// <summary>凸多边形场地（按顺时针或逆时针凸包顶点存储）。</summary>
    ConvexPolygon = 3,

    /// <summary>组合场地（外边界减去若干内部挖空洞，支持环形/带坑平台）。</summary>
    Composite = 4
}

/// <summary>
/// 统一可行走域查询接口（用于场地边界或滚动走廊缓存的多态消费）。
/// 热路径推荐直接使用值类型 <see cref="WalkableDomain"/> 以避免虚派发与装箱。
/// </summary>
public interface IWalkableDomain
{
    /// <summary>判断玩家在给定时刻立于 <paramref name="point"/> 是否合法可行走。</summary>
    bool ContainsWalkable(Vector2 point, float nowSec, float extraMargin = 0f);

    /// <summary>将任意点投影到最近合法可行走位置。</summary>
    Vector2 ClampWalkable(Vector2 point, float nowSec, float extraMargin = 0f);

    /// <summary>查询包围盒；若无固定边界则以 <paramref name="fallbackCenter"/> 为中心外扩返回。</summary>
    void GetSearchAabb(Vector2 fallbackCenter, float fallbackHalfExtent, out Vector2 min, out Vector2 max);
}

/// <summary>
/// 统一场地边界不可变值描述，支持圆形、旋转矩形、凸多边形与带洞组合场地。
/// 区分 FFXIV 地形边缘 0.5y 玩家碰撞内缩与 AOE 0y 质点判定。
/// 坐标系约定：<see cref="Vector2.X"/> = 世界 X，<see cref="Vector2.Y"/> = 世界 Z；
/// 朝向弧度沿用游戏约定 <c>(sin f, cos f)</c>。
/// </summary>
public readonly struct ArenaBounds : IWalkableDomain
{
    /// <summary>FFXIV 玩家角色与场地边缘/掉崖碰撞的默认内缩半径（yalms）。AOE 受击判定为 0y 质点。</summary>
    public const float DefaultPlayerEdgeInsetYalms = 0.5f;

    private readonly ImmutableArray<Vector2> _vertices;
    private readonly ImmutableArray<ArenaBounds> _holes;

    private ArenaBounds(
        ArenaBoundsKind kind,
        Vector2 center,
        float param1,
        float param2,
        float rotationRadians,
        float playerEdgeInsetYalms,
        ImmutableArray<Vector2> vertices,
        ImmutableArray<ArenaBounds> holes)
    {
        Kind = kind;
        Center = center;
        Param1 = param1;
        Param2 = param2;
        RotationRadians = rotationRadians;
        PlayerEdgeInsetYalms = playerEdgeInsetYalms;
        _vertices = vertices;
        _holes = holes;
    }

    /// <summary>场地边界形状类别。</summary>
    public ArenaBoundsKind Kind { get; }

    /// <summary>场地中心（X, Z）。</summary>
    public Vector2 Center { get; }

    /// <summary>圆形半径或矩形半宽（沿本地 X 轴，即朝向右侧方向）。</summary>
    public float Param1 { get; }

    /// <summary>矩形半长（沿本地 Z 轴，即朝向正前方）。</summary>
    public float Param2 { get; }

    /// <summary>旋转矩形朝向（弧度，游戏约定 <c>(sin f, cos f)</c>）。</summary>
    public float RotationRadians { get; }

    /// <summary>玩家碰撞边界内缩量（默认 0.5y）。</summary>
    public float PlayerEdgeInsetYalms { get; }

    /// <summary>凸多边形顶点（非多边形时为空）。</summary>
    public ImmutableArray<Vector2> Vertices => _vertices.IsDefault ? ImmutableArray<Vector2>.Empty : _vertices;

    /// <summary>组合场地内部洞列表（非组合时为空）。</summary>
    public ImmutableArray<ArenaBounds> Holes => _holes.IsDefault ? ImmutableArray<ArenaBounds>.Empty : _holes;

    /// <summary>是否为无界域。</summary>
    public bool IsUnbounded => Kind == ArenaBoundsKind.Unbounded;

    /// <summary>创建无固定边界的场地描述。</summary>
    public static ArenaBounds CreateUnbounded() =>
        new(ArenaBoundsKind.Unbounded, Vector2.Zero, 0f, 0f, 0f, 0f, default, default);

    /// <summary>创建圆形场地。</summary>
    public static ArenaBounds CreateCircle(
        Vector2 center,
        float radiusYalms,
        float playerEdgeInsetYalms = DefaultPlayerEdgeInsetYalms) =>
        new(
            ArenaBoundsKind.Circle,
            center,
            MathF.Max(0f, radiusYalms),
            0f,
            0f,
            MathF.Max(0f, playerEdgeInsetYalms),
            default,
            default);

    /// <summary>创建可旋转矩形场地。<paramref name="halfWidthYalms"/> 对应侧向半宽，<paramref name="halfLengthYalms"/> 对应前向半长。</summary>
    public static ArenaBounds CreateRect(
        Vector2 center,
        float halfWidthYalms,
        float halfLengthYalms,
        float rotationRadians = 0f,
        float playerEdgeInsetYalms = DefaultPlayerEdgeInsetYalms) =>
        new(
            ArenaBoundsKind.Rect,
            center,
            MathF.Max(0f, halfWidthYalms),
            MathF.Max(0f, halfLengthYalms),
            rotationRadians,
            MathF.Max(0f, playerEdgeInsetYalms),
            default,
            default);

    /// <summary>创建凸多边形场地（自动按质心极角规范化为逆时针顺序）。</summary>
    public static ArenaBounds CreateConvexPolygon(
        ReadOnlySpan<Vector2> vertices,
        float playerEdgeInsetYalms = DefaultPlayerEdgeInsetYalms)
    {
        if (vertices.Length < 3)
            return CreateUnbounded();

        var centroid = Vector2.Zero;
        for (var i = 0; i < vertices.Length; i++)
            centroid += vertices[i];
        centroid /= vertices.Length;

        var copy = new Vector2[vertices.Length];
        vertices.CopyTo(copy);

        // 规范化为标准逆时针（在 X-Z 平面上签名为正面积），便于统一内向法线。
        var signedArea2 = 0f;
        for (var i = 0; i < copy.Length; i++)
        {
            var a = copy[i];
            var b = copy[(i + 1) % copy.Length];
            signedArea2 += (a.X * b.Y) - (b.X * a.Y);
        }

        if (signedArea2 < 0f)
            Array.Reverse(copy);

        var maxRadius = 0f;
        for (var i = 0; i < copy.Length; i++)
            maxRadius = MathF.Max(maxRadius, Vector2.Distance(centroid, copy[i]));

        return new ArenaBounds(
            ArenaBoundsKind.ConvexPolygon,
            centroid,
            maxRadius,
            0f,
            0f,
            MathF.Max(0f, playerEdgeInsetYalms),
            ImmutableArray.Create(copy),
            default);
    }

    /// <summary>创建带内部不可站立挖空区域的组合场地（外轮廓必须为非无界场地）。</summary>
    public static ArenaBounds CreateComposite(
        ArenaBounds outer,
        ReadOnlySpan<ArenaBounds> holes,
        float? overrideEdgeInsetYalms = null)
    {
        var inset = overrideEdgeInsetYalms is { } v ? MathF.Max(0f, v) : outer.PlayerEdgeInsetYalms;
        var builder = ImmutableArray.CreateBuilder<ArenaBounds>(holes.Length + 1);
        builder.Add(outer.WithPlayerEdgeInset(inset));
        for (var i = 0; i < holes.Length; i++)
            builder.Add(holes[i]);

        return new ArenaBounds(
            ArenaBoundsKind.Composite,
            outer.Center,
            outer.Param1,
            outer.Param2,
            outer.RotationRadians,
            inset,
            default,
            builder.MoveToImmutable());
    }

    /// <summary>返回调整玩家边缘内缩后的副本。</summary>
    public ArenaBounds WithPlayerEdgeInset(float playerEdgeInsetYalms) =>
        new(Kind, Center, Param1, Param2, RotationRadians, MathF.Max(0f, playerEdgeInsetYalms), _vertices, _holes);

    /// <summary>返回整体内缩（正值）或外扩（负值）后的等效场地边界。</summary>
    public ArenaBounds WithInset(float insetDeltaYalms) =>
        Kind switch
        {
            ArenaBoundsKind.Circle => new(Kind, Center, MathF.Max(0f, Param1 - insetDeltaYalms), 0f, 0f, PlayerEdgeInsetYalms, default, default),
            ArenaBoundsKind.Rect => new(Kind, Center, MathF.Max(0f, Param1 - insetDeltaYalms), MathF.Max(0f, Param2 - insetDeltaYalms), RotationRadians, PlayerEdgeInsetYalms, default, default),
            _ => WithPlayerEdgeInset(MathF.Max(0f, PlayerEdgeInsetYalms + insetDeltaYalms))
        };

    /// <summary>
    /// 计算点到场地边界的精确有符号距离：<b>正值在场地内，负值在场地外</b>（1-Lipschitz 精确 SDF）。
    /// 当 <paramref name="applyPlayerInset"/> 为 true 时自动扣除 <see cref="PlayerEdgeInsetYalms"/>（默认 0.5y）。
    /// </summary>
    public float SignedDistanceInside(Vector2 point, bool applyPlayerInset = true, float extraMargin = 0f)
    {
        var inset = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;
        return Kind switch
        {
            ArenaBoundsKind.Unbounded => float.PositiveInfinity,
            ArenaBoundsKind.Circle => (Param1 - inset) - Vector2.Distance(point, Center),
            ArenaBoundsKind.Rect => SignedDistanceInsideRect(point, inset),
            ArenaBoundsKind.ConvexPolygon => SignedDistanceInsidePolygon(point, inset),
            ArenaBoundsKind.Composite => SignedDistanceInsideComposite(point, applyPlayerInset, extraMargin),
            _ => float.PositiveInfinity
        };
    }

    /// <summary>判断玩家站立点是否在可行走场地内（默认含 0.5y 地形碰撞内缩）。</summary>
    public bool ContainsPlayer(Vector2 point, float extraMargin = 0f) =>
        SignedDistanceInside(point, applyPlayerInset: true, extraMargin: extraMargin) >= 0f;

    /// <summary>判断 0y 质点是否在原始场地几何内（不含 0.5y 玩家碰撞内缩，用于 AOE 交集等）。</summary>
    public bool ContainsRawPoint(Vector2 point) =>
        SignedDistanceInside(point, applyPlayerInset: false, extraMargin: 0f) >= 0f;

    /// <summary>将点投影到场地合法区域内（若已在内则原样返回）。</summary>
    public Vector2 ClampInside(Vector2 point, bool applyPlayerInset = true, float extraMargin = 0f)
    {
        var inset = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;
        return Kind switch
        {
            ArenaBoundsKind.Unbounded => point,
            ArenaBoundsKind.Circle => ClampInsideCircle(point, inset),
            ArenaBoundsKind.Rect => ClampInsideRect(point, inset),
            ArenaBoundsKind.ConvexPolygon => ClampInsidePolygon(point, inset),
            ArenaBoundsKind.Composite => ClampInsideComposite(point, applyPlayerInset, extraMargin),
            _ => point
        };
    }

    /// <summary>将点投影到最近场地边界上（无论点在内还是在外）。</summary>
    public Vector2 ProjectToBoundary(Vector2 point, bool applyPlayerInset = true, float extraMargin = 0f)
    {
        var inset = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;
        switch (Kind)
        {
            case ArenaBoundsKind.Circle:
            {
                var effRadius = MathF.Max(0f, Param1 - inset);
                var delta = point - Center;
                var len = delta.Length();
                if (len < 1e-6f)
                    return Center + new Vector2(effRadius, 0f);
                return Center + (delta * (effRadius / len));
            }
            case ArenaBoundsKind.Rect:
            {
                ToRectLocal(point, out var forward, out var side);
                var effW = MathF.Max(0f, Param1 - inset);
                var effL = MathF.Max(0f, Param2 - inset);
                if (MathF.Abs(side) <= effW && MathF.Abs(forward) <= effL)
                {
                    var dSide = effW - MathF.Abs(side);
                    var dForward = effL - MathF.Abs(forward);
                    if (dSide <= dForward)
                        side = side >= 0f ? effW : -effW;
                    else
                        forward = forward >= 0f ? effL : -effL;
                }
                else
                {
                    side = Math.Clamp(side, -effW, effW);
                    forward = Math.Clamp(forward, -effL, effL);
                }

                return FromRectLocal(forward, side);
            }
            case ArenaBoundsKind.ConvexPolygon:
            {
                return ProjectToPolygonBoundary(point, inset);
            }
            case ArenaBoundsKind.Composite when !_holes.IsDefaultOrEmpty:
            {
                var outer = _holes[0];
                var best = outer.ProjectToBoundary(point, applyPlayerInset, extraMargin);
                var bestDistSq = Vector2.DistanceSquared(point, best);
                for (var i = 1; i < _holes.Length; i++)
                {
                    // 洞边界对外侧玩家向外推（负 extraMargin 等价于外扩洞）
                    var holeInset = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;
                    var candidate = _holes[i].ProjectToBoundary(point, applyPlayerInset: false, extraMargin: -holeInset);
                    var dSq = Vector2.DistanceSquared(point, candidate);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        best = candidate;
                    }
                }

                return best;
            }
            default:
                return point;
        }
    }

    /// <summary>
    /// 从起点沿单位方向发射射线，求首次离开合法场地的交点距离（支持圆形、旋转矩形、凸多边形与带洞组合场地）。
    /// </summary>
    public bool TryRaycastExit(
        Vector2 origin,
        Vector2 dirUnit,
        float maxDistance,
        out float hitDistance,
        out Vector2 hitPoint,
        bool applyPlayerInset = true,
        float extraMargin = 0f)
    {
        hitDistance = 0f;
        hitPoint = origin;

        var dirLen = dirUnit.Length();
        if (dirLen < 1e-6f || maxDistance <= 0f || Kind == ArenaBoundsKind.Unbounded)
            return false;

        dirUnit /= dirLen;
        var inset = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;

        switch (Kind)
        {
            case ArenaBoundsKind.Circle:
                return TryRaycastExitCircle(origin, dirUnit, maxDistance, inset, out hitDistance, out hitPoint);
            case ArenaBoundsKind.Rect:
                return TryRaycastExitRect(origin, dirUnit, maxDistance, inset, out hitDistance, out hitPoint);
            case ArenaBoundsKind.ConvexPolygon:
                return TryRaycastExitPolygon(origin, dirUnit, maxDistance, inset, out hitDistance, out hitPoint);
            case ArenaBoundsKind.Composite when !_holes.IsDefaultOrEmpty:
                return TryRaycastExitComposite(origin, dirUnit, maxDistance, applyPlayerInset, extraMargin, out hitDistance, out hitPoint);
            default:
                return false;
        }
    }

    /// <summary>计算场地包围盒。</summary>
    public bool TryComputeAabb(out Vector2 min, out Vector2 max)
    {
        switch (Kind)
        {
            case ArenaBoundsKind.Circle:
                min = Center - new Vector2(Param1, Param1);
                max = Center + new Vector2(Param1, Param1);
                return true;
            case ArenaBoundsKind.Rect:
            {
                var sin = MathF.Abs(MathF.Sin(RotationRadians));
                var cos = MathF.Abs(MathF.Cos(RotationRadians));
                var ex = (Param2 * sin) + (Param1 * cos);
                var ez = (Param2 * cos) + (Param1 * sin);
                min = Center - new Vector2(ex, ez);
                max = Center + new Vector2(ex, ez);
                return true;
            }
            case ArenaBoundsKind.ConvexPolygon when !_vertices.IsDefaultOrEmpty:
            {
                min = _vertices[0];
                max = _vertices[0];
                for (var i = 1; i < _vertices.Length; i++)
                {
                    min = Vector2.Min(min, _vertices[i]);
                    max = Vector2.Max(max, _vertices[i]);
                }

                return true;
            }
            case ArenaBoundsKind.Composite when !_holes.IsDefaultOrEmpty:
                return _holes[0].TryComputeAabb(out min, out max);
            default:
                min = Vector2.Zero;
                max = Vector2.Zero;
                return false;
        }
    }

    /// <inheritdoc />
    public bool ContainsWalkable(Vector2 point, float nowSec, float extraMargin = 0f) =>
        ContainsPlayer(point, extraMargin);

    /// <inheritdoc />
    public Vector2 ClampWalkable(Vector2 point, float nowSec, float extraMargin = 0f) =>
        ClampInside(point, applyPlayerInset: true, extraMargin: extraMargin);

    /// <inheritdoc />
    public void GetSearchAabb(Vector2 fallbackCenter, float fallbackHalfExtent, out Vector2 min, out Vector2 max)
    {
        if (!TryComputeAabb(out min, out max))
        {
            min = fallbackCenter - new Vector2(fallbackHalfExtent, fallbackHalfExtent);
            max = fallbackCenter + new Vector2(fallbackHalfExtent, fallbackHalfExtent);
        }
    }

    private float SignedDistanceInsideRect(Vector2 point, float inset)
    {
        var effW = MathF.Max(0f, Param1 - inset);
        var effL = MathF.Max(0f, Param2 - inset);
        // 复用 Contracts 的 AoeRect 精确 1-Lipschitz SDF（AoeRect 内部为负，取反后内部为正）。
        var rect = new AoeRect(new Vector3(Center.X, 0f, Center.Y), RotationRadians, effL, effW, effL);
        return -rect.Distance(new Vector3(point.X, 0f, point.Y));
    }

    private float SignedDistanceInsidePolygon(Vector2 point, float inset)
    {
        if (_vertices.IsDefaultOrEmpty || _vertices.Length < 3)
            return float.PositiveInfinity;

        var inside = true;
        var minEdgeDistSq = float.PositiveInfinity;
        var minSignedPlaneDist = float.PositiveInfinity;
        var n = _vertices.Length;

        for (var i = 0; i < n; i++)
        {
            var a = _vertices[i];
            var b = _vertices[(i + 1) % n];
            var ab = b - a;
            var abLen = ab.Length();
            if (abLen < 1e-6f)
                continue;

            // 逆时针多边形的内向单位法线为 (-ab.Y, ab.X) / |ab|。
            var inwardNormal = new Vector2(-ab.Y / abLen, ab.X / abLen);
            var signedPlaneDist = Vector2.Dot(point - a, inwardNormal);
            if (signedPlaneDist < 0f)
                inside = false;
            if (signedPlaneDist < minSignedPlaneDist)
                minSignedPlaneDist = signedPlaneDist;

            var t = Math.Clamp(Vector2.Dot(point - a, ab) / (abLen * abLen), 0f, 1f);
            var closest = a + (ab * t);
            var distSq = Vector2.DistanceSquared(point, closest);
            if (distSq < minEdgeDistSq)
                minEdgeDistSq = distSq;
        }

        var rawSdf = inside ? minSignedPlaneDist : -MathF.Sqrt(minEdgeDistSq);
        return rawSdf - inset;
    }

    private float SignedDistanceInsideComposite(Vector2 point, bool applyPlayerInset, float extraMargin)
    {
        if (_holes.IsDefaultOrEmpty)
            return float.PositiveInfinity;

        var outerSdf = _holes[0].SignedDistanceInside(point, applyPlayerInset, extraMargin);
        var holeMargin = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;
        var best = outerSdf;

        for (var i = 1; i < _holes.Length; i++)
        {
            // 洞内部为不可行走区，玩家必须距离洞原始边界至少 holeMargin 以外。
            var holeInside = _holes[i].SignedDistanceInside(point, applyPlayerInset: false, extraMargin: 0f);
            var distOutsideHole = -holeInside - holeMargin;
            if (distOutsideHole < best)
                best = distOutsideHole;
        }

        return best;
    }

    private Vector2 ClampInsideCircle(Vector2 point, float inset)
    {
        var effRadius = MathF.Max(0f, Param1 - inset);
        var delta = point - Center;
        var lenSq = delta.LengthSquared();
        if (lenSq <= effRadius * effRadius)
            return point;
        var len = MathF.Sqrt(lenSq);
        return len < 1e-6f ? Center : Center + (delta * (effRadius / len));
    }

    private Vector2 ClampInsideRect(Vector2 point, float inset)
    {
        ToRectLocal(point, out var forward, out var side);
        var effW = MathF.Max(0f, Param1 - inset);
        var effL = MathF.Max(0f, Param2 - inset);
        var clampedF = Math.Clamp(forward, -effL, effL);
        var clampedS = Math.Clamp(side, -effW, effW);
        return FromRectLocal(clampedF, clampedS);
    }

    private Vector2 ClampInsidePolygon(Vector2 point, float inset)
    {
        if (SignedDistanceInsidePolygon(point, inset) >= 0f)
            return point;

        return ProjectToPolygonBoundary(point, inset);
    }

    private Vector2 ProjectToPolygonBoundary(Vector2 point, float inset)
    {
        if (_vertices.IsDefaultOrEmpty || _vertices.Length < 3)
            return point;

        // 对每条内缩边迭代投影（对凸多边形 3 轮 Dykstra/POCS 投影可精确收敛至内缩多边形内）。
        var p = point;
        var n = _vertices.Length;
        for (var iter = 0; iter < 4; iter++)
        {
            var violated = false;
            for (var i = 0; i < n; i++)
            {
                var a = _vertices[i];
                var b = _vertices[(i + 1) % n];
                var ab = b - a;
                var abLen = ab.Length();
                if (abLen < 1e-6f)
                    continue;
                var inward = new Vector2(-ab.Y / abLen, ab.X / abLen);
                var dist = Vector2.Dot(p - a, inward);
                if (dist < inset)
                {
                    p += inward * (inset - dist);
                    violated = true;
                }
            }

            if (!violated)
                break;
        }

        return p;
    }

    private Vector2 ClampInsideComposite(Vector2 point, bool applyPlayerInset, float extraMargin)
    {
        if (_holes.IsDefaultOrEmpty)
            return point;

        var p = _holes[0].ClampInside(point, applyPlayerInset, extraMargin);
        var holeMargin = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;

        for (var i = 1; i < _holes.Length; i++)
        {
            var hole = _holes[i];
            var holeInside = hole.SignedDistanceInside(p, applyPlayerInset: false, extraMargin: 0f);
            if (holeInside > -holeMargin)
            {
                p = hole.ProjectToBoundary(p, applyPlayerInset: false, extraMargin: -holeMargin);
                p = _holes[0].ClampInside(p, applyPlayerInset, extraMargin);
            }
        }

        return p;
    }

    private bool TryRaycastExitCircle(
        Vector2 origin,
        Vector2 dirUnit,
        float maxDistance,
        float inset,
        out float hitDistance,
        out Vector2 hitPoint)
    {
        var r = MathF.Max(0f, Param1 - inset);
        var oc = origin - Center;
        var b = Vector2.Dot(oc, dirUnit);
        var c = oc.LengthSquared() - (r * r);
        var disc = (b * b) - c;
        if (disc < 0f)
        {
            hitDistance = 0f;
            hitPoint = origin;
            return false;
        }

        var t = -b + MathF.Sqrt(disc);
        if (t < 0f || t > maxDistance)
        {
            hitDistance = 0f;
            hitPoint = origin;
            return false;
        }

        hitDistance = t;
        hitPoint = origin + (dirUnit * t);
        return true;
    }

    private bool TryRaycastExitRect(
        Vector2 origin,
        Vector2 dirUnit,
        float maxDistance,
        float inset,
        out float hitDistance,
        out Vector2 hitPoint)
    {
        var effW = MathF.Max(0f, Param1 - inset);
        var effL = MathF.Max(0f, Param2 - inset);
        ToRectLocal(origin, out var of, out var os);
        var sin = MathF.Sin(RotationRadians);
        var cos = MathF.Cos(RotationRadians);
        var df = (dirUnit.X * sin) + (dirUnit.Y * cos);
        var ds = (dirUnit.X * cos) - (dirUnit.Y * sin);

        var tMin = 0f;
        var tMax = maxDistance;
        if (!ClipSlab(of, df, -effL, effL, ref tMin, ref tMax) || !ClipSlab(os, ds, -effW, effW, ref tMin, ref tMax))
        {
            hitDistance = 0f;
            hitPoint = origin;
            return false;
        }

        // 若起点在矩形内，tMax 即为首次穿出边界的距离。
        if (tMax < 0f || tMax > maxDistance)
        {
            hitDistance = 0f;
            hitPoint = origin;
            return false;
        }

        hitDistance = tMax;
        hitPoint = origin + (dirUnit * tMax);
        return true;
    }

    private bool TryRaycastExitPolygon(
        Vector2 origin,
        Vector2 dirUnit,
        float maxDistance,
        float inset,
        out float hitDistance,
        out Vector2 hitPoint)
    {
        if (_vertices.IsDefaultOrEmpty || _vertices.Length < 3)
        {
            hitDistance = 0f;
            hitPoint = origin;
            return false;
        }

        var tMin = 0f;
        var tMax = maxDistance;
        var n = _vertices.Length;

        for (var i = 0; i < n; i++)
        {
            var a = _vertices[i];
            var b = _vertices[(i + 1) % n];
            var ab = b - a;
            var abLen = ab.Length();
            if (abLen < 1e-6f)
                continue;

            var inward = new Vector2(-ab.Y / abLen, ab.X / abLen);
            // 合法条件：dot(origin + t * dir - a, inward) >= inset
            var num = Vector2.Dot(origin - a, inward) - inset;
            var den = Vector2.Dot(dirUnit, inward);

            if (MathF.Abs(den) < 1e-7f)
            {
                if (num < 0f)
                {
                    hitDistance = 0f;
                    hitPoint = origin;
                    return false;
                }
            }
            else if (den < 0f)
            {
                // 朝向外侧离开半平面：t <= -num / den
                var tExit = -num / den;
                if (tExit < tMax)
                    tMax = tExit;
            }
            else
            {
                var tEnter = -num / den;
                if (tEnter > tMin)
                    tMin = tEnter;
            }

            if (tMin > tMax)
            {
                hitDistance = 0f;
                hitPoint = origin;
                return false;
            }
        }

        hitDistance = tMax;
        hitPoint = origin + (dirUnit * tMax);
        return true;
    }

    private bool TryRaycastExitComposite(
        Vector2 origin,
        Vector2 dirUnit,
        float maxDistance,
        bool applyPlayerInset,
        float extraMargin,
        out float hitDistance,
        out Vector2 hitPoint)
    {
        var hasHit = _holes[0].TryRaycastExit(origin, dirUnit, maxDistance, out var bestT, out var bestPt, applyPlayerInset, extraMargin);
        var holeMargin = (applyPlayerInset ? PlayerEdgeInsetYalms : 0f) + extraMargin;

        for (var i = 1; i < _holes.Length; i++)
        {
            if (TryRaycastEnterHole(_holes[i], origin, dirUnit, hasHit ? bestT : maxDistance, holeMargin, out var holeT))
            {
                if (!hasHit || holeT < bestT)
                {
                    hasHit = true;
                    bestT = holeT;
                    bestPt = origin + (dirUnit * holeT);
                }
            }
        }

        hitDistance = hasHit ? bestT : 0f;
        hitPoint = hasHit ? bestPt : origin;
        return hasHit;
    }

    private static bool TryRaycastEnterHole(
        in ArenaBounds hole,
        Vector2 origin,
        Vector2 dirUnit,
        float maxDistance,
        float expandMargin,
        out float hitDistance)
    {
        if (hole.Kind == ArenaBoundsKind.Circle)
        {
            var r = hole.Param1 + expandMargin;
            var oc = origin - hole.Center;
            var b = Vector2.Dot(oc, dirUnit);
            var c = oc.LengthSquared() - (r * r);
            if (c <= 0f)
            {
                hitDistance = 0f;
                return true;
            }

            var disc = (b * b) - c;
            if (disc < 0f)
            {
                hitDistance = 0f;
                return false;
            }

            var t = -b - MathF.Sqrt(disc);
            if (t >= 0f && t <= maxDistance)
            {
                hitDistance = t;
                return true;
            }

            hitDistance = 0f;
            return false;
        }

        // 通用凸洞：使用 1-Lipschitz 球面步进求精确进入距离。
        var tWalk = 0f;
        for (var step = 0; step < 32 && tWalk <= maxDistance; step++)
        {
            var p = origin + (dirUnit * tWalk);
            var distOutside = -hole.SignedDistanceInside(p, applyPlayerInset: false, extraMargin: 0f) - expandMargin;
            if (distOutside <= 1e-3f)
            {
                hitDistance = tWalk;
                return true;
            }

            tWalk += MathF.Max(distOutside, 0.02f);
        }

        hitDistance = 0f;
        return false;
    }

    private static bool ClipSlab(float origin, float dir, float minVal, float maxVal, ref float tMin, ref float tMax)
    {
        if (MathF.Abs(dir) < 1e-7f)
            return origin >= minVal && origin <= maxVal;

        var inv = 1f / dir;
        var t1 = (minVal - origin) * inv;
        var t2 = (maxVal - origin) * inv;
        if (t1 > t2)
            (t1, t2) = (t2, t1);

        if (t1 > tMin) tMin = t1;
        if (t2 < tMax) tMax = t2;
        return tMin <= tMax;
    }

    private void ToRectLocal(Vector2 point, out float forward, out float side)
    {
        var dx = point.X - Center.X;
        var dz = point.Y - Center.Y;
        var sin = MathF.Sin(RotationRadians);
        var cos = MathF.Cos(RotationRadians);
        forward = (dx * sin) + (dz * cos);
        side = (dx * cos) - (dz * sin);
    }

    private Vector2 FromRectLocal(float forward, float side)
    {
        var sin = MathF.Sin(RotationRadians);
        var cos = MathF.Cos(RotationRadians);
        return new Vector2(
            Center.X + (forward * sin) + (side * cos),
            Center.Y + (forward * cos) - (side * sin));
    }
}
