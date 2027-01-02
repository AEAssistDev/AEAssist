using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using AEAssist4.Scripting;
using Xunit;

namespace AEAssist4.DutyDataGen.Tests;

/// <summary>
/// Batch 1 新增 7 条 DutyDataGen 静态审计护栏单元测试：
/// 覆盖 DG_ZERO_ID_WIPE_GUARD、DG_LOOP_INDEX_HAZARD_ID、DG_ROLLING_SHORT_PERSISTENT_ENDSEC、
/// DG_MULTISLOT_CAST_FINISH_NO_CASTER、DG_OOC_ARENA_RESET_CONFLICT、DG_MISSING_HAZARD_ACTION_ID
/// 与 DG_STRATEGY_ANCHOR_BOUNDS 的正反用例。
/// </summary>
public sealed class Batch1StaticGuardrailsTests : IDisposable
{
    private readonly string _tempDir;

    public Batch1StaticGuardrailsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ae4-batch1-guardrails-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static (List<string> Errors, List<string> Warnings) RunHazardChecker(
        string groupKey,
        string source,
        string relPath = "TestEncounterScript.cs")
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        HazardAndActionGuardrailChecker.CheckSyntaxTrees(
            groupKey,
            [new ScriptSource(relPath, relPath, source)],
            errors.Add,
            warnings.Add);
        return (errors, warnings);
    }

    private static (List<string> Errors, List<string> Warnings) RunArenaChecker(
        string groupKey,
        string source,
        string relPath = "TestEncounterScript.cs")
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        ArenaScriptInvariantChecker.CheckSyntaxTrees(
            groupKey,
            [new ScriptSource(relPath, relPath, source)],
            errors.Add,
            warnings.Add);
        return (errors, warnings);
    }

    [Fact]
    public void ZeroIdWipeGuard_FlagsZeroIdOrRemovalLoopsAsError_AndAllowsSafePatterns()
    {
        const string badSource = """
            using AEAssist4.Mechanics;
            public sealed class ZeroWipeComponent : EncounterComponent
            {
                private struct Bait { public ulong TargetId; public float EndSec; }
                private readonly Bait[] _baits = new Bait[8];
                private int _count;

                public ZeroWipeComponent(EncounterModule m) : base(m) { }

                private void ClearResolved(ulong targetId, float nowSec)
                {
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if (targetId == 0UL || _baits[i].TargetId == targetId || _baits[i].EndSec <= nowSec)
                            RemoveAt(i);
                    }
                }

                public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if (cast.TargetEntityId == 0UL || _baits[i].TargetId == cast.TargetEntityId)
                        {
                            _baits[i] = _baits[--_count];
                            _baits[_count] = default;
                        }
                    }
                }

                private void RemoveAt(int idx) { _baits[idx] = _baits[--_count]; }
            }
            """;

        var (errors, warnings) = RunHazardChecker("new_zero_wipe_duty", badSource);
        Assert.Equal(2, errors.Count(e => e.Contains("[DG_ZERO_ID_WIPE_GUARD]", StringComparison.Ordinal)));
        Assert.Empty(warnings);

        // Both allowlists are completely empty after Batch 2 remediation; DG_ZERO_ID_WIPE_GUARD is strictly an Error.
        Assert.Empty(HazardAndActionGuardrailChecker.LegacyBaselineAllowlist);
        Assert.Empty(HazardAndActionGuardrailChecker.PendingRemediationAllowlist);
        var (a3nErrors, a3nWarnings) = RunHazardChecker(
            "a3nlivingliquid",
            badSource,
            "A3nlivingliquidEncounterScript.cs");
        Assert.Equal(2, a3nErrors.Count(e => e.Contains("[DG_ZERO_ID_WIPE_GUARD]", StringComparison.Ordinal)));
        Assert.Empty(a3nWarnings);
        var (m2sErrors, m2sWarnings) = RunHazardChecker(
            "m2s",
            badSource,
            "M2sEncounterScript.cs");
        Assert.Equal(2, m2sErrors.Count(e => e.Contains("[DG_ZERO_ID_WIPE_GUARD]", StringComparison.Ordinal)));
        Assert.Empty(m2sWarnings);

        const string cleanSource = """
            using AEAssist4.Mechanics;
            public sealed class SafeRemovalComponent : EncounterComponent
            {
                private struct Bait { public ulong SourceId; public ulong TargetId; public float EndSec; }
                private readonly Bait[] _baits = new Bait[8];
                private int _count;

                public SafeRemovalComponent(EncounterModule m) : base(m) { }

                private void ClearResolved(ulong targetId, float nowSec)
                {
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if ((targetId != 0UL && _baits[i].TargetId == targetId) || _baits[i].EndSec <= nowSec)
                            RemoveAt(i);
                    }
                }

                public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
                {
                    if (tether.TetherId != 0u && tether.TetherId != 17u)
                        return;
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if (_baits[i].SourceId == source.EntityId
                            && (tether.TargetEntityId == 0UL || _baits[i].TargetId == tether.TargetEntityId))
                            RemoveAt(i);
                    }
                }

                public void SingleExit(ulong targetId)
                {
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if (targetId == 0UL || _baits[i].TargetId == targetId)
                        {
                            RemoveAt(i);
                            break;
                        }
                    }
                }

                public void SkipGuard(ulong targetId)
                {
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if (targetId == 0UL || _baits[i].TargetId == targetId)
                            continue;
                        _baits[i].EndSec += 1f;
                    }
                }

                private void RemoveAt(int idx) { _baits[idx] = _baits[--_count]; }
            }
            """;

        var (cleanErrors, cleanWarnings) = RunHazardChecker("safe_zero_guard", cleanSource);
        Assert.Empty(cleanErrors);
        Assert.Empty(cleanWarnings);
    }

    [Fact]
    public void LoopIndexHazardId_FlagsIndexArithmeticAsError_AndAcceptsInstanceId()
    {
        const string badSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class LoopIndexIdComponent : EncounterComponent
            {
                private const uint AidWave = 41001u;
                public LoopIndexIdComponent(EncounterModule m) : base(m) { }

                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        sink.SubmitHazard(HazardSpec.Circle(
                            new Vector2(i * 4f, 0f), 4f, world.NowSec, world.NowSec + 5f,
                            id: AidWave + (uint)i, actionId: AidWave));

                        var localId = AidWave ^ (uint)(i + 1);
                        sink.SubmitHazard(HazardSpec.Circle(
                            new Vector2(i * 4f, 4f), 4f, world.NowSec, world.NowSec + 5f,
                            id: localId, actionId: AidWave));

                        sink.SubmitHazard(new HazardSpec
                        {
                            Id = (AidWave << 4) | (uint)i,
                            ActionId = AidWave,
                            Shape = HazardShape.Circle,
                            OriginXZ = new Vector2(i * 4f, 8f),
                            Param1 = 4f,
                            StartSec = world.NowSec,
                            EndSec = world.NowSec + 5f
                        });
                    }
                }
            }
            """;

        var (errors, warnings) = RunHazardChecker("bad_loop_idx_id", badSource);
        Assert.Equal(3, errors.Count(e => e.Contains("[DG_LOOP_INDEX_HAZARD_ID]", StringComparison.Ordinal)));
        Assert.Empty(warnings);

        const string cleanSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class CleanInstanceIdComponent : EncounterComponent
            {
                private const uint AidWave = 41001u;
                public CleanInstanceIdComponent(EncounterModule m) : base(m) { }

                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        sink.SubmitHazard(HazardSpec.Circle(
                            new Vector2(i * 4f, 0f), 4f, world.NowSec, world.NowSec + 5f,
                            id: HazardSpec.InstanceId(AidWave, i), actionId: AidWave));
                    }
                }
            }
            """;

        var (cleanErrors, cleanWarnings) = RunHazardChecker("clean_instance_id", cleanSource);
        Assert.Empty(cleanErrors);
        Assert.Empty(cleanWarnings);
    }

    [Fact]
    public void RollingShortPersistentEndSec_WarnsOnShortStaticWindow_AndExcludesDynamicAndMovingOrigins()
    {
        const string badSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class RollingShortStaticComponent : EncounterComponent
            {
                private readonly Vector2[] _zones = new Vector2[4];
                private int _count;
                public RollingShortStaticComponent(EncounterModule m) : base(m) { }

                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    var now = world.NowSec;
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 6f, world.NowSec, world.NowSec + 1.5f, actionId: 5001u));
                    sink.SubmitHazard(HazardSpec.Donut(Vector2.Zero, 5f, 15f, now, now + 2.5f, actionId: 5002u));
                    for (var i = 0; i < _count; i++)
                    {
                        sink.SubmitHazard(new HazardSpec
                        {
                            Id = HazardSpec.InstanceId(5003u, i),
                            ActionId = 5003u,
                            Shape = HazardShape.Circle,
                            OriginXZ = _zones[i],
                            Param1 = 5f,
                            StartSec = now,
                            EndSec = now + 1.0f
                        });
                    }
                }
            }
            """;

        var (errors, warnings) = RunHazardChecker("bad_rolling_short", badSource);
        Assert.Empty(errors);
        Assert.Equal(3, warnings.Count(w => w.Contains("[DG_ROLLING_SHORT_PERSISTENT_ENDSEC]", StringComparison.Ordinal)));

        const string cleanSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class CleanRollingHazardsComponent : EncounterComponent
            {
                public CleanRollingHazardsComponent(EncounterModule m) : base(m) { }

                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    var now = world.NowSec;
                    // Long persistent horizon is safe.
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 6f, now, now + 3600f, actionId: 5010u));
                    // Window > 2.5f is outside SIPP AftermathMaxWaitSec threshold.
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 6f, now, now + 3.0f, actionId: 5011u));
                    // Dynamic ally/self/probable hazards are excluded.
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 5f, now, now + 1.5f, certainty: HazardCertainty.AllyOwnedDynamic, actionId: 5012u));
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 5f, now, now + 1.5f, certainty: HazardCertainty.SelfOwnedDynamic, actionId: 5013u));
                    // Live moving entity PosXZ is excluded.
                    for (var i = 0; i < world.Actors.Length; i++)
                    {
                        ref readonly var orb = ref world.Actors[i];
                        sink.SubmitHazard(HazardSpec.Circle(orb.PosXZ, 4f, now, now + 1.0f, id: HazardSpec.InstanceId(5014u, i), actionId: 5014u));
                    }
                    if (world.TryFindActorPosition(123UL, out var trackedPos))
                        sink.SubmitHazard(HazardSpec.Circle(trackedPos, 4f, now, now + 1.2f, actionId: 5015u));
                    // Rotating cleave is excluded.
                    sink.SubmitHazard(HazardSpec.Cone(Vector2.Zero, 0f, 20f, 0.5f, now, now + 1.0f, isRotating: true, angularVelocityRadPerSec: 0.4f, actionId: 5016u));
                }
            }
            """;

        var (cleanErrors, cleanWarnings) = RunHazardChecker("clean_rolling_short", cleanSource);
        Assert.Empty(cleanErrors);
        Assert.Empty(cleanWarnings);
    }

    [Fact]
    public void MultiSlotCastFinishNoCaster_WarnsOnWholeArrayClearWithoutCasterId_AndAcceptsFilteredClear()
    {
        const string badSource = """
            using System;
            using AEAssist4.Mechanics;
            public sealed class BadCountResetComponent : EncounterComponent
            {
                private readonly ulong[] _casters = new ulong[8];
                private int _count;
                public BadCountResetComponent(EncounterModule m) : base(m) { }

                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6001u && _count < _casters.Length)
                        _casters[_count++] = caster.EntityId;
                }

                public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6001u)
                        _count = 0;
                }
            }

            public sealed class BadArrayClearComponent : EncounterComponent
            {
                private readonly float[] _ends = new float[4];
                private int _activeCount;
                public BadArrayClearComponent(EncounterModule m) : base(m) { }

                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6002u && _activeCount < _ends.Length)
                        _ends[_activeCount++] = cast.EndSec;
                }

                public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6002u)
                        Array.Clear(_ends, 0, _ends.Length);
                }
            }

            public sealed class BadResetCallComponent : EncounterComponent
            {
                private readonly float[] _ends = new float[4];
                private int _n;
                public BadResetCallComponent(EncounterModule m) : base(m) { }

                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6003u)
                        AddEntry(cast.EndSec);
                }

                private void AddEntry(float endSec)
                {
                    if (_n < _ends.Length)
                        _ends[_n++] = endSec;
                }

                public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6003u)
                        Reset();
                }
            }
            """;

        var (errors, warnings) = RunHazardChecker("bad_multislot_finish", badSource);
        Assert.Empty(errors);
        Assert.Equal(3, warnings.Count(w => w.Contains("[DG_MULTISLOT_CAST_FINISH_NO_CASTER]", StringComparison.Ordinal)));

        const string cleanSource = """
            using AEAssist4.Mechanics;
            public sealed class CleanCasterFilteredComponent : EncounterComponent
            {
                private readonly ulong[] _casters = new ulong[8];
                private int _count;
                public CleanCasterFilteredComponent(EncounterModule m) : base(m) { }

                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 6001u && _count < _casters.Length)
                        _casters[_count++] = caster.EntityId;
                }

                public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId != 6001u)
                        return;
                    for (var i = _count - 1; i >= 0; i--)
                    {
                        if (_casters[i] == caster.EntityId)
                            _casters[i] = _casters[--_count];
                    }
                }
            }
            """;

        var (cleanErrors, cleanWarnings) = RunHazardChecker("clean_multislot_finish", cleanSource);
        Assert.Empty(cleanErrors);
        Assert.Empty(cleanWarnings);
    }

    [Fact]
    public void OocArenaResetConflict_FlagsElevationReplaceOuterWithoutAutoResetOverrideAsError()
    {
        const string badSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class BadMultiFloorModule : EcsEncounterModule
            {
                public BadMultiFloorModule() : base(ArenaBoundsSpec.Circle(Vector2.Zero, 20f)) { }
                public override string DutyKey => "bad_floor";
                public override uint TerritoryId => 999u;
                protected override void BuildBlueprint(DutyEcsBuilder b) { }

                private sealed class FloorSwitchComponent : EncounterComponent
                {
                    public FloorSwitchComponent(EncounterModule m) : base(m) { }
                    public override void Update(in EncounterWorldView world)
                    {
                        if (world.Player.PositionYalms.Y < -50f)
                            EnterLowerFloor();
                    }

                    private void EnterLowerFloor()
                    {
                        var bounds = ArenaBoundsSpec.Circle(new Vector2(0f, 100f), 15f);
                        Module.SetArenaModifier(10, 20, ArenaModifierOp.ReplaceOuter, in bounds);
                    }
                }
            }
            """;

        var (errors, warnings) = RunArenaChecker("bad_floor", badSource);
        Assert.Contains(errors, e => e.Contains("[DG_OOC_ARENA_RESET_CONFLICT]", StringComparison.Ordinal)
            && e.Contains("FloorSwitchComponent", StringComparison.Ordinal));
        Assert.Empty(warnings);

        const string cleanSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class SafeMultiFloorModule : EcsEncounterModule
            {
                public SafeMultiFloorModule() : base(ArenaBoundsSpec.Circle(Vector2.Zero, 20f)) { }
                public override string DutyKey => "safe_floor";
                public override uint TerritoryId => 999u;
                protected override bool AutoResetArenaBoundsOutOfCombat => false;
                protected override void BuildBlueprint(DutyEcsBuilder b) { }

                private sealed class FloorSwitchComponent : EncounterComponent
                {
                    public FloorSwitchComponent(EncounterModule m) : base(m) { }
                    public override void Update(in EncounterWorldView world)
                    {
                        if (world.Player.PositionYalms.Y < -50f)
                        {
                            var bounds = ArenaBoundsSpec.Circle(new Vector2(0f, 100f), 15f);
                            Module.SetArenaModifier(10, 20, ArenaModifierOp.ReplaceOuter, in bounds);
                        }
                    }
                }
            }
            """;

        var (cleanErrors, cleanWarnings) = RunArenaChecker("safe_floor", cleanSource);
        Assert.Empty(cleanErrors);
        Assert.Empty(cleanWarnings);
    }

    [Fact]
    public void MissingHazardActionId_FlagsCastDrivenComponentsAsError_AndAllowsExplicitOrMixedComponents()
    {
        const string badSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class MissingActionIdComponent : EncounterComponent
            {
                private bool _active;
                private float _endSec;
                public MissingActionIdComponent(EncounterModule m) : base(m) { }

                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == 7001u)
                    {
                        _active = true;
                        _endSec = cast.EndSec;
                    }
                }

                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    if (!_active) return;
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 6f, world.NowSec, _endSec));
                    sink.SubmitHazard(new HazardSpec
                    {
                        Shape = HazardShape.Circle,
                        OriginXZ = Vector2.Zero,
                        Param1 = 8f,
                        StartSec = world.NowSec,
                        EndSec = _endSec
                    });
                }
            }
            """;

        var (errors, warnings) = RunHazardChecker("bad_missing_aid", badSource);
        Assert.Equal(2, errors.Count(e => e.Contains("[DG_MISSING_HAZARD_ACTION_ID]", StringComparison.Ordinal)));
        Assert.Empty(warnings);

        const string cleanSource = """
            using System.Numerics;
            using AEAssist4.Mechanics;
            public sealed class ExplicitActionIdComponent : EncounterComponent
            {
                private const uint AidHit = 7001u;
                private bool _active;
                private float _endSec;
                public ExplicitActionIdComponent(EncounterModule m) : base(m) { }

                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
                {
                    if (cast.ActionId == AidHit)
                    {
                        _active = true;
                        _endSec = cast.EndSec;
                    }
                }

                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    if (!_active) return;
                    sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 6f, world.NowSec, _endSec, actionId: AidHit));
                    sink.SubmitHazard(HazardSpec.Donut(Vector2.Zero, 4f, 12f, world.NowSec, _endSec) with { ActionId = AidHit });
                }
            }

            public sealed class MixedMapEffectComponent : EncounterComponent
            {
                private bool _active;
                private float _endSec;
                public MixedMapEffectComponent(EncounterModule m) : base(m) { }
                public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec) { _endSec = cast.EndSec; }
                public override void OnMapEffect(in MapEffectEvent ev) { _active = true; }
                public override void Emit(in EncounterWorldView world, IMechanicSink sink)
                {
                    if (_active)
                        sink.SubmitHazard(HazardSpec.Circle(Vector2.Zero, 5f, world.NowSec, _endSec));
                }
            }
            """;

        var (cleanErrors, cleanWarnings) = RunHazardChecker("clean_missing_aid", cleanSource);
        Assert.Empty(cleanErrors);
        Assert.Empty(cleanWarnings);
    }

    [Fact]
    public void StrategyAnchorBounds_FlagsOutOfBoundsStaticAnchorsAsError_AndSkipsInBoundsTargetAndUnbounded()
    {
        var boundedScript = new TestBoundedScript(ArenaBoundsSpec.Circle(new Vector2(100f, 100f), 20f));
        var waymarks = new DutyWaymarksDocument
        {
            DutyKey = "test_bounds",
            MapId = 1u,
            Presets =
            [
                new DutyWaymarkPreset
                {
                    StrategyId = "default",
                    MapId = 1u,
                    Marks = new Dictionary<string, WaymarkPointDto>
                    {
                        ["A"] = new WaymarkPointDto { X = 100f, Y = 0f, Z = 90f },
                        ["B"] = new WaymarkPointDto { X = 140f, Y = 0f, Z = 100f }
                    }
                }
            ]
        };

        var strategies = new DutyStrategiesDocument
        {
            DutyKey = "test_bounds",
            Strategies =
            [
                new DutyStrategyProfile
                {
                    DutyKey = "test_bounds",
                    StrategyId = "default",
                    DisplayName = "Default",
                    RolePriorityOrder =
                    [
                        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
                        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
                    ],
                    Choreography =
                    [
                        new StrategyChoreographyCueDto
                        {
                            Id = "c_ok",
                            Kind = "FixedRoleAnchor",
                            Assignments =
                            [
                                new ChoreographyRoleAssignmentDto
                                {
                                    Roles = ["MT"],
                                    Anchor = new ChoreographyAnchorDto { Frame = "ArenaCenter", RadiusYalms = 10f, ClockwiseDeg = 0f }
                                },
                                new ChoreographyRoleAssignmentDto
                                {
                                    Roles = ["ST"],
                                    Anchor = new ChoreographyAnchorDto { Frame = "Waymark", Waymark = "A" }
                                },
                                new ChoreographyRoleAssignmentDto
                                {
                                    Roles = ["H1"],
                                    Anchor = new ChoreographyAnchorDto { Frame = "TargetTrueNorth", RadiusYalms = 50f }
                                }
                            ]
                        },
                        new StrategyChoreographyCueDto
                        {
                            Id = "c_oob",
                            Kind = "BranchMinimax",
                            Assignments =
                            [
                                new ChoreographyRoleAssignmentDto
                                {
                                    Roles = ["D1"],
                                    Branches =
                                    [
                                        new ChoreographyAnchorDto { Frame = "ArenaWorld", X = 130f, Z = 100f },
                                        new ChoreographyAnchorDto { Frame = "Waymark", Waymark = "B" },
                                        new ChoreographyAnchorDto { Frame = "ArenaCenter", RadiusYalms = 25f, ClockwiseDeg = 90f }
                                    ]
                                }
                            ]
                        }
                    ]
                }
            ]
        };

        var errors = new List<string>();
        GroupingGuardrailChecker.ValidateStrategyAnchorsAgainstBounds(
            "test_bounds",
            boundedScript,
            strategies,
            waymarks,
            errors.Add);

        Assert.Equal(3, errors.Count);
        Assert.All(errors, e => Assert.Contains("[DG_STRATEGY_ANCHOR_BOUNDS]", e, StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("branch #0 (ArenaWorld)", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("branch #1 (Waymark)", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("branch #2 (ArenaCenter)", StringComparison.Ordinal));

        // Unbounded arenas should never emit out-of-bounds anchor errors.
        var unboundedErrors = new List<string>();
        GroupingGuardrailChecker.ValidateStrategyAnchorsAgainstBounds(
            "test_unbounded",
            new TestBoundedScript(ArenaBoundsSpec.Unbounded()),
            strategies,
            waymarks,
            unboundedErrors.Add);
        Assert.Empty(unboundedErrors);

        // Composite arena with interior cutout: static arena flags interior cutout, dynamic arena checks outer boundary only.
        var compositeBounds = ArenaBoundsSpec.CustomMultiDiff(
            new Vector2(100f, 100f),
            10f,
            15f,
            [ArenaCutout.Rect(new Vector2(97.5f, 107.5f), 2f, 2f)]);
        var compositeStrategies = new DutyStrategiesDocument
        {
            DutyKey = "test_composite",
            Strategies =
            [
                new DutyStrategyProfile
                {
                    DutyKey = "test_composite",
                    StrategyId = "default",
                    DisplayName = "Default",
                    RolePriorityOrder =
                    [
                        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
                        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
                    ],
                    Choreography =
                    [
                        new StrategyChoreographyCueDto
                        {
                            Id = "cutout_and_outer",
                            Kind = "FixedRoleAnchor",
                            Assignments =
                            [
                                new ChoreographyRoleAssignmentDto
                                {
                                    Roles = ["D1"],
                                    Anchor = new ChoreographyAnchorDto { Frame = "ArenaWorld", X = 97.5f, Z = 107.5f }
                                },
                                new ChoreographyRoleAssignmentDto
                                {
                                    Roles = ["D2"],
                                    Anchor = new ChoreographyAnchorDto { Frame = "ArenaWorld", X = 120f, Z = 100f }
                                }
                            ]
                        }
                    ]
                }
            ]
        };

        var staticCompositeErrors = new List<string>();
        GroupingGuardrailChecker.ValidateStrategyAnchorsAgainstBounds(
            "test_composite",
            new TestBoundedScript(compositeBounds),
            compositeStrategies,
            waymarks: null,
            staticCompositeErrors.Add,
            hasDynamicArenaModifiers: false);
        Assert.Equal(2, staticCompositeErrors.Count);

        var dynamicCompositeErrors = new List<string>();
        GroupingGuardrailChecker.ValidateStrategyAnchorsAgainstBounds(
            "test_composite",
            new TestBoundedScript(compositeBounds),
            compositeStrategies,
            waymarks: null,
            dynamicCompositeErrors.Add,
            hasDynamicArenaModifiers: true);
        Assert.Single(dynamicCompositeErrors);
        Assert.Contains("(120.00, 100.00)", dynamicCompositeErrors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateDirectory_EmitsStrategyAnchorBoundsErrorEndToEnd()
    {
        var packRoot = Path.Combine(_tempDir, "pack");
        var metaDir = Path.Combine(packRoot, "global", "duties");
        var dutyDir = Path.Combine(packRoot, "duties", "synth_anchor");
        var scriptDir = Path.Combine(dutyDir, "scripts");
        Directory.CreateDirectory(metaDir);
        Directory.CreateDirectory(scriptDir);

        File.WriteAllText(
            Path.Combine(metaDir, "metadata.json"),
            """
            {
              "schemaVersion": 1,
              "duties": [
                {
                  "dutyKey": "synth_anchor",
                  "territoryId": 998,
                  "contentFinderConditionId": 887,
                  "name": "Synth Anchor",
                  "contentType": "Raid",
                  "partySize": 8,
                  "isHighEnd": true
                }
              ]
            }
            """);

        File.WriteAllText(
            Path.Combine(metaDir, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "dutiesFile": "global/duties/metadata.json",
              "entries": [
                {
                  "dutyKey": "synth_anchor",
                  "territoryId": 998,
                  "contentFinderConditionId": 887,
                  "hasCustomScript": true,
                  "strategiesFile": "duties/synth_anchor/strategies.json",
                  "waymarksFile": "duties/synth_anchor/waymarks.json"
                }
              ]
            }
            """);

        File.WriteAllText(
            Path.Combine(dutyDir, "waymarks.json"),
            """
            {
              "schemaVersion": 1,
              "dutyKey": "synth_anchor",
              "mapId": 887,
              "presets": [
                {
                  "strategyId": "std",
                  "mapId": 887,
                  "marks": {
                    "A": { "x": 100, "y": 0, "z": 70 }
                  }
                }
              ]
            }
            """);

        File.WriteAllText(
            Path.Combine(dutyDir, "strategies.json"),
            """
            {
              "schemaVersion": 1,
              "dutyKey": "synth_anchor",
              "strategies": [
                {
                  "dutyKey": "synth_anchor",
                  "strategyId": "std",
                  "displayName": "Standard",
                  "rolePriorityOrder": [1, 2, 3, 4, 5, 6, 7, 8],
                  "choreography": [
                    {
                      "id": "oob_cue",
                      "kind": "FixedRoleAnchor",
                      "resolveOffsetMs": 10000,
                      "preMoveLeadMs": 3000,
                      "hardCommitLeadMs": 1000,
                      "holdAfterResolveMs": 500,
                      "assignments": [
                        {
                          "roles": ["MT"],
                          "anchor": { "frame": "Waymark", "waymark": "A", "toleranceYalms": 1.0 }
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """);

        File.WriteAllText(
            Path.Combine(scriptDir, "SynthAnchorEncounterScript.cs"),
            """
            using System.Numerics;
            using AEAssist4.CombatRoutine.Contracts;
            using AEAssist4.Mechanics;
            namespace AEAssist4.DutyScripts.SynthAnchor;
            public sealed class SynthAnchorEncounterScript : EcsEncounterModule
            {
                public SynthAnchorEncounterScript() : base(ArenaBoundsSpec.Circle(new Vector2(100f, 100f), 20f)) { }
                public override string DutyKey => "synth_anchor";
                public override uint TerritoryId => 998u;
                protected override void BuildBlueprint(DutyEcsBuilder b) { }
            }
            """);

        var report = DutyDataValidator.ValidateDirectory(packRoot, Path.Combine(_tempDir, "cache"), bypassScriptCache: true);
        Assert.False(report.IsSuccess);
        Assert.Contains(report.Errors, e => e.Contains("[DG_STRATEGY_ANCHOR_BOUNDS]", StringComparison.Ordinal)
            && e.Contains("oob_cue", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Warnings, w => w.Contains("[DG_STRATEGY_ANCHOR_BOUNDS]", StringComparison.Ordinal));
    }

    private sealed class TestBoundedScript : EcsEncounterModule
    {
        public TestBoundedScript(ArenaBoundsSpec bounds) : base(bounds) { }
        public override string DutyKey => "test_bounds";
        public override uint TerritoryId => 999u;
        protected override void BuildBlueprint(DutyEcsBuilder b) { }
    }
}
