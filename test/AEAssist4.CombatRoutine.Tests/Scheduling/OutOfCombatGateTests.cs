using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 脱战优先准备；主动攻击获准后才进入常规队列，倒计时仍按预拉规则处理。
public sealed class OutOfCombatGateTests
{
    // 真机脱战时游戏明确报 InCombat=false；帧来源不覆写遭遇快照时是 Unknown，走不到这条 gate。
    private static readonly EncounterSnapshot OutOfCombat =
        new(false, null, null, 1, null, DutyState.None, 0, false, false, null, null);

    [Fact]
    public void OutOfCombatFramesSkipRegularResolvers()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));

        Assert.Empty(scheduler.Attempts);
        Assert.Equal(0, rotation.Calls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void RegularLanesRequireAnAuthorizedTargetAndKeepRealCombatState(bool enabled, bool ignored)
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings { ProactiveAttackEnabled = enabled }, null);
        var rotation = new LaneProbe();
        var enemy = CombatRoutineServiceFixture.Enemy(8, 100) with
        {
            InCombat = false, IsDead = false, IsTargetable = true, HasIgnoreMarker = ignored, CurrentHp = 100, MaxHp = 100
        };
        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame with
        {
            CurrentTarget = new(8), Entities = new[] { enemy }, EntityIndex = default
        }, State(100, gcd: 0), new Host(), rotation, true, false));

        Assert.Equal(("pull", false, (bool?)false), rotation.Seen[0]);
        if (!enabled || ignored)
            Assert.Single(rotation.Seen);
        else
        {
            Assert.Equal(("always", true, (bool?)false), rotation.Seen[1]);
            Assert.Equal(("gcd", true, (bool?)false), rotation.Seen[2]);
        }
    }

    // 在回调内记录帧状态，不持有宿主复用的帧视图。
    private sealed class LaneProbe() : TestRotation(Intent(10))
    {
        public List<(string Key, bool Proactive, bool? InCombat)> Seen { get; } = [];
        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations =>
            [new("pull", ResolverLane.Pull), new("always", ResolverLane.Always), new("gcd", ResolverLane.Gcd)];

        public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            Seen.Add((resolverKey, frame.IsProactiveAttack, frame.Encounter.InCombat));
            return ResolverResult.NoDecision;
        }
    }

    [Fact]
    public void SelfPreparationRunsWithProactiveAttackOff()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new PullRotation();
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));

        Assert.Single(scheduler.Attempts);
        Assert.Equal(1, rotation.Calls);
    }

    [Fact]
    public void BlockedAttackStillAllowsTheNextResolverToPrepareOnSelfByObjectId()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new AttackThenPrepareRotation();
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));

        Assert.Equal(Intent(11).ActionKey, Assert.Single(scheduler.Attempts).ActionKey);
    }

    [Theory]
    [InlineData(ActionTargetKind.CurrentTarget)]
    [InlineData(ActionTargetKind.ObjectId)]
    [InlineData(ActionTargetKind.Self)]
    public void ProactiveAttackGatesBothTargetedAttacksAndSelfCenteredDamage(ActionTargetKind target)
    {
        var settings = new CombatRoutineSettings();
        var scheduler = new CombatScheduler(settings, null);
        var rotation = new PullRotation(target, aoe: target == ActionTargetKind.Self);
        var host = new Host();

        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
        Assert.Equal(0, host.Requests);
        settings.ProactiveAttackEnabled = true;
        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, false), 200);
        Assert.Equal(1, host.Requests);
    }

    [Fact]
    public void ProactiveAttackFallsBackToCatalogAttackWithoutPullResolver()
    {
        var settings = new CombatRoutineSettings { ProactiveAttackEnabled = true };
        var scheduler = new CombatScheduler(settings, null);
        var rotation = new CatalogOnlyRotation();
        var host = new Host();

        WithHostileTargetFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false));

        var attempt = Assert.Single(scheduler.Attempts);
        Assert.Equal(new ActionCatalogKey("action-10"), attempt.ActionKey);
        Assert.Equal(7ul, attempt.TargetObjectId);
        Assert.Equal("proactive-attack", attempt.Source);
        Assert.Equal(1, host.Requests);
    }

    [Fact]
    public void ProactiveAttackPrefersReachableRangedGcdOverMeleeGcd()
    {
        var settings = new CombatRoutineSettings { ProactiveAttackEnabled = true };
        var scheduler = new CombatScheduler(settings, null);
        var rotation = new CatalogOnlyRotation([
            new(new("action-10"), ActionKind.Gcd, 10, ActionTargetCompatibility.Hostile, false),
            new(new("action-20"), ActionKind.Gcd, 20, ActionTargetCompatibility.Hostile, false)
        ]);
        var host = new Host();

        WithHostileTargetFrame(
            frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false),
            playerPosition: Vector3.Zero, targetPosition: new Vector3(6, 0, 0),
            rangeForId: id => id == 10 ? 3f : 15f,
            actions: [
                new(new("action-10"), 10, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Hostile, false),
                new(new("action-20"), 20, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Hostile, false)
            ]);

        Assert.Equal(new ActionCatalogKey("action-20"), Assert.Single(scheduler.Attempts).ActionKey);
    }

    [Fact]
    public void ProactiveAttackSkipsCastTimeActionsWhileMoving()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings { ProactiveAttackEnabled = true }, null);
        var rotation = new CatalogOnlyRotation([
            new(new("action-10"), ActionKind.Gcd, 10, ActionTargetCompatibility.Hostile, false),
            new(new("action-20"), ActionKind.Gcd, 20, ActionTargetCompatibility.Hostile, false)
        ]);
        var host = new Host();

        WithHostileTargetFrame(
            frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false),
            moving: true,
            rangeForId: id => id == 10 ? 25f : 20f,
            castTimeForId: id => id == 10 ? 1_500 : 0,
            actions: [
                new(new("action-10"), 10, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Hostile, false),
                new(new("action-20"), 20, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Hostile, false)
            ]);

        Assert.Equal(new ActionCatalogKey("action-20"), Assert.Single(scheduler.Attempts).ActionKey);
    }

    [Fact]
    public void CatalogFallbackStaysOffWhenProactiveAttackDisabled()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new CatalogOnlyRotation();
        var host = new Host();

        WithHostileTargetFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false));

        Assert.Empty(scheduler.Attempts);
        Assert.Equal(0, host.Requests);
    }

    [Fact]
    public void PreparationThatResolvesToAnOffensiveAoeIsBlockedBeforeSubmission()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var host = new Host();
        var rotation = new PullRotation(aoeReplacementId: 10);
        WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
        Assert.Equal(0, host.Requests);
        Assert.Empty(scheduler.Attempts);
    }

    [Fact]
    public void ProactiveAttackDoesNotBypassDisabledPausedOrStoppedStates()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings { ProactiveAttackEnabled = true }, null);
        var rotation = new PullRotation(ActionTargetKind.CurrentTarget);
        var host = new Host();
        void Tick(long now, bool enabled = true, bool paused = false) =>
            WithOutOfCombatFrame(frame => scheduler.ExecuteFrame(frame, State(now), host, rotation, enabled, paused), now);

        Tick(100, enabled: false);
        Tick(200, paused: true);
        scheduler.Stop();
        Tick(300);
        Assert.Equal(0, host.Requests);
        Assert.Equal(0, rotation.Calls);
        scheduler.Resume();
        Tick(400);
        Assert.Equal(1, host.Requests);
    }

    [Fact]
    public void CountdownRunsRegularResolversButRejectsPlainActions()
    {
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null);
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false),
            countdownMs: 13_000, nowMs: 100);

        Assert.True(rotation.Calls > 0);
        Assert.Empty(scheduler.Attempts);
    }

    private static void WithOutOfCombatFrame(Action<CombatFrame> callback, long nowMs = 100) =>
        new CombatFramePublisher(new Source([], nowMs, OutOfCombat), new TargetMemory(), eventCapacity: 16)
            .TryPublish(callback);

    // 两个任意目标类动作分别指向外部对象和玩家，验证拦截不会吞掉后续准备。
    private sealed class AttackThenPrepareRotation() : TestRotation(Intent(10)), IRotationCallbackHost
    {
        public ActionCatalog ActionCatalog { get; } = new([
            new ActionCatalogEntry(Intent(10).ActionKey, ActionKind.Ogcd, 10, ActionTargetCompatibility.Any, false),
            new ActionCatalogEntry(Intent(11).ActionKey, ActionKind.Ogcd, 11, ActionTargetCompatibility.Any, false)
        ]);

        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations =>
            [new("attack", ResolverLane.Pull), new("prepare", ResolverLane.Pull)];

        public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) =>
            ResolverResult.Execute(resolverKey == "attack"
                ? Intent(10) with { Target = ActionTarget.ForObjectId(8) }
                : Intent(11) with { Target = ActionTarget.ForObjectId(frame.Player.ObjectId) });
    }

    private static void WithHostileTargetFrame(Action<CombatFrame> callback, long nowMs = 100,
        Vector3? playerPosition = null, Vector3? targetPosition = null, bool moving = false,
        Func<uint, float?>? rangeForId = null, Func<uint, long?>? castTimeForId = null,
        IReadOnlyList<ActionSamplerEntry>? actions = null)
    {
        var publisher = new CombatFramePublisher(
            new HostileTargetSource(nowMs, playerPosition, targetPosition, moving, rangeForId, castTimeForId),
            new TargetMemory(), eventCapacity: 16);
        publisher.ConfigureActions(actions ?? [new ActionSamplerEntry(new("action-10"), 10, (byte)ActionKind.Gcd,
            (byte)ActionTargetCompatibility.Hostile, false)]);
        publisher.TryPublish(callback);
    }

    // 没有 Pull lane、只有敌对 GCD 目录项的 rotation：验证宿主的通用开怪兜底。
    private sealed class CatalogOnlyRotation(IReadOnlyList<ActionCatalogEntry>? entries = null)
        : TestRotation(Intent(10, ActionLane.Gcd)), IRotationCallbackHost
    {
        public ActionCatalog ActionCatalog { get; } = new(entries ?? [
            new ActionCatalogEntry(new ActionCatalogKey("action-10"), ActionKind.Gcd, 10, ActionTargetCompatibility.Hostile, false)
        ]);

        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations => [];

        public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
    }

    // 脱战、选中一个敌对木桩，并让目录里的 GCD 全部可用。
    private sealed class HostileTargetSource(long nowMs, Vector3? playerPosition = null,
        Vector3? targetPosition = null, bool moving = false, Func<uint, float?>? rangeForId = null,
        Func<uint, long?>? castTimeForId = null) : ICombatFrameSnapshotSource
    {
        public long MonotonicTimeMs => nowMs;

        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);

        public PlayerSnapshot? ReadPlayer() => new(7, null, null, playerPosition, 0, 100, 100, null, null,
            IsMoving: moving)
        {
            HitboxRadiusYalms = 0.5f
        };

        public bool TryReadCurrentTarget(out CurrentTargetSnapshot target)
        {
            target = new(7);
            return true;
        }

        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count)
        {
            destination[0] = new EntitySnapshot(7, 1, CombatEntityCategory.Hostile, targetPosition, 0.5f, 0,
                null, null, null, null, true, true, false, false, null, null, null, null, null);
            count = 1;
            return true;
        }

        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }

        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }

        public int CopyEvents(long start, long end, Span<CombatEvent> destination, out EventLoss loss)
        {
            loss = new(EventLossKind.Complete, null);
            return 0;
        }

        public bool TryReadGauge(out JobGaugePayload gauge)
        {
            gauge = new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None));
            return true;
        }

        public bool TryReadEncounter(out EncounterSnapshot snapshot)
        {
            snapshot = OutOfCombat;
            return true;
        }

        public bool TryCopyActionStates(ReadOnlySpan<ActionSamplerEntry> entries, Span<ActionStateSnapshot> destination, out int count)
        {
            count = entries.Length;
            for (var index = 0; index < entries.Length; index++)
            {
                var entry = entries[index];
                destination[index] = new(entry.Key, Availability.Available, entry.CanonicalId, entry.CanonicalId,
                    true, true, 2_500, 0, 1, 1, 0, castTimeForId?.Invoke(entry.CanonicalId) ?? 0, 600, 0,
                    rangeForId?.Invoke(entry.CanonicalId) ?? 25f, (ActionTargetCompatibility)entry.TargetCompatibility);
            }
            return true;
        }
    }

    // 只注册 Pull lane 的 rotation 替身：用来观察脱战时整条链是否被调用。
    private sealed class PullRotation(ActionTargetKind target = ActionTargetKind.Self, bool aoe = false, uint aoeReplacementId = 0)
        : TestRotation(Intent(10) with { Target = target == ActionTargetKind.ObjectId ? ActionTarget.ForObjectId(8) : new(target) }), IRotationCallbackHost
    {
        public ActionCatalog ActionCatalog { get; } = new([
            new ActionCatalogEntry(Intent(10).ActionKey, ActionKind.Ogcd, 10,
                target == ActionTargetKind.Self ? ActionTargetCompatibility.Self : ActionTargetCompatibility.Hostile,
                aoeReplacementId != 0) { IsOffensiveAoe = aoe, AoeReplacementId = aoeReplacementId }
        ]);

        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations =>
            [new("pull", ResolverLane.Pull)];
    }
}
