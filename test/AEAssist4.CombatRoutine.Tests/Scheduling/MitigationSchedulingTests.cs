using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using ActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ActionTarget = AEAssist4.CombatRoutine.Contracts.ActionTarget;
using ErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 验证从敌方读条，经包回调，到常规能力技提交的完整调度路径。
public sealed class MitigationSchedulingTests
{
    private static readonly ActionCatalogKey MitigationKey = new("action-10");

    [Fact]
    public void EarliestWideCastIsSubmittedOnceWhileStillCasting()
    {
        var scheduler = Scheduler();
        var host = new Host();
        using var rotation = new MitigationRotation();
        var frame = Frame(100, [Enemy(20, 41, 1_700), Enemy(30, 42, 1_500), Enemy(40, 43, 900)]);

        Assert.True(scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false).Succeeded);
        Assert.Equal(new MitigationRequest(30, 42, 1_600), rotation.LastRequest);
        Assert.Equal("mitigation", Assert.Single(scheduler.Attempts).Source);

        frame = Frame(400, [Enemy(30, 42, 1_200)]);
        scheduler.ExecuteFrame(frame, State(400, cycle: 2), host, rotation, true, false);
        Assert.Equal(1, host.Requests);
        Assert.Equal(1, rotation.Calls);

        frame = Frame(1_900, [Enemy(30, 42, 1_500)]);
        Assert.True(scheduler.ExecuteFrame(frame, State(1_900, cycle: 3), host, rotation, true, false).Succeeded);
        Assert.Equal(2, host.Requests);
    }

    [Fact]
    public void OnlyCastsOnTheCurrentOnlineListTriggerMitigation()
    {
        IReadOnlySet<uint>? list = null;
        var scheduler = new CombatScheduler(new CombatRoutineSettings { AutoMitigation = true }, () => list, diagnosticsEnabled: false);
        var host = new Host();
        using var rotation = new MitigationRotation();
        var frame = Frame(100, [Enemy(20, 41, 1_300), Enemy(30, 43, 1_500)]);

        Assert.False(scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false).Succeeded);
        Assert.Equal(0, rotation.Calls);

        list = new HashSet<uint> { 43 };
        frame = Frame(2_100, [Enemy(20, 41, 1_300), Enemy(30, 43, 1_500)]);
        Assert.True(scheduler.ExecuteFrame(frame, State(2_100, cycle: 2), host, rotation, true, false).Succeeded);
        Assert.Equal(43u, rotation.LastRequest.EnemyActionId);
    }

    [Theory]
    [InlineData(7ul, 42u, JobRole.Tank, true, true, true)]
    [InlineData(8ul, 42u, JobRole.Tank, true, true, false)]
    [InlineData(null, 42u, JobRole.Tank, true, true, false)]
    [InlineData(7ul, 43u, JobRole.Tank, true, true, false)]
    [InlineData(7ul, 42u, JobRole.Healer, true, true, false)]
    [InlineData(7ul, 42u, JobRole.Tank, false, true, false)]
    [InlineData(7ul, 42u, JobRole.Tank, true, false, false)]
    public void TankBusterUsesTheCastTargetAndCanMitigateWithIdleGcd(
        ulong? target, uint actionId, JobRole role, bool supports, bool enabled, bool expected)
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings { AutoMitigation = enabled },
            aoeActions: null, diagnosticsEnabled: false,
            tankBusterActions: static () => new HashSet<uint> { 42 });
        var host = new Host();
        using var rotation = new MitigationRotation(tankBuster: supports);
        var cast = Enemy(30, actionId, 1_500) with { CastTargetObjectId = target, CurrentTargetObjectId = 7 };
        var frame = Frame(100, [cast]);
        frame = frame with { Player = frame.Player with { Role = role } };

        Assert.Equal(expected, scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false).Succeeded);
        if (expected)
        {
            Assert.Equal(new MitigationRequest(30, 42, 1_600), rotation.LastRequest);
            Assert.Equal("tank-buster-mitigation", Assert.Single(scheduler.Attempts).Source);
        }

        frame = frame with { Header = new(400, 1, 1), Entities = new[] { cast with { CastRemainingMs = 1_200 } } };
        scheduler.ExecuteFrame(frame, State(400, gcd: 0, cycle: 2), host, rotation, true, false);
        Assert.Equal(expected ? 1 : 0, host.Requests);
        Assert.Equal(expected ? 1 : 0, rotation.TankBusterCalls);
        Assert.Equal(0, rotation.Calls);
    }

    [Fact]
    public void ASpellOnBothListsCanTriggerIndividualAndPartyMitigation()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings { AutoMitigation = true },
            aoeActions: static () => new HashSet<uint> { 42 }, diagnosticsEnabled: false,
            tankBusterActions: static () => new HashSet<uint> { 42 });
        var host = new Host();
        using var rotation = new MitigationRotation(tankBuster: true);
        var cast = Enemy(30, 42, 2_000) with { CastTargetObjectId = 7 };
        var frame = Frame(100, [cast]);
        frame = frame with { Player = frame.Player with { Role = JobRole.Tank } };

        Assert.True(scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false).Succeeded);
        frame = frame with { Header = new(800, 1, 1), Entities = new[] { cast with { CastRemainingMs = 1_300 } } };
        Assert.True(scheduler.ExecuteFrame(frame, State(800, cycle: 2), host, rotation, true, false).Succeeded);
        Assert.Equal(new[] { "tank-buster-mitigation", "mitigation" }, scheduler.Attempts.Select(attempt => attempt.Source));
    }

    [Theory]
    [InlineData(false, true, false, true, 1_500, 1_000)]
    [InlineData(true, false, false, true, 1_500, 1_000)]
    [InlineData(true, true, true, true, 1_500, 1_000)]
    [InlineData(true, true, false, false, 1_500, 1_000)]
    [InlineData(true, true, false, true, 3_001, 1_000)]
    [InlineData(true, true, false, true, 650, 1_000)]
    [InlineData(true, true, false, true, 1_500, 0)]
    public void GuardsLeaveTheMitigationCallbackIdle(bool auto, bool enabled, bool paused, bool inCombat, long remaining, float gcd)
    {
        var scheduler = Scheduler(auto);
        var host = new Host();
        using var rotation = new MitigationRotation();
        var frame = Frame(100, [Enemy(20, 41, remaining)]);
        frame = frame with { Encounter = frame.Encounter with { InCombat = inCombat } };

        scheduler.ExecuteFrame(frame, State(100, gcd), host, rotation, enabled, paused);

        Assert.Equal(0, rotation.Calls);
        Assert.Equal(0, host.Requests);
    }

    [Fact]
    public void LiveValidationFailureCanRetryBeforeImpact()
    {
        var scheduler = Scheduler();
        var host = new Host { Validation = ErrorCode.ActionUnavailable };
        using var rotation = new MitigationRotation();

        var rejected = scheduler.ExecuteFrame(Frame(100, [Enemy(20, 41, 1_900)]), State(100), host, rotation, true, false);
        Assert.Equal(ErrorCode.ActionUnavailable, rejected.ErrorCode);

        host.Validation = ErrorCode.None;
        scheduler.ExecuteFrame(Frame(200, [Enemy(20, 41, 1_800)]), State(200), host, rotation, true, false);
        Assert.Equal(1, rotation.Calls);
        Assert.Equal(0, host.Requests);

        var retried = scheduler.ExecuteFrame(Frame(350, [Enemy(20, 41, 1_650)]), State(350), host, rotation, true, false);
        Assert.True(retried.Succeeded);
        Assert.Equal(2, rotation.Calls);
        Assert.Equal(1, host.Requests);
    }

    [Theory]
    [InlineData(ActionKind.Gcd, true)]
    [InlineData(ActionKind.Ogcd, false)]
    public void OnlyReadyCatalogAbilitiesCanBeSubmitted(ActionKind kind, bool ready)
    {
        var scheduler = Scheduler();
        var host = new Host();
        using var rotation = new MitigationRotation(kind);
        var frame = Frame(100, [Enemy(20, 41, 1_500)]);
        frame = frame with { ActionStates = new[] { frame.ActionStates.Span[0] with { IsUsable = ready } } };

        scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false);

        Assert.Equal(1, rotation.Calls);
        Assert.Equal(0, host.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PackageCallbackRespectsSessionAndIsolatesFailures(bool throws)
    {
        var registry = new PackageInvocationRegistry();
        var session = PackageSessionKey.Create("test");
        registry.RegisterSession(session, () => { });
        var request = new MitigationRequest(20, 41, 1_600);
        var calls = 0;
        MitigationCallback handler = (frame, context, incoming) =>
        {
            calls++;
            Assert.Equal(request, incoming);
            Assert.Equal(1, context.ExecutionEpoch);
            if (throws)
                throw new InvalidOperationException("Mitigation resolution failed.");
            return new(MitigationKey, ActionTarget.Self);
        };
        var frozen = Rotation.Create().Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .Mitigation(handler).Freeze();
        var callback = registry.Register(session, PackageCallbackKind.Mitigation, Assert.IsType<MitigationCallback>(frozen.Mitigation));
        var identity = new RotationIdentity(new PackageId("pkg"), new RotationId("rot"));
        var metadata = new RotationMetadata(identity, "Test", "Author", [JobId.Bard], 1, 100, "Combat");
        var callbacks = new PackageCallbackMap { Resolvers = [], Commands = [], Plans = [], Mitigation = callback };
        using var proxy = new PackageRotationProxy(registry, session, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));

        Assert.Equal(!throws, proxy.ResolveMitigation(Frame(100, []), request, 1).HasValue);
        Assert.False(proxy.Faulted);
        registry.Close(session);
        frozen.ClearDelegates();
        Assert.Null(frozen.Mitigation);
        Assert.Null(proxy.ResolveMitigation(Frame(100, []), request, 1));
        Assert.Equal(0, registry.CallbackCount);
        Assert.Equal(1, calls);
    }

    private static CombatScheduler Scheduler(bool enabled = true) =>
        new(new CombatRoutineSettings { AutoMitigation = enabled }, static () => new HashSet<uint> { 41, 42 }, diagnosticsEnabled: false);

    private static CombatFrame Frame(long now, EntitySnapshot[] enemies) => default(CombatFrame) with
    {
        Header = new(now, 1, 1),
        Player = default(PlayerSnapshot) with { ObjectId = 7, JobId = JobId.Bard, IsDead = false },
        Encounter = default(EncounterSnapshot) with { InCombat = true, IsPvp = false, DutyState = DutyState.InProgress },
        Entities = enemies,
        ActionStates = new[] { ItemState(MitigationKey, 0) }
    };

    private static EntitySnapshot Enemy(ulong id, uint actionId, long remaining) => default(EntitySnapshot) with
    {
        ObjectId = id, Category = CombatEntityCategory.Hostile, IsHostile = true, IsDead = false,
        IsCasting = true, CastActionId = actionId, CastRemainingMs = remaining
    };

    // 包回调给出能力技建议，宿主独立校验动作键与能力技窗口。
    private sealed class MitigationRotation(ActionKind kind = ActionKind.Ogcd, bool tankBuster = false) : IRotationCallbackHost
    {
        public string Name => "test";
        public string Author => "test";
        public bool SupportsMitigation => true;
        public bool SupportsTankBusterMitigation => tankBuster;
        public ActionCatalog ActionCatalog { get; } = new([new(MitigationKey, kind, 10, ActionTargetCompatibility.Self, false)]);
        public int Calls { get; private set; }
        public int TankBusterCalls { get; private set; }
        public MitigationRequest LastRequest { get; private set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public MitigationAction? ResolveMitigation(ICombatFrame frame, MitigationRequest request, long epoch)
        {
            Calls++;
            LastRequest = request;
            return new(MitigationKey, ActionTarget.Self);
        }
        public MitigationAction? ResolveTankBusterMitigation(ICombatFrame frame, MitigationRequest request, long epoch)
        {
            TankBusterCalls++;
            LastRequest = request;
            return new(MitigationKey, ActionTarget.Self);
        }
        public void Dispose() { }
    }
}
