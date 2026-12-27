using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Mechanics;
using AEAssist4.Simulator.Mocks;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>Ally landings during area avoidance.</summary>
public sealed class AllyEscapeTests
{
    private const ulong PlayerId = 1UL;
    private const ulong AllyId = 2UL;
    private const float Now = 78.521f;
    private static readonly Vector2 Player = new(255.405f, 24.728f);
    private static readonly Vector2 Ally = new(273.671f, 12.314f);
    private static readonly Vector2 WalkTarget = new(273.185f, 31.5f);
    private static readonly Vector2 Center = new(270f, 12f);
    private static readonly HazardPrimitive[] Circles =
    [
        HazardPrimitive.CreateCircle(new(260f, 2f), 15f, 82.858f, 83.208f),
        HazardPrimitive.CreateCircle(new(260f, 22f), 15f, 82.858f, 83.208f),
        HazardPrimitive.CreateCircle(new(280f, 2f), 8f, 82.858f, 83.208f),
        HazardPrimitive.CreateCircle(new(280f, 22f), 8f, 82.858f, 83.208f)
    ];
    private static CombatObjectiveFrameOutput Objective => new()
    {
        IsTurretMode = true,
        MoveSpeedYalmsPerSec = 6f,
        HasValidTarget = true,
        EffectiveCombatValue = CombatValueField.CreateCaster(Center, 2.72f, false, 0f, 0f)
    };

    [Fact]
    public void SafeAllyCompletesEscapeAwayFromWalkTarget()
    {
        var hints = Evaluate();
        Assert.True(hints.IsTeleportLandingSafe);
        Assert.Equal(AllyId, hints.RecommendedTeleportAllyObjectId);
        Assert.Equal(Vector2.Distance(Player, WalkTarget) - 1.5f, hints.TeleportGainYalms, 3);
        Assert.Equal(hints.TeleportGainYalms, Evaluate(ally: WalkTarget).TeleportGainYalms);
    }

    [Fact]
    public void EqualGainPrefersClearanceAtTheActualLandingInEitherSlot()
    {
        var edge = new Vector2(272.65f, 12f);
        var only = Evaluate(ally: edge);
        Assert.True(only.IsTeleportLandingSafe);
        var safer = Evaluate(ally: edge, secondAlly: Ally);
        Assert.Equal(3UL, safer.RecommendedTeleportAllyObjectId);
        Assert.Equal(AllyId, Evaluate(ally: Ally, secondAlly: edge).RecommendedTeleportAllyObjectId);
        Assert.Equal(only.TeleportGainYalms, safer.TeleportGainYalms);
        Assert.Equal(3UL, Evaluate(ally: Ally, secondAlly: Ally,
            previous: Ally + new Vector2(0.2f, 0f)).RecommendedTeleportAllyObjectId);
    }

    [Fact]
    public void ActiveLeyLinesBreakTiesWithoutOverridingAnExplicitPreference()
    {
        var zone = SpatialValueZone.CreateCircle(1, WalkTarget, 2.85f, 50f,
            ZonePriorityLayer.SelfAnchor, ZoneFlags.IsPrimarySelfAnchor);
        var anchor = Objective with { EffectiveCombatValue = Objective.EffectiveCombatValue.WithValueZone(zone) };
        Assert.Equal(3UL, Evaluate(anchor, secondAlly: WalkTarget).RecommendedTeleportAllyObjectId);
        var preferred = anchor with
        {
            HasPreferredAm = true,
            PreferredAmHint = new PreferredAmAlliesHint(PartyPositionMask.H2, false, false, 100_000, 0)
        };
        Assert.Equal(AllyId, Evaluate(preferred, secondAlly: WalkTarget).RecommendedTeleportAllyObjectId);
    }

    [Fact]
    public void NearbyAllyAtWalkTargetKeepsTheMinimumNetGain()
    {
        var point = Player + new Vector2(5f, 0f);
        HazardPrimitive[] hazards = [HazardPrimitive.CreateCircle(Player, 3f, Now + 4f, Now + 5f)];
        var hints = Evaluate(ally: point, walkTarget: point, hazards: hazards);
        Assert.True(hints.IsTeleportLandingSafe);
        Assert.Equal(3.5f, hints.TeleportGainYalms);
        Reject(Evaluate(ally: point, walkTarget: Player + new Vector2(4.25f, 0f), hazards: hazards));
    }

    [Fact]
    public void BlockedAllyAtWalkTargetCannotDisplaceSafeAlternative()
    {
        var wall = HazardPrimitive.CreateCircle(Vector2.Lerp(Player, WalkTarget, 0.5f), 2f, Now, Now + 1f);
        HazardPrimitive[] hazards = [.. Circles, wall];
        Reject(Evaluate(ally: WalkTarget, hazards: hazards));
        var hints = Evaluate(ally: WalkTarget, hazards: hazards, secondAlly: Ally);
        Assert.True(hints.IsTeleportLandingSafe);
        Assert.Equal(3UL, hints.RecommendedTeleportAllyObjectId);
    }

    [Fact]
    public void IndependentLandingRequiresThreatAndNoOtherAssignment()
    {
        Reject(Evaluate(hazards: [HazardPrimitive.CreateCircle(new(280f, 22f), 8f, 82.858f, 83.208f)]));
        Reject(Evaluate(objective: Objective with
        {
            GoalIsMandatory = true,
            EffectiveGoal = GoalSpec.CreatePointAnchor(WalkTarget, 1f, 1f)
        }));
        Reject(Evaluate(objective: Objective with { HasActiveUnexemptLocalKnockback = true }));
        Reject(Evaluate(objective: Objective with { FacingPreLockActive = true }));
        Reject(Evaluate(gate: new GuardGateOutput { ManualOverrideActive = true }));
        Reject(Evaluate(objective: Objective with
        {
            EffectiveCombatValue = CombatValueField.CreateCaster(new(259f, 31f), 1f, false, 0f, 0f, maxRangeYalms: 15f)
        }));
    }

    [Fact]
    public void RejectsBlockedTransitAndUnsafeCurrentOrPredictedLanding()
    {
        var wall = HazardPrimitive.CreateCircle(Vector2.Lerp(Player, Ally, 0.5f), 2f, Now, Now + 1f);
        Reject(Evaluate(hazards: [.. Circles, wall]));
        Reject(Evaluate(future: [HazardPrimitive.CreateCircle(Ally, 3f, Now + 5f, Now + 5.5f)]));
        Reject(Evaluate(previous: Ally + new Vector2(1.4f, 0f)));
        Reject(Evaluate(ally: new(271f, 12f), previous: new(270f, 12f)));
        // The ally's center clears both circles, but the dash stops at the near edge of the hitbox.
        Reject(Evaluate(ally: new(271.8f, 12f)));
        Reject(Evaluate(ally: new(287f, 12f)));
    }

    [Fact]
    public void RejectsLocalSpreadAndMarkedAlly()
    {
        var sink = new EncounterMechanicSink();
        sink.SubmitCombatHint(new CombatHintSpec
        {
            Kind = CombatHintKind.PersonalDamage,
            HintCode = "spread_self",
            TargetEntityId = PlayerId,
            TriggerAtSec = Now + 3f
        });
        Reject(Evaluate(sink: sink));
        Reject(Evaluate(ally: WalkTarget, sink: sink));
        Reject(Evaluate(raw: [HazardPrimitive.CreateCircle(Ally, 5f, Now + 3f, Now + 3.5f, ownerEntityId: AllyId)]));
        var buster = new EncounterMechanicSink();
        buster.SubmitCombatHint(new CombatHintSpec
        {
            Kind = CombatHintKind.TankBuster,
            TargetEntityId = AllyId,
            TriggerAtSec = Now + 3f
        });
        Reject(Evaluate(ally: WalkTarget, sink: buster));
    }

    [Fact]
    public void OccupiedCircleExitRequiresOptInAndAnOutwardPathToSafety()
    {
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var ice = HazardPrimitive.CreateCircle(Vector2.Zero, 4f, Now - 1f, Now + 2f);
        Assert.False(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in domain, [ice], [], Vector2.UnitX, new(10f, 0f), Now, Now + 1.5f, 0.25f,
            allowStrictSurvivalProgress: true));

        bool CanExit(float fromX, float toX) => WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in domain, [ice], [], new(fromX, 0f), new(toX, 0f), Now, Now + 1.5f, 0.25f,
            allowStrictSurvivalProgress: true, allowOccupiedCircleExit: true);

        Assert.True(CanExit(1f, 10f));
        Assert.False(CanExit(1f, -10f));
        Assert.False(CanExit(4.1f, 10f)); // Only the safety margin overlaps.
        Assert.False(CanExit(3f, 3.5f));
        Assert.False(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in domain, [ice], [], Vector2.UnitX, new(3.5f, 0f), Now, Now + 1.5f, 0.25f,
            allowOccupiedCircleExit: true));
    }

    [Fact]
    public void OccupiedCircleExitExemptsOnlyTheActiveStaticCircleUnderfoot()
    {
        var arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f);
        var domain = WalkableDomain.FromArena(arena);
        var ice = HazardPrimitive.CreateCircle(Vector2.Zero, 4f, Now - 1f, Now + 2f);
        var landing = new Vector2(10f, 0f);
        bool CanExit(ReadOnlySpan<HazardPrimitive> hazards, ReadOnlySpan<HazardPrimitive> future = default) =>
            WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
                in domain, hazards, future, Vector2.UnitX, landing, Now, Now + 1.5f, 0.25f,
                snapshotCushionSec: 0.45f, allowStrictSurvivalProgress: true, allowOccupiedCircleExit: true);

        Assert.True(CanExit([ice]));
        Assert.False(CanExit([ice with { StartSec = Now + 0.4f }]));
        Assert.False(CanExit([], [ice]));
        Assert.False(CanExit([ice with { IsMovingOrRotating = true, MotionRefSec = Now, LinearVelocity = Vector2.UnitY }]));
        Assert.False(CanExit([ice with { Origin = landing, IsInvertedSafeZone = true }]));
        var crossing = HazardPrimitive.CreateCircle(new(7f, 0f), 1f, Now, Now + 1f);
        Assert.False(CanExit([ice, crossing]));
        Assert.False(CanExit([ice], [crossing]));
        var push = KnockbackPreImage.CreateDirectional(Vector2.UnitX, 13f, Now + 0.5f).ToHazardPrimitive(in arena);
        Assert.False(CanExit([ice, push]));
    }

    private static void Reject(MechanicsSolverHintsContext hints)
    {
        Assert.False(hints.IsTeleportLandingSafe);
        Assert.Equal(0UL, hints.RecommendedTeleportAllyObjectId);
    }

    private static MechanicsSolverHintsContext Evaluate(
        CombatObjectiveFrameOutput? objective = null,
        GuardGateOutput gate = default,
        EncounterMechanicSink? sink = null,
        HazardPrimitive[]? hazards = null,
        HazardPrimitive[]? raw = null,
        HazardPrimitive[]? future = null,
        Vector2? ally = null,
        Vector2? secondAlly = null,
        Vector2? previous = null,
        Vector2? walkTarget = null)
    {
        var config = new Configuration();
        using var host = new EncounterHost(config);
        var pipeline = new EncounterPerceptionPipeline(config, host, new AutoHazardSensor(new MockMemApiData()));
        var position = ally ?? Ally;
        if (previous is { } previousPos)
        {
            pipeline.AllyKinematics.Update([new() { EntityId = AllyId, Position = previousPos }], Center, Now - 0.2f);
            pipeline.AllyKinematics.Update([new() { EntityId = AllyId, Position = position }], Center, Now);
        }
        var member = new PartyMemberSnapshot(2, AllyId, JobId.Scholar, 100, 50_000u, 50_000u, 10_000u, 10_000u, false)
        {
            IsTargetable = true,
            ResolvedPartyPosition = PartyPosition.H2,
            HitboxRadiusYalms = 0.5f,
            PositionYalms = new Vector3(position.X, 0f, position.Y)
        };
        PartyMemberSnapshot[] party = secondAlly is { } second
            ? [member, member with { Slot = 3, ObjectId = 3UL, ResolvedPartyPosition = PartyPosition.H1, PositionYalms = new Vector3(second.X, 0f, second.Y) }]
            : [member];
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(78_521L, 1292u, PlayerId),
            Player = new PlayerSnapshot(PlayerId, JobId.BlackMage, 100, new(Player.X, 0f, Player.Y), 0f,
                50_000u, 50_000u, 10_000u, 10_000u, InCombat: true),
            Party = party
        };
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateRect(Center, 20f, 20f));
        var perception = new PerceptionFrameSnapshot { NowSec = Now, NowMs = 78_521L, PlayerXZ = Player, Domain = domain };
        var solve = new TacticalSolveFrameOutput
        {
            Domain = domain,
            Result = new SolverResult
            {
                Tier = SolveTier.L2AnalyticRefined,
                Regime = CasterMovementRegime.PlannedInstant,
                NeedsMove = true,
                PlanNeedsMove = true,
                MovePermittedNow = true,
                TargetPoint = walkTarget ?? WalkTarget,
                RequiredMoveDistanceYalms = Vector2.Distance(Player, walkTarget ?? WalkTarget),
                EarliestThreatSec = 82.858f
            }
        };
        return WorldHintsAndEdgeLogSystem.BuildHintsContext(
            in frame, pipeline, in perception, objective ?? Objective, in solve, sink ?? new EncounterMechanicSink(),
            hazards ?? Circles, raw ?? hazards ?? Circles, future, in gate, SolverConfig.CasterTurret,
            safetyMarginYalms: 0.25f, takeoverActive: true, isNonHazardApproachOrDrift: false,
            stationDisplacedDurationMs: 0, knockbackLeadMs: 3000L, raidwideLeadMs: 5000L, tankBusterLeadMs: 5000L);
    }
}
