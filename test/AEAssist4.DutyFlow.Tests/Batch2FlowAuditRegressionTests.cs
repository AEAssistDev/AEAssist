using System.Numerics;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>
/// Batch 2 离线碰撞贴地审计修复回归测试：覆盖 12 份官方副本 flow.json 的 P0 阻断修复、
/// Tier-1 陡坡/楼梯拆点与非传送型控制盘/退出点分类修复。
/// </summary>
public sealed class Batch2FlowAuditRegressionTests
{
    private static readonly string[] OwnedDuties =
    [
        "d02worqor_zormor",
        "d06aetherochemical_research_facility",
        "d12mistwake",
        "d11meso_terminal",
        "d_d2d3_1109",
        "d_r2d1_1366",
        "d06haukke",
        "d_w1d3_1267",
        "d12aurum_vale",
        "d10underkeep",
        "d05origenics",
        "d11antitower"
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

    private static void AssertSmoothElevationChain(string label, IReadOnlyList<Vector3> points, float maxStepDeltaY)
    {
        Assert.True(points.Count >= 2, $"{label}: chain must have at least 2 points.");
        for (var i = 1; i < points.Count; i++)
        {
            var dy = MathF.Abs(points[i].Y - points[i - 1].Y);
            Assert.True(dy <= maxStepDeltaY,
                $"{label}: subsegment [{i - 1}->{i}] |dY|={dy:F2}y exceeds {maxStepDeltaY:F2}y ({points[i - 1]} -> {points[i]}).");
        }
    }

    [Fact]
    public void All12Batch2Flows_PassStrictDutyFlowValidationWithZeroIssues()
    {
        foreach (var dutyKey in OwnedDuties)
        {
            var doc = LoadOfficialFlow(dutyKey);
            var result = DutyFlowValidator.Validate(doc);
            Assert.True(result.IsValid, $"{dutyKey}: " + string.Join("; ", result.Issues.Select(i => $"{i.Code}({i.NodeId}):{i.Message}")));
            Assert.Empty(result.Issues);
        }
    }

    [Fact]
    public void WorqorZormor_GroundsWp10AndSplitsTrans13CliffApproach()
    {
        var doc = LoadOfficialFlow("d02worqor_zormor");

        var wp10 = Assert.Single(doc.Nodes, n => n.Id == "lgb_wp_10");
        Assert.Single(wp10.Waypoints);
        Assert.InRange(wp10.Waypoints[0].Y, 71.8f, 72.0f);

        var approachIdx = doc.Nodes.FindIndex(n => n.Id == "wp_13_approach");
        var transIdx = doc.Nodes.FindIndex(n => n.Id == "trans_13");
        Assert.True(approachIdx >= 0 && transIdx == approachIdx + 1, "wp_13_approach must immediately precede trans_13.");

        var approach = doc.Nodes[approachIdx];
        Assert.Equal(DutyFlowNodeKind.PullAnchor, approach.Kind);
        Assert.False(approach.BypassNavmesh);
        Assert.InRange(approach.Position.Y, 104.0f, 104.8f);

        var trans = doc.Nodes[transIdx];
        Assert.Equal(DutyFlowNodeKind.Transition, trans.Kind);
        Assert.True(trans.BypassNavmesh);
        Assert.True(trans.DirectMoveDurationSec >= 3f);
    }

    [Fact]
    public void AetherochemicalResearchFacility_Trans19UsesDirectWalkClearOfShaftBarrier()
    {
        var doc = LoadOfficialFlow("d06aetherochemical_research_facility");
        var trans19 = Assert.Single(doc.Nodes, n => n.Id == "trans_19");

        Assert.Equal(DutyFlowNodeKind.Transition, trans19.Kind);
        Assert.True(trans19.BypassNavmesh);
        Assert.True(trans19.DirectMoveDurationSec >= 3f);
        Assert.NotNull(trans19.ExpectedDestination);
        Assert.InRange(Vector3.Distance(trans19.Position.ToVector3(), new Vector3(-366.74f, -299.984f, -261.78f)), 0f, 1.5f);
    }

    [Fact]
    public void Mistwake_Trans5FollowsGroundedRampWithoutRockLedgeDetour()
    {
        var doc = LoadOfficialFlow("d12mistwake");
        var approach = Assert.Single(doc.Nodes, n => n.Id == "wp_5_approach");
        var trans5 = Assert.Single(doc.Nodes, n => n.Id == "trans_5");

        Assert.False(approach.BypassNavmesh);
        Assert.InRange(approach.Position.Y, 35.8f, 36.8f);
        Assert.Empty(trans5.Waypoints);
        Assert.InRange(trans5.Position.Y, 33.8f, 34.4f);
        Assert.True(trans5.BypassNavmesh);
        Assert.True(trans5.DirectMoveDurationSec >= 4f);

        var horiz = MathF.Sqrt(DutyFlowVector3.HorizontalDistanceSquared(approach.Position, trans5.Position));
        Assert.InRange(horiz, 2f, 10f);
    }

    [Fact]
    public void MesoTerminal_Trans14GroundedToJumpPad()
    {
        var doc = LoadOfficialFlow("d11meso_terminal");
        var trans14 = Assert.Single(doc.Nodes, n => n.Id == "trans_14");
        Assert.InRange(trans14.Position.Y, -484.1f, -483.7f);
    }

    [Fact]
    public void GreatGubalLibrary_Wp22ClearedFromDemonTomePushOutBox()
    {
        var doc = LoadOfficialFlow("d_d2d3_1109");
        var wp22 = Assert.Single(doc.Nodes, n => n.Id == "lgb_wp_22");
        // Demon Tome push-out box occupies X in [-8, 8]; wp22 must sit east of the book on Y=0.
        Assert.True(wp22.Position.X >= 10f, $"lgb_wp_22 X={wp22.Position.X} must be outside Demon Tome box [-8..8].");
        Assert.InRange(wp22.Position.Y, -0.25f, 0.25f);
    }

    [Fact]
    public void DuskVigil_Lever2PositionedGroundedOutsideWinchBoxWithinInteractRange()
    {
        var doc = LoadOfficialFlow("d_r2d1_1366");
        var lever2 = Assert.Single(doc.Nodes, n => n.Id == "lever_2");
        Assert.Equal(DutyFlowNodeKind.Interactable, lever2.Kind);
        Assert.Equal(2005173u, lever2.DataId);
        Assert.InRange(lever2.Position.Y, 0.8f, 1.2f);

        var winchCenter = new Vector3(-3.958f, 1.125f, 32.35f);
        var horizDist = MathF.Sqrt(DutyFlowVector3.HorizontalDistanceSquared(lever2.Position, new DutyFlowVector3(winchCenter.X, winchCenter.Y, winchCenter.Z)));
        Assert.InRange(horizDist, 0.6f, lever2.MaxInteractDistanceYalms - 0.5f);
    }

    [Fact]
    public void Tier1StaircaseAndRampRoutes_HaveSmoothGroundedWaypoints()
    {
        // d06haukke: mistletoe_door -> b1_landing U-shaped staircase
        var haukke = LoadOfficialFlow("d06haukke");
        var door = Assert.Single(haukke.Nodes, n => n.Id == "mistletoe_door");
        var b1 = Assert.Single(haukke.Nodes, n => n.Id == "b1_landing");
        Assert.True(b1.Waypoints.Count >= 6);
        var haukkeChain = new List<Vector3> { door.Position.ToVector3() };
        haukkeChain.AddRange(b1.Waypoints.Select(w => w.ToVector3()));
        haukkeChain.Add(b1.Position.ToVector3());
        AssertSmoothElevationChain("d06haukke mistletoe_door->b1_landing", haukkeChain, 6.0f);

        // d_w1d3_1267: wp_7_stairs_down_1 -> wp_8_stairs_down_2
        var qarn = LoadOfficialFlow("d_w1d3_1267");
        var wp7 = Assert.Single(qarn.Nodes, n => n.Id == "wp_7_stairs_down_1");
        var wp8 = Assert.Single(qarn.Nodes, n => n.Id == "wp_8_stairs_down_2");
        Assert.True(wp8.Waypoints.Count >= 8);
        var qarnChain = new List<Vector3> { wp7.Position.ToVector3() };
        qarnChain.AddRange(wp8.Waypoints.Select(w => w.ToVector3()));
        qarnChain.Add(wp8.Position.ToVector3());
        AssertSmoothElevationChain("d_w1d3_1267 wp_7->wp_8", qarnChain, 6.0f);

        // d12aurum_vale: pull_3 -> chest_4 -> wait_5
        var aurum = LoadOfficialFlow("d12aurum_vale");
        var pull3 = Assert.Single(aurum.Nodes, n => n.Id == "pull_3");
        var chest4 = Assert.Single(aurum.Nodes, n => n.Id == "chest_4");
        var wait5 = Assert.Single(aurum.Nodes, n => n.Id == "wait_5");
        Assert.NotEmpty(chest4.Waypoints);
        Assert.True(wait5.Waypoints.Count >= 4);
        var aurumChain = new List<Vector3> { pull3.Position.ToVector3() };
        aurumChain.AddRange(chest4.Waypoints.Select(w => w.ToVector3()));
        aurumChain.Add(chest4.Position.ToVector3());
        aurumChain.AddRange(wait5.Waypoints.Select(w => w.ToVector3()));
        aurumChain.Add(wait5.Position.ToVector3());
        AssertSmoothElevationChain("d12aurum_vale pull_3->chest_4->wait_5", aurumChain, 6.0f);

        // d10underkeep: lgb_wp_6 -> trans_6_drop -> lgb_wp_7 -> lgb_wp_8
        var underkeep = LoadOfficialFlow("d10underkeep");
        var uk6 = Assert.Single(underkeep.Nodes, n => n.Id == "lgb_wp_6");
        var ukDrop = Assert.Single(underkeep.Nodes, n => n.Id == "trans_6_drop");
        var uk7 = Assert.Single(underkeep.Nodes, n => n.Id == "lgb_wp_7");
        var uk8 = Assert.Single(underkeep.Nodes, n => n.Id == "lgb_wp_8");
        Assert.False(uk6.BypassNavmesh);
        Assert.Equal(DutyFlowNodeKind.Transition, ukDrop.Kind);
        Assert.True(ukDrop.BypassNavmesh);
        Assert.True(ukDrop.DirectMoveDurationSec >= 3f);
        Assert.NotNull(ukDrop.ExpectedDestination);
        Assert.InRange(Vector3.Distance(ukDrop.ExpectedDestination!.Value.ToVector3(), uk7.Position.ToVector3()), 0f, 1.0f);
        Assert.Empty(uk7.Waypoints);
        Assert.True(uk8.Waypoints.Count >= 4);
        var ukRampChain = new List<Vector3> { uk7.Position.ToVector3() };
        ukRampChain.AddRange(uk8.Waypoints.Select(w => w.ToVector3()));
        ukRampChain.Add(uk8.Position.ToVector3());
        AssertSmoothElevationChain("d10underkeep lgb_wp_7->lgb_wp_8", ukRampChain, 5.0f);
    }

    [Fact]
    public void OrigenicsLift4AndAntitowerPortal9_DoNotRequireTransportExpectedDestination()
    {
        var origenics = LoadOfficialFlow("d05origenics");
        var lift4 = Assert.Single(origenics.Nodes, n => n.Id == "lift_4");
        Assert.Equal(DutyFlowNodeKind.Interactable, lift4.Kind);
        Assert.Equal(2013731u, lift4.DataId);
        Assert.Equal(DutyInteractableKind.Lever, lift4.InteractableKind);
        Assert.Null(lift4.ExpectedDestination);

        var antitower = LoadOfficialFlow("d11antitower");
        var portal9 = Assert.Single(antitower.Nodes, n => n.Id == "portal_9");
        Assert.Equal(DutyFlowNodeKind.Interactable, portal9.Kind);
        Assert.Equal(2000139u, portal9.DataId);
        Assert.Equal(DutyInteractableKind.Generic, portal9.InteractableKind);
        Assert.True(portal9.RequiresYesNo);
        Assert.Null(portal9.ExpectedDestination);
    }

    [Fact]
    public void UnderkeepEngine_WalksToDropLipThenLandsAndTraversesLowerRamp()
    {
        var doc = LoadOfficialFlow("d10underkeep");
        var wp6Idx = doc.Nodes.FindIndex(n => n.Id == "lgb_wp_6");
        Assert.True(wp6Idx >= 0);

        var engine = new DutyFlowEngine(new StubFlowPort());
        var pos = doc.Nodes[wp6Idx].Position.ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, pos, 0f).IsValid);
        Assert.True(engine.JumpToNode(wp6Idx, pos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick() => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 1266,
            InDuty = true,
            IsDutyStarted = true,
            PlayerRole = DutyFlowRoleCategory.Tank,
            PlayerPosition = pos
        });

        // Arrives at lgb_wp_6 and advances to trans_6_drop with BypassNavmesh direct walk.
        var step = Tick();
        for (var i = 0; i < 6 && step.State != DutyFlowState.WaitingTransition; i++)
        {
            if (step.MoveRequest.IsActive)
                pos = step.MoveRequest.TargetPosition;
            step = Tick();
        }

        Assert.Equal(DutyFlowState.WaitingTransition, step.State);
        Assert.Equal("trans_6_drop", step.NodeId);
        Assert.True(
            step.MoveRequest.TravelMode is DutyFlowTravelMode.DirectWalkExplicit or DutyFlowTravelMode.OffMeshTransitionDirect,
            $"Expected direct-walk travel mode on trans_6_drop, got {step.MoveRequest.TravelMode}.");

        // Simulate landing at lgb_wp_7 on lower floor -> engine confirms drop and walks ramp to lgb_wp_8.
        pos = new Vector3(-246.493f, -59.77f, 163.962f);
        step = Tick();
        Assert.Equal(DutyFlowState.RunningNode, step.State);
        Assert.Equal("lgb_wp_7", step.NodeId);

        step = Tick();
        Assert.Equal(DutyFlowState.RunningNode, step.State);
        Assert.Equal("lgb_wp_8", step.NodeId);
        Assert.True(step.MoveRequest.IsActive);
        Assert.Equal(DutyFlowTravelMode.NavexPath, step.MoveRequest.TravelMode);
        Assert.InRange(step.MoveRequest.TargetPosition.Y, -61.0f, -59.5f);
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
