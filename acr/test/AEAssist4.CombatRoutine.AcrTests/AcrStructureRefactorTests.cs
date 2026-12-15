using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Machinist;
using AEAssist4.Jobs.Paladin;
using AEAssist4.Jobs.Pictomancer;
using AEAssist4.Jobs.Warrior;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证公共重构原语与跨职业共享契约的行为正确性。</summary>
public sealed class AcrStructureRefactorTests
{
    private const ulong PlayerId = 1;
    private const ulong PrimaryEnemyId = 10;

    private sealed class RecordingNamedSink : INamedValueSink
    {
        private readonly Dictionary<string, SettingValue> _values = new(StringComparer.Ordinal);

        public void SetFact(string name, SettingValue value) => _values[name] = value;

        public bool TryGet(string name, out SettingValue value) => _values.TryGetValue(name, out value);
    }

    private sealed class CountingCombatFrame(CombatFrame inner) : ICombatFrame
    {
        public int EntitiesReads { get; private set; }
        public int StatusesReads { get; private set; }

        public CombatFrameHeader Header => inner.Header;
        public PlayerSnapshot Player => inner.Player;
        public CurrentTargetSnapshot CurrentTarget => inner.CurrentTarget;
        public ReadOnlyMemory<PartyMemberSnapshot> Party => inner.Party;

        public ReadOnlyMemory<EntitySnapshot> Entities
        {
            get
            {
                EntitiesReads++;
                return inner.Entities;
            }
        }

        public ReadOnlyMemory<StatusSnapshot> Statuses
        {
            get
            {
                StatusesReads++;
                return inner.Statuses;
            }
        }

        public JobGaugePayload? JobGauge => inner.JobGauge;
        public ReadOnlyMemory<ActionStateSnapshot> ActionStates => inner.ActionStates;
        public EncounterSnapshot Encounter => inner.Encounter;
        public ExecutionWindow ExecutionWindow => inner.ExecutionWindow;
        public CombatEventBatch Events => inner.Events;
        public ExecutionHistory ExecutionHistory => inner.ExecutionHistory;
        public PriorityRequestHistory PriorityRequestHistory => inner.PriorityRequestHistory;
        public TargetMemorySnapshot TargetMemory => inner.TargetMemory;
        public ActionStateIndex ActionIndex => inner.ActionIndex;
        public StatusIndex StatusIndex => inner.StatusIndex;
        public EntityIndex EntityIndex => inner.EntityIndex;
        public EnemyListSnapshot EnemyList => inner.EnemyList;
        public ReadOnlyMemory<BlockedTarget> BlockedTargets => inner.BlockedTargets;
        public AoeTargetingDecision AoeTargeting => inner.AoeTargeting;
        public bool AutoMitigationEnabled => inner.AutoMitigationEnabled;
        public bool BurstDisabled => inner.BurstDisabled;
        public bool AoeDisabled => inner.AoeDisabled;
        public bool HoldCasts => inner.HoldCasts;
        public bool? IsActionTargetReachable(ActionCatalogKey actionKey, ulong targetObjectId) => true;
    }

    [Fact]
    public void CallbackContextTrySetFactHandlesMissingAndAttachedSink()
    {
        var detached = new ResolverContext(1, default);
        Assert.False(detached.TrySetFact("flag", SettingValue.FromBool(true)));
        Assert.False(((ICallbackContext)detached).TrySetFact("flag", SettingValue.FromBool(true)));
        Assert.Throws<InvalidOperationException>(() => detached.SetFact("flag", SettingValue.FromBool(true)));

        var sink = new RecordingNamedSink();
        var attached = new ResolverContext(1, default, named: sink);
        Assert.True(attached.TrySetFact("flag", SettingValue.FromBool(true)));
        Assert.True(sink.TryGet("flag", out var stored));
        Assert.True(stored.Bool);
    }

    [Fact]
    public void FrameSliceMemoAndFrameMemoCacheWithinFrameAndInvalidateOnIdentityOrKeyChange()
    {
        var entitiesA = new[] { HostileEntity(PrimaryEnemyId, new(0, 0, 4)) with { IsBoss = false, IsDummy = false } };
        var entitiesB = new[] { HostileEntity(PrimaryEnemyId, new(0, 0, 4)) with { IsBoss = false, IsDummy = false } };
        ReadOnlyMemory<EntitySnapshot> sliceA = entitiesA;
        ReadOnlyMemory<EntitySnapshot> sliceB = entitiesB;
        var header = new CombatFrameHeader(1_000, 10, 1);

        var memo = new FrameSliceMemo<EntitySnapshot, int>();
        Assert.False(memo.TryGet(in header, sliceA, 7, 9, out _));
        Assert.Equal(42, memo.Store(in header, sliceA, 42, 7, 9));

        Assert.True(memo.TryGet(in header, sliceA, 7, 9, out var hit));
        Assert.Equal(42, hit);

        Assert.False(memo.TryGet(header with { SampledAtMs = 1_010 }, sliceA, 7, 9, out _));
        Assert.False(memo.TryGet(header with { RuntimeSessionId = 11 }, sliceA, 7, 9, out _));
        Assert.False(memo.TryGet(header with { SamplerGeneration = 2 }, sliceA, 7, 9, out _));
        Assert.False(memo.TryGet(in header, sliceB, 7, 9, out _));
        Assert.False(memo.TryGet(in header, sliceA, 8, 9, out _));
        Assert.False(memo.TryGet(in header, sliceA, 7, 10, out _));

        memo.Reset();
        Assert.False(memo.TryGet(in header, sliceA, 7, 9, out _));

        var statuses = new[] { new StatusSnapshot(PlayerId, 141, 20, 14_000, 1) };
        var baseFrame = BaseFrame() with
        {
            Header = header,
            Encounter = BaseEncounter() with { IsDungeon = true, InBossBattle = false },
            Entities = sliceA,
            Statuses = statuses,
            Party = new[] { new PartyMemberSnapshot(2, 20, JobId.Dragoon, 100, 100, 100, 10_000, 10_000, false) },
        };
        var counter = new CountingCombatFrame(baseFrame);

        var packMemo = new FrameSliceMemo<EntitySnapshot, DungeonPackMetrics>();
        var pack1 = FrameMemo.GetDungeonPack(ref packMemo, counter, in entitiesA[0]);
        var afterMiss = counter.EntitiesReads;
        var pack2 = FrameMemo.GetDungeonPack(ref packMemo, counter, in entitiesA[0]);
        Assert.Equal(pack1, pack2);
        Assert.Equal(afterMiss + 1, counter.EntitiesReads);

        var damagedTarget = entitiesA[0] with { CurrentHp = 500_000 };
        _ = FrameMemo.GetDungeonPack(ref packMemo, counter, in damagedTarget);
        Assert.Equal(afterMiss + 1 + afterMiss, counter.EntitiesReads);

        var raidMemo = new FrameSliceMemo<StatusSnapshot, long>();
        Assert.Equal(14_000, FrameMemo.GetRaidBuffRemainingMs(ref raidMemo, counter, null));
        var afterRaidMiss = counter.StatusesReads;
        Assert.Equal(14_000, FrameMemo.GetRaidBuffRemainingMs(ref raidMemo, counter, null));
        Assert.Equal(afterRaidMiss + 1, counter.StatusesReads);

        var nextFrame = new CountingCombatFrame(baseFrame with { Header = header with { SampledAtMs = 1_100 } });
        Assert.Equal(14_000, FrameMemo.GetRaidBuffRemainingMs(ref raidMemo, nextFrame, null));
        Assert.Equal(afterRaidMiss, nextFrame.StatusesReads);
    }

    [Fact]
    public void PartyBurstWindowCoversWarriorTailSamuraiPhaseAndNullBossMonkExclusionAndViperLead()
    {
        var boss = HostileEntity(PrimaryEnemyId, new(0, 0, 5)) with { IsBoss = true, IsDummy = false };
        var partyWithBuffer = new[]
        {
            new PartyMemberSnapshot(2, 20, JobId.Bard, 100, 100, 100, 10_000, 10_000, false),
        };

        // 战士 OnTimeBurstTailLimitMs = 36_000 尾部截断。
        var warriorOptions = new PartyBurstOptions(
            ExpectedBuffStartMs: 9_000,
            CarryHorizonMs: 24_000,
            TimelineSettledStartMs: 5_000,
            MinSettledWindowMs: 15_000,
            OnTimeBurstTailLimitMs: 36_000);
        var schedule = new TimelineSchedule(
            180_000,
            [],
            [],
            [],
            [
                new TimelineBurstWindow(0, 30_000, TimelineBurstMode.Allowed),
                new TimelineBurstWindow(120_000, 145_000, TimelineBurstMode.Allowed),
            ]);
        var timeline = new AcrTimelineView();
        timeline.SetSchedule(schedule);

        var warBeforeCutoff = BaseFrame() with
        {
            Encounter = BaseEncounter() with { CombatElapsedMs = 10_000 },
            Party = partyWithBuffer,
        };
        var warActive = PartyBurstWindow.Read(warBeforeCutoff, boss, timeline, 10_000, inOwnBurst: true, in warriorOptions);
        Assert.Equal(15_000, warActive.RemainingMs);
        Assert.Null(warActive.ExpectedInMs);

        var warTailCutoff = warBeforeCutoff with
        {
            Encounter = BaseEncounter() with { CombatElapsedMs = 26_000 },
        };
        var warAfterCutoff = PartyBurstWindow.Read(warTailCutoff, boss, timeline, 26_000, inOwnBurst: true, in warriorOptions);
        Assert.Equal(0, warAfterCutoff.RemainingMs);
        Assert.Null(warAfterCutoff.ExpectedInMs);

        // 武士 AfterFirstMinuteExpectedStartMs = 5_000 与 AllowNullBossInHighEndDuty。
        var samuraiOptions = new PartyBurstOptions(
            ExpectedBuffStartMs: 9_000,
            AfterFirstMinuteExpectedStartMs: 5_000,
            AllowNullBossInHighEndDuty: true,
            CarryHorizonMs: 15_000);
        var samFirstMinute = BaseFrame() with
        {
            Encounter = BaseEncounter() with { CombatElapsedMs = 7_000, IsHighEndDuty = true },
            Party = partyWithBuffer,
        };
        var samFirst = PartyBurstWindow.Read(samFirstMinute, boss, null, 7_000, inOwnBurst: true, in samuraiOptions);
        Assert.Equal(0, samFirst.RemainingMs);
        Assert.Equal(2_000, samFirst.ExpectedInMs);

        var samTwoMinute = samFirstMinute with
        {
            Encounter = BaseEncounter() with { CombatElapsedMs = 127_000, IsHighEndDuty = true },
        };
        var nullBoss = boss with { IsBoss = null };
        var samSecond = PartyBurstWindow.Read(samTwoMinute, nullBoss, null, 127_000, inOwnBurst: true, in samuraiOptions);
        Assert.Equal(18_000, samSecond.RemainingMs);
        Assert.Null(samSecond.ExpectedInMs);

        var disallowNullBoss = samuraiOptions with { AllowNullBossInHighEndDuty = false };
        Assert.Equal(default, PartyBurstWindow.Read(samTwoMinute, nullBoss, null, 127_000, inOwnBurst: true, in disallowNullBoss));

        // 武僧 ExcludePlayerSource = true 忽略自身施放的团辅状态。
        var monkOptions = new PartyBurstOptions(
            ExpectedBuffStartMs: 5_000,
            ExcludePlayerSource: true,
            CarryHorizonMs: 15_000);
        var ownBuffFrame = BaseFrame() with
        {
            Encounter = BaseEncounter() with { CombatElapsedMs = 3_000 },
            Party = partyWithBuffer,
            Statuses = new[] { new StatusSnapshot(PlayerId, 1185, PlayerId, 15_000, 1) },
        };
        var monkWindow = PartyBurstWindow.Read(ownBuffFrame, boss, null, 3_000, inOwnBurst: false, in monkOptions);
        Assert.Equal(0, monkWindow.RemainingMs);
        Assert.Equal(2_000, monkWindow.ExpectedInMs);

        var teammateBuffFrame = ownBuffFrame with
        {
            Statuses = new[] { new StatusSnapshot(PlayerId, 786, 20, 12_000, 1) },
        };
        var monkTeammate = PartyBurstWindow.Read(teammateBuffFrame, boss, null, 3_000, inOwnBurst: false, in monkOptions);
        Assert.Equal(12_000, monkTeammate.RemainingMs);

        // 蝰蛇剑士 leadMs 推算与 ExpectedWithin。
        var viperOptions = new PartyBurstOptions(
            ExpectedBuffStartMs: 5_000,
            CarryHorizonMs: 35_000,
            MinSettledWindowMs: 15_000,
            RequireOwnBurstForPhaseFallback: false);
        var viperFrame = BaseFrame() with
        {
            Encounter = BaseEncounter() with { CombatElapsedMs = 1_000 },
            Party = partyWithBuffer,
        };
        var viperLead = PartyBurstWindow.Read(viperFrame, boss, null, 1_000, inOwnBurst: false, in viperOptions, leadMs: 1_500);
        Assert.Equal(0, viperLead.RemainingMs);
        Assert.Equal(2_500, viperLead.ExpectedInMs);
        Assert.True(viperLead.ExpectedWithin(2_500));
        Assert.False(viperLead.ExpectedWithin(2_499));
    }

    [Fact]
    public void TankDungeonEnmityHandlesPullProvokeDebounceAndPaladinPassageHold()
    {
        var warSpec = new TankEnmitySpec(
            JobId.Warrior,
            1,
            100,
            "auto-pull",
            WarriorActions.HeavySwing,
            WarriorActions.Tomahawk,
            WarriorJobFacts.TomahawkLevel,
            WarriorActions.Overpower,
            WarriorActions.Tempest,
            WarriorActions.Provoke,
            WarriorJobFacts.MeleeRange,
            WarriorJobFacts.RangedReach,
            WarriorJobFacts.ProvokeRange,
            WarriorJobFacts.CircleRadius,
            static (entry, id) => WarriorActions.Accepts(in entry, id));

        var settings = new Dictionary<string, SettingValue>(StringComparer.Ordinal)
        {
            ["auto-pull"] = SettingValue.FromBool(true),
        };
        var context = new ResolverContext(1, default, settings);

        var farUntapped = HostileEntity(20, new(0, 0, 12)) with { IsBoss = false, IsDummy = false, InCombat = false };
        var pullFrame = BaseFrame() with
        {
            Header = new(5_000, 1, 1),
            Player = BasePlayer(JobId.Warrior, 100),
            Encounter = BaseEncounter() with { IsDungeon = true, IsDutyStarted = true, InBossBattle = false, IsHighEndDuty = false },
            ExecutionWindow = OpenWindow(),
            Entities = new[] { farUntapped },
            CurrentTarget = new(farUntapped.ObjectId),
            ActionStates = new[]
            {
                ReadyState(WarriorActions.Overpower, WarriorActions.Overpower.CanonicalId),
                ReadyState(WarriorActions.Tomahawk, WarriorActions.Tomahawk.CanonicalId),
                ReadyState(WarriorActions.HeavySwing, WarriorActions.HeavySwing.CanonicalId),
                ReadyState(WarriorActions.Provoke, WarriorActions.Provoke.CanonicalId),
            },
        };
        var pullCounter = new CountingCombatFrame(pullFrame);
        var pullResult = TankDungeonEnmity.Pull(pullCounter, context, in warSpec);
        Assert.Equal(ResolverOutcome.Execute, pullResult.Outcome);
        Assert.Equal(WarriorActions.Tomahawk.Key, pullResult.Intent.ActionKey);

        // 挑衅 650ms 防抖：近期刚交过飞斧或扇形/圆形 AoE 时跳过，超过 650ms 后正常补挑衅。
        var looseTrash = HostileEntity(21, new(0, 0, 4)) with { IsBoss = false, IsDummy = false, InCombat = true };
        var enemyList = new EnemyListSnapshot(Availability.Available, new[] { new EnemyListEntry(looseTrash.ObjectId, 100) { HasTopEnmity = false } });
        var recentThrowFrame = pullFrame with
        {
            Entities = new[] { looseTrash },
            EnemyList = enemyList,
            ExecutionHistory = new ExecutionHistory(new[]
            {
                new ExecutionHistoryEntry(1, new(1, 1), null, WarriorActions.Tomahawk.Key, WarriorActions.Tomahawk.CanonicalId,
                    PlayerId, looseTrash.ObjectId, null, 4_500, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.ActionEffect),
            }),
        };
        Assert.Equal(ResolverOutcome.NoDecision,
            TankDungeonEnmity.Ogcd(new CountingCombatFrame(recentThrowFrame), context, in warSpec).Outcome);

        var recentAreaFrame = recentThrowFrame with
        {
            ExecutionHistory = new ExecutionHistory(new[]
            {
                new ExecutionHistoryEntry(2, new(1, 1), null, WarriorActions.Overpower.Key, WarriorActions.Overpower.CanonicalId,
                    PlayerId, PlayerId, null, 4_500, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.ActionEffect),
            }),
        };
        Assert.Equal(ResolverOutcome.NoDecision,
            TankDungeonEnmity.Ogcd(new CountingCombatFrame(recentAreaFrame), context, in warSpec).Outcome);

        var expiredDebounceFrame = recentThrowFrame with { Header = new(5_200, 1, 1) };
        var provokeResult = TankDungeonEnmity.Ogcd(new CountingCombatFrame(expiredDebounceFrame), context, in warSpec);
        Assert.Equal(ResolverOutcome.Execute, provokeResult.Outcome);
        Assert.Equal(WarriorActions.Provoke.Key, provokeResult.Intent.ActionKey);
        Assert.Equal(ActionTarget.ForObjectId(looseTrash.ObjectId), provokeResult.Intent.Target);

        // 骑士武装戍卫引导锁在 Pull/Gcd/Ogcd/IdleOgcd 全 lane 保持 StopLane。
        var pldSpec = new TankEnmitySpec(
            JobId.Paladin,
            1,
            100,
            "auto-pull",
            PaladinActions.FastBlade,
            PaladinActions.ShieldLob,
            PaladinJobFacts.ShieldLobLevel,
            PaladinActions.TotalEclipse,
            PaladinActions.Prominence,
            PaladinActions.Provoke,
            PaladinJobFacts.MeleeRange,
            PaladinJobFacts.RangedReach,
            PaladinJobFacts.ProvokeRange,
            PaladinJobFacts.CircleRadius,
            static (entry, id) => PaladinActions.Accepts(in entry, id),
            ChannelGuardStatusId: PaladinJobFacts.PassageOfArmsStatus);
        var passageFrame = new CountingCombatFrame(expiredDebounceFrame with
        {
            Player = BasePlayer(JobId.Paladin, 100),
            ExecutionWindow = OpenWindow() with { CanSubmitOgcd = false },
            Statuses = new[] { new StatusSnapshot(PlayerId, PaladinJobFacts.PassageOfArmsStatus, PlayerId, 12_000, 1) },
        });
        Assert.Equal(ResolverOutcome.StopLane, TankDungeonEnmity.Pull(passageFrame, context, in pldSpec).Outcome);
        Assert.Equal(ResolverOutcome.StopLane, TankDungeonEnmity.Gcd(passageFrame, context, in pldSpec).Outcome);
        Assert.Equal(ResolverOutcome.StopLane, TankDungeonEnmity.Ogcd(passageFrame, context, in pldSpec).Outcome);
        Assert.Equal(ResolverOutcome.StopLane, TankDungeonEnmity.IdleOgcd(passageFrame, context, in pldSpec).Outcome);
    }

    [Fact]
    public void HealerPartySnapshotFiltersLivingDeadPrioritizesWalkingDeadAndFindsBestCenter()
    {
        var snapshot = new HealerPartySnapshot(30f);

        var livingDeadFrame = BaseFrame() with
        {
            Player = BasePlayer(JobId.WhiteMage, 100) with { Role = JobRole.Healer, CurrentHp = 90_000, MaxHp = 100_000 },
            Party = new[]
            {
                Ally(20, JobId.DarkKnight, JobRole.Tank, 10_000, 100_000, new(2, 0, 0)),
                Ally(21, JobId.Warrior, JobRole.Tank, 40_000, 100_000, new(10, 0, 0)),
                Ally(22, JobId.Dragoon, JobRole.MeleeDps, 30_000, 100_000, new(11, 0, 0)),
                Ally(23, JobId.Bard, JobRole.RangedDps, 50_000, 100_000, new(12, 0, 0)),
            },
            Statuses = new[]
            {
                new StatusSnapshot(20, HealerStatusQuery.DarkKnightLivingDeadStatus, 20, 6_000, 1),
            },
        };
        snapshot.Refresh(livingDeadFrame);

        Assert.Equal(20ul, snapshot.Lowest?.Id);
        Assert.Equal(22ul, snapshot.LowestWithoutLivingDead?.Id);
        Assert.Equal(22ul, snapshot.LowestExcludingOnlyLivingDead?.Id);
        Assert.Equal(21ul, snapshot.LowestTank?.Id);
        Assert.Null(snapshot.WalkingDead);

        // 存在 2 名死而不僵时优先剩余时间更短者；BestCenter 选覆盖最多伤员的中心队员。
        var walkingDeadFrame = livingDeadFrame with
        {
            Header = new(2_000, 1, 1),
            Statuses = new[]
            {
                new StatusSnapshot(20, HealerStatusQuery.DarkKnightWalkingDeadStatus, 20, 5_000, 1),
                new StatusSnapshot(21, HealerStatusQuery.DarkKnightWalkingDeadStatus, 21, 2_000, 1),
            },
        };
        snapshot.Refresh(walkingDeadFrame);

        Assert.Equal(21ul, snapshot.WalkingDead?.Id);
        Assert.Equal(20ul, snapshot.LowestExcludingOnlyLivingDead?.Id);
        Assert.Equal(22ul, snapshot.LowestWithoutLivingDead?.Id);
        Assert.Equal(20ul, snapshot.LowestTank?.Id);

        var center = snapshot.BestCenter(radius: 3f, hp: 60, minimumHits: 3);
        Assert.NotNull(center);
        Assert.InRange(center.Value.Id, 21ul, 23ul);
        Assert.Null(snapshot.BestCenter(radius: 3f, hp: 60, minimumHits: 4));
    }

    [Fact]
    public void AcrDebugMonitorDeduplicatesObserveRespectsPauseAndResets()
    {
        var monitor = new AcrDebugMonitor<int>(traceCapacity: 4);
        var frame1 = BaseFrame() with { Header = new(1_000, 1, 1) };
        var frame2 = BaseFrame() with { Header = new(1_100, 1, 1) };
        var calls = 0;

        monitor.Observe(frame1, _ => ++calls);
        monitor.Observe(frame1, _ => ++calls);
        Assert.Equal(1, calls);
        Assert.Equal(1, monitor.Metrics);

        monitor.Observe(frame2, _ => ++calls);
        Assert.Equal(2, calls);
        Assert.Equal(2, monitor.Metrics);

        var exec = ResolverResult.Execute(IntentBuild.Gcd(MachinistActions.Split.Key).Intent);
        monitor.Record(1_000, ResolverLane.Gcd, "rule-1", in exec);
        monitor.Record(1_050, ResolverLane.Ogcd, "rule-ignore", ResolverResult.NoDecision);
        monitor.TraceCapturePaused = true;
        monitor.Record(1_100, ResolverLane.Gcd, "rule-paused", in exec);
        monitor.TraceCapturePaused = false;

        Assert.Equal(1, monitor.Trace.Count);
        Assert.True(monitor.Trace.TryGetLatest(out var latest));
        Assert.Equal("rule-1", latest.RuleId);

        monitor.Reset();
        Assert.Equal(0, monitor.Metrics);
        Assert.Equal(0, monitor.Trace.Count);

        monitor.Observe(frame2, _ => ++calls);
        Assert.Equal(3, calls);
    }

    [Fact]
    public void MachinistActionsCatalogAndAcceptsMatchJobFacts()
    {
        Assert.Equal(23, MachinistActions.Catalog.Entries.Count);
        Assert.True(MachinistActions.Catalog.TryGetEntry(MachinistActions.Drill.Key, out var drill));
        Assert.Equal(MachinistJobFacts.Drill, drill.CanonicalId);

        Assert.True(MachinistActions.Accepts(MachinistActions.Split, MachinistJobFacts.SplitShot));
        Assert.True(MachinistActions.Accepts(MachinistActions.Split, MachinistJobFacts.HeatedSplitShot));
        Assert.True(MachinistActions.Accepts(MachinistActions.Anchor, MachinistJobFacts.AirAnchor));
        Assert.True(MachinistActions.Accepts(MachinistActions.HeatShot, MachinistJobFacts.BlazingShot));
        Assert.True(MachinistActions.Accepts(MachinistActions.Spread, MachinistJobFacts.Scattergun));
        Assert.True(MachinistActions.Accepts(MachinistActions.Robot, MachinistJobFacts.AutomatonQueen));
        Assert.True(MachinistActions.Accepts(MachinistActions.Gauss, MachinistJobFacts.DoubleCheck));
        Assert.True(MachinistActions.Accepts(MachinistActions.Ricochet, MachinistJobFacts.Checkmate));
        Assert.False(MachinistActions.Accepts(MachinistActions.Split, MachinistJobFacts.HeatedSlugShot));
        Assert.False(MachinistActions.Accepts(MachinistActions.Robot, MachinistJobFacts.Wildfire));
    }

    [Fact]
    public void PictomancerOpenerPaintsCreatureAndWeaponMotifsDuringCountdownWhenAoeDisabled()
    {
        var assemblyPath = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", "PictomancerAI", "PictomancerAI.dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes()
            .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var frozen = package.CreateRotation(info.RotationId).Freeze();

        var opener = Assert.Single(frozen.Plans);
        var settings = new Dictionary<string, SettingValue>(StringComparer.Ordinal)
        {
            ["auto-paint"] = SettingValue.FromBool(true),
            ["countdown-pull"] = SettingValue.FromBool(true),
        };

        var creatureFrame = BuildPictomancerCountdownFrame(
            frozen.ActionCatalog,
            new PictomancerGauge(0, 0, PictomancerCanvasFlags.None, PictomancerCreatureFlags.None),
            aoeDisabled: true);
        var creatureStep = opener.Callback!(
            creatureFrame,
            new PlanContext(1, default, new ActivationId(1), "paint-creature", PlanPreviousOutcome.None, 0, settings));
        Assert.Equal(PlanStepOutcome.Execute, creatureStep.Outcome);
        Assert.Equal(PictomancerActions.PomMotif.Key, creatureStep.Intent.ActionKey);

        var weaponFrame = BuildPictomancerCountdownFrame(
            frozen.ActionCatalog,
            new PictomancerGauge(0, 0, PictomancerCanvasFlags.Pom, PictomancerCreatureFlags.None),
            aoeDisabled: true);
        var weaponStep = opener.Callback!(
            weaponFrame,
            new PlanContext(1, default, new ActivationId(1), "paint-weapon", PlanPreviousOutcome.Confirmed, 0, settings));
        Assert.Equal(PlanStepOutcome.Execute, weaponStep.Outcome);
        Assert.Equal(PictomancerActions.HammerMotif.Key, weaponStep.Intent.ActionKey);
    }

    [Theory]
    [InlineData("BardAI")]
    [InlineData("MachinistAI")]
    [InlineData("PictomancerAI")]
    [InlineData("WhiteMageAI")]
    [InlineData("WarriorAI")]
    [InlineData("PaladinAI")]
    [InlineData("DarkKnightAI")]
    [InlineData("GunbreakerAI")]
    [InlineData("ScholarAI")]
    [InlineData("AstrologianAI")]
    [InlineData("SageAI")]
    [InlineData("DancerAI")]
    [InlineData("BlackMageAI")]
    [InlineData("SummonerAI")]
    [InlineData("RedMageAI")]
    [InlineData("MonkAI")]
    [InlineData("DragoonAI")]
    [InlineData("NinjaAI")]
    [InlineData("SamuraiAI")]
    [InlineData("ReaperAI")]
    [InlineData("ViperAI")]
    [InlineData("BlueMageAI")]
    [InlineData("BeastmasterAI")]
    public void AllTwentyThreeProductionAcrsConformToContextRulesAndDebugPanelParadigm(string folder)
    {
        var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder);
        var assemblyPath = Path.Combine(packageDir, folder + ".dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var alc = new CollectibleAcrLoadContext(packageDir);
        FrozenRotation? frozen = null;
        try
        {
            var assembly = alc.LoadEntry(assemblyPath);
            var types = assembly.GetTypes();
            var isBard = string.Equals(folder, "BardAI", StringComparison.Ordinal);

            Assert.Contains(types, t =>
                t.IsByRefLike
                && t.Name.EndsWith("Context", StringComparison.Ordinal)
                && (isBard || !t.IsPublic));
            Assert.Contains(types, t =>
                t.IsClass && t.IsAbstract && t.IsSealed
                && t.Name.EndsWith("GcdRules", StringComparison.Ordinal)
                && (isBard || !t.IsPublic));
            Assert.Contains(types, t =>
                t.IsClass && t.IsAbstract && t.IsSealed
                && t.Name.EndsWith("OgcdRules", StringComparison.Ordinal)
                && (isBard || !t.IsPublic));

            var packageType = types.Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
            var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
            var info = Assert.Single(package.GetRotations());
            frozen = package.CreateRotation(info.RotationId).Freeze();

            Assert.Contains(frozen.StandalonePanels, p => p is PriorityDebugPanelBase);
        }
        finally
        {
            frozen?.ClearDelegates();
            alc.Unload();
        }
    }

    [Theory]
    [InlineData("WarriorAI", JobId.Warrior, JobRole.Tank, "war.")]
    [InlineData("WhiteMageAI", JobId.WhiteMage, JobRole.Healer, "whm.")]
    [InlineData("MonkAI", JobId.Monk, JobRole.MeleeDps, "mnk.")]
    [InlineData("BlackMageAI", JobId.BlackMage, JobRole.MagicDps, "blm.")]
    [InlineData("MachinistAI", JobId.Machinist, JobRole.RangedDps, "mch.")]
    public void RepresentativeConvertedAcrsRecordFineGrainedDottedRuleTraceIds(
        string folder,
        JobId job,
        JobRole role,
        string expectedPrefix)
    {
        var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder);
        var assemblyPath = Path.Combine(packageDir, folder + ".dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var populateMethod = typeof(PriorityDebugPanelBase).GetMethod(
            "PopulateSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(IAcrPanelContext), typeof(PriorityDebugSnapshot)],
            modifiers: null);
        Assert.NotNull(populateMethod);

        var alc = new CollectibleAcrLoadContext(packageDir);
        FrozenRotation? frozen = null;
        try
        {
            var assembly = alc.LoadEntry(assemblyPath);
            var packageType = assembly.GetTypes()
                .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
            var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
            var info = Assert.Single(package.GetRotations());
            frozen = package.CreateRotation(info.RotationId).Freeze();

            var settings = BuildDefaultSettings(frozen.Ui);
            var frame = BuildReadyCombatFrame(job, role, frozen.ActionCatalog);

            frozen.Enter?.Invoke(new LifecycleContext(1, default, settings));
            frozen.Update?.Invoke(frame, new LifecycleContext(1, default, settings));

            var resolverCtx = new ResolverContext(1, default, settings);
            var executedGcd = false;
            foreach (var reg in frozen.Resolvers)
            {
                if (reg.Lane is not (ResolverLane.Gcd or ResolverLane.Ogcd))
                    continue;

                var result = frozen.ResolverHandlers[reg.Key](frame, resolverCtx);
                if (reg.Lane == ResolverLane.Gcd && result.Outcome == ResolverOutcome.Execute)
                    executedGcd = true;
            }

            Assert.True(executedGcd, $"Expected at least one GCD execution in 1-frame smoke for {folder}.");

            var panel = Assert.IsAssignableFrom<PriorityDebugPanelBase>(
                Assert.Single(frozen.StandalonePanels, p => p is PriorityDebugPanelBase));
            var snapshot = new PriorityDebugSnapshot(24);
            populateMethod.Invoke(panel, [new EchoPanelContext(), snapshot]);

            Assert.True(snapshot.TraceCount >= 1, $"Expected recorded trace entries for {folder}.");
            Assert.Contains(snapshot.Traces.ToArray(), e =>
                e.Lane == ResolverLane.Gcd
                && e.RuleId.StartsWith(expectedPrefix, StringComparison.Ordinal)
                && e.RuleId.Contains(".gcd.", StringComparison.Ordinal));

            foreach (ref readonly var entry in snapshot.Traces)
            {
                Assert.StartsWith(expectedPrefix, entry.RuleId, StringComparison.Ordinal);
                Assert.True(
                    entry.RuleId.Contains(".gcd.", StringComparison.Ordinal)
                    || entry.RuleId.Contains(".ogcd.", StringComparison.Ordinal),
                    $"Expected fine-grained dotted rule ID in {folder}, got '{entry.RuleId}'.");
            }
        }
        finally
        {
            frozen?.ClearDelegates();
            alc.Unload();
        }
    }

    private static CombatFrame BuildPictomancerCountdownFrame(ActionCatalog catalog, PictomancerGauge gauge, bool aoeDisabled)
    {
        var actions = new ActionStateSnapshot[catalog.Entries.Count];
        for (var i = 0; i < catalog.Entries.Count; i++)
            actions[i] = ReadyState(catalog.Entries[i], catalog.Entries[i].CanonicalId);

        return BaseFrame() with
        {
            Player = BasePlayer(JobId.Pictomancer, 100) with { Role = JobRole.MagicDps, InCombat = false },
            Encounter = BaseEncounter() with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = 15_000 },
            JobGauge = new JobGaugePayload(JobGaugeKind.Pictomancer, 1, null) { Pictomancer = gauge },
            ActionStates = actions,
            ExecutionWindow = OpenWindow(),
            AoeDisabled = aoeDisabled,
        };
    }

    private static PartyMemberSnapshot Ally(ulong id, JobId job, JobRole role, uint hp, uint maxHp, Vector3 position) =>
        new(1, id, job, 100, hp, maxHp, 10_000, 10_000, false)
        {
            Role = role,
            PositionYalms = position,
            HitboxRadiusYalms = 0.5f,
            IsTargetable = true,
        };

    private static CombatFrame BaseFrame() => new(
        new CombatFrameHeader(1_000, 1, 1),
        BasePlayer(JobId.Machinist, 100),
        new CurrentTargetSnapshot(null),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        BaseEncounter(),
        default,
        default,
        default,
        default,
        default);

    private static PlayerSnapshot BasePlayer(JobId job, byte level) => new(
        PlayerId, job, level, Vector3.Zero, 0, 100_000, 100_000, 10_000, 10_000,
        IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
        IsDead: false, InCombat: true, CurrentTargetObjectId: null)
    {
        HitboxRadiusYalms = 0.5f,
    };

    private static EncounterSnapshot BaseEncounter() => new(
        InCombat: true,
        CombatElapsedMs: 10_000,
        CountdownRemainingMs: null,
        TerritoryId: 1,
        ContentId: 1,
        DutyState.InProgress,
        WeatherId: 1,
        IsPvp: false,
        IsHighEndDuty: true,
        IsLevelSynced: false,
        SyncedLevel: null);

    private static EntitySnapshot HostileEntity(ulong objectId, Vector3 position) => new(
        objectId, 1, CombatEntityCategory.Hostile, position, 1f, 0,
        null, false, null, null,
        IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
        CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: PlayerId);

    private static ExecutionWindow OpenWindow() => new(
        GcdCycle: 1, GcdDurationMs: 2_500, GcdRemainingMs: 0, GcdQueueOpenMs: 500,
        AnimationLockRemainingMs: 0, EstimatedLatencyMs: 0, SafetyMarginMs: 0,
        WeaveLockBudgetMs: 600, WeavesThatFit: 2, AllowedWeaves: 2,
        ConfirmedWeaveCount: 0, SubmittedWeaveReservations: 0, SubmittedReservations: 0,
        RemainingWeaveCapacity: 2, CanSubmitGcd: true, OgcdQueueOpen: true,
        CanSubmitOgcd: true, SecondHalfOpen: false, ClosedForCycle: false);

    private static ActionStateSnapshot ReadyState(ActionCatalogEntry entry, uint resolvedId) => new(
        entry.Key, Availability.Available, entry.CanonicalId, resolvedId, true, true,
        2_500, 0, 1, 1, 0, 0, 600, 0, 25, entry.TargetCompatibility,
        IsOffCooldown: true, IsResourceSufficient: true);

    private static Dictionary<string, SettingValue> BuildDefaultSettings(RotationUi? ui)
    {
        var values = new Dictionary<string, SettingValue>(StringComparer.Ordinal);
        if (ui is null)
            return values;

        foreach (var ctrl in ui.Controls.Concat(ui.Settings))
        {
            if (ctrl.Kind != UiControlKind.Button)
                values[ctrl.Key] = ctrl.DefaultValue;
        }

        return values;
    }

    private static CombatFrame BuildReadyCombatFrame(JobId job, JobRole role, ActionCatalog catalog)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = BasePlayer(job, 100) with
        {
            Role = role,
            CurrentTargetObjectId = PrimaryEnemyId,
        };
        harness.CurrentTarget = new CurrentTargetSnapshot(PrimaryEnemyId);
        harness.Encounter = BaseEncounter() with { CombatElapsedMs = 5_000, IsHighEndDuty = true, IsDungeon = false };
        harness.Entities.Clear();
        harness.Entities.Add(HostileEntity(PrimaryEnemyId, new(0, 0, 2)) with { IsBoss = true, IsDummy = false });
        harness.Party.Clear();
        harness.Party.Add(Ally(PlayerId, job, role, 100_000, 100_000, Vector3.Zero));
        harness.Party.Add(Ally(2, JobId.Warrior, JobRole.Tank, 100_000, 100_000, new(2, 0, 0)));
        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));
        if (JobCatalog.For(job) is { } jobDef)
            captured = captured with { JobGauge = jobDef.World.CreateGaugeModel().GetPayload() };

        return captured with { ExecutionWindow = OpenWindow() };
    }

    /// <summary>回显文本键的最小面板上下文（供测试直接驱动调试面板快照生成）。</summary>
    private sealed class EchoPanelContext : IAcrPanelContext
    {
        public bool IsPoppedOut => false;
        public string Resolve(string textId) => textId;
        public string Resolve(string textId, params object?[] args) => string.Format(textId, args);
    }

    /// <summary>可回收的 ACR 程序集加载上下文，确保每个测试包独立加载并在结束时卸载。</summary>
    private sealed class CollectibleAcrLoadContext(string packageDir) : AssemblyLoadContext(isCollectible: true)
    {
        private static readonly Assembly[] SharedAssemblies =
        [
            typeof(IRoutinePackage).Assembly,
            typeof(JobId).Assembly,
            typeof(PriorityDebugPanelBase).Assembly,
        ];

        public Assembly LoadEntry(string assemblyPath)
        {
            using var stream = File.OpenRead(assemblyPath);
            return LoadFromStream(stream);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            foreach (var shared in SharedAssemblies)
            {
                if (string.Equals(shared.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
                    return shared;
            }

            foreach (var loaded in Default.Assemblies)
            {
                if (string.Equals(loaded.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
                    return loaded;
            }

            if (assemblyName.Name is { Length: > 0 } name)
            {
                var candidate = Path.Combine(packageDir, name + ".dll");
                if (File.Exists(candidate))
                {
                    using var stream = File.OpenRead(candidate);
                    return LoadFromStream(stream);
                }
            }

            return null;
        }
    }
}
