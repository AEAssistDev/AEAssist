using System.Numerics;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>
/// Batch 4C 离线 sqpack 碰撞贴地审计回归测试：覆盖 5 份 Batch 2 已改官方副本 flow.json 的剩余
/// FLOW_DIRECT_WALK_LONG_SEGMENT 与 FLOW_NORMAL_EDGE_EXCEEDS_SLOPE_LIMIT 修复（共 8 条），
/// 同时验证不破坏 Batch 2 既有修复与 DutyFlowEngine 运行时推进语义。
/// </summary>
public sealed class Batch4FlowDirtyAuditTests
{
    private const float SlopeMaxDeltaYalms = 15.0f;
    private const float LongDirectWalkThresholdYalms = 35.0f;

    private static readonly string[] OwnedDuties =
    [
        "d11antitower",
        "d02worqor_zormor",
        "d06aetherochemical_research_facility",
        "d10underkeep",
        "d_r2d1_1366"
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

    private static List<Vector3> BuildNodeChain(DutyFlowDocument doc, string fromId, string toId)
    {
        var from = Assert.Single(doc.Nodes, n => n.Id == fromId);
        var to = Assert.Single(doc.Nodes, n => n.Id == toId);
        var chain = new List<Vector3> { from.Position.ToVector3() };
        chain.AddRange(to.Waypoints.Select(w => w.ToVector3()));
        chain.Add(to.Position.ToVector3());
        return chain;
    }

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

    private static DutyFlowVector3? ResolvePreviousPoint(List<DutyFlowNode> nodes, int index)
    {
        if (index <= 0)
            return null;
        var prev = nodes[index - 1];
        var prevIsWarp = prev.Kind is DutyFlowNodeKind.Shortcut or DutyFlowNodeKind.Transition
            || prev.TransitionKind is DutyTransitionKind.CliffDrop or DutyTransitionKind.VerticalLift or DutyTransitionKind.InteractWarp or DutyTransitionKind.WalkThroughPortal or DutyTransitionKind.ReturnSpell
            || (prev.Kind == DutyFlowNodeKind.Interactable && prev.InteractableKind is DutyInteractableKind.Portal or DutyInteractableKind.Lift or DutyInteractableKind.Shortcut);
        if (prevIsWarp && prev.ExpectedDestination is { } dest)
            return dest;
        return prev.Position;
    }

    [Fact]
    public void All5Batch4DirtyFlows_PassStrictValidationAndZeroSlopeOrLongDirectWalkViolations()
    {
        foreach (var dutyKey in OwnedDuties)
        {
            var doc = LoadOfficialFlow(dutyKey);
            var validation = DutyFlowValidator.Validate(doc);
            Assert.True(validation.IsValid, $"{dutyKey}: " + string.Join("; ", validation.Issues.Select(i => $"{i.Code}({i.NodeId}):{i.Message}")));
            Assert.Empty(validation.Issues);

            for (var i = 0; i < doc.Nodes.Count; i++)
            {
                var node = doc.Nodes[i];
                var effectiveDirect = node.BypassNavmesh || node.NavigationMode == DutyFlowNavigationMode.DirectWalk;
                var isInteractWarp = node.Kind == DutyFlowNodeKind.Interactable
                    && node.InteractableKind is DutyInteractableKind.Portal or DutyInteractableKind.Lift or DutyInteractableKind.Shortcut;
                var prevPos = ResolvePreviousPoint(doc.Nodes, i);

                // Check FLOW_NORMAL_EDGE_EXCEEDS_SLOPE_LIMIT across entry edge and internal waypoint edges.
                if (node.Kind is not (DutyFlowNodeKind.Shortcut or DutyFlowNodeKind.Transition) && !isInteractWarp && prevPos.HasValue)
                {
                    var prevNode = doc.Nodes[i - 1];
                    var prevIsWarp = prevNode.Kind is DutyFlowNodeKind.Shortcut or DutyFlowNodeKind.Transition
                        || prevNode.TransitionKind is DutyTransitionKind.CliffDrop or DutyTransitionKind.VerticalLift or DutyTransitionKind.InteractWarp or DutyTransitionKind.WalkThroughPortal or DutyTransitionKind.ReturnSpell
                        || (prevNode.Kind == DutyFlowNodeKind.Interactable && prevNode.InteractableKind is DutyInteractableKind.Portal or DutyInteractableKind.Lift or DutyInteractableKind.Shortcut);
                    if (!prevIsWarp && !effectiveDirect)
                    {
                        var entryPos = node.Waypoints.Count > 0 ? node.Waypoints[0] : node.Position;
                        var entryDy = MathF.Abs(prevPos.Value.Y - entryPos.Y);
                        Assert.True(entryDy <= SlopeMaxDeltaYalms,
                            $"{dutyKey}/{node.Id}: entry |dY|={entryDy:F2}y exceeds {SlopeMaxDeltaYalms:F0}y.");
                    }
                }

                // Check FLOW_DIRECT_WALK_LONG_SEGMENT.
                if (effectiveDirect && !isInteractWarp && node.Kind != DutyFlowNodeKind.Shortcut)
                {
                    var cursor = prevPos;
                    for (var w = 0; w < node.Waypoints.Count; w++)
                    {
                        var wp = node.Waypoints[w];
                        if (cursor.HasValue)
                        {
                            var d = HorizDist(cursor.Value, wp);
                            Assert.True(d <= LongDirectWalkThresholdYalms,
                                $"{dutyKey}/{node.Id}.waypoints[{w}]: direct-walk length {d:F1}y exceeds {LongDirectWalkThresholdYalms:F0}y.");
                        }
                        cursor = wp;
                    }

                    if (cursor.HasValue)
                    {
                        var d = HorizDist(cursor.Value, node.Position);
                        Assert.True(d <= LongDirectWalkThresholdYalms,
                            $"{dutyKey}/{node.Id}: direct-walk length {d:F1}y exceeds {LongDirectWalkThresholdYalms:F0}y.");
                    }
                }
            }
        }
    }

    [Fact]
    public void Antitower_SplitsTransAutomove3ApproachAndRemovesDuplicateAutoTransitions()
    {
        var doc = LoadOfficialFlow("d11antitower");

        // Duplicate auto_transition nodes (trans_4, trans_6, trans_8) must be removed.
        Assert.DoesNotContain(doc.Nodes, n => n.Id is "trans_4" or "trans_6" or "trans_8");

        var approachIdx = doc.Nodes.FindIndex(n => n.Id == "wp_3_approach");
        var trans3Idx = doc.Nodes.FindIndex(n => n.Id == "trans_automove_3");
        var boss1Idx = doc.Nodes.FindIndex(n => n.Id == "boss_1_d111zuroroggo");
        Assert.True(approachIdx >= 0 && trans3Idx == approachIdx + 1 && boss1Idx == trans3Idx + 1,
            "wp_3_approach -> trans_automove_3 -> boss_1_d111zuroroggo must be contiguous.");

        var approach = doc.Nodes[approachIdx];
        Assert.Equal(DutyFlowNodeKind.PullAnchor, approach.Kind);
        Assert.False(approach.BypassNavmesh);
        Assert.Single(approach.Waypoints);
        Assert.InRange(approach.Position.Y, 289.8f, 290.2f);

        var trans3 = doc.Nodes[trans3Idx];
        Assert.Equal(DutyFlowNodeKind.Transition, trans3.Kind);
        Assert.True(trans3.BypassNavmesh);
        Assert.True(trans3.DirectMoveDurationSec >= 3.5f);
        Assert.Empty(trans3.Waypoints);
        Assert.InRange(HorizDist(approach.Position, trans3.Position), 5f, 15f);
        Assert.True(trans3.TransitionTimeoutSec >= 18f);

        // trans_automove_5 and trans_automove_7 advance straight to boss_2 and boss_3 with >=18s timeout.
        var trans5Idx = doc.Nodes.FindIndex(n => n.Id == "trans_automove_5");
        var boss2Idx = doc.Nodes.FindIndex(n => n.Id == "boss_2_d112ziggy");
        var trans7Idx = doc.Nodes.FindIndex(n => n.Id == "trans_automove_7");
        var boss3Idx = doc.Nodes.FindIndex(n => n.Id == "boss_3_d113calcabrina");
        Assert.Equal(trans5Idx + 1, boss2Idx);
        Assert.Equal(trans7Idx + 1, boss3Idx);
        Assert.True(doc.Nodes[trans5Idx].TransitionTimeoutSec >= 18f);
        Assert.True(doc.Nodes[trans7Idx].TransitionTimeoutSec >= 18f);
    }

    [Fact]
    public void WorqorZormor_InsertsGroundedMidRampNodeBetweenWp9AndLgbWp10WithoutBreakingBatch2Contract()
    {
        var doc = LoadOfficialFlow("d02worqor_zormor");

        var wp9Idx = doc.Nodes.FindIndex(n => n.Id == "wp_9");
        var wp9bIdx = doc.Nodes.FindIndex(n => n.Id == "wp_9b");
        var wp10Idx = doc.Nodes.FindIndex(n => n.Id == "lgb_wp_10");
        Assert.True(wp9Idx >= 0 && wp9bIdx == wp9Idx + 1 && wp10Idx == wp9bIdx + 1,
            "wp_9 -> wp_9b -> lgb_wp_10 must be contiguous.");

        var wp9b = doc.Nodes[wp9bIdx];
        Assert.Equal(DutyFlowNodeKind.PullAnchor, wp9b.Kind);
        Assert.False(wp9b.BypassNavmesh);
        Assert.NotEmpty(wp9b.Waypoints);

        var chain = new List<Vector3> { doc.Nodes[wp9Idx].Position.ToVector3() };
        chain.AddRange(wp9b.Waypoints.Select(w => w.ToVector3()));
        chain.Add(wp9b.Position.ToVector3());
        chain.AddRange(doc.Nodes[wp10Idx].Waypoints.Select(w => w.ToVector3()));
        chain.Add(doc.Nodes[wp10Idx].Position.ToVector3());
        AssertSmoothElevationChain("d02worqor_zormor wp_9->wp_9b->lgb_wp_10", chain, maxStepDeltaY: 8.0f);
    }

    [Fact]
    public void AetherochemicalResearchFacility_AddsGroundedRampWaypointsToPull8()
    {
        var doc = LoadOfficialFlow("d06aetherochemical_research_facility");

        var pull8 = Assert.Single(doc.Nodes, n => n.Id == "pull_8");
        Assert.Equal(DutyFlowNavigationMode.Navex, pull8.NavigationMode);
        Assert.True(pull8.Waypoints.Count >= 2);
        AssertSmoothElevationChain(
            "d06aetherochemical_research_facility wp_before_ramp->pull_8",
            BuildNodeChain(doc, "wp_before_ramp", "pull_8"),
            maxStepDeltaY: 9.0f);
    }

    [Fact]
    public void Underkeep_AddsGroundedCorridorWaypointsToPull4()
    {
        var doc = LoadOfficialFlow("d10underkeep");

        var pull4 = Assert.Single(doc.Nodes, n => n.Id == "pull_4");
        Assert.True(pull4.Waypoints.Count >= 3);
        AssertSmoothElevationChain(
            "d10underkeep wp_3_mid->pull_4",
            BuildNodeChain(doc, "wp_3_mid", "pull_4"),
            maxStepDeltaY: 9.0f);
    }

    [Fact]
    public void DuskVigil_ModelsUpperFloorAreaTransitionBetweenWp7aAndWp7b()
    {
        var doc = LoadOfficialFlow("d_r2d1_1366");

        var wp7aIdx = doc.Nodes.FindIndex(n => n.Id == "wp_7a");
        var trans7aIdx = doc.Nodes.FindIndex(n => n.Id == "trans_7a");
        var wp7bIdx = doc.Nodes.FindIndex(n => n.Id == "wp_7b");
        Assert.True(wp7aIdx >= 0 && trans7aIdx == wp7aIdx + 1 && wp7bIdx == trans7aIdx + 1,
            "wp_7a -> trans_7a -> wp_7b must be contiguous.");

        var wp7a = doc.Nodes[wp7aIdx];
        var trans7a = doc.Nodes[trans7aIdx];
        var wp7b = doc.Nodes[wp7bIdx];

        Assert.Equal(DutyFlowNodeKind.PullAnchor, wp7a.Kind);
        Assert.False(wp7a.BypassNavmesh);
        Assert.InRange(wp7a.Position.Y, -8.3f, -7.8f);

        Assert.Equal(DutyFlowNodeKind.Transition, trans7a.Kind);
        Assert.True(trans7a.BypassNavmesh);
        Assert.True(trans7a.DirectMoveDurationSec >= 3f);
        Assert.InRange(HorizDist(wp7a.Position, trans7a.Position), 3f, 10f);
        Assert.NotNull(trans7a.ExpectedDestination);
        Assert.InRange(trans7a.ExpectedDestination!.Value.Y, 15.8f, 16.2f);

        var postLandDy = MathF.Abs(wp7b.Waypoints[0].Y - trans7a.ExpectedDestination!.Value.Y);
        Assert.True(postLandDy <= 5.0f, $"Post-transition |dY|={postLandDy:F2}y to wp_7b.waypoints[0] should be <= 5y.");
    }

    [Fact]
    public void DuskVigilEngine_ApproachesWp7aOnNavexThenDirectWalksNorthIntoAreaTransition()
    {
        var doc = LoadOfficialFlow("d_r2d1_1366");
        var wp7aIdx = doc.Nodes.FindIndex(n => n.Id == "wp_7a");
        Assert.True(wp7aIdx >= 0);

        var engine = new DutyFlowEngine(new StubFlowPort());
        var pos = doc.Nodes[wp7aIdx].Position.ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, pos, 0f).IsValid);
        Assert.True(engine.JumpToNode(wp7aIdx, pos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick() => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 1366u,
            InDuty = true,
            IsDutyStarted = true,
            PlayerRole = DutyFlowRoleCategory.Tank,
            PlayerPosition = pos
        });

        var step = Tick();
        Assert.Equal("trans_7a", step.NodeId);

        // Step onto trans_7a trigger -> engine enters WaitingTransition with OffMeshTransitionDirect heading north (-Z).
        pos = doc.Nodes[wp7aIdx + 1].Position.ToVector3();
        step = Tick();
        Assert.Equal(DutyFlowState.WaitingTransition, step.State);
        Assert.Equal("trans_7a", step.NodeId);
        Assert.True(step.MoveRequest.IsActive);
        Assert.Equal(DutyFlowTravelMode.OffMeshTransitionDirect, step.MoveRequest.TravelMode);
        Assert.True(step.MoveRequest.DirectMoveDirectionXZ.Y < -0.9f,
            $"Expected northward (-Z) heading through EventRange 5657042, got {step.MoveRequest.DirectMoveDirectionXZ}.");

        // Teleport lands at PopRange 5657144 (192.14, 16, -225.46) -> advances smoothly onto wp_7b via Navex.
        pos = doc.Nodes[wp7aIdx + 1].ExpectedDestination!.Value.ToVector3();
        step = Tick();
        Assert.Equal(DutyFlowState.RunningNode, step.State);
        Assert.Equal("wp_7b", step.NodeId);
    }

    [Fact]
    public void AntitowerEngine_ApproachesJumpPadOnNavexThenLaunchesDirectlyToBoss1()
    {
        var doc = LoadOfficialFlow("d11antitower");
        var approachIdx = doc.Nodes.FindIndex(n => n.Id == "wp_3_approach");
        Assert.True(approachIdx >= 0);

        var approach = doc.Nodes[approachIdx];
        var engine = new DutyFlowEngine(new StubFlowPort());
        var pos = approach.Waypoints[0].ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, pos, 0f).IsValid);
        Assert.True(engine.JumpToNode(approachIdx, pos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick() => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 1111u,
            InDuty = true,
            IsDutyStarted = true,
            PlayerRole = DutyFlowRoleCategory.Tank,
            PlayerPosition = pos
        });

        // Landing at platform 3 entry walks via Navex to wp_3_approach.Position before the jump pad.
        var step = Tick();
        Assert.Equal("wp_3_approach", step.NodeId);
        Assert.True(step.MoveRequest.IsActive);
        Assert.Equal(DutyFlowTravelMode.NavexPath, step.MoveRequest.TravelMode);

        // Arriving at wp_3_approach.Position advances onto trans_automove_3.
        pos = approach.Position.ToVector3();
        step = Tick();
        Assert.Equal("trans_automove_3", step.NodeId);

        // Moving onto trans_automove_3 jump pad engages OffMeshTransitionDirect heading north (-Z).
        pos = doc.Nodes[approachIdx + 1].Position.ToVector3();
        step = Tick();
        Assert.Equal(DutyFlowState.WaitingTransition, step.State);
        Assert.Equal("trans_automove_3", step.NodeId);
        Assert.Equal(DutyFlowTravelMode.OffMeshTransitionDirect, step.MoveRequest.TravelMode);
        Assert.True(step.MoveRequest.DirectMoveDirectionXZ.Y < -0.9f,
            $"Expected northward (-Z) launch direction, got {step.MoveRequest.DirectMoveDirectionXZ}.");

        // Landing at Boss 1 platform advances directly to boss_1_d111zuroroggo (no duplicate trans_4).
        pos = doc.Nodes[approachIdx + 1].ExpectedDestination!.Value.ToVector3();
        step = Tick();
        Assert.Equal("boss_1_d111zuroroggo", step.NodeId);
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
