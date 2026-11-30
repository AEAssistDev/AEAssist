using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 通过战斗调度器验证新月岛动作的槽位、目标、开关和提交窗口。
public sealed class DutyActionSchedulingTests
{
    private const int South = 1252;
    private const int North = 1346;
    private const ulong Player = 1;
    private const ulong Enemy = 9;
    private const uint Shuriken = 49062;
    private const uint FireScroll = 49065;
    private const uint Dance = 46598;
    private const uint SwordDance = 46599;
    private const uint GroundAttack = 41601;

    [Theory]
    [InlineData(South, true, true, true, false, true)]
    [InlineData(North, true, true, true, false, true)]
    [InlineData(1, true, true, true, false, false)]
    [InlineData(South, false, true, true, false, false)]
    [InlineData(South, true, false, true, false, false)]
    [InlineData(South, true, true, false, false, false)]
    [InlineData(South, true, true, true, true, false)]
    public void OnlyEnabledEquippedActionsAreSubmittedThroughTheActiveLoop(
        int territory, bool master, bool equipped, bool enabled, bool paused, bool expected)
    {
        var config = new Configuration { DutyActions = new() { OccultCrescentEnabled = master, EnabledOccultCrescentActions = [Shuriken] } };
        var executor = new HarnessExecutionHost();
        var scheduler = CreateScheduler(config, equipped ? [FireScroll, Shuriken] : [FireScroll]);

        scheduler.ExecuteFrame(Frame((uint)territory), State(), executor, null, enabled, paused);

        if (expected)
        {
            var attempt = Assert.Single(scheduler.Attempts);
            Assert.Equal(Shuriken, attempt.ActualId);
            Assert.Equal(Enemy, executor.Target.ObjectId);
            Assert.Equal(ActionLane.Ogcd, attempt.Lane);
            Assert.Equal(1, executor.Requests);
        }
        else
        {
            Assert.Empty(scheduler.Attempts);
            Assert.Equal(0, executor.Requests);
        }
    }

    [Theory]
    [InlineData(Dance, false)]
    [InlineData(SwordDance, true)]
    public void AnActiveDanceFollowUpHasItsOwnSwitch(uint enabledAction, bool expected)
    {
        var config = Enabled(enabledAction);
        var executor = new HarnessExecutionHost();
        var scheduler = CreateScheduler(config, [Dance]);
        var frame = Frame(South) with { Statuses = new[] { new StatusSnapshot(Player, 4794, Player, 10_000, null) } };
        scheduler.ExecuteFrame(frame, State(gcdRemaining: 0), executor, null, true, false);

        if (expected)
        {
            var attempt = Assert.Single(scheduler.Attempts);
            Assert.Equal(SwordDance, attempt.ActualId);
            Assert.Equal(ActionLane.Gcd, attempt.Lane);
        }
        else
        {
            Assert.Equal(0, executor.Requests);
        }
    }

    [Fact]
    public void GroundActionWaitsForRecastAndLocksTheEnemyPosition()
    {
        var scheduler = CreateScheduler(Enabled(GroundAttack), [GroundAttack], queueable: true);
        var executor = new HarnessExecutionHost();
        var frame = Frame(South);

        scheduler.ExecuteFrame(frame, State(gcdRemaining: 300), executor, null, true, false);
        Assert.Equal(0, executor.Requests);

        scheduler.ExecuteFrame(frame with { Header = new(1300, South, 1) }, State(1300, 0), executor, null, true, false);
        Assert.Equal(1, executor.Requests);
        Assert.Equal(ResolvedActionTargetKind.Location, executor.Target.Kind);
        Assert.Equal(frame.Entities.Span[1].PositionYalms, executor.Target.Location);
    }

    [Fact]
    public void AnUnengagedCurrentEnemyIsNotAttacked()
    {
        var scheduler = CreateScheduler(Enabled(Shuriken), [Shuriken]);
        var executor = new HarnessExecutionHost();
        var frame = Frame(South);
        var entities = frame.Entities.ToArray();
        entities[1] = entities[1] with { InCombat = false };
        scheduler.ExecuteFrame(frame with { Entities = entities }, State(), executor, null, true, false);
        Assert.Equal(0, executor.Requests);
    }

    [Fact]
    public void AHealingActionTargetsTheLowestHealthNearbyAlly()
    {
        const uint heal = 41590;
        var scheduler = CreateScheduler(Enabled(heal), [heal]);
        var executor = new HarnessExecutionHost();
        var frame = Frame(South);
        var allies = new[]
        {
            CombatRoutineServiceFixture.Member(2, 0) with { PositionYalms = new(3, 0, 0), CurrentHp = 45, MaxHp = 100 },
            CombatRoutineServiceFixture.Member(3, 0) with { PositionYalms = new(4, 0, 0), CurrentHp = 30, MaxHp = 100 },
            CombatRoutineServiceFixture.Member(4, 0) with { PositionYalms = new(60, 0, 0), CurrentHp = 10, MaxHp = 100 }
        };

        EntitySnapshot[] entities = [.. frame.Entities.Span, .. allies];
        scheduler.ExecuteFrame(frame with { Entities = entities },
            State(), executor, null, true, false);

        Assert.Equal(heal, Assert.Single(scheduler.Attempts).ActualId);
        Assert.Equal(3ul, executor.Target.ObjectId);
    }

    private static Configuration Enabled(uint action) => new()
    {
        DutyActions = new() { OccultCrescentEnabled = true, EnabledOccultCrescentActions = [action] }
    };

    private static CombatScheduler CreateScheduler(Configuration config, uint[] equipped, bool queueable = false)
    {
        PhantomActionSlots slots = default;
        for (var index = 0; index < equipped.Length; index++)
            slots[index] = equipped[index];
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) => method.Name switch
        {
            nameof(IMemApiAction.ReadPhantomActions) => slots,
            nameof(IMemApiAction.CheckActionChange) => (uint)args![0]!,
            nameof(IMemApiAction.CheckActionRange) => ActionRangeCheck.Ok,
            nameof(IMemApiAction.IsReadyOnTarget) => true,
            nameof(IMemApiAction.CanQueueGcd) => queueable,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        return new(config.CombatRoutine, null, diagnosticsEnabled: false, actions: actions, dutyActions: new(config, actions, null));
    }

    private static ExecutionHostState State(long now = 1000, float gcdRemaining = 1200) =>
        new(now, Player, gcdRemaining, 2500, 0, false);

    private static CombatFrame Frame(uint territory) => new()
    {
        Header = new(1000, territory, 1),
        Player = new(Player, JobId.Bard, 100, Vector3.Zero, 0, 100, 100, 10_000, 10_000,
            IsMoving: false, IsDead: false, InCombat: true),
        CurrentTarget = new(Enemy),
        Encounter = new() { InCombat = true, IsPvp = false },
        Entities = new[]
        {
            CombatRoutineServiceFixture.Friendly(Player, 0) with { PositionYalms = Vector3.Zero },
            CombatRoutineServiceFixture.Enemy(Enemy, 100) with { PositionYalms = new(8, 0, 3), InCombat = true }
        }
    };
}
