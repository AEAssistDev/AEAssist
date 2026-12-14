using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 通过真实包加载和宿主调度验证青魔法师（Lv 1–80）无量谱约定、动态 24 格青魔书裁剪、
/// 月之笛爆发/副作用窗口、怒发冲冠快照 DoT、治疗驱散与减伤命令行为。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class BlueMageCombatRunTests
{
    private const ulong Enemy = 10;
    private const ulong FirstAlly = 20;
    private const string PackageFolder = "BlueMageAI";
    private const string RotationKey = "AEAssist.ACR.BlueMageAI::ai.blu";

    private const uint WaterCannonId = 11385;
    private const uint SongOfTormentId = 11386;
    private const uint BristleId = 11393;
    private const uint SharpenedKnifeId = 11400;
    private const uint WhiteWindId = 11406;
    private const uint OffGuardId = 11411;
    private const uint MoonFluteId = 11415;
    private const uint DiamondbackId = 11424;
    private const uint EruptionId = 11427;
    private const uint SonicBoomId = 18308;
    private const uint ExuviationId = 18318;
    private const uint SurpanakhaId = 18323;
    private const uint TripleTridentId = 23264;
    private const uint NightbloomId = 23290;
    private const uint BreathOfMagicId = 34567;
    private const uint MortalFlameId = 34579;
    private const uint SeaShantyId = 34580;
    private const uint BeingMortalId = 34582;
    private const uint AddleId = 7560;
    private const uint LucidId = 7562;

    private const uint BleedingStatus = 1714;
    private const uint WaxingNocturneStatus = 1718;
    private const uint MortalFlameStatus = 3643;
    private const uint BreathOfMagicStatus = 3712;

    [Fact]
    public void BlueMageJobDefinitionDeclaresNoGameGaugeAndProbeHandlesMissingGauge()
    {
        var builtDir = BuiltPackageDirectory();
        var pack = Assert.IsAssignableFrom<IJobDefinition>(JobCatalog.For(JobId.BlueMage));
        Assert.Equal(JobId.BlueMage, pack.Job);
        Assert.Equal(JobGaugeKind.BlueMage, pack.GaugeKind);
        Assert.False(string.IsNullOrWhiteSpace(pack.FactsHash));

        Assert.False(pack.Client.TryReadGauge(new DummyGaugeSource(), out var payload));
        Assert.Equal(default, payload);
        Assert.False(pack.Client.TryReadTimelineField(default, "any", out _));
        Assert.Empty(pack.Client.StatsDebugFields);

        var model = pack.World.CreateGaugeModel();
        Assert.Equal(JobGaugeKind.BlueMage, model.Kind);
        Assert.Equal(default, model.GetPayload());
        model.SetPayload(new JobGaugePayload(JobGaugeKind.Bard, 1, null));
        Assert.Equal(default, model.GetPayload());
        Assert.False(model.TryReadField(SimulatedGaugeFieldId.ActiveSong, out _));

        var sink = new ProbeSink();
        pack.Client.CreateProbeTracker().Observe(new() { Trigger = JobProbeTrigger.Frame, HasGauge = false, Gauge = default }, sink);
        Assert.Empty(sink.Rows);
    }

    [Fact]
    public void MoonFluteBurstAndPrimalOgcdsFireWithWaxingAndPauseDuringWaning()
    {
        var world = CreateBlueMageWorld(80);
        var run = Run(world, 58_000);

        Assert.Contains(run, a => a.ActualId == MoonFluteId);
        Assert.Contains(run, a => a.ActualId == NightbloomId);
        Assert.Contains(run, a => a.ActualId == SeaShantyId);
        Assert.Contains(run, a => a.ActualId == BeingMortalId);
        Assert.True(run.Count(a => a.ActualId == SurpanakhaId) >= 2, "Expected Surpanakha charges to weave during Moon Flute burst.");

        // 狂战士化（15s，于提交后 300ms 落地）结束后进入 15s 副作用锁窗，期间不得有任何技能出手；副作用结束后恢复常规循环。
        var fluteCastAt = run.First(a => a.ActualId == MoonFluteId).SubmittedAtMs;
        var waxingStartAt = fluteCastAt + 300;
        Assert.DoesNotContain(run, a => a.SubmittedAtMs >= waxingStartAt + 15_100 && a.SubmittedAtMs < waxingStartAt + 29_500);
        Assert.Contains(run, a => a.SubmittedAtMs >= waxingStartAt + 29_500 && a.ActualId is SharpenedKnifeId or SonicBoomId or SurpanakhaId);
    }

    [Fact]
    public void MoonFluteWaitsForReachableBurstAndSupportsBothEndsWithoutNightbloom()
    {
        const uint bothEnds = 23287;
        var distant = CreateBlueMageWorld(allowedActionIds: [SonicBoomId, MoonFluteId, NightbloomId, BristleId, SongOfTormentId]);
        distant.SetEntities([Self(), Hostile(Enemy, 18, dummy: true)]);
        var run = Run(distant, 12_000);
        Assert.DoesNotContain(run, a => a.ActualId is MoonFluteId or NightbloomId);
        Assert.Contains(run, a => a.ActualId == SongOfTormentId);

        var close = CreateBlueMageWorld(allowedActionIds: [SonicBoomId, MoonFluteId, bothEnds]);
        var burst = Run(close, 12_000);
        var flute = Assert.Single(burst, a => a.ActualId == MoonFluteId);
        Assert.Contains(burst, a => a.ActualId == bothEnds && a.SubmittedAtMs > flute.SubmittedAtMs);
    }

    [Fact]
    public void BlacklistedTargetNeverGetsNightbloomEvenWhenBothEndsIsMissing()
    {
        var world = CreateBlueMageWorld(allowedActionIds: [SonicBoomId, NightbloomId, SeaShantyId]);
        var timeline = new TimelineSchedule(60_000, [], [new TimelineDotBlacklistEntry((uint)Enemy, "skip")], [], []);
        world.SetSchedule(new FightSchedule(timeline));
        var run = Run(world, 10_000, timeline: new StaticCombatTimeline(timeline));
        Assert.Contains(run, a => a.ActualId == SeaShantyId);
        Assert.DoesNotContain(run, a => a.ActualId == NightbloomId);
    }

    [Fact]
    public void DynamicSpellbookSubsetSkipsUnslottedSpellsWithoutFailures()
    {
        var world = CreateBlueMageWorld(80, allowedActionIds: [SonicBoomId, BristleId, SongOfTormentId, EruptionId, LucidId]);
        var run = Run(world, 15_000);

        Assert.Contains(run, a => a.ActualId == BristleId);
        Assert.Contains(run, a => a.ActualId == SongOfTormentId);
        Assert.Contains(run, a => a.ActualId == EruptionId);
        Assert.Contains(run, a => a.ActualId == SonicBoomId);
        Assert.DoesNotContain(run, a => a.ActualId is MoonFluteId or NightbloomId or BreathOfMagicId or SharpenedKnifeId or SurpanakhaId);
        Assert.True(world.TryGetStatus(BleedingStatus, (uint)Enemy, out _));
    }

    [Fact]
    public void BristleSnapshotsLongDotsOnTarget()
    {
        var world = CreateBlueMageWorld(80, allowedActionIds: [SonicBoomId, BristleId, BreathOfMagicId, MortalFlameId]);
        var run = Run(world, 12_000);

        var firstBristle = run.First(a => a.ActualId == BristleId).SubmittedAtMs;
        var breath = run.First(a => a.ActualId == BreathOfMagicId).SubmittedAtMs;
        Assert.True(firstBristle <= breath, "Expected Bristle before Breath of Magic.");
        Assert.True(world.TryGetStatus(BreathOfMagicStatus, (uint)Enemy, out _));
        Assert.True(world.TryGetStatus(MortalFlameStatus, (uint)Enemy, out _));
    }

    [Fact]
    public void ExuviationCleansesDebuffAndWhiteWindHealsEmergencyParty()
    {
        var injuredA = Ally(FirstAlly, 2, 25, 4);
        var injuredB = Ally(FirstAlly + 1, 3, 28, 5);
        var world = CreateBlueMageWorld(80, allies: [injuredA, injuredB]);
        world.SetStatuses([new StatusSnapshot(world.Player.ObjectId, 999, Enemy, 15_000, 1) { CanDispel = true }]);

        var run = Run(world, 8_000, heal: true, burstEnabled: false);

        Assert.Contains(run, a => a.ActualId == ExuviationId);
        Assert.Contains(run, a => a.ActualId == WhiteWindId);
        Assert.False(world.TryGetStatus(999, (uint)world.Player.ObjectId, out _));
    }

    [Fact]
    public void DisablingFrameworkAoeHoldsOffensiveAoeAndUsesSingleTargetFiller()
    {
        var world = CreateBlueMageWorld(80);
        world.SetEntities([Self(), Hostile(Enemy, 3, dummy: true), Hostile(Enemy + 1, 4, dummy: true), Hostile(Enemy + 2, 5, dummy: true)]);
        world.SetEnemyList([Enemy, Enemy + 1, Enemy + 2]);

        var run = Run(world, 26_000, burstEnabled: false, aoeEnabled: false);

        Assert.DoesNotContain(run, a => a.ActualId is NightbloomId or SurpanakhaId or BreathOfMagicId or SeaShantyId or BeingMortalId);
        Assert.Contains(run, a => a.ActualId is SharpenedKnifeId or SonicBoomId or WaterCannonId);
    }

    [Fact]
    public void TimelineDotBlacklistSkipsDotsAndBurstWindowHoldsMoonFlute()
    {
        var world = CreateBlueMageWorld(80);
        var timeline = new TimelineSchedule(
            35_000,
            [],
            [new TimelineDotBlacklistEntry((uint)Enemy, "blacklisted")],
            [],
            [new TimelineBurstWindow(10_000, 28_000, TimelineBurstMode.Allowed)]);
        world.SetSchedule(new FightSchedule(timeline));

        var run = Run(world, 16_000, timeline: new StaticCombatTimeline(timeline));

        Assert.DoesNotContain(run, a => a.ActualId is BreathOfMagicId or MortalFlameId or SongOfTormentId or NightbloomId);
        var flute = Assert.Single(run, a => a.ActualId == MoonFluteId);
        Assert.True(flute.SubmittedAtMs >= 9_500, $"Expected Moon Flute to wait for 10s allowed burst window, fired at {flute.SubmittedAtMs}ms.");
    }

    [Fact]
    public void MitigationAndStandardCommandsExecuteReadyActions()
    {
        var world = CreateBlueMageWorld(80);
        InRotation(world, mitigate: true, heal: true, (_, combat, rotation) =>
        {
            var entries = rotation.ActionCatalog.Entries.Where(e => e.CanonicalId is AddleId or 18304u or DiamondbackId or ExuviationId or 7559u or 7561u);
            var enemy = Hostile(Enemy, 5).Snapshot;
            var frame = default(CombatFrame) with
            {
                Header = new(1_000, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.BlueMage,
                    IsDead = false,
                    ObjectId = SimulatedPlayer.Default.ObjectId,
                    Level = 80,
                    PositionYalms = Vector3.Zero,
                    HitboxRadiusYalms = 0.5f,
                    InCombat = true,
                    CurrentTargetObjectId = Enemy,
                    CurrentMp = 10_000,
                    MaxMp = 10_000
                },
                CurrentTarget = new CurrentTargetSnapshot(Enemy),
                Entities = new[] { Self().Snapshot, enemy },
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key,
                    Availability = Availability.Available,
                    CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId,
                    IsUnlocked = true,
                    IsUsable = true,
                    IsOffCooldown = true,
                    IsResourceSufficient = true,
                    TargetCompatibility = entry.TargetCompatibility,
                    RangeYalms = 25f
                }).ToArray()
            };

            var request = new MitigationRequest(Enemy, 0, 4_000);
            var mit = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(frame, request, combat.Snapshot.Epoch));
            Assert.Equal("addle", mit.ActionKey.Value);

            var epoch = combat.Snapshot.Epoch;
            var gcd = rotation.ResolverRegistrations.Single(r => r.Lane == ResolverLane.Gcd).Key;
            var gcdFrame = frame with
            {
                AutoMitigationEnabled = true,
                Encounter = default(EncounterSnapshot) with { InCombat = true, DutyState = DutyState.InProgress },
                ExecutionWindow = default(ExecutionWindow) with { CanSubmitGcd = true }
            };
            Assert.NotEqual("gobskin", rotation.Resolve(gcdFrame, gcd, epoch).Intent.ActionKey.Value);
            var stack = new MitigationRequest(0, 0, 4_000) { MarkerKind = DamageMarkerKind.Stack };
            Assert.Null(rotation.ResolveMitigation(frame, stack, epoch));
            var shield = rotation.Resolve(gcdFrame, gcd, epoch);
            Assert.Equal("gobskin", shield.Intent.ActionKey.Value);
            Assert.Equal(ActionKind.Gcd, shield.Intent.Kind);
            Assert.NotEqual("gobskin", rotation.Resolve(gcdFrame with { AutoMitigationEnabled = false }, gcd, epoch).Intent.ActionKey.Value);
            var late = gcdFrame with { Header = new(2_000, 1, 1) };
            Assert.NotEqual("gobskin", rotation.Resolve(late, gcd, epoch).Intent.ActionKey.Value);

            var weave = gcdFrame with { ExecutionWindow = default(ExecutionWindow) with { CanSubmitOgcd = true, GcdRemainingMs = 1_000 } };
            var instant = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(weave, stack, epoch));
            Assert.Equal("swiftcast", instant.ActionKey.Value);
            Assert.NotEqual("gobskin", rotation.Resolve(late, gcd, epoch).Intent.ActionKey.Value);
            var swift = late with { Statuses = new[] { new StatusSnapshot(frame.Player.ObjectId, 167, frame.Player.ObjectId, 9_000, 1) } };
            Assert.Equal("gobskin", rotation.Resolve(swift, gcd, epoch).Intent.ActionKey.Value);

            Assert.All(rotation.NamedCommands, cmd => Assert.NotNull(cmd.Spec));
            Assert.Equal(NamedCommandOutcome.Execute, rotation.InvokeNamedCommand(frame, "mit.party.addle", epoch).Outcome);
            Assert.Equal(NamedCommandOutcome.Execute, rotation.InvokeNamedCommand(frame, "mit.party.gobskin", epoch).Outcome);
            Assert.Equal(NamedCommandOutcome.Execute, rotation.InvokeNamedCommand(frame, "mit.self.diamondback", epoch).Outcome);
            Assert.Equal(NamedCommandOutcome.Execute, rotation.InvokeNamedCommand(frame, "util.cleanse.exuviation", epoch).Outcome);
            Assert.Equal(NamedCommandOutcome.Execute, rotation.InvokeNamedCommand(frame, "util.anti_kb", epoch).Outcome);
            return true;
        });
    }

    private static SimulatedCombatWorld CreateBlueMageWorld(
        byte level = 80,
        uint[]? allowedActionIds = null,
        PartyMemberSnapshot[]? allies = null)
    {
        var builtDir = BuiltPackageDirectory();
        var pack = JobCatalog.For(JobId.BlueMage)
            ?? throw new InvalidOperationException("BlueMage job definition is missing.");

        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.BlueMage, Level = 80, Role = JobRole.MagicDps });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 80, SyncedLevel = level < 80 ? level : null });
        var specs = pack.World.ActionsForLevel(level);
        if (allowedActionIds is not null)
        {
            var set = allowedActionIds.ToHashSet();
            specs = specs.Where(s => set.Contains(s.ActionId)).ToArray();
        }

        world.DeclareRange(specs);
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        var party = allies ?? [];
        world.SetParty(party);
        world.SetEntities([Self(), Hostile(Enemy, 3, dummy: true), .. party.Select(PartyEntity)]);
        return world;
    }

    private static ActionAttempt[] Run(
        SimulatedCombatWorld world,
        int duration,
        bool mitigate = false,
        bool heal = true,
        bool burstEnabled = true,
        bool aoeEnabled = true,
        ICombatTimeline? timeline = null) =>
        InRotation(world, mitigate, heal, (host, combat, _) =>
        {
            combat.IsBurstEnabled = burstEnabled;
            combat.IsAoeEnabled = aoeEnabled;
            combat.IsEnabled = true;
            for (var elapsed = 0; elapsed < duration; elapsed += 100)
            {
                world.Advance(100);
                world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
            }

            Assert.Equal(0u, world.LastFailureActionId);
            Assert.DoesNotContain(combat.Snapshot.Attempts, attempt => attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            return combat.Snapshot.Attempts.Where(a => a.State is ActionAttemptState.Confirmed or ActionAttemptState.Submitted).ToArray();
        }, timeline);

    private static T InRotation<T>(
        SimulatedCombatWorld world,
        bool mitigate,
        bool heal,
        Func<MockDalamudHost, ICombatRoutineService, IRotationCallbackHost, T> run,
        ICombatTimeline? timeline = null)
    {
        var builtDir = BuiltPackageDirectory();
        using var directory = new TemporaryDirectory();
        var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
            if (timeline is not null)
            {
                for (var i = overrides.Count - 1; i >= 0; i--)
                {
                    if (overrides[i].ServiceType == typeof(ICombatTimeline))
                        overrides.RemoveAt(i);
                }

                overrides.AddSingleton(timeline);
            }
        });
        try
        {
            var manager = App.Resolve<RotationManager>();
            InstallBuiltPackage(builtDir, manager.AcrRootDirectory, PackageFolder);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));
            var configuration = App.Resolve<Configuration>();
            configuration.TargetSelector.Enabled = false;
            configuration.CombatRoutine.AutoMitigation = mitigate;
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            host.MockFramework.TriggerFrame();
            var ui = Assert.IsAssignableFrom<IRotationUiSession>(App.Resolve<IRotationUiService>().Current);
            if (!heal)
                Assert.True(ui.SetControl("heal", SettingValue.FromBool(false)));
            ui.PublishFrame();
            host.MockFramework.TriggerFrame();
            return run(host, combat, Assert.IsType<LoadedRotation>(manager.Snapshot.CurrentRotation).Rotation);
        }
        finally
        {
            core.Dispose();
        }
    }

    internal static string BuiltPackageDirectory()
    {
        var dir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        if (!File.Exists(Path.Combine(dir, PackageFolder + ".dll")))
            throw new FileNotFoundException($"Built package '{PackageFolder}' not found in {dir}");
        return dir;
    }

    internal static void InstallBuiltPackage(string sourceRoot, string acrRootDirectory, string folder)
    {
        var destination = Path.Combine(acrRootDirectory, folder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    private static PartyMemberSnapshot Ally(ulong id, byte slot, uint hp, float x) =>
        new(slot, id, JobId.Paladin, 80, hp, 100, 10_000, 10_000, hp == 0)
        { IsTargetable = true, HitboxRadiusYalms = 0.5f, PositionYalms = new Vector3(x, 0, 0), Role = JobRole.Tank };

    private static SimEntity Self() => Entity(SimulatedPlayer.Default.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100);

    private static SimEntity Hostile(ulong id, float x, bool dummy = false) =>
        Entity(id, CombatEntityCategory.Hostile, new Vector3(x, 0, 0), 100_000, dummy);

    private static SimEntity PartyEntity(PartyMemberSnapshot member) =>
        Entity(member.ObjectId, CombatEntityCategory.PartyMember, member.PositionYalms!.Value, member.CurrentHp!.Value);

    private static SimEntity Entity(ulong id, CombatEntityCategory category, Vector3 position, uint hp, bool dummy = false) =>
        new(new(id, (uint)id, category, position, 0.5f, 0, null, false, null, null, true,
            category == CombatEntityCategory.Hostile, hp == 0, true, hp, Math.Max(100, hp),
            10_000, 10_000, null, IsDummy: dummy), $"Actor {id}");

    private sealed class DummyGaugeSource : IJobGaugeSource
    {
        public BardGauge Bard => default;
        public MachinistGauge Machinist => default;
        public WhiteMageGauge WhiteMage => default;
        public WarriorGauge Warrior => default;
        public PaladinGauge Paladin => default;
        public DarkKnightGauge DarkKnight => default;
        public GunbreakerGauge Gunbreaker => default;
        public ScholarGauge Scholar => default;
        public AstrologianGauge Astrologian => default;
        public SageGauge Sage => default;
        public MonkGauge Monk => default;
        public DragoonGauge Dragoon => default;
        public NinjaGauge Ninja => default;
        public SamuraiGauge Samurai => default;
        public ReaperGauge Reaper => default;
        public ViperGauge Viper => default;
        public DancerGauge Dancer => default;
        public BlackMageGauge BlackMage => default;
        public SummonerGauge Summoner => default;
        public RedMageGauge RedMage => default;
        public PictomancerGauge Pictomancer => default;
        public BeastmasterGauge Beastmaster => default;
    }

    private sealed class ProbeSink : IJobProbeSink
    {
        public List<string> Rows { get; } = [];
        public void Append(string channel, string line) => Rows.Add(line);
    }

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }

    private sealed class StaticCombatTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }
}
