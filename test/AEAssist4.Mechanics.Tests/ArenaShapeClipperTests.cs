using System.Numerics;
using Xunit;

namespace AEAssist4.Mechanics.Tests;

/// <summary>场地几何裁切引擎 <see cref="ArenaShapeClipper"/> 精度、孔洞挖空、边界约束与零堆分配测试。</summary>
public sealed class ArenaShapeClipperTests
{
    private const float InsideTol = 0.08f;

    private struct RecordingConsumer : IClippedGeometryConsumer
    {
        public int FillCount;
        public int StrokeCount;
        public float TotalFillArea;
        public float MaxOutsideDepth;
        public bool AnyPointInsideHole;
        public ArenaBounds Bounds;
        public ArenaBounds? HoleCheck;

        public void AcceptConvexFill(ReadOnlySpan<Vector2> worldPolygon)
        {
            Assert.True(worldPolygon.Length >= 3);
            FillCount++;

            var area2 = 0f;
            var centroid = Vector2.Zero;
            for (var i = 0; i < worldPolygon.Length; i++)
            {
                var a = worldPolygon[i];
                var b = worldPolygon[(i + 1) % worldPolygon.Length];
                area2 += (a.X * b.Y) - (b.X * a.Y);
                centroid += a;
                TrackPoint(a);
            }

            Assert.True(area2 > 0f, $"Expected CCW polygon, got signed area2={area2}");
            TotalFillArea += area2 * 0.5f;

            centroid /= worldPolygon.Length;
            TrackPoint(centroid);
        }

        public void AcceptStrokeSegment(Vector2 worldStart, Vector2 worldEnd)
        {
            StrokeCount++;
            TrackPoint(worldStart);
            TrackPoint(worldEnd);
            TrackPoint(Vector2.Lerp(worldStart, worldEnd, 0.5f));
        }

        private void TrackPoint(Vector2 p)
        {
            var sd = Bounds.SignedDistanceInside(p, applyPlayerInset: false);
            if (sd < -MaxOutsideDepth)
                MaxOutsideDepth = -sd;

            if (HoleCheck is { } hole && hole.SignedDistanceInside(p, applyPlayerInset: false) > 0.1f)
                AnyPointInsideHole = true;
        }
    }

    [Fact]
    public void CircularArena_ClipsAllHazardKindsWithinBounds()
    {
        var arena = ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f);
        var ws = new ArenaClipWorkspace();
        var blockers = default(LineOfSightBlockerBuffer16);
        blockers[0] = new LineOfSightBlocker(new Vector2(106f, 100f), 2.5f);

        var hazards = new[]
        {
            HazardPrimitive.CreateCircle(new Vector2(118f, 100f), 12f, 0f, 5f),
            HazardPrimitive.CreateDonut(new Vector2(100f, 100f), 14f, 30f, 0f, 5f),
            HazardPrimitive.CreateCone(new Vector2(100f, 100f), 0.3f, 40f, 0.6f, 0f, 5f),
            HazardPrimitive.CreateCone(new Vector2(100f, 100f), 0.3f, 40f, 2.2f, 0f, 5f), // > 180°
            HazardPrimitive.CreateDonutSector(new Vector2(100f, 100f), 1.0f, 10f, 35f, 0.7f, 0f, 5f),
            HazardPrimitive.CreateRect(new Vector2(100f, 100f), 0.4f, 35f, 6f, 10f, 0f, 5f),
            HazardPrimitive.CreateCross(new Vector2(100f, 100f), 0.25f, 35f, 4f, 0f, 5f),
            HazardPrimitive.CreateCapsule(new Vector2(80f, 95f), new Vector2(130f, 105f), 5f, 0f, 5f),
            HazardPrimitive.CreatePolygon([
                new Vector2(95f, 90f), new Vector2(128f, 92f), new Vector2(125f, 112f), new Vector2(98f, 108f)
            ], 0f, 5f),
            HazardPrimitive.CreatePolygon([
                // 凹 L 形多边形
                new Vector2(90f, 90f), new Vector2(128f, 90f), new Vector2(128f, 100f),
                new Vector2(105f, 100f), new Vector2(105f, 128f), new Vector2(90f, 128f),
            ], 0f, 5f),
            HazardPrimitive.CreateLineOfSight(new LineOfSightShelterSpec
            {
                Mode = LineOfSightMode.Radial,
                OriginXZ = new Vector2(100f, 100f),
                MaxRangeYalms = 15f,
                StartSec = 0f,
                EndSec = 5f,
                Blockers = blockers,
                BlockerCount = 1,
            }),
            HazardPrimitive.CreateArcCapsule(new Vector2(100f, 100f), 0.5f, 18f, 0.8f, 4f, 0f, 5f),
        };

        var arenaArea = MathF.PI * 20f * 20f;
        foreach (var h in hazards)
        {
            var consumer = new RecordingConsumer { Bounds = arena };
            ArenaShapeClipper.ClipHazard(in arena, in h, ws, ref consumer);

            Assert.True(consumer.FillCount > 0, $"Kind {h.Kind} should produce fill polygons.");
            Assert.True(consumer.StrokeCount > 0, $"Kind {h.Kind} should produce stroke segments.");
            Assert.True(consumer.MaxOutsideDepth <= InsideTol,
                $"Kind {h.Kind} leaked outside circular arena by {consumer.MaxOutsideDepth:F4}y.");
            Assert.InRange(consumer.TotalFillArea, 1f, arenaArea + 2f);
        }

        // 超大半径覆盖整个场地时：填充保留整个场地，而完全在场外的原始外圈描边被全部裁掉。
        var fullCoverLos = HazardPrimitive.CreateLineOfSight(new LineOfSightShelterSpec
        {
            Mode = LineOfSightMode.Radial,
            OriginXZ = new Vector2(100f, 100f),
            MaxRangeYalms = 40f,
            StartSec = 0f,
            EndSec = 5f,
            Blockers = blockers,
            BlockerCount = 1,
        });
        var fullCoverConsumer = new RecordingConsumer { Bounds = arena };
        ArenaShapeClipper.ClipHazard(in arena, in fullCoverLos, ws, ref fullCoverConsumer);
        Assert.True(fullCoverConsumer.FillCount > 0);
        Assert.Equal(0, fullCoverConsumer.StrokeCount);
        Assert.InRange(fullCoverConsumer.TotalFillArea, arenaArea * 0.98f, arenaArea * 1.01f);

        // LoS 阴影同样裁切在场地内。
        var shadowConsumer = new RecordingConsumer { Bounds = arena };
        ArenaShapeClipper.ClipLineOfSightShadow(in arena, in fullCoverLos, blockers[0], ws, ref shadowConsumer);
        Assert.True(shadowConsumer.FillCount > 0);
        Assert.True(shadowConsumer.MaxOutsideDepth <= InsideTol);
    }

    [Fact]
    public void OutsideHazardProducesNoGeometryAndInsideHazardPreservesArea()
    {
        var arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        var ws = new ArenaClipWorkspace();

        var outside = HazardPrimitive.CreateCircle(new Vector2(50f, 50f), 8f, 0f, 5f);
        var outConsumer = new RecordingConsumer { Bounds = arena };
        ArenaShapeClipper.ClipHazard(in arena, in outside, ws, ref outConsumer);
        Assert.Equal(0, outConsumer.FillCount);
        Assert.Equal(0, outConsumer.StrokeCount);

        var insideRect = HazardPrimitive.CreateRect(Vector2.Zero, 0.5f, 6f, 4f, 4f, 0f, 5f);
        var rectConsumer = new RecordingConsumer { Bounds = arena };
        ArenaShapeClipper.ClipHazard(in arena, in insideRect, ws, ref rectConsumer);
        var expectedRectArea = 10f * 8f;
        Assert.InRange(rectConsumer.TotalFillArea, expectedRectArea * 0.99f, expectedRectArea * 1.01f);

        var insideCircle = HazardPrimitive.CreateCircle(Vector2.Zero, 5f, 0f, 5f);
        var circleConsumer = new RecordingConsumer { Bounds = arena };
        ArenaShapeClipper.ClipHazard(in arena, in insideCircle, ws, ref circleConsumer);
        var expectedCircleArea = MathF.PI * 25f;
        Assert.InRange(circleConsumer.TotalFillArea, expectedCircleArea * 0.97f, expectedCircleArea * 1.01f);
    }

    [Fact]
    public void RotatedRectAndConvexPolygonArenas_ClipWithoutOverflow()
    {
        var ws = new ArenaClipWorkspace();
        var rotRect = ArenaBounds.CreateRect(new Vector2(100f, 100f), 18f, 12f, rotationRadians: 0.6f);
        var cone = HazardPrimitive.CreateCone(new Vector2(100f, 100f), 0.2f, 40f, 1.1f, 0f, 5f);
        var rectConsumer = new RecordingConsumer { Bounds = rotRect };
        ArenaShapeClipper.ClipHazard(in rotRect, in cone, ws, ref rectConsumer);
        Assert.True(rectConsumer.FillCount > 0);
        Assert.True(rectConsumer.MaxOutsideDepth <= InsideTol, $"Rotated rect leak: {rectConsumer.MaxOutsideDepth:F4}");

        var hex = ArenaBounds.CreateConvexPolygon([
            new Vector2(115f, 100f), new Vector2(108f, 114f), new Vector2(92f, 114f),
            new Vector2(85f, 100f), new Vector2(92f, 86f), new Vector2(108f, 86f),
        ]);
        var bigRect = HazardPrimitive.CreateRect(new Vector2(100f, 100f), 0.35f, 35f, 12f, 35f, 0f, 5f);
        var hexConsumer = new RecordingConsumer { Bounds = hex };
        ArenaShapeClipper.ClipHazard(in hex, in bigRect, ws, ref hexConsumer);
        Assert.True(hexConsumer.FillCount > 0);
        Assert.True(hexConsumer.MaxOutsideDepth <= InsideTol, $"ConvexPolygon leak: {hexConsumer.MaxOutsideDepth:F4}");
    }

    [Fact]
    public void CompositeArenaWithHole_SubtractsHoleFromFillAndStroke()
    {
        var outer = ArenaBounds.CreateRect(new Vector2(100f, 100f), 20f, 20f);
        var hole = ArenaBounds.CreateRect(new Vector2(100f, 100f), 6f, 6f);
        var composite = ArenaBounds.CreateComposite(outer, [hole]);
        var ws = new ArenaClipWorkspace();

        var fullRect = HazardPrimitive.CreateRect(new Vector2(100f, 100f), 0f, 20f, 20f, 20f, 0f, 5f);
        var consumer = new RecordingConsumer { Bounds = composite, HoleCheck = hole };
        ArenaShapeClipper.ClipHazard(in composite, in fullRect, ws, ref consumer);

        Assert.True(consumer.FillCount > 0);
        Assert.False(consumer.AnyPointInsideHole, "Clipped fill/stroke must not enter composite hole.");
        Assert.True(consumer.MaxOutsideDepth <= InsideTol);
        var expectedArea = (40f * 40f) - (12f * 12f);
        Assert.InRange(consumer.TotalFillArea, expectedArea * 0.98f, expectedArea * 1.02f);

        // 穿过中央孔洞的直线段应被切成左右两段，均不穿过孔洞内部。
        var lineConsumer = new RecordingConsumer { Bounds = composite, HoleCheck = hole };
        ArenaShapeClipper.ClipStrokeSegment(in composite, new Vector2(70f, 100f), new Vector2(130f, 100f), ws, ref lineConsumer);
        Assert.Equal(2, lineConsumer.StrokeCount);
        Assert.False(lineConsumer.AnyPointInsideHole);
    }

    [Fact]
    public void ComplexPolygonArenaWithHole_ClipsConcaveAndHoleCorrectly()
    {
        var outer = new[]
        {
            new Vector2(80f, 80f), new Vector2(120f, 80f), new Vector2(120f, 100f),
            new Vector2(100f, 100f), new Vector2(100f, 120f), new Vector2(80f, 120f),
        };
        var holeVerts = new[]
        {
            new Vector2(86f, 86f), new Vector2(94f, 86f), new Vector2(94f, 94f), new Vector2(86f, 94f),
        };
        var complex = ComplexPolygonArena.Create([outer], [holeVerts]);
        var arena = ArenaBounds.CreateComplexPolygon(complex);
        var holeBounds = ArenaBounds.CreateRect(new Vector2(90f, 90f), 4f, 4f);
        var ws = new ArenaClipWorkspace();

        var bigCircle = HazardPrimitive.CreateCircle(new Vector2(100f, 100f), 35f, 0f, 5f);
        var consumer = new RecordingConsumer { Bounds = arena, HoleCheck = holeBounds };
        ArenaShapeClipper.ClipHazard(in arena, in bigCircle, ws, ref consumer);

        Assert.True(consumer.FillCount > 0);
        Assert.False(consumer.AnyPointInsideHole, "Clipped complex polygon hazard entered hole.");
        Assert.True(consumer.MaxOutsideDepth <= InsideTol, $"ComplexPolygon leak: {consumer.MaxOutsideDepth:F4}");

        var deckConsumer = new RecordingConsumer { Bounds = arena, HoleCheck = holeBounds };
        ArenaShapeClipper.EmitArenaDeckFill(in arena, ws, ref deckConsumer);
        Assert.True(deckConsumer.FillCount > 0);
        Assert.False(deckConsumer.AnyPointInsideHole);
        var expectedArea = (40f * 20f) + (20f * 20f) - (8f * 8f);
        Assert.InRange(deckConsumer.TotalFillArea, expectedArea * 0.98f, expectedArea * 1.02f);
    }

    [Fact]
    public void ClipCircleStroke_ClipsBossHitboxRingToArenaAndHoles()
    {
        var ws = new ArenaClipWorkspace();
        var circleArena = ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f);
        var wallBossCenter = new Vector2(100f, 70f);
        Assert.False(circleArena.ContainsRawPoint(wallBossCenter));

        // 1. 场外大型首领判定圈弧线伸入圆形场地：只输出裁切后的线段，无填充且不越界。
        var circleConsumer = new RecordingConsumer { Bounds = circleArena };
        ArenaShapeClipper.ClipCircleStroke(in circleArena, wallBossCenter, 16f, ws, ref circleConsumer);
        Assert.True(circleConsumer.StrokeCount > 0);
        Assert.Equal(0, circleConsumer.FillCount);
        Assert.True(circleConsumer.MaxOutsideDepth <= InsideTol);

        // 2. 远离场地的首领：判定圈与场地不相交，零输出。
        var farConsumer = new RecordingConsumer { Bounds = circleArena };
        ArenaShapeClipper.ClipCircleStroke(in circleArena, new Vector2(100f, 40f), 10f, ws, ref farConsumer);
        Assert.Equal(0, farConsumer.StrokeCount);
        Assert.Equal(0, farConsumer.FillCount);

        // 3. 矩形场地裁切场外首领判定圈。
        var rectArena = ArenaBounds.CreateRect(new Vector2(100f, 100f), 20f, 15f);
        var rectConsumer = new RecordingConsumer { Bounds = rectArena };
        ArenaShapeClipper.ClipCircleStroke(in rectArena, new Vector2(100f, 78f), 14f, ws, ref rectConsumer);
        Assert.True(rectConsumer.StrokeCount > 0);
        Assert.Equal(0, rectConsumer.FillCount);
        Assert.True(rectConsumer.MaxOutsideDepth <= InsideTol);

        // 4. 带孔洞组合场地中穿过中央孔洞的判定圈：孔洞内部无任何线段点。
        var hole = ArenaBounds.CreateRect(new Vector2(100f, 100f), 6f, 6f);
        var composite = ArenaBounds.CreateComposite(ArenaBounds.CreateRect(new Vector2(100f, 100f), 20f, 20f), [hole]);
        var holeConsumer = new RecordingConsumer { Bounds = composite, HoleCheck = hole };
        ArenaShapeClipper.ClipCircleStroke(in composite, new Vector2(100f, 100f), 8f, ws, ref holeConsumer);
        Assert.True(holeConsumer.StrokeCount > 0);
        Assert.False(holeConsumer.AnyPointInsideHole);
        Assert.True(holeConsumer.MaxOutsideDepth <= InsideTol);

        // 5. 稳态零堆分配验证。
        var sink = default(NoopConsumer);
        for (var i = 0; i < 4; i++)
        {
            ArenaShapeClipper.ClipCircleStroke(in circleArena, wallBossCenter, 16f, ws, ref sink);
            ArenaShapeClipper.ClipCircleStroke(in composite, new Vector2(100f, 100f), 8f, ws, ref sink);
        }

        var minAlloc = long.MaxValue;
        for (var i = 0; i < 8; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            ArenaShapeClipper.ClipCircleStroke(in circleArena, wallBossCenter, 16f, ws, ref sink);
            ArenaShapeClipper.ClipCircleStroke(in composite, new Vector2(100f, 100f), 8f, ws, ref sink);
            minAlloc = Math.Min(minAlloc, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, minAlloc);
    }

    [Fact]
    public void ClipHazard_IsZeroAllocationInSteadyState()
    {
        var ws = new ArenaClipWorkspace();
        var circleArena = ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f);
        var rectArena = ArenaBounds.CreateRect(new Vector2(100f, 100f), 20f, 16f, 0.3f);
        var compositeArena = ArenaBounds.CreateComposite(
            ArenaBounds.CreateRect(new Vector2(100f, 100f), 20f, 20f),
            [ArenaBounds.CreateCircle(new Vector2(100f, 100f), 5f)]);
        var complexArena = ArenaBounds.CreateComplexPolygon(ComplexPolygonArena.Create(
            [[new Vector2(80f, 80f), new Vector2(120f, 80f), new Vector2(120f, 100f), new Vector2(100f, 100f), new Vector2(100f, 120f), new Vector2(80f, 120f)]],
            [[new Vector2(86f, 86f), new Vector2(92f, 86f), new Vector2(92f, 92f), new Vector2(86f, 92f)]]));
        var hazard = HazardPrimitive.CreateCone(new Vector2(100f, 100f), 0.4f, 35f, 1.2f, 0f, 5f);

        var sink = default(NoopConsumer);
        // 预热
        for (var i = 0; i < 4; i++)
        {
            ArenaShapeClipper.ClipHazard(in circleArena, in hazard, ws, ref sink);
            ArenaShapeClipper.ClipHazard(in rectArena, in hazard, ws, ref sink);
            ArenaShapeClipper.ClipHazard(in compositeArena, in hazard, ws, ref sink);
            ArenaShapeClipper.ClipHazard(in complexArena, in hazard, ws, ref sink);
        }

        var minAlloc = long.MaxValue;
        for (var i = 0; i < 8; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            ArenaShapeClipper.ClipHazard(in circleArena, in hazard, ws, ref sink);
            ArenaShapeClipper.ClipHazard(in rectArena, in hazard, ws, ref sink);
            ArenaShapeClipper.ClipHazard(in compositeArena, in hazard, ws, ref sink);
            ArenaShapeClipper.ClipHazard(in complexArena, in hazard, ws, ref sink);
            minAlloc = Math.Min(minAlloc, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, minAlloc);
    }

    private struct NoopConsumer : IClippedGeometryConsumer
    {
        public int Count;

        public void AcceptConvexFill(ReadOnlySpan<Vector2> worldPolygon) => Count += worldPolygon.Length;

        public void AcceptStrokeSegment(Vector2 worldStart, Vector2 worldEnd) => Count++;
    }
}
