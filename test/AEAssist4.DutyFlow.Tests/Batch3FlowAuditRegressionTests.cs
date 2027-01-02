using System.Numerics;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>
/// Batch 3B 离线 sqpack 碰撞贴地审计修复回归测试：覆盖 8 份 Tier-2 官方副本 flow.json 的
/// 陡坡/楼梯拆点、断层绕行、穿墙避让、长距直走转场拆分与复活点可达性修复，以及合法跃落/电梯/传送带保留验证。
/// </summary>
public sealed class Batch3FlowAuditRegressionTests
{
    private static readonly string[] AuditedDuties =
    [
        "d_d2d2_1065",
        "d02tower_of_babil",
        "d14praetorium",
        "d02dohn_mheg",
        "d03qitana_ravel",
        "d_w1d1_1038",
        "d15ghimlyt_dark",
        "d13the_clyteum",
        "d04malikahs_well"
    ];

    private static DutyFlowDocument LoadOfficialFlow(string dutyKey)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "packs", "_official", "duties", dutyKey, "flow.json");
            if (File.Exists(candidate))
            {
                var doc = JsonSerializer.Deserialize(File.ReadAllText(candidate), DutyFlowJsonContext.Default.DutyFlowDocument);
                Assert.NotNull(doc);
                return doc!;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"Official flow.json not found for duty '{dutyKey}'.");
    }

    private static float HorizDist(DutyFlowVector3 a, DutyFlowVector3 b)
        => MathF.Sqrt(DutyFlowVector3.HorizontalDistanceSquared(a, b));

    private static float HorizDist(Vector3 a, Vector3 b)
        => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static void AssertSmoothElevationChain(string label, IReadOnlyList<Vector3> points, float maxStepDeltaY, float maxSlope = 0.75f)
    {
        Assert.True(points.Count >= 2, $"{label}: chain must contain at least 2 points.");
        for (var i = 1; i < points.Count; i++)
        {
            var dy = MathF.Abs(points[i].Y - points[i - 1].Y);
            var h = HorizDist(points[i - 1], points[i]);
            Assert.True(dy <= maxStepDeltaY,
                $"{label}: subsegment [{i - 1}->{i}] |dY|={dy:F2}y exceeds {maxStepDeltaY:F2}y ({points[i - 1]} -> {points[i]}).");
            if (dy >= 5f)
            {
                Assert.True(h > 0.01f && dy / h <= maxSlope,
                    $"{label}: subsegment [{i - 1}->{i}] slope={dy / MathF.Max(h, 0.01f):F2} exceeds {maxSlope:F2}.");
            }
        }
    }

    private static List<Vector3> BuildNodeChain(DutyFlowDocument doc, string fromId, string toId)
    {
        var from = Assert.Single(doc.Nodes, n => n.Id == fromId);
        var to = Assert.Single(doc.Nodes, n => n.Id == toId);
        var chain = new List<Vector3> { from.Position.ToVector3() };
        chain.AddRange(to.Waypoints.Select(w => w.ToVector3()));
        chain.Add(to.Position.ToVector3());
        return chain;
    }

    [Fact]
    public void All9Batch3TargetFlows_PassStrictDutyFlowValidationWithZeroIssues()
    {
        foreach (var dutyKey in AuditedDuties)
        {
            var doc = LoadOfficialFlow(dutyKey);
            var result = DutyFlowValidator.Validate(doc);
            Assert.True(result.IsValid, $"{dutyKey}: " + string.Join("; ", result.Issues.Select(i => $"{i.Code}({i.NodeId}):{i.Message}")));
            Assert.Empty(result.Issues);
        }
    }

    [Fact]
    public void TheAery_AllSixSteepUphillRampsHaveSmoothGroundedWaypointsAndPreserveCliffDescent()
    {
        var doc = LoadOfficialFlow("d_d2d2_1065");

        var rampPairs = new (string From, string To, int MinWaypoints)[]
        {
            ("lgb_wp_10", "lgb_wp_11", 2),
            ("lgb_wp_12", "lgb_wp_13", 2),
            ("lgb_wp_14", "lgb_wp_16", 3),
            ("lgb_wp_16", "lgb_wp_17", 3),
            ("lgb_wp_18", "lgb_wp_19", 5),
            ("pull_21", "wp_22", 4),
        };

        foreach (var (fromId, toId, minWps) in rampPairs)
        {
            var toNode = Assert.Single(doc.Nodes, n => n.Id == toId);
            Assert.True(toNode.Waypoints.Count >= minWps, $"d_d2d2_1065/{toId} expected >= {minWps} grounded waypoints.");
            AssertSmoothElevationChain($"d_d2d2_1065 {fromId}->{toId}", BuildNodeChain(doc, fromId, toId), maxStepDeltaY: 11.0f);
        }

        // Preserve legitimate multi-tier cliff descent after Boss 1 (Rangda).
        var drop9 = Assert.Single(doc.Nodes, n => n.Id == "lgb_drop_9");
        Assert.Equal(5, drop9.Waypoints.Count);
    }

    [Fact]
    public void TowerOfBabil_AddsGroundedEntranceStairsSplitsWp3RampAndRoutesPull37AroundCorner()
    {
        var doc = LoadOfficialFlow("d02tower_of_babil");

        // Entrance anchor stays on respawn floor (-199.5y) and climbs switchback stairs to pull_1.
        Assert.Equal("wp_entrance_0", doc.Nodes[0].Id);
        Assert.Equal("pull_1", doc.Nodes[1].Id);
        var respawn = new DutyFlowVector3(-265.0f, -199.5f, 379.0f);
        Assert.True(HorizDist(respawn, doc.Nodes[0].Position) <= 10f);
        Assert.InRange(MathF.Abs(doc.Nodes[0].Position.Y - respawn.Y), 0f, 0.5f);
        AssertSmoothElevationChain("d02tower_of_babil wp_entrance_0->pull_1", BuildNodeChain(doc, "wp_entrance_0", "pull_1"), maxStepDeltaY: 6.5f);

        // Switchback ramp down from pull_2 (-180.27y) to wp_3 (-200.0y).
        var wp3 = Assert.Single(doc.Nodes, n => n.Id == "wp_3");
        Assert.True(wp3.Waypoints.Count >= 4);
        AssertSmoothElevationChain("d02tower_of_babil pull_2->wp_3", BuildNodeChain(doc, "pull_2", "wp_3"), maxStepDeltaY: 6.5f);

        // Curved hallway between pull_36 and pull_37 eliminates both cliff SegmentDiscontinuity hits.
        var pull37 = Assert.Single(doc.Nodes, n => n.Id == "pull_37");
        Assert.True(pull37.Waypoints.Count >= 3);
        AssertSmoothElevationChain("d02tower_of_babil pull_36->pull_37", BuildNodeChain(doc, "pull_36", "pull_37"), maxStepDeltaY: 4.0f);

        // Preserve east conveyor corridor and blue-line transition trigger.
        var pull5 = Assert.Single(doc.Nodes, n => n.Id == "pull_5");
        var trans21 = Assert.Single(doc.Nodes, n => n.Id == "trans_21");
        Assert.InRange(pull5.Position.X, -255f, -249f);
        Assert.InRange(trans21.Position.Z, -153.0f, -151.67f);
    }

    [Fact]
    public void Praetorium_ClearsTerminalWallClipsAndModelsLever9CutsceneTransition()
    {
        var doc = LoadOfficialFlow("d14praetorium");

        var lever9Idx = doc.Nodes.FindIndex(n => n.Id == "lever_9");
        var trans9bIdx = doc.Nodes.FindIndex(n => n.Id == "trans_9b");
        var dsc10Idx = doc.Nodes.FindIndex(n => n.Id == "pull_dsc_10");
        Assert.True(lever9Idx >= 0 && trans9bIdx == lever9Idx + 1 && dsc10Idx == trans9bIdx + 1,
            "trans_9b must bridge lever_9 (Y=76) and pull_dsc_10 (Y=102).");

        var lever9 = doc.Nodes[lever9Idx];
        var oldLever9 = new DutyFlowVector3(174.78f, 76f, 3.76f);
        Assert.InRange(HorizDist(lever9.Position, oldLever9), 0.25f, lever9.MaxInteractDistanceYalms - 1.0f);
        Assert.InRange(lever9.Position.Y, 75.9f, 76.1f);

        var trans9b = doc.Nodes[trans9bIdx];
        Assert.Equal(DutyFlowNodeKind.Transition, trans9b.Kind);
        Assert.True(trans9b.BypassNavmesh);
        Assert.NotNull(trans9b.ExpectedDestination);
        Assert.InRange(Vector3.Distance(trans9b.ExpectedDestination!.Value.ToVector3(), doc.Nodes[dsc10Idx].Position.ToVector3()), 0f, 0.5f);

        var lever15 = Assert.Single(doc.Nodes, n => n.Id == "lever_15");
        var trans16 = Assert.Single(doc.Nodes, n => n.Id == "trans_16");
        var oldLever15 = new DutyFlowVector3(-238.41f, -104f, -19.2f);
        Assert.InRange(HorizDist(lever15.Position, oldLever15), 0.5f, lever15.MaxInteractDistanceYalms - 1.0f);
        Assert.Equal(lever15.Position, trans16.Position);
    }

    [Fact]
    public void DohnMheg_SplitsWaterSlideApproachToNavexAndClearsChest24WallClip()
    {
        var doc = LoadOfficialFlow("d02dohn_mheg");

        var approachIdx = doc.Nodes.FindIndex(n => n.Id == "wp_16_approach");
        var warpIdx = doc.Nodes.FindIndex(n => n.Id == "lgb_warp_16");
        Assert.True(approachIdx >= 0 && warpIdx == approachIdx + 1, "wp_16_approach must immediately precede lgb_warp_16.");

        var approach = doc.Nodes[approachIdx];
        var warp = doc.Nodes[warpIdx];
        Assert.Equal(DutyFlowNodeKind.PullAnchor, approach.Kind);
        Assert.False(approach.BypassNavmesh);
        Assert.Empty(warp.Waypoints);
        Assert.True(warp.BypassNavmesh);
        Assert.True(warp.DirectMoveDurationSec >= 3f);
        Assert.InRange(HorizDist(approach.Position, warp.Position), 2.0f, 10.0f);

        var chest24 = Assert.Single(doc.Nodes, n => n.Id == "chest_24");
        var oldChest24 = new DutyFlowVector3(-119.67f, -156f, -169.661f);
        Assert.InRange(HorizDist(chest24.Position, oldChest24), 0.4f, chest24.MaxInteractDistanceYalms - 1.0f);
    }

    [Fact]
    public void QitanaRavel_RoutesTcWp23aAroundPitAndGroundsTrans24WithoutShiftingNodeIndices()
    {
        var doc = LoadOfficialFlow("d03qitana_ravel");

        // Keep exact node indices expected by Issue #338 regression tests.
        Assert.Equal("lgb_wp_13", doc.Nodes[15].Id);
        Assert.Equal("lgb_wp_14a", doc.Nodes[17].Id);
        Assert.Equal("trans_15", doc.Nodes[19].Id);
        Assert.Equal("trans_24", doc.Nodes[32].Id);

        var tc23a = Assert.Single(doc.Nodes, n => n.Id == "tc_wp_23a");
        Assert.True(tc23a.Waypoints.Count >= 3);
        Assert.Contains(tc23a.Waypoints, w => w.Z >= -421.5f);
        AssertSmoothElevationChain("d03qitana_ravel chest_4->tc_wp_23a", BuildNodeChain(doc, "chest_4", "tc_wp_23a"), maxStepDeltaY: 2.0f);

        var trans24 = doc.Nodes[32];
        Assert.InRange(trans24.Position.Y, -60.1f, -59.6f);
        Assert.True(trans24.BypassNavmesh);
        Assert.True(trans24.DirectMoveDurationSec >= 3f);
    }

    [Fact]
    public void CopperbellMines_RoutesGeneric18AroundPillarSplitsLgWp25AndPreservesLiftDecks()
    {
        var doc = LoadOfficialFlow("d_w1d1_1038");

        var generic18 = Assert.Single(doc.Nodes, n => n.Id == "generic_18");
        Assert.True(generic18.Waypoints.Count >= 2);
        Assert.Contains(generic18.Waypoints, w => w.Z >= 61.0f);
        AssertSmoothElevationChain("d_w1d1_1038 lever_17->generic_18", BuildNodeChain(doc, "lever_17", "generic_18"), maxStepDeltaY: 2.0f);

        var wp25 = Assert.Single(doc.Nodes, n => n.Id == "lgb_wp_25");
        Assert.True(wp25.Waypoints.Count >= 3);
        AssertSmoothElevationChain("d_w1d1_1038 lgb_wp_24->lgb_wp_25", BuildNodeChain(doc, "lgb_wp_24", "lgb_wp_25"), maxStepDeltaY: 9.0f);

        // Preserve dynamic SGB lift deck arrival heights flush with landing platforms.
        var lift1 = Assert.Single(doc.Nodes, n => n.Id == "lift_floor1");
        var lift2 = Assert.Single(doc.Nodes, n => n.Id == "lift_floor2");
        Assert.InRange(lift1.ExpectedDestination!.Value.Y, -6.2f, -5.8f);
        Assert.InRange(lift2.ExpectedDestination!.Value.Y, -38.5f, -38.0f);
    }

    [Fact]
    public void GhimlytDark_PrependsGroundedEntranceTrenchRouteBeforeTrans1()
    {
        var doc = LoadOfficialFlow("d15ghimlyt_dark");

        Assert.Equal("wp_entrance_0", doc.Nodes[0].Id);
        Assert.Equal("wp_1_approach", doc.Nodes[1].Id);
        Assert.Equal("trans_1", doc.Nodes[2].Id);

        var respawn = new DutyFlowVector3(-414.022f, 106.963f, 158.088f);
        Assert.True(HorizDist(respawn, doc.Nodes[0].Position) <= 2.0f);
        Assert.InRange(MathF.Abs(doc.Nodes[0].Position.Y - respawn.Y), 0f, 0.25f);
        Assert.False(doc.Nodes[0].BypassNavmesh);
        Assert.False(doc.Nodes[1].BypassNavmesh);
        AssertSmoothElevationChain("d15ghimlyt_dark wp_entrance_0->wp_1_approach", BuildNodeChain(doc, "wp_entrance_0", "wp_1_approach"), maxStepDeltaY: 8.0f);
        Assert.True(HorizDist(doc.Nodes[1].Position, doc.Nodes[2].Position) <= 12.0f);
    }

    [Fact]
    public void TheClyteum_SplitsLongDirectWalksClearsWallClipsAndGroundsTransitions()
    {
        var doc = LoadOfficialFlow("d13the_clyteum");

        var wp5Idx = doc.Nodes.FindIndex(n => n.Id == "wp_5_approach");
        var trans5Idx = doc.Nodes.FindIndex(n => n.Id == "trans_5");
        Assert.True(wp5Idx >= 0 && trans5Idx == wp5Idx + 1);
        Assert.False(doc.Nodes[wp5Idx].BypassNavmesh);
        Assert.True(HorizDist(doc.Nodes[wp5Idx].Position, doc.Nodes[trans5Idx].Position) <= 25.0f);

        var chest10 = Assert.Single(doc.Nodes, n => n.Id == "chest_10");
        Assert.InRange(HorizDist(chest10.Position, new DutyFlowVector3(653.033f, -7.567f, 2.151f)), 0.4f, chest10.MaxInteractDistanceYalms - 1.0f);

        var wp12bIdx = doc.Nodes.FindIndex(n => n.Id == "wp_12b_approach");
        var trans12bIdx = doc.Nodes.FindIndex(n => n.Id == "trans_12b");
        Assert.True(wp12bIdx >= 0 && trans12bIdx == wp12bIdx + 1);
        Assert.False(doc.Nodes[wp12bIdx].BypassNavmesh);
        AssertSmoothElevationChain("d13the_clyteum pull_12->wp_12b_approach", BuildNodeChain(doc, "pull_12", "wp_12b_approach"), maxStepDeltaY: 11.5f);
        Assert.Empty(doc.Nodes[trans12bIdx].Waypoints);
        Assert.True(HorizDist(doc.Nodes[wp12bIdx].Position, doc.Nodes[trans12bIdx].Position) <= 15.0f);
        Assert.InRange(doc.Nodes[trans12bIdx].Position.Y, 3.7f, 4.2f);

        var trans17 = Assert.Single(doc.Nodes, n => n.Id == "trans_17");
        Assert.InRange(trans17.Position.Y, 8.0f, 8.3f);

        var wp20bIdx = doc.Nodes.FindIndex(n => n.Id == "wp_20b_approach");
        var trans20bIdx = doc.Nodes.FindIndex(n => n.Id == "trans_20b");
        Assert.True(wp20bIdx >= 0 && trans20bIdx == wp20bIdx + 1);
        Assert.False(doc.Nodes[wp20bIdx].BypassNavmesh);
        Assert.Empty(doc.Nodes[trans20bIdx].Waypoints);
        Assert.True(doc.Nodes[trans20bIdx].BypassNavmesh);
        Assert.True(doc.Nodes[trans20bIdx].DirectMoveDurationSec >= 3f);
        Assert.InRange(HorizDist(doc.Nodes[wp20bIdx].Position, doc.Nodes[trans20bIdx].Position), 2.0f, 8.0f);
        Assert.InRange(doc.Nodes[trans20bIdx].Position.Y, 75.9f, 76.4f);
    }

    [Fact]
    public void TheClyteumEngine_ApproachesTrans20bLipOnNavexThenDirectWalksDownStairs()
    {
        var doc = LoadOfficialFlow("d13the_clyteum");
        var wp20bIdx = doc.Nodes.FindIndex(n => n.Id == "wp_20b_approach");
        Assert.True(wp20bIdx >= 0);

        var engine = new DutyFlowEngine(new StubFlowPort());
        var pos = doc.Nodes[wp20bIdx].Position.ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, pos, 0f).IsValid);
        Assert.True(engine.JumpToNode(wp20bIdx, pos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick() => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 1345u,
            InDuty = true,
            IsDutyStarted = true,
            PlayerPosition = pos
        });

        // Arriving at wp_20b_approach advances onto trans_20b.
        var step = Tick();
        Assert.Equal("trans_20b", step.NodeId);

        // Moving to the top lip of the staircase engages OffMeshTransitionDirect heading south (-Z).
        pos = doc.Nodes[wp20bIdx + 1].Position.ToVector3();
        step = Tick();
        Assert.Equal("trans_20b", step.NodeId);
        Assert.True(step.MoveRequest.IsActive);
        Assert.Equal(DutyFlowTravelMode.OffMeshTransitionDirect, step.MoveRequest.TravelMode);
        Assert.True(step.MoveRequest.DirectMoveDirectionXZ.Y < -0.9f,
            $"Expected southward (-Z) heading down stairs, got {step.MoveRequest.DirectMoveDirectionXZ}.");

        // Landing at the bottom of the stairs advances to Boss 3 (Malphas).
        pos = doc.Nodes[wp20bIdx + 1].ExpectedDestination!.Value.ToVector3();
        step = Tick();
        Assert.Equal("boss_3_d133malphas", step.NodeId);
    }

    private sealed class StubFlowPort : IDutyFlowPort
    {
        public DutyFlowCapabilities Capabilities => DutyFlowCapabilities.ConfirmYesNo | DutyFlowCapabilities.UseReturn;
        public DutyFlowPortResult TryInteract(ulong gameObjectId, uint dataId, DutyInteractableKind kind) => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryConfirmSelectYesNo(bool accept) => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryUseReturn() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryConfirmRevive() => DutyFlowPortResult.Succeeded;
        public void SetCombatActive(bool active, bool suspendAutoTarget) { }
        public DutyFlowPortResult TryLeaveDuty(bool forced) => DutyFlowPortResult.Succeeded;
    }
}
