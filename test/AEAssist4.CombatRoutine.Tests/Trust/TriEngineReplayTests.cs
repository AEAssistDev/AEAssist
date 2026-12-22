using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.TrustReplay;
using AEAssist4.TrustReplay.Data;
using AEAssist4.TrustReplay.Engine;
using AEAssist4.TrustReplay.Optimize;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 验证 Phase 2–3 三引擎无伤害闭环仿真内核：
/// 1. <see cref="SimulationMode.MechanicsOnly"/> 零随机方差确定性威力账本；
/// 2. 四级 0 死亡替身选择器（含跨职业 <c>SameSubRole</c> 与过滤 FFLogs 非参战/LimitBreak 演员）；
/// 3. 6 大绝境战信号反推合成器与忠实度报告；
/// 4. 有/无标点零差异运行、位移技能目录与三轴帕累托矩阵排序。
/// </summary>
public sealed class TriEngineReplayTests
{
    [Fact]
    public void MechanicsOnlyModeComputesDeterministicWeightedPotencyWithZeroDamageRng()
    {
        var world = new SimulatedCombatWorld
        {
            Mode = SimulationMode.MechanicsOnly,
        };
        var jobDef = JobCatalog.For(JobId.BlackMage);
        Assert.NotNull(jobDef);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.BlackMage, Role = JobRole.MagicDps, Level = 100 });
        world.DeclareRange(jobDef!.World.ActionsForLevel(100));
        world.SetGauge(jobDef.World.CreateGaugeModel().GetPayload());
        world.SetEntities([new SimEntity(new EntitySnapshot(10UL, 100u, CombatEntityCategory.Hostile, new Vector3(0, 0, 5), 2f, 0f, false, false, null, null, true, true, false, true, 1_000_000u, 1_000_000u, null, null, 1UL) { IsBoss = true }, "Boss")]);
        world.SetCurrentTarget(10UL);

        // Execute an instant spell (Scathe 156) — MechanicsOnly skips crit/DH RNG & damage amount
        var useResult = world.TryUseAction(156u, NativeActionKind.Action, ResolvedActionTarget.ForObjectId(10UL));
        Assert.True(useResult.Succeeded);
        Assert.Equal(0L, world.TotalDamageDealt);
        Assert.Equal(0.0, world.TotalExpectedDamage);
        Assert.False(world.LastDamageWasCritical);
        Assert.False(world.LastDamageWasDirectHit);
        Assert.True(world.TotalPotency > 0.0);
        Assert.Equal(world.TotalWeightedPotency, world.TotalRatedPotency, precision: 6);
    }

    [Fact]
    public void SubstitutionTargetSelectorFiltersInactiveAndDeadAndSupportsCrossJobSameSubRole()
    {
        var timeline = new ReplayFightTimeline
        {
            FightKey = "TEST_SUB",
            DurationMs = 100_000L,
            Actors =
            [
                new ReplayActorTrack { ActorId = 1, ObjectId = 1, Kind = ReplayEntityKind.Player, Name = "UnknownLeftover", JobId = default, PartyPosition = PartyPosition.None },
                new ReplayActorTrack { ActorId = 2, ObjectId = 2, Kind = ReplayEntityKind.Player, Name = "LimitBreak", JobId = default, PartyPosition = PartyPosition.None },
                new ReplayActorTrack { ActorId = 3, ObjectId = 3, Kind = ReplayEntityKind.Player, Name = "DeadBlm", JobId = JobId.BlackMage, Role = JobRole.MagicDps, PartyPosition = PartyPosition.D4 },
                new ReplayActorTrack { ActorId = 4, ObjectId = 4, Kind = ReplayEntityKind.Player, Name = "CleanSmn", JobId = JobId.Summoner, Role = JobRole.MagicDps, PartyPosition = PartyPosition.D2 },
                new ReplayActorTrack { ActorId = 5, ObjectId = 5, Kind = ReplayEntityKind.Player, Name = "CleanDrg", JobId = JobId.Dragoon, Role = JobRole.MeleeDps, PartyPosition = PartyPosition.D1 },
            ],
            Events =
            [
                new ReplayTimelineEvent { Sequence = 1, AtMs = 0, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 3, ActionId = 141 },
                new ReplayTimelineEvent { Sequence = 2, AtMs = 50_000, Kind = ReplayTimelineEventKind.Death, SourceActorId = 99, TargetActorId = 3 },
                new ReplayTimelineEvent { Sequence = 3, AtMs = 99_000, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 3, ActionId = 141 },
                new ReplayTimelineEvent { Sequence = 4, AtMs = 0, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 4, ActionId = 163 },
                new ReplayTimelineEvent { Sequence = 5, AtMs = 98_000, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 4, ActionId = 163 },
                new ReplayTimelineEvent { Sequence = 6, AtMs = 0, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 5, ActionId = 75 },
                new ReplayTimelineEvent { Sequence = 7, AtMs = 99_000, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 5, ActionId = 75 },
            ],
        };

        var tape = EncounterTapeBuilder.Build(timeline, "ucob");

        // Request Pictomancer -> no PCT in fight, dead BLM disqualified -> must pick 0-death SMN (SameSubRole MagicRanged)!
        var decision = SubstitutionTargetSelector.Select(tape, requestedJobId: JobId.Pictomancer);
        Assert.Equal(4L, decision.Target.ActorId);
        Assert.Equal(SubstitutionFidelity.SameSubRole, decision.Fidelity);
        Assert.True(decision.IsCrossJob);
        Assert.Null(decision.DirtyReplayWarning);

        // Explicitly picking DeadBlm must emit DirtyReplayWarning
        var explicitDead = SubstitutionTargetSelector.Select(tape, explicitActorId: 3L);
        Assert.Equal(SubstitutionFidelity.Explicit, explicitDead.Fidelity);
        Assert.NotNull(explicitDead.DirtyReplayWarning);
    }

    [Theory]
    [InlineData("ucob", 9910u, ReplayTimelineEventKind.CastStarted, 0u)]
    [InlineData("uwu", 1545u, ReplayTimelineEventKind.StatusApplied, 10L)]
    [InlineData("tea", 18532u, ReplayTimelineEventKind.ActionEffect, 10L)]
    [InlineData("dsr", 2750u, ReplayTimelineEventKind.StatusApplied, 10L)]
    [InlineData("top", 3004u, ReplayTimelineEventKind.StatusApplied, 10L)]
    [InlineData("fru", 2460u, ReplayTimelineEventKind.StatusApplied, 10L)]
    public void EncounterSignalSynthesizerUpgradesAllSixUltimatesToL2(
        string encounterKey,
        uint triggerActionId,
        ReplayTimelineEventKind triggerKind,
        long targetActorId)
    {
        var timeline = new ReplayFightTimeline
        {
            SourceKind = ReplayInputSourceKind.FflogsBundle,
            FightKey = $"SYNTH_{encounterKey}",
            ModuleKeyHint = encounterKey,
            DurationMs = 30_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 99,
                    ObjectId = 99,
                    Kind = ReplayEntityKind.Boss,
                    MaxHp = 1000,
                    Waypoints =
                    [
                        new ReplayActorWaypoint(0, 100, 100, 0, true, 1000),
                        new ReplayActorWaypoint(10_000, 105, 95, 0, true, 700),
                    ],
                },
            ],
            Events =
            [
                new ReplayTimelineEvent
                {
                    Sequence = 1,
                    AtMs = 15_000,
                    Kind = triggerKind,
                    SourceActorId = 99,
                    TargetActorId = targetActorId == 0 ? null : targetActorId,
                    ActionId = triggerActionId,
                },
            ],
        };

        var (_, fidelity) = EncounterSignalSynthesizer.Synthesize(timeline, encounterKey);
        Assert.Equal(ReplayFidelityTier.L2FflogsSynthesized, fidelity.Tier);
        Assert.True(fidelity.SynthesizedEventCount > 0);
    }

    [Fact]
    public void TriEngineReplayProducesIdenticalResultsWithAndWithoutWaymarks()
    {
        var timeline = new ReplayFightTimeline
        {
            FightKey = "TEST_NO_WM",
            TerritoryId = 733u,
            ModuleKeyHint = "ucob",
            DurationMs = 4_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 10UL,
                    Kind = ReplayEntityKind.Player,
                    Name = "CleanBlm",
                    JobId = JobId.BlackMage,
                    Role = JobRole.MagicDps,
                    PartyPosition = PartyPosition.D4,
                    Waypoints = [new ReplayActorWaypoint(0, 0, 10, 0), new ReplayActorWaypoint(4000, 2, 10, 0)],
                },
                new ReplayActorTrack
                {
                    ActorId = 2,
                    ObjectId = 20UL,
                    Kind = ReplayEntityKind.Boss,
                    Name = "Twintania",
                    HitboxRadiusYalms = 4f,
                    Waypoints = [new ReplayActorWaypoint(0, 0, 0, 0), new ReplayActorWaypoint(4000, 0, 0, 0)],
                },
            ],
            Events =
            [
                new ReplayTimelineEvent { Sequence = 1, AtMs = 500, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 1, ActionId = 141 },
                new ReplayTimelineEvent { Sequence = 2, AtMs = 3_500, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 1, ActionId = 141 },
            ],
        };

        var tapeWithWm = EncounterTapeBuilder.Build(timeline, "ucob", "game8", disableWaymarks: false);
        var tapeNoWm = EncounterTapeBuilder.Build(timeline, "ucob", "game8", disableWaymarks: true);

        Assert.True(tapeWithWm.Waymarks is { HasAnyActive: true });
        Assert.False(tapeNoWm.Waymarks is { HasAnyActive: true });

        var runner = new TriEngineReplayRunner();
        var r1 = runner.Run(tapeWithWm, new TriEngineReplayOptions { EnableAcr = false, DisableWaymarks = false, StepMs = 100 });
        var r2 = runner.Run(tapeNoWm, new TriEngineReplayOptions { EnableAcr = false, DisableWaymarks = true, StepMs = 100 });

        Assert.Equal(r1.Scorecard.UnplannedHits, r2.Scorecard.UnplannedHits);
        Assert.Equal(r1.Scorecard.TotalMoveDistanceYalms, r2.Scorecard.TotalMoveDistanceYalms, precision: 3);
        Assert.True(r1.HasWaymarks);
        Assert.False(r2.HasWaymarks);
        Assert.Equal("disabled", r2.WaymarkSource);

        // Also confirm ActionDisplacementCatalog computes exact gap-closer writeback
        Assert.True(ActionDisplacementCatalog.TryGet(16461u, out var intervene));
        var nextPos = ActionDisplacementCatalog.ApplyDisplacement(intervene, new Vector2(0, 15), 0f, Vector2.Zero, 4f);
        Assert.InRange(nextPos.Length(), 4.4f, 4.6f);
    }

    [Fact]
    public void TriAxisMatrixRunnerRanksVariantsAndReportsWinner()
    {
        var timeline = new ReplayFightTimeline
        {
            FightKey = "TEST_MATRIX",
            TerritoryId = 733u,
            ModuleKeyHint = "ucob",
            DurationMs = 2_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 10UL,
                    Kind = ReplayEntityKind.Player,
                    Name = "CleanDrg",
                    JobId = JobId.Dragoon,
                    Role = JobRole.MeleeDps,
                    PartyPosition = PartyPosition.D1,
                    Waypoints = [new ReplayActorWaypoint(0, 0, 5, 0), new ReplayActorWaypoint(2000, 0, 5, 0)],
                },
                new ReplayActorTrack
                {
                    ActorId = 2,
                    ObjectId = 20UL,
                    Kind = ReplayEntityKind.Boss,
                    Name = "Boss",
                    HitboxRadiusYalms = 4f,
                    Waypoints = [new ReplayActorWaypoint(0, 0, 0, 0), new ReplayActorWaypoint(2000, 0, 0, 0)],
                },
            ],
            Events = [new ReplayTimelineEvent { Sequence = 1, AtMs = 200, Kind = ReplayTimelineEventKind.ActionEffect, SourceActorId = 1, ActionId = 75 }],
        };

        var tape = EncounterTapeBuilder.Build(timeline, "ucob");
        var matrix = new TriAxisMatrixRunner().Run("strategy", [tape],
        [
            new MatrixVariantSpec("game8", new TriEngineReplayOptions { EnableAcr = false, StrategyPresetId = "game8", StepMs = 100, CaptureFrameTrace = false }),
            new MatrixVariantSpec("cn-pug", new TriEngineReplayOptions { EnableAcr = false, StrategyPresetId = "cn-pug", StepMs = 100, CaptureFrameTrace = false }),
        ]);

        Assert.Equal(2, matrix.Variants.Count);
        Assert.NotEmpty(matrix.WinnerLabel);
        Assert.All(matrix.Variants, static v => Assert.True(v.AllSurvived));
    }
}
