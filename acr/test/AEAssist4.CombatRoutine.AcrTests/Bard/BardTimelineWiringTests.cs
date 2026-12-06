using System.Numerics;
using System.Reflection;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴从 Contracts 的 ICombatTimeline 进到策略。这里钉三件事：
// ① 快照到 BardTimeline 的映射；② 时间轴查询用战斗开始时基；③ 宿主只读门面返回同一份快照。
public sealed class BardTimelineWiringTests
{
    [Fact]
    public void AdapterMapsWindowsAndSupportsTheCombinedTimelineClock()
    {
        var schedule = new TimelineSchedule(
            120_000,
            [
                new TimelineSegment(10_000, 20_000, TimelineWindowFlags.Untargetable),
                new TimelineSegment(30_000, 35_000, TimelineWindowFlags.Invulnerable | TimelineWindowFlags.ActionLocked),
                new TimelineSegment(40_000, 45_000, TimelineWindowFlags.PlayerDead),
            ],
            [],
            [],
            []);

        var timeline = BardTimelineAdapter.From(schedule);
        Assert.False(timeline.IsEmpty);
        Assert.Equal(120_000, timeline.FightEndMs);
        Assert.Equal(3, timeline.Windows.Count);
        Assert.True(timeline.IsInside(15_000, TimelineWindowFlags.Untargetable));
        Assert.True(timeline.IsInside(31_000, TimelineWindowFlags.Invulnerable));
        Assert.True(timeline.IsInside(31_000, TimelineWindowFlags.ActionLocked));
        // 玩家死亡对"能不能出手"等价于锁行动。
        Assert.True(timeline.IsInside(41_000, TimelineWindowFlags.ActionLocked));

        Assert.Same(BardTimeline.Empty, BardTimelineAdapter.From(null));
    }

    [Fact]
    public void AdapterMapsTargetsAndDotBlacklistWithoutInventingBinding()
    {
        var schedule = new TimelineSchedule(
            30_000,
            [],
            [new TimelineDotBlacklistEntry(200, "dot-immune")],
            [
                new TimelineTarget("a", 100, TimelineTargetRole.Focus, 0, 20_000,
                    [new TimelineInterval(1_000, 10_000)]),
                new TimelineTarget("b", 101, TimelineTargetRole.Aoe, 2_000, null, []),
            ],
            []);

        var timeline = BardTimelineAdapter.From(schedule);

        Assert.Equal(2, timeline.Targets.Count);
        Assert.Equal("a", timeline.Targets[0].Id);
        Assert.Equal(TimelineTargetRole.Focus, timeline.Targets[0].Role);
        Assert.Equal(20_000, timeline.Targets[0].DespawnMs);
        Assert.Single(timeline.Targets[0].Targetable);
        Assert.True(timeline.IsDotBlacklisted(200));
        Assert.False(timeline.IsDotBlacklisted(100));
    }

    [Fact]
    public void TimelineClockPrefersCombatElapsedButFallsBackToElapsedWithoutATimeline()
    {
        var state = default(BardState) with
        {
            ElapsedMs = 14_000,
            TimelineElapsedMs = 2_000,
        };

        // 没有时间轴：故意退回 ElapsedMs，保证不接线的路径逐位不变。
        Assert.Equal(14_000, BardTimeline.Empty.NowMs(in state));

        // 有时间轴但只有总长：用 TimelineElapsedMs。
        var lengthOnly = new BardTimeline([], 120_000);
        Assert.Equal(2_000, lengthOnly.NowMs(in state));

        // 观测层没给 TimelineElapsedMs 时退回 ElapsedMs（旧状态/测试状态）。
        var noClock = default(BardState) with { ElapsedMs = 7_000 };
        Assert.Equal(7_000, lengthOnly.NowMs(in noClock));

        // 只有目标表/黑名单、没有窗口和总长，也仍然是一份时间轴：不能用 ElapsedMs 冒充战斗时基。
        var targetOnly = new BardTimeline(
            [],
            null,
            [new TimelineTarget("a", 100, TimelineTargetRole.Focus, 0, null, [])],
            [100]);
        Assert.Equal(2_000, targetOnly.NowMs(in state));
    }

    [Fact]
    public void ObservationUsesCombatElapsedForTheTimelineClockNotCountdown()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(10_000, inCombat: false, countdown: 15_000, combatElapsed: 0));
        Assert.Equal(0, observation.State.ElapsedMs);
        Assert.Equal(0, observation.State.TimelineElapsedMs);

        observation.Refresh(Frame(24_000, inCombat: false, countdown: 1_000, combatElapsed: 0));
        // 倒计时已经走了 14 秒，但时间轴还停在 t=0。
        Assert.Equal(14_000, observation.State.ElapsedMs);
        Assert.Equal(0, observation.State.TimelineElapsedMs);

        observation.Refresh(Frame(25_000, inCombat: true, countdown: null, combatElapsed: 0));
        Assert.Equal(0, observation.State.ElapsedMs);
        Assert.Equal(0, observation.State.TimelineElapsedMs);

        observation.Refresh(Frame(26_000, inCombat: true, countdown: null, combatElapsed: 1_000));
        Assert.Equal(1_000, observation.State.ElapsedMs);
        Assert.Equal(1_000, observation.State.TimelineElapsedMs);
    }

    [Fact]
    public void ObservationAnchorsTimelineAtTheCombatEdgeWhenCombatElapsedIsMissing()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(10_000, inCombat: false, countdown: 15_000, combatElapsed: null));
        observation.Refresh(Frame(24_000, inCombat: false, countdown: 1_000, combatElapsed: null));
        Assert.Equal(14_000, observation.State.ElapsedMs);
        Assert.Equal(0, observation.State.TimelineElapsedMs);

        observation.Refresh(Frame(25_000, inCombat: true, countdown: null, combatElapsed: null));
        Assert.Equal(0, observation.State.TimelineElapsedMs);

        observation.Refresh(Frame(28_000, inCombat: true, countdown: null, combatElapsed: null));
        Assert.Equal(3_000, observation.State.ElapsedMs);
        Assert.Equal(3_000, observation.State.TimelineElapsedMs);
    }

    [Fact]
    public void RotationEntryProjectsTheHostTimelineIntoThePolicy()
    {
        var schedule = new TimelineSchedule(
            120_000,
            [new TimelineSegment(10_000, 20_000, TimelineWindowFlags.Untargetable)],
            [],
            [],
            []);
        var host = new FakeHost(schedule);

        var entry = new BardAiRotationEntry();
        var createPolicy = typeof(BardAiRotationEntry).GetMethod(
            "CreatePolicy", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(createPolicy);
        // `CreatePolicy` 有两个参数（控制层与宿主），反射 `Invoke` 必须给满实参个数。
        var policy = Assert.IsType<BardPolicy>(createPolicy.Invoke(entry, [new BardControl(), host]));

        Assert.Equal(120_000, policy.Timeline.FightEndMs);
        Assert.True(policy.Timeline.IsInside(15_000, TimelineWindowFlags.Untargetable));
        Assert.Contains(host.Log.Messages, message => message.Contains("timeline active", StringComparison.Ordinal));

        var noTimeline = new FakeHost(null);
        var emptyPolicy = Assert.IsType<BardPolicy>(createPolicy.Invoke(entry, [new BardControl(), noTimeline]));
        Assert.True(emptyPolicy.Timeline.IsEmpty);
        Assert.Null(emptyPolicy.Timeline.FightEndMs);
    }

    [Fact]
    public void RotationEntryAppliesTheResponseAxisSchedule()
    {
        // 应对轴随快照送达：排班与两个容差来自文件，不是出厂值。
        var bare = new TimelineSchedule(120_000, [], [], [], []);
        var hash = BardResponseHash.Of(bare);
        var payload = ResponsePayload(hash, cutLeadMs: 5_000);
        var schedule = bare
            .WithBurstWindows([new TimelineBurstWindow(5_000, 25_000, TimelineBurstMode.Allowed)])
            .WithResponsePayload(payload);
        // 贴窗/换副本不许把应对轴载荷丢掉，否则包这边就只剩窗口、拿不到排班。
        Assert.Same(payload, schedule.WithBurstWindows([]).ResponsePayload);

        var host = new FakeHost(schedule);
        var entry = new BardAiRotationEntry();
        var createPolicy = typeof(BardAiRotationEntry).GetMethod(
            "CreatePolicy", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(createPolicy);
        var policy = Assert.IsType<BardPolicy>(createPolicy.Invoke(entry, [new BardControl(), host]));

        Assert.Equal(5_000, policy.Schedule.SongAxis[0].CutLeadMs);
        Assert.Equal(900, policy.Parameters.SongCutWeaveLeadMs);
        Assert.Contains(host.Log.Messages, message => message.Contains("response axis", StringComparison.Ordinal)
            && message.Contains("applied", StringComparison.Ordinal));
    }

    [Fact]
    public void RotationEntryKeepsTheFactoryScheduleWhenTheResponseDoesNotMatch()
    {
        // 哈希对不上（换了副本轴、版本不同、共享目录混放）：保持出厂，并且只警告一次。
        var bare = new TimelineSchedule(120_000, [], [], [], []);
        var stale = ResponsePayload("0000000000000000", cutLeadMs: 5_000);
        var schedule = bare
            .WithBurstWindows([new TimelineBurstWindow(5_000, 25_000, TimelineBurstMode.Allowed)])
            .WithResponsePayload(stale);
        var host = new FakeHost(schedule);

        var entry = new BardAiRotationEntry();
        var createPolicy = typeof(BardAiRotationEntry).GetMethod(
            "CreatePolicy", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(createPolicy);
        var policy = Assert.IsType<BardPolicy>(createPolicy.Invoke(entry, [new BardControl(), host]));

        Assert.Same(SchedulePlan.Default, policy.Schedule);
        Assert.Contains(host.Log.Messages, message => message.Contains("keeping the factory schedule", StringComparison.Ordinal));
    }

    [Fact]
    public void HostProviderExposesTheSameImmutableSnapshot()
    {
        var store = new CombatTimelineService();
        var provider = new CombatTimelineProvider(store);
        Assert.Null(provider.Current);

        var schedule = new TimelineSchedule(10_000, [], [], [], []);
        store.Set(schedule);
        Assert.Same(schedule, provider.Current);

        store.Set(null);
        Assert.Null(provider.Current);
    }

    private static TimelineResponsePayload ResponsePayload(string hash, int cutLeadMs) => new(
        $$"""
        {
          "schemaVersion": 1,
          "fightId": "synthetic",
          "scheduleHash": "{{hash}}",
          "lengthMs": 120000,
          "burstWindows": [ { "startMs": 5000, "endMs": 25000 } ],
          "songAxis": [
            { "song": "wanderers-minuet", "cutLeadMs": {{cutLeadMs}} },
            { "song": "mages-ballad", "cutLeadMs": 2000 },
            { "song": "armys-paeon", "cutLeadMs": 11000 }
          ],
          "burstHead": [
            { "action": "raging-strikes", "gcdOffset": 0 },
            { "action": "battle-voice", "gcdOffset": 1 },
            { "action": "radiant-finale", "gcdOffset": 1 },
            { "action": "barrage", "gcdOffset": 2 }
          ],
          "apexHold": { "ragingRemainingAtLeastMs": 8000, "ragingCooldownBelowMs": 12000 },
          "burstHeadHold": [ 3560 ],
          "dotPhaseBlacklist": [],
          "parameters": { "songCutWeaveLeadMs": 900, "burstStepSkipGraceMs": 4000 },
          "solver": { "name": "test", "generatedOn": "2026-11-20", "budget": 0, "fitSet": "reference", "selectSet": "reference", "verifySet": "reference" }
        }
        """,
        hash,
        "<synthetic>");

    private sealed class FakeHost : ICombatRoutineHostAbilities
    {
        private readonly CombatTimelineService _store = new();
        private readonly CombatTimelineProvider _provider;
        private readonly FakeServices _services;

        public FakeHost(TimelineSchedule? schedule)
        {
            _provider = new CombatTimelineProvider(_store);
            _store.Set(schedule);
            _services = new FakeServices(_provider);
        }

        public ICombatRoutineHostServices Services => _services;
        public IChatCommandHost Commands => throw new NotSupportedException();
        public IInterPluginHost Ipc => throw new NotSupportedException();
        public IGameChatHost Chat => throw new NotSupportedException();
        public FakeLog Log { get; } = new();
        IGameLogHost ICombatRoutineHostAbilities.Log => Log;
    }

    private sealed class FakeServices(CombatTimelineProvider provider) : ICombatRoutineHostServices
    {
        public T? Get<T>() where T : class =>
            typeof(T) == typeof(ICombatTimeline) ? (T?)(object)provider : null;

        public object? Get(Type serviceType) =>
            serviceType == typeof(ICombatTimeline) ? provider : null;
    }

    private sealed class FakeLog : IGameLogHost
    {
        public List<string> Messages { get; } = [];

        public void Debug(string message) => Messages.Add(message);
        public void Info(string message) => Messages.Add(message);
        public void Warning(string message) => Messages.Add(message);
        public void Error(string message) => Messages.Add(message);
    }

    private static CombatFrame Frame(long nowMs, bool inCombat, long? countdown, long? combatElapsed) => new(
        new CombatFrameHeader(nowMs, 1, 1),
        new PlayerSnapshot(
            1, JobId.Bard, 100, Vector3.Zero, 0, 100, 100, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: inCombat, CurrentTargetObjectId: 2),
        new CurrentTargetSnapshot(2),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        new EncounterSnapshot(
            InCombat: inCombat,
            CombatElapsedMs: combatElapsed,
            CountdownRemainingMs: countdown,
            TerritoryId: 1,
            ContentId: 1,
            DutyState.InProgress,
            WeatherId: 1,
            IsPvp: false,
            IsHighEndDuty: true,
            IsLevelSynced: false,
            SyncedLevel: null)
        {
            InBossBattle = true,
            InMission = true,
        },
        default,
        default,
        default,
        default,
        default);
}
