using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// AoeShape 形状族的纯值语义测试。
public sealed class AoeShapeTests
{
    // 采样格点与参数都刻意取非整值：避免采样点正好压在边界上，让"在不在里面"变成浮点谁差一个 ulp 的问题。
    private static readonly float[] Grid = [-4.7f, -2.3f, -0.7f, 0f, 0.9f, 2.6f, 5.3f];
    private static readonly float[] Facings = [0.3f, 1.9f, -2.4f];

    private static IEnumerable<Vector3> Points()
    {
        foreach (var x in Grid)
            foreach (var z in Grid)
                yield return new Vector3(x, 0f, z);
    }

    // 每个形状都要满足的不变量：Contains 与 Distance 永远同号，不可能出现"距离说在里面、判定说不在"。
    // 用泛型局部函数而不是 IAoeShape 数组——扩展方法的约束是 struct，接口变量根本调不到它。
    [Fact]
    public void ContainsAgreesWithDistanceForEveryShape()
    {
        var origin = new Vector3(0.4f, 0f, -1.1f);
        Check(new AoeCircle(origin, 4.13f));
        Check(new AoeDonut(origin, 1.7f, 4.13f));
        Check(new AoeCone(origin, 0.9f, 4.13f, 0.71f));
        Check(new AoeCone(origin, -1.4f, 4.13f, 2.2f));
        Check(new AoeDonutSector(origin, 0.9f, 1.7f, 4.13f, 0.71f));
        Check(new AoeRect(origin, 0.9f, 4.13f, 1.31f));
        Check(new AoeRect(origin, 0.9f, 1.31f, 4.13f, 2.07f));
        Check(new AoeCross(origin, 0.9f, 4.13f, 0.87f));
        Check(new AoeCapsule(new(-3.1f, 0f, 0.2f), new(2.7f, 0f, 1.4f), 1.09f));

        void Check<TShape>(TShape shape) where TShape : struct, IAoeShape
        {
            foreach (var point in Points())
            {
                var distance = shape.Distance(point);
                Assert.False(float.IsNaN(distance), $"{typeof(TShape).Name} 在 {point} 上给出了 NaN");
                Assert.Equal(distance <= 0f, shape.Contains(point));
            }
        }
    }

    [Fact]
    public void CircleIsExactBothWays()
    {
        var circle = new AoeCircle(Vector3.Zero, 5f);
        Assert.True(circle.Contains(new Vector3(3, 0, 4)));   // 正好在边界上，算命中
        Assert.False(circle.Contains(new Vector3(3, 0, 4.01f)));
        Assert.Equal(-2f, circle.Distance(new Vector3(0, 0, 3)), 4);
        Assert.Equal(0f, circle.Distance(new Vector3(0, 0, 5)), 4);
        // 圆形是精确 SDF：拐角方向也要给真值 √50 ≈ 7.071 − 5。
        Assert.Equal(MathF.Sqrt(50f) - 5f, circle.Distance(new Vector3(5, 0, 5)), 4);
    }

    [Fact]
    public void DonutTreatsTheHoleAsOutsideAndTheInnerEdgeAsHit()
    {
        var donut = new AoeDonut(Vector3.Zero, 3f, 6f);
        Assert.True(donut.Contains(new Vector3(0, 0, 4)));
        Assert.True(donut.Contains(new Vector3(0, 0, 3)));    // 内边界相切算命中
        Assert.False(donut.Contains(new Vector3(0, 0, 2.9f))); // 洞里，不算
        Assert.False(donut.Contains(new Vector3(0, 0, 6.1f))); // 环外，不算
        Assert.Equal(-1f, donut.Distance(new Vector3(0, 0, 5)), 4);
        // 内径大于外径是非法参数，不猜一个结果出来。
        Assert.True(float.IsNaN(new AoeDonut(Vector3.Zero, 6f, 3f).Distance(Vector3.Zero)));
    }

    // 半平面算式不是"照抄就能对"的那种，必须拿一个独立实现交叉验证。
    // 参照实现走的是完全不同的路子：先比距离，再比方位角差。
    [Fact]
    public void ConeMatchesAnIndependentAngleBasedReference()
    {
        foreach (var facing in Facings)
            foreach (var halfAngle in new[] { 0.35f, 0.71f, 1.2f, 2.2f, 3.0f })
            {
                var cone = new AoeCone(Vector3.Zero, facing, 4.13f, halfAngle);
                foreach (var point in Points())
                {
                    var reference = ReferenceCone(Vector3.Zero, facing, 4.13f, halfAngle, point);
                    Assert.Equal(reference, cone.Contains(point));
                }
            }
    }

    [Theory]
    // 朝向 0 = +Z：正前方命中，正右方（+X）在 90° 外。
    [InlineData(0f, 0f, 5f, true)]
    [InlineData(0f, 5f, 0f, false)]
    // 朝向 π/2 = +X：反过来。
    [InlineData(MathF.PI / 2, 5f, 0f, true)]
    [InlineData(MathF.PI / 2, 0f, 5f, false)]
    // 朝向 π = -Z。
    [InlineData(MathF.PI, 0f, -5f, true)]
    [InlineData(MathF.PI, 0f, 5f, false)]
    public void ConeFollowsTheGameFacingConvention(float facing, float x, float z, bool expected)
    {
        var cone = new AoeCone(Vector3.Zero, facing, 6f, MathF.PI / 4);
        Assert.Equal(expected, cone.Contains(new Vector3(x, 0, z)));
    }

    [Fact]
    public void RectHonoursBackLengthAndCornerDistanceIsAConservativeBound()
    {
        var forwardOnly = new AoeRect(Vector3.Zero, 0f, 5f, 2f);
        Assert.True(forwardOnly.Contains(new Vector3(0, 0, 5)));
        Assert.False(forwardOnly.Contains(new Vector3(0, 0, -0.1f)));  // 不向后延伸
        Assert.False(forwardOnly.Contains(new Vector3(2.1f, 0, 3)));   // 超出半宽

        var withBack = new AoeRect(Vector3.Zero, 0f, 5f, 2f, 3f);
        Assert.True(withBack.Contains(new Vector3(0, 0, -3)));
        Assert.False(withBack.Contains(new Vector3(0, 0, -3.1f)));

        // 拐角外的距离是保守下界：真值到原点是 2√2 ≈ 2.828，这里按两条无限直线算，报到 2。
        // 这条断言是故意的——把这个已知偏差钉住，而不是假装它是精确 SDF。
        var degenerate = new AoeRect(Vector3.Zero, 0f, 0f, 0f);
        Assert.Equal(2f, degenerate.Distance(new Vector3(2, 0, 2)), 4);
    }

    [Fact]
    public void CrossCoversBothArms()
    {
        var cross = new AoeCross(Vector3.Zero, 0f, 5f, 1f);
        Assert.True(cross.Contains(new Vector3(0, 0, 4)));   // 沿朝向那条臂
        Assert.True(cross.Contains(new Vector3(4, 0, 0)));   // 垂直那条臂
        Assert.False(cross.Contains(new Vector3(3, 0, 3)));  // 对角线上的空档
        Assert.False(cross.Contains(new Vector3(1.5f, 0, 4))); // 臂外侧
    }

    [Fact]
    public void CapsuleCoversTheSegmentAndDegeneratesToACircle()
    {
        var capsule = new AoeCapsule(new(-3f, 0, 0), new(3f, 0, 0), 1f);
        Assert.True(capsule.Contains(new Vector3(0, 0, 0.9f)));
        Assert.True(capsule.Contains(new Vector3(3.9f, 0, 0)));  // 端点外的半圆
        Assert.False(capsule.Contains(new Vector3(0, 0, 1.1f)));
        Assert.False(capsule.Contains(new Vector3(4.1f, 0, 0)));
        Assert.Equal(-1f, capsule.Distance(new Vector3(0, 0, 0)), 4);

        // 起点终点重合时不能除零，退化成以该点为心的圆。
        var degenerate = new AoeCapsule(new(2f, 0, 2f), new(2f, 0, 2f), 1f);
        Assert.True(degenerate.Contains(new Vector3(2.9f, 0, 2f)));
        Assert.False(degenerate.Contains(new Vector3(3.1f, 0, 2f)));
    }

    [Fact]
    public void DonutSectorNeedsBothTheAnnulusAndTheWedge()
    {
        var sector = new AoeDonutSector(Vector3.Zero, 0f, 3f, 6f, MathF.PI / 4);
        Assert.True(sector.Contains(new Vector3(0, 0, 4)));
        Assert.False(sector.Contains(new Vector3(0, 0, 2)));   // 在洞里
        Assert.False(sector.Contains(new Vector3(0, 0, 7)));   // 太远
        // 在环里但落在扇形的角度外：方位角 atan2(5,2) ≈ 68°，超过 45° 半角。
        // 别用 (4,0,4)——那正好压在 45° 边界上，按"相切算命中"的约定应当算在里面。
        Assert.False(sector.Contains(new Vector3(5, 0, 2)));
    }

    [Fact]
    public void InvalidShapeParametersFakeNoHits()
    {
        // NaN 半径 / 负半径 / 非有限朝向 / 越界半角：一律判 NaN，而且 Contains 必须是 false——
        // 宁可漏报也不能拿非法参数编一个"命中"出来。
        Rejects(new AoeCircle(Vector3.Zero, float.NaN));
        Rejects(new AoeCircle(Vector3.Zero, -1f));
        Rejects(new AoeDonut(Vector3.Zero, -1f, 5f));
        Rejects(new AoeCone(Vector3.Zero, float.NaN, 5f, 1f));
        Rejects(new AoeCone(Vector3.Zero, 0f, 5f, MathF.PI + 0.01f));
        Rejects(new AoeCone(Vector3.Zero, 0f, 5f, -0.1f));
        Rejects(new AoeRect(Vector3.Zero, 0f, -5f, 1f));
        Rejects(new AoeCross(Vector3.Zero, 0f, 5f, float.NaN));
        Rejects(new AoeCapsule(Vector3.Zero, Vector3.Zero, -1f));

        void Rejects<TShape>(TShape shape) where TShape : struct, IAoeShape
        {
            Assert.True(float.IsNaN(shape.Distance(Vector3.Zero)), $"{typeof(TShape).Name} 应当判非法");
            Assert.False(shape.Contains(Vector3.Zero));
        }

        // 非有限坐标同样不给结论。
        Assert.False(new AoeCircle(Vector3.Zero, 5f).Contains(new Vector3(float.NaN, 0, 0)));
    }

    [Fact]
    public void EntityHitboxExpandsTheShapeWithoutBendingTheOrigin()
    {
        var circle = new AoeCircle(Vector3.Zero, 5f);

        // 实体半径 1：圆心到它 5.5，落在 5 + 1 之内，算命中。
        Assert.True(circle.Contains(Entity(new Vector3(0, 0, 5.5f), 1f)));
        Assert.False(circle.Contains(Entity(new Vector3(0, 0, 6.1f), 1f)));
        Assert.True(circle.TryDistance(Entity(new Vector3(0, 0, 5.5f), 1f), out var distance));
        Assert.Equal(-0.5f, distance, 4);

        // 位置或 hitbox 读不到时判不了，返回 false——不能当成 0 半径的实体混进计数。
        Assert.False(circle.Contains(Entity(null, 1f)));
        Assert.False(circle.Contains(Entity(Vector3.Zero, null)));
        Assert.False(circle.TryDistance(Entity(Vector3.Zero, null), out _));
    }

    // 独立参照实现：先比距离，再比方位角差。它和 AoeCone 内部的半平面算式走的是两条完全不同的路。
    private static bool ReferenceCone(Vector3 origin, float facing, float radius, float halfAngle, Vector3 point)
    {
        var dx = point.X - origin.X;
        var dz = point.Z - origin.Z;
        var distance = MathF.Sqrt((dx * dx) + (dz * dz));
        if (distance > radius) return false;
        if (distance == 0) return true;
        var delta = MathF.Atan2(dx, dz) - facing;
        delta %= 2 * MathF.PI;
        if (delta >= MathF.PI) delta -= 2 * MathF.PI;
        if (delta < -MathF.PI) delta += 2 * MathF.PI;
        return MathF.Abs(delta) <= halfAngle;
    }

    private static EntitySnapshot Entity(Vector3? position, float? hitboxRadius) =>
        new(1, 1, CombatEntityCategory.Hostile, position, hitboxRadius, 0, null, null, null, null, true, true, false, true, 1, 1, 0, 0, null);
}
