using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.Mechanics.Tests;

/// <summary>
/// 回归测试（issue #432 开场顺劈）：验证非读条常驻追踪顺劈不再把“非主目标刚站进扇形”误判为已错失快照（Unavoidable/NoSolution），
/// 而是立即给出可执行的普通逃生目标，同时保持持续长视界与 Enabled 开关语义。
/// </summary>
public sealed class Issue432PersistentCleaveLeadTests
{
    private const uint BossOid = 0x1996u;
    private const ulong PlayerId = 0x1000_0001UL;
    private const ulong TankId = 0x1000_0002UL;
    private const ulong BossId = 0x4000_0100UL;

    private sealed class TestModule(ArenaBoundsSpec bounds) : EncounterModule(bounds)
    {
    }

    [Fact]
    public void ContinuousCleave_WhenNonTargetInsideOpeningCone_EscapesWithPlannedMoveInsteadOfUnavoidable()
    {
        // Real opening-pull coordinates from T637 MNK log (boss facing toward MT near +Z, player standing behind MT inside cone).
        var bossPos = new Vector2(-0.015f, -0.015f);
        var tankPos = new Vector2(-0.65f, 12.63f);
        var playerPos = new Vector2(-0.626f, 14.49f);
        var nowSec = 10.0f;
        var module = new TestModule(ArenaBoundsSpec.Circle(Vector2.Zero, 20f));
        var cleave = new Cleave(module, 7744u, HazardShape.Cone, 37.4f, 0.785f, activeOnlyDuringCast: false, enemyOids: [BossOid]);

        var player = new EncounterActor
        {
            EntityId = PlayerId,
            PositionYalms = new Vector3(playerPos.X, 0f, playerPos.Y),
            IsPlayer = true,
            Role = JobRole.MeleeDps
        };
        var tank = new EncounterActor
        {
            EntityId = TankId,
            PositionYalms = new Vector3(tankPos.X, 0f, tankPos.Y),
            Role = JobRole.Tank
        };
        var boss = new EncounterActor
        {
            EntityId = BossId,
            DataId = BossOid,
            PositionYalms = new Vector3(bossPos.X, 0f, bossPos.Y),
            TargetId = TankId,
            IsHostile = true,
            IsTargetable = true
        };

        var sink = new RecordingMechanicSink();
        cleave.Emit(new EncounterWorldView
        {
            NowSec = nowSec,
            Player = player,
            PlayerSlot = 1,
            HasPrimaryBoss = true,
            PrimaryBoss = boss,
            Party = [player, tank],
            Actors = [boss, tank, player]
        }, sink);

        var spec = Assert.Single(sink.Hazards);
        Assert.Equal(nowSec + Cleave.PersistentCleaveLeadSec, spec.StartSec, precision: 2);
        Assert.Equal(nowSec + Cleave.PersistentCleaveLeadSec + 3600f, spec.EndSec, precision: 1);

        var primitive = spec.ToPrimitive();
        Assert.True(primitive.SignedDistance(playerPos) < 0f, "Precondition: player must start inside the cleave cone.");

        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var playerState = new SolverPlayerState { Position = playerPos, MoveSpeedYalmsPerSec = 6.0f };
        var solver = new HybridAvoidanceSolver();
        var cfg = SolverConfig.Default;
        var res = solver.Solve(new SolverWorkspace(), in domain, [primitive], GoalSpec.None(), in playerState, nowSec, in cfg);

        Assert.True(res.NeedsMove, "Player inside cleave cone must be told to move.");
        Assert.True(res.MovePermittedNow, "Non-casting melee DPS should be allowed to move out immediately.");
        Assert.NotEqual(SolveTier.Unavoidable, res.Tier);
        Assert.True(res.TargetMinHazardSdf >= 0f, $"Expected escape target outside cleave safety margin, got sdf={res.TargetMinHazardSdf}.");
        Assert.True(domain.Arena.ContainsPlayer(res.TargetPoint));
    }

    [Fact]
    public void ContinuousCleave_EnabledToggleSuppressesHazards_AndResetRestoresDefault()
    {
        var module = new TestModule(ArenaBoundsSpec.Circle(Vector2.Zero, 20f));
        var cleave = new Cleave(module, 7744u, HazardShape.Cone, 37.4f, 0.785f, activeOnlyDuringCast: false, enemyOids: [BossOid]);
        var world = new EncounterWorldView
        {
            NowSec = 5f,
            Player = new EncounterActor { EntityId = PlayerId, PositionYalms = new Vector3(0f, 0f, 8f), IsPlayer = true },
            Actors =
            [
                new EncounterActor { EntityId = BossId, DataId = BossOid, PositionYalms = Vector3.Zero, TargetId = TankId, IsHostile = true }
            ]
        };

        var sink = new RecordingMechanicSink();
        cleave.Enabled = false;
        cleave.Emit(in world, sink);
        Assert.Empty(sink.Hazards);

        cleave.Reset();
        Assert.True(cleave.Enabled);
        cleave.Emit(in world, sink);
        Assert.Single(sink.Hazards);
    }
}
