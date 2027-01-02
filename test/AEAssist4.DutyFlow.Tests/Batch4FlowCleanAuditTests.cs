using System.Numerics;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>
/// Batch 4B 离线 FFXIV sqpack 碰撞贴地与导航审计修复回归测试：覆盖 16 份未改动官方副本 flow.json
/// 的冗余 auto_transition 清理、长距直走前置 Navex 接近段拆分、Sohr Khai Phase 3 双跳台精确建模
/// 与 8 处真实陡坡/楼梯/弯道贴地拆点（30/30 全量清零）。
/// </summary>
public sealed class Batch4FlowCleanAuditTests
{
    private const float SlopeMaxDeltaYalms = 15.0f;
    private const float LongDirectWalkThresholdYalms = 35.0f;

    private static readonly string[] All16TargetDuties =
    [
        "d03bardams_mettle",
        "d03vanaspati",
        "d06ala_mhigo",
        "d09alzadaals_legacy",
        "d10fell_court_of_troia",
        "d13burn",
        "d13lunar_subterrane",
        "d13sohr_khai",
        "d17baelsars_wall",
        "d_d2d1_1064",
        "d01sastasha",
        "d03skydeep_cenote",
        "d11dzemael_darkhold",
        "d_o3d1_1142",
        "d_r2d2_1066",
        "d_s1d2_1041"
    ];

    private static readonly string[] Cleared15Duties = All16TargetDuties;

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

    private static DutyFlowVector3? ResolvePreviousPoint(IReadOnlyList<DutyFlowNode> nodes, int index)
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

    private static List<Vector3> BuildNodeChain(DutyFlowDocument doc, string fromId, string toId)
    {
        var from = Assert.Single(doc.Nodes, n => n.Id == fromId);
        var to = Assert.Single(doc.Nodes, n => n.Id == toId);
        var chain = new List<Vector3> { from.Position.ToVector3() };
        chain.AddRange(to.Waypoints.Select(w => w.ToVector3()));
        chain.Add(to.Position.ToVector3());
        return chain;
    }

    private static void AssertSmoothElevationChain(string label, IReadOnlyList<Vector3> points, float maxStepDeltaY)
    {
        Assert.True(points.Count >= 2, $"{label}: chain must contain at least 2 points.");
        for (var i = 1; i < points.Count; i++)
        {
            var dy = MathF.Abs(points[i].Y - points[i - 1].Y);
            Assert.True(dy <= maxStepDeltaY,
                $"{label}: subsegment [{i - 1}->{i}] |dY|={dy:F2}y exceeds {maxStepDeltaY:F2}y ({points[i - 1]} -> {points[i]}).");
        }
    }

    [Fact]
    public void All16Batch4CleanFlows_PassStrictDutyFlowValidationWithZeroIssues()
    {
        foreach (var dutyKey in All16TargetDuties)
        {
            var doc = LoadOfficialFlow(dutyKey);
            var result = DutyFlowValidator.Validate(doc);
            Assert.True(result.IsValid, $"{dutyKey}: " + string.Join("; ", result.Issues.Select(i => $"{i.Code}({i.NodeId}):{i.Message}")));
            Assert.Empty(result.Issues);
        }
    }

    [Fact]
    public void All16Batch4CleanFlows_HaveZeroLongDirectWalksAndZeroNormalEdgeSlopeViolations()
    {
        foreach (var dutyKey in Cleared15Duties)
        {
            var doc = LoadOfficialFlow(dutyKey);
            for (var i = 0; i < doc.Nodes.Count; i++)
            {
                var node = doc.Nodes[i];
                var effectiveDirect = node.BypassNavmesh || node.NavigationMode == DutyFlowNavigationMode.DirectWalk;
                var isInteractWarp = node.Kind == DutyFlowNodeKind.Interactable
                    && node.InteractableKind is DutyInteractableKind.Portal or DutyInteractableKind.Lift or DutyInteractableKind.Shortcut;
                var isCliffDrop = node.TransitionKind == DutyTransitionKind.CliffDrop;
                var isVerticalLift = node.TransitionKind == DutyTransitionKind.VerticalLift;
                var prevPos = ResolvePreviousPoint(doc.Nodes, i);
                var entryPos = node.Waypoints.Count > 0 ? node.Waypoints[0] : node.Position;

                if (node.Kind is not (DutyFlowNodeKind.Shortcut or DutyFlowNodeKind.Transition) && !isInteractWarp && prevPos.HasValue)
                {
                    var prevNode = doc.Nodes[i - 1];
                    var prevIsWarp = prevNode.Kind is DutyFlowNodeKind.Shortcut or DutyFlowNodeKind.Transition
                        || prevNode.TransitionKind is DutyTransitionKind.CliffDrop or DutyTransitionKind.VerticalLift or DutyTransitionKind.InteractWarp or DutyTransitionKind.WalkThroughPortal or DutyTransitionKind.ReturnSpell
                        || (prevNode.Kind == DutyFlowNodeKind.Interactable && prevNode.InteractableKind is DutyInteractableKind.Portal or DutyInteractableKind.Lift or DutyInteractableKind.Shortcut);
                    if (!prevIsWarp)
                    {
                        var approachDrop = prevPos.Value.Y - entryPos.Y;
                        var allowExplicitDrop = (isCliffDrop && approachDrop > 0f) || isVerticalLift;
                        var dy = MathF.Abs(approachDrop);
                        Assert.True(dy <= SlopeMaxDeltaYalms || effectiveDirect || allowExplicitDrop,
                            $"{dutyKey}/{node.Id}: normal edge |dY|={dy:F2}y exceeds {SlopeMaxDeltaYalms:F0}y.");
                    }
                }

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
    public void RedundantAutoTransitionDuplicatesRemovedWhilePreservingAutoMoveTransitions()
    {
        var cases = new (string DutyKey, string KeptId, string RemovedId, string ExpectedNextId)[]
        {
            ("d03bardams_mettle", "trans_automove_4", "trans_5", "trans_automove_6"),
            ("d06ala_mhigo", "trans_automove_1", "trans_2", "wp_2b"),
            ("d13burn", "trans_automove_1", "trans_2", "boss_1_d131hedetet"),
            ("d17baelsars_wall", "trans_automove_5", "trans_6", "lift_7"),
            ("d17baelsars_wall", "trans_automove_9", "trans_10", "generic_11")
        };

        foreach (var (dutyKey, keptId, removedId, expectedNextId) in cases)
        {
            var doc = LoadOfficialFlow(dutyKey);
            Assert.DoesNotContain(doc.Nodes, n => n.Id == removedId);

            var keptIdx = doc.Nodes.FindIndex(n => n.Id == keptId);
            Assert.True(keptIdx >= 0 && keptIdx + 1 < doc.Nodes.Count, $"{dutyKey}: missing '{keptId}'.");
            var kept = doc.Nodes[keptIdx];
            Assert.Equal(DutyFlowNodeKind.Transition, kept.Kind);
            Assert.True(kept.BypassNavmesh);
            Assert.True(kept.DirectMoveDurationSec > 0f);
            Assert.NotNull(kept.ExpectedDestination);
            Assert.Equal(expectedNextId, doc.Nodes[keptIdx + 1].Id);
        }
    }

    [Fact]
    public void ApproachSplitsUseNavexBeforeShortDirectWalkTransitions()
    {
        var splits = new (string DutyKey, string ApproachId, string TransId, float MaxFinalDirectHoriz)[]
        {
            ("d03vanaspati", "wp_6_approach", "trans_automove_6", 15f),
            ("d09alzadaals_legacy", "wp_5_approach", "trans_automove_5", 10f),
            ("d09alzadaals_legacy", "wp_6_approach", "trans_automove_6", 22f),
            ("d10fell_court_of_troia", "wp_1_approach", "trans_automove_1", 10f),
            ("d10fell_court_of_troia", "wp_5_approach", "trans_automove_5", 12f),
            ("d13burn", "wp_1_approach", "trans_automove_1", 5f),
            ("d13burn", "wp_11_approach", "trans_automove_11", 20f),
            ("d13lunar_subterrane", "wp_6_approach", "trans_6", 13f),
            ("d13lunar_subterrane", "wp_7_approach", "trans_7", 22f),
            ("d13lunar_subterrane", "wp_9_approach", "trans_9", 33f),
            ("d17baelsars_wall", "wp_9_approach", "trans_automove_9", 15f),
            ("d_d2d1_1064", "wp_6_approach", "trans_6", 11f),
            ("d_d2d1_1064", "wp_25_approach", "trans_25", 11f)
        };

        foreach (var (dutyKey, approachId, transId, maxFinalHoriz) in splits)
        {
            var doc = LoadOfficialFlow(dutyKey);
            var appIdx = doc.Nodes.FindIndex(n => n.Id == approachId);
            var trIdx = doc.Nodes.FindIndex(n => n.Id == transId);
            Assert.True(appIdx >= 0 && trIdx == appIdx + 1,
                $"{dutyKey}: expected '{approachId}' immediately before '{transId}'.");

            var approach = doc.Nodes[appIdx];
            var trans = doc.Nodes[trIdx];
            Assert.Equal(DutyFlowNodeKind.PullAnchor, approach.Kind);
            Assert.False(approach.BypassNavmesh);
            Assert.Equal(DutyFlowNodeKind.Transition, trans.Kind);
            Assert.True(trans.BypassNavmesh);
            Assert.True(trans.DirectMoveDurationSec > 0f);
            Assert.Empty(trans.Waypoints);

            var finalDist = HorizDist(approach.Position, trans.Position);
            Assert.InRange(finalDist, 1.0f, maxFinalHoriz);
        }
    }

    [Fact]
    public void BurnOpeningCanyonApproachBypassesRockArchAtFloorElevation()
    {
        var doc = LoadOfficialFlow("d13burn");
        Assert.Equal("wp_1_canyon", doc.Nodes[0].Id);
        Assert.Equal("wp_1_approach", doc.Nodes[1].Id);
        Assert.Equal("trans_automove_1", doc.Nodes[2].Id);

        var chain = new List<Vector3>();
        chain.AddRange(doc.Nodes[0].Waypoints.Select(w => w.ToVector3()));
        chain.Add(doc.Nodes[0].Position.ToVector3());
        chain.AddRange(doc.Nodes[1].Waypoints.Select(w => w.ToVector3()));
        chain.Add(doc.Nodes[1].Position.ToVector3());

        // Stay on the canyon floor (~65-66.5y) instead of climbing the Y=77.54 rock arch.
        Assert.All(chain, p => Assert.InRange(p.Y, 64.5f, 67.0f));
        AssertSmoothElevationChain("d13burn wp_1_canyon->wp_1_approach", chain, maxStepDeltaY: 2.0f);
    }

    [Fact]
    public void AllEightSlopeFixes_HaveSmoothGroundedSqpackChains()
    {
        // 1. d01sastasha: script_read_memo -> wp_cave_3a -> wp_cave_3b -> lgb_cave_3
        var sastasha = LoadOfficialFlow("d01sastasha");
        var sasChain = new List<Vector3> { Assert.Single(sastasha.Nodes, n => n.Id == "script_read_memo").Position.ToVector3() };
        foreach (var id in new[] { "wp_cave_3a", "wp_cave_3b", "lgb_cave_3" })
        {
            var n = Assert.Single(sastasha.Nodes, x => x.Id == id);
            sasChain.AddRange(n.Waypoints.Select(w => w.ToVector3()));
            sasChain.Add(n.Position.ToVector3());
        }
        AssertSmoothElevationChain("d01sastasha cave spiral", sasChain, maxStepDeltaY: 8.5f);

        // 2. d03skydeep_cenote: pull_17 -> wp_17_stairs -> chest_18
        var cenote = LoadOfficialFlow("d03skydeep_cenote");
        var stairsIdx = cenote.Nodes.FindIndex(n => n.Id == "wp_17_stairs");
        var chestIdx = cenote.Nodes.FindIndex(n => n.Id == "chest_18");
        Assert.True(stairsIdx > 0 && chestIdx == stairsIdx + 1);
        AssertSmoothElevationChain("d03skydeep_cenote pull_17->wp_17_stairs", BuildNodeChain(cenote, "pull_17", "wp_17_stairs"), maxStepDeltaY: 8.5f);
        Assert.True(MathF.Abs(cenote.Nodes[chestIdx].Position.Y - cenote.Nodes[stairsIdx].Position.Y) <= 1.0f);

        // 3. d11dzemael_darkhold: chest_2 -> pull_3 spiral ramp
        var dzemael = LoadOfficialFlow("d11dzemael_darkhold");
        AssertSmoothElevationChain("d11dzemael_darkhold chest_2->pull_3", BuildNodeChain(dzemael, "chest_2", "pull_3"), maxStepDeltaY: 6.0f);

        // 4 & 5. d17baelsars_wall: lever_12 -> wp_13 -> boss_3 switchback ramps
        var baelsar = LoadOfficialFlow("d17baelsars_wall");
        AssertSmoothElevationChain("d17baelsars_wall lever_12->wp_13", BuildNodeChain(baelsar, "lever_12", "wp_13"), maxStepDeltaY: 9.0f);
        AssertSmoothElevationChain("d17baelsars_wall wp_13->boss_3", BuildNodeChain(baelsar, "wp_13", "boss_3_d173thegriffin"), maxStepDeltaY: 9.0f);

        // 6. d_o3d1_1142: lgb_wp_5 -> lgb_wp_6 downhill ramp
        var sirensong = LoadOfficialFlow("d_o3d1_1142");
        AssertSmoothElevationChain("d_o3d1_1142 lgb_wp_5->lgb_wp_6", BuildNodeChain(sirensong, "lgb_wp_5", "lgb_wp_6"), maxStepDeltaY: 9.0f);

        // 7. d_r2d2_1066: boss_1 -> pull_5 curved staircase
        var vault = LoadOfficialFlow("d_r2d2_1066");
        AssertSmoothElevationChain("d_r2d2_1066 boss_1->pull_5", BuildNodeChain(vault, "boss_1_d_r2d2_1066_b1", "pull_5"), maxStepDeltaY: 9.0f);

        // 8. d_s1d2_1041: lgb_wp_11 -> lgb_wp_12 uphill switchback trail
        var brayflox = LoadOfficialFlow("d_s1d2_1041");
        AssertSmoothElevationChain("d_s1d2_1041 lgb_wp_11->lgb_wp_12", BuildNodeChain(brayflox, "lgb_wp_11", "lgb_wp_12"), maxStepDeltaY: 7.5f);
    }

    [Fact]
    public void SohrKhai_ModelsPhase3JumpPadChainWithGroundedLandingAndUpperPlatformApproach()
    {
        var doc = LoadOfficialFlow("d13sohr_khai");
        var wp9Idx = doc.Nodes.FindIndex(n => n.Id == "wp_9");
        var trans9bIdx = doc.Nodes.FindIndex(n => n.Id == "trans_9b");
        var wp10Idx = doc.Nodes.FindIndex(n => n.Id == "wp_10_approach");
        var trans10Idx = doc.Nodes.FindIndex(n => n.Id == "trans_10");
        Assert.True(wp9Idx >= 0 && trans9bIdx == wp9Idx + 1 && wp10Idx == trans9bIdx + 1 && trans10Idx == wp10Idx + 1);

        var trans9b = doc.Nodes[trans9bIdx];
        Assert.Equal(DutyFlowNodeKind.Transition, trans9b.Kind);
        Assert.True(trans9b.BypassNavmesh);
        Assert.True(trans9b.DirectMoveDurationSec >= 3f);
        Assert.NotNull(trans9b.ExpectedDestination);
        Assert.InRange(trans9b.ExpectedDestination!.Value.Y, -25.0f, -24.0f);
        Assert.InRange(HorizDist(doc.Nodes[wp9Idx].Position, trans9b.Position), 2.0f, 5.0f);

        var wp10 = doc.Nodes[wp10Idx];
        Assert.Equal(DutyFlowNodeKind.PullAnchor, wp10.Kind);
        Assert.False(wp10.BypassNavmesh);
        Assert.InRange(HorizDist(wp10.Position, doc.Nodes[trans10Idx].Position), 5.0f, 20.0f);

        // Verify DutyFlowEngine drives trans_9b northward into EventRange #6249646 and lands onto wp_10_approach.
        var engine = new DutyFlowEngine(new StubFlowPort());
        var startPos = doc.Nodes[wp9Idx].Position.ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, startPos, 0f).IsValid);
        Assert.True(engine.JumpToNode(trans9bIdx, startPos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick(Vector3 pos) => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 1112u,
            InDuty = true,
            IsDutyStarted = true,
            PlayerPosition = pos
        });

        // Approach lip at trans_9b.Position, then engage OffMeshTransitionDirect heading north (-Z).
        var approach = Tick(startPos);
        Assert.Equal("trans_9b", approach.NodeId);
        Assert.True(approach.MoveRequest.IsActive);

        var atLip = trans9b.Position.ToVector3();
        var direct = Tick(atLip);
        Assert.Equal("trans_9b", direct.NodeId);
        Assert.Equal(DutyFlowTravelMode.OffMeshTransitionDirect, direct.MoveRequest.TravelMode);
        Assert.True(direct.MoveRequest.DirectMoveDirectionXZ.Y < -0.9f,
            $"Expected northward (-Z) direct heading into jump pad #6249646, got {direct.MoveRequest.DirectMoveDirectionXZ}.");

        // Landing at PopRange #6249648 advances onto wp_10_approach on Navex.
        var landed = trans9b.ExpectedDestination!.Value.ToVector3();
        var upper = Tick(landed);
        Assert.Equal("wp_10_approach", upper.NodeId);
        Assert.Equal(DutyFlowTravelMode.NavexPath, upper.MoveRequest.TravelMode);
    }

    [Fact]
    public void VanaspatiEngine_NavexApproachesWp6ThenDirectWalksTransAutomove6()
    {
        var doc = LoadOfficialFlow("d03vanaspati");
        var appIdx = doc.Nodes.FindIndex(n => n.Id == "wp_6_approach");
        Assert.True(appIdx >= 0);

        var engine = new DutyFlowEngine(new StubFlowPort());
        var startPos = doc.Nodes[appIdx - 1].Position.ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, startPos, 0f).IsValid);
        Assert.True(engine.JumpToNode(appIdx, startPos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick(Vector3 pos) => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 970u,
            InDuty = true,
            IsDutyStarted = true,
            PlayerPosition = pos
        });

        // Walking from boss_2 to wp_6_approach uses Navex (not DirectWalk).
        var moveApproach = Tick(startPos);
        Assert.Equal("wp_6_approach", moveApproach.NodeId);
        Assert.True(moveApproach.MoveRequest.IsActive);
        Assert.Equal(DutyFlowTravelMode.NavexPath, moveApproach.MoveRequest.TravelMode);

        // Arriving at wp_6_approach advances onto trans_automove_6 and engages direct walk.
        var atApproach = doc.Nodes[appIdx].Position.ToVector3();
        var toTrans = Tick(atApproach);
        Assert.Equal("trans_automove_6", toTrans.NodeId);
        Assert.True(toTrans.MoveRequest.IsActive);
        Assert.NotEqual(DutyFlowTravelMode.NavexPath, toTrans.MoveRequest.TravelMode);

        // Landing at expectedDestination advances directly to pull_9.
        var landed = doc.Nodes[appIdx + 1].ExpectedDestination!.Value.ToVector3();
        var afterLanding = Tick(landed);
        Assert.Equal("pull_9", afterLanding.NodeId);
    }

    [Fact]
    public void BaelsarsWallEngine_LandingFromAutoMove5AdvancesDirectlyToLift7WithoutRedundantTrans6()
    {
        var doc = LoadOfficialFlow("d17baelsars_wall");
        var transIdx = doc.Nodes.FindIndex(n => n.Id == "trans_automove_5");
        Assert.True(transIdx >= 0);

        var engine = new DutyFlowEngine(new StubFlowPort());
        var triggerPos = doc.Nodes[transIdx].Position.ToVector3();
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, triggerPos, 0f).IsValid);
        Assert.True(engine.JumpToNode(transIdx, triggerPos, 0f));

        var now = 0f;
        DutyFlowStepResult Tick(Vector3 pos) => engine.Tick(new DutyFlowContext
        {
            NowSec = now += 0.5f,
            TerritoryId = 1114u,
            InDuty = true,
            IsDutyStarted = true,
            PlayerPosition = pos
        });

        var waiting = Tick(triggerPos);
        Assert.Equal("trans_automove_5", waiting.NodeId);

        var landed = doc.Nodes[transIdx].ExpectedDestination!.Value.ToVector3();
        var next = Tick(landed);
        Assert.Equal("lift_7", next.NodeId);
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
