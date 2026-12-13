using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过宿主动态装载驯兽师包并验证 Lv 1–50 循环、兽心协作连击、控制面命令与减伤回调。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class BeastmasterCombatRunTests
{
    private const ulong Enemy = 10;
    private const string PackageFolder = "BeastmasterAI";
    private const string RotationKey = "AEAssist.ACR.BeastmasterAI::ai.bst";

    private const uint SmashId = 44879;
    private const uint CaptureId = 44880;
    private const uint Battlehorn1Id = 44881;
    private const uint BiteId = 44883;
    private const uint MountainBusterId = 44884;
    private const uint ShieldSplitterId = 44885;
    private const uint BeastTechId = 44886;
    private const uint ColdWindId = 44887;
    private const uint SpinningAxeId = 44888;
    private const uint GaleAxeId = 44889;
    private const uint ReleaseId = 44890;
    private const uint FinalStingId = 44891;
    private const uint Battlehorn2Id = 44892;
    private const uint ShieldBashId = 44893;
    private const uint Battlehorn3Id = 44894;
    private const uint BorrowId = 44895;
    private const uint CheeringId = 44904;
    private const uint EncouragementId = 44905;
    private const uint SignatureMoveId = 47093;

    private const uint KinshipStatusId = 4601;
    private const uint InstinctBeastStatusId = 4602;
    private const uint CapturableDebuffStatusId = 4626;

    [Fact]
    public void JobDefinitionMetadataCustomFieldsAndTimelineReadWork()
    {
        var pack = JobCatalog.For(JobId.Beastmaster)!;
        Assert.Equal("beastmaster", pack.Id);
        Assert.Equal(JobId.Beastmaster, pack.Job);
        Assert.Equal(JobGaugeKind.Beastmaster, pack.GaugeKind);
        Assert.Equal(20, pack.World.ActionsForLevel(50).Count);

        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.Beastmaster.BeastmasterJobFacts")
            ?? throw new InvalidOperationException("BeastmasterJobFacts type not found.");
        var computeMethod = factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException("ComputeFactsHash method not found.");
        var computedHash = Assert.IsType<string>(computeMethod.Invoke(null, null));
        Assert.True(string.Equals(computedHash, pack.FactsHash, StringComparison.Ordinal),
            $"FactsHash mismatch: expected '{computedHash}', actual '{pack.FactsHash}'.");

        var expectedFields = new (string Name, int Min, int Max)[]
        {
            ("tpGauge", 0, 250),
            ("petTpGauge", 0, 250),
            ("activeBattlehorn", 0, 3),
            ("currentAffinity", 0, 6),
            ("chainCount", 0, 10),
            ("naturalInstinct", 0, 3),
            ("masteredInstinct", 0, 3)
        };
        Assert.Equal(expectedFields.Length, pack.World.CustomGaugeFields.Count);
        for (var i = 0; i < expectedFields.Length; i++)
        {
            var meta = pack.World.CustomGaugeFields[i];
            Assert.Equal(i, meta.Slot);
            Assert.Equal(expectedFields[i].Name, meta.Name);
            Assert.Equal(expectedFields[i].Min, meta.MinValue);
            Assert.Equal(expectedFields[i].Max, meta.MaxValue);
        }

        var model = pack.World.CreateGaugeModel();
        var gauge = new BeastmasterGauge(250, 240, 150, 2, 1, BeastmasterAffinity.Rampant, 4, 0x12, 0x0B);
        Assert.True(pack.Client.TryReadGauge(new StubGaugeSource(gauge), out var payload));
        model.SetPayload(in payload);

        Assert.True(model.TryReadCustomField(0, out var tp) && tp == 250);
        Assert.True(model.TryReadCustomField(1, out var petTp) && petTp == 240);
        Assert.True(model.TryReadCustomField(2, out var horn) && horn == 2);
        Assert.True(model.TryReadCustomField(3, out var affinity) && affinity == (int)BeastmasterAffinity.Rampant);
        Assert.True(model.TryReadCustomField(4, out var chain) && chain == 4);
        Assert.True(model.TryReadCustomField(5, out var natural) && natural == 3);
        Assert.True(model.TryReadCustomField(6, out var mastered) && mastered == 2);

        Assert.True(model.TryWriteCustomField(5, 1));
        Assert.True(model.TryWriteCustomField(6, 3));
        var cloned = model.Clone();
        Assert.True(cloned.TryReadCustomField(5, out var clonedNatural) && clonedNatural == 1);
        Assert.True(cloned.TryReadCustomField(6, out var clonedMastered) && clonedMastered == 3);

        var readPayload = model.GetPayload();
        Assert.True(pack.Client.TryReadTimelineField(in readPayload, "naturalInstinct", out var tlNat) && tlNat == 1);
        Assert.True(pack.Client.TryReadTimelineField(in readPayload, "masteredInstinct", out var tlMast) && tlMast == 3);
        Assert.Equal(7, pack.Client.StatsDebugFields.Count);
    }

    [Fact]
    public void RallyWaitsForThreeStacksAtLevelCap()
    {
        foreach (var stacks in new byte[] { 1, 3 })
        {
            var world = World();
            world.SetGauge(new JobGaugePayload(JobGaugeKind.Beastmaster, 1, null)
            {
                Beastmaster = new BeastmasterGauge(0, 0, 0, 1, 0, BeastmasterAffinity.None, 0, 0, (byte)(stacks << 2))
            });
            var attempts = Run(world, 3_000);
            Assert.Equal(stacks == 3, attempts.Any(a => a.ActualId == EncouragementId));
        }
    }

    [Theory]
    [InlineData(4599u, 44933u, true)]
    [InlineData(4600u, 44932u, true)]
    [InlineData(4600u, SmashId, false)]
    public void FullTpUsesOppositeAffinityAndRespectsAoe(uint status, uint expected, bool aoe)
    {
        var world = World();
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Beastmaster, 1, null)
        {
            Beastmaster = new BeastmasterGauge(250, 0, 0, 1, 0, BeastmasterAffinity.None, 0, 0, 0)
        });
        world.SetStatuses([new StatusSnapshot(world.Player.ObjectId, status, world.Player.ObjectId, 7_000, 1)]);
        uint[] axes = [MountainBusterId, ColdWindId, SpinningAxeId, GaleAxeId];
        for (var i = 0; i < axes.Length; i++)
            world.Declare(SimulatedActionSpec.Gcd(44930u + (uint)i, rangeYalms: 10) with { CanonicalId = axes[i] });
        var attempts = RunWithTimeline(world, null, 2_000, (_, _) => App.Resolve<ICombatRoutineService>().IsAoeEnabled = aoe);
        Assert.Equal(expected, attempts.First(a => a.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Fact]
    public void CountdownSummonsBattlehornOnceAtThreeSecondsWithoutAnEnemyTarget()
    {
        var world = BeforePull(4_000);

        var summon = Assert.Single(Run(world, 3_900));
        Assert.Equal(Battlehorn1Id, summon.ActualId);
        Assert.Equal(world.Player.ObjectId, summon.TargetObjectId);
        Assert.Equal(1_000L, summon.SubmittedAtMs);
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.True(gauge.Beastmaster is { ActiveBattlehorn: 1 });
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public void CountdownRespectsAutoSummonAndDoesNotReplaceAnActiveFamiliar(bool enabled, byte activeHorn)
    {
        var world = BeforePull(3_000);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Beastmaster, 1, null)
        {
            Beastmaster = new BeastmasterGauge { ActiveBattlehorn = activeHorn }
        });

        Assert.Empty(Run(world, 2_900, ("auto-summon-battlehorn", enabled)));
    }

    [Fact]
    public void BattlehornComingOffCooldownAfterCountdownDoesNotTriggerAnIdleSummon()
    {
        var world = BeforePull(1_000);
        world.PutOnRecast(Battlehorn1Id, elapsedMs: 0);

        Assert.Empty(Run(world, 3_000));
    }

    private static SimulatedCombatWorld BeforePull(int countdownMs)
    {
        var world = World();
        world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = countdownMs });
        world.SetCurrentTarget(null);
        var self = world.Entities[0];
        world.SetEntities([self with { Snapshot = self.Snapshot with { InCombat = false } }]);
        return world;
    }

    [Fact]
    public void AutoSummonsBattlehorn1AndExecutes123ComboToBuildTpAndPetTp()
    {
        var world = World(50);
        var attempts = Run(world, 12_000);

        Assert.Contains(attempts, a => a.ActualId == Battlehorn1Id);
        var gcds = attempts.Where(a => a.ActionKind == ActionKind.Gcd).Select(a => a.ActualId).ToArray();
        Assert.Contains(SmashId, gcds);
        Assert.Contains(BiteId, gcds);
        Assert.Contains(ShieldSplitterId, gcds);

        var firstSmashIndex = Array.IndexOf(gcds, SmashId);
        Assert.True(firstSmashIndex >= 0);
        Assert.True(gcds.Length >= firstSmashIndex + 3);
        Assert.Equal(new[] { SmashId, BiteId, ShieldSplitterId }, gcds.Skip(firstSmashIndex).Take(3));
    }

    [Fact]
    public void InstinctualComboSequencesAffinitiesAndWeavesSignatureMoveAndSupportOgcds()
    {
        var world = World(50);
        var attempts = Run(world, 45_000);

        var axes = attempts
            .Where(a => a.ActualId is MountainBusterId or ColdWindId or SpinningAxeId or GaleAxeId)
            .Select(a => a.ActualId)
            .ToArray();
        Assert.True(axes.Length >= 4,
            $"Expected >= 4 instinctual axes, got {axes.Length}. Log: {string.Join(", ", attempts.Select(a => $"{a.ActualId}@{a.SubmittedAtMs}"))}");
        Assert.Equal(MountainBusterId, axes[0]);
        Assert.True(axes.Distinct().Count() >= 2, $"Expected multiple affinity axes in sequence, got [{string.Join(", ", axes)}].");
        Assert.True(attempts.Count(a => a.ActualId == SignatureMoveId) >= 2);
        Assert.Contains(attempts, a => a.ActualId == ReleaseId);
        Assert.Contains(attempts, a => a.ActualId == BorrowId);
        Assert.Contains(attempts, a => a.ActualId == ShieldBashId);
        Assert.Contains(attempts, a => a.ActualId == EncouragementId);
        Assert.Contains(attempts, a => a.ActualId == CheeringId);
    }

    [Theory]
    [InlineData(1, new uint[] { SmashId }, new uint[] { Battlehorn1Id })]
    [InlineData(4, new uint[] { SmashId, BiteId, MountainBusterId }, new uint[] { Battlehorn1Id })]
    [InlineData(12, new uint[] { SmashId, BiteId, ShieldSplitterId, MountainBusterId }, new uint[] { Battlehorn1Id, SignatureMoveId })]
    public void LevelSyncRestrictsActionsToCurrentLevel(byte level, uint[] expectedGcds, uint[] expectedOgcds)
    {
        var world = World(level);
        var attempts = Run(world, 22_000);

        foreach (var id in expectedGcds)
            Assert.Contains(attempts, a => a.ActualId == id);
        foreach (var id in expectedOgcds)
            Assert.Contains(attempts, a => a.ActualId == id);

        if (level < 12)
            Assert.DoesNotContain(attempts, a => a.ActualId == ShieldSplitterId);
        if (level < 28)
            Assert.DoesNotContain(attempts, a => a.ActualId == EncouragementId);
        if (level < 40)
            Assert.DoesNotContain(attempts, a => a.ActualId == CheeringId);
    }

    [Fact]
    public void StandardizedCommandsAndMitigationCallbackWorkAsSpecified()
    {
        var pack = JobCatalog.For(JobId.Beastmaster)!;
        var (info, _, frozen, manifest) = LoadPackageAndExport();

        Assert.Equal("ai.bst", info.RotationId.Value);
        Assert.Equal((byte)1, info.MinLevel);
        Assert.Equal((byte)50, info.MaxLevel);

        string[] expectedCommands = ["util.battlehorn_1", "util.battlehorn_2", "util.battlehorn_3", "mit.self.borrow"];
        foreach (var cmd in expectedCommands)
        {
            Assert.Contains(cmd, manifest.CommandNames);
            var registered = Assert.Single(frozen.Commands, c => c.Name == cmd);
            Assert.NotNull(registered.Spec);
            Assert.False(string.IsNullOrWhiteSpace(registered.Spec.Summary));
        }

        Assert.Contains("tpGauge", manifest.JobGaugeFields);
        Assert.Contains("petTpGauge", manifest.JobGaugeFields);

        var emptyCtx = new NamedCommandContext(0, default);
        var frame = BuildFrameForPack(frozen.ActionCatalog, KinshipStatusId);

        var horn2 = frozen.CommandHandlers["util.battlehorn_2"](frame, emptyCtx);
        Assert.Equal(NamedCommandOutcome.Execute, horn2.Outcome);
        Assert.Equal("battlehorn-2", horn2.Intent.ActionKey.Value);

        var borrowCmd = frozen.CommandHandlers["mit.self.borrow"](frame, emptyCtx);
        Assert.Equal(NamedCommandOutcome.Execute, borrowCmd.Outcome);
        Assert.Equal("borrow", borrowCmd.Intent.ActionKey.Value);

        Assert.NotNull(frozen.Mitigation);
        var request = new MitigationRequest(Enemy, 0u, frame.Header.SampledAtMs + 2_000) { MarkerKind = DamageMarkerKind.Stack };
        var borrowMit = frozen.Mitigation!(frame, new StubCallbackContext(), request);
        Assert.NotNull(borrowMit);
        Assert.Equal("borrow", borrowMit!.Value.ActionKey.Value);

        var beastTechFrame = BuildFrameForPack(frozen.ActionCatalog, InstinctBeastStatusId) with
        {
            AutoMitigationEnabled = true,
            ExecutionWindow = default(ExecutionWindow) with { CanSubmitGcd = true }
        };
        var gcd = frozen.ResolverHandlers[Assert.Single(frozen.Resolvers, r => r.Lane == ResolverLane.Gcd).Key];
        var context = new ResolverContext(1, default, new Dictionary<string, SettingValue>
        {
            ["auto-capture"] = SettingValue.FromBool(false),
            ["auto-beast-tech"] = SettingValue.FromBool(false)
        });
        // 借用后宿主已将本次机制去重，不依赖第二次回调。
        var followUp = gcd(beastTechFrame, context);
        Assert.Equal("beast-tech", followUp.Intent.ActionKey.Value);
        Assert.Equal(ActionKind.Gcd, followUp.Intent.Kind);
        Assert.Null(frozen.Mitigation(beastTechFrame, context, request));
        Assert.Equal("beast-tech", gcd(beastTechFrame, context).Intent.ActionKey.Value);
        Assert.NotEqual("beast-tech", gcd(beastTechFrame with { AutoMitigationEnabled = false }, context).Intent.ActionKey.Value);
        var late = beastTechFrame with { Header = new(request.ImpactAtMs - 500, 1, 1) };
        Assert.NotEqual("beast-tech", gcd(late, context).Intent.ActionKey.Value);

        Assert.NotNull(pack);
    }

    [Fact]
    public void OptInCaptureAndFinalStingStayOffByDefaultAndActivateWhenEnabled()
    {
        var defaultWorld = World(50, enemyHp: 20, enemyMaxHp: 100, isDummy: false);
        var defaultSchedule = new TimelineSchedule(lengthMs: 12_000, segments: [], dotBlacklist: [], targets: [], burstWindows: []);
        var defaultAttempts = RunWithTimeline(defaultWorld, defaultSchedule, 11_000, null);
        Assert.DoesNotContain(defaultAttempts, a => a.ActualId == CaptureId);
        Assert.DoesNotContain(defaultAttempts, a => a.ActualId == FinalStingId);

        var enabledWorld = World(50, enemyHp: 20, enemyMaxHp: 100, isDummy: false);
        var enabledAttempts = RunWithTimeline(
            enabledWorld,
            defaultSchedule,
            11_000,
            null,
            ("auto-capture", true),
            ("use-final-sting", true));
        Assert.Contains(enabledAttempts, a => a.ActualId == CaptureId);
        Assert.Contains(enabledAttempts, a => a.ActualId == FinalStingId);
    }

    private static string PackageSourceDir =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    private static void InstallBeastmasterPackage(string acrRootDirectory)
    {
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(PackageSourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(PackageSourceDir, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    private static SimulatedCombatWorld World(byte level = 50, uint enemyHp = 10_000_000, uint enemyMaxHp = 10_000_000, bool isDummy = true)
    {
        var pack = JobCatalog.For(JobId.Beastmaster)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Beastmaster, Level = level, Role = JobRole.MeleeDps });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers([.. pack.World.DamageModifiers]);
        world.SetGauge(pack.World.CreateGaugeModel().GetPayload());
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        world.SetEntities([
            Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 10_000, 10_000, isDummy: false),
            Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), enemyHp, enemyMaxHp, isDummy: isDummy)
        ]);
        return world;
    }

    private static SimEntity Entity(
        ulong id,
        CombatEntityCategory category,
        Vector3 position,
        uint hp,
        uint maxHp,
        bool isDummy) =>
        new(new(
            id,
            (uint)id,
            category,
            position,
            0.5f,
            0,
            null,
            false,
            null,
            null,
            true,
            category == CombatEntityCategory.Hostile,
            false,
            true,
            hp,
            maxHp,
            10_000,
            10_000,
            null,
            IsDummy: isDummy), $"Actor {id}");

    private static ActionAttempt[] Run(SimulatedCombatWorld world, int duration, params (string Key, bool Enabled)[] toggles) =>
        RunWithTimeline(world, null, duration, null, toggles);

    private static ActionAttempt[] RunWithTimeline(
        SimulatedCombatWorld world,
        TimelineSchedule? timeline,
        int duration,
        Action<SimulatedCombatWorld, int>? beforeFrame,
        params (string Key, bool Enabled)[] toggles) =>
        InRotation(world, (host, loaded) =>
        {
            var ui = loaded.Ui;
            foreach (var (key, enabled) in toggles)
                Assert.True(ui.SetControl(key, SettingValue.FromBool(enabled)));
            ui.PublishFrame();
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = true;

            for (var elapsed = 0; elapsed < duration; elapsed += 100)
            {
                world.Advance(100);
                beforeFrame?.Invoke(world, elapsed + 100);
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
            }

            Assert.Equal(0u, world.LastFailureActionId);
            Assert.DoesNotContain(
                combat.Snapshot.Attempts,
                attempt => attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            return combat.Snapshot.Attempts
                .Where(a => a.State is ActionAttemptState.Confirmed or ActionAttemptState.Submitted)
                .ToArray();
        }, timeline);

    private static T InRotation<T>(
        SimulatedCombatWorld world,
        Func<MockDalamudHost, LoadedRotation, T> run,
        TimelineSchedule? timeline = null)
    {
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

                overrides.AddSingleton<ICombatTimeline>(new StaticTimeline(timeline));
            }
        });
        try
        {
            var manager = App.Resolve<RotationManager>();
            InstallBeastmasterPackage(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));
            App.Resolve<Configuration>().TargetSelector.Enabled = false;
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            host.MockFramework.TriggerFrame();
            return run(host, Assert.IsType<LoadedRotation>(manager.Snapshot.CurrentRotation));
        }
        finally
        {
            core.Dispose();
        }
    }

    private static (RotationInfo Info, Rotation Rotation, FrozenRotation Frozen, AcrCapabilityManifest Manifest) LoadPackageAndExport()
    {
        var pack = JobCatalog.For(JobId.Beastmaster)!;
        var assemblyPath = Path.Combine(PackageSourceDir, "BeastmasterAI.dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var context = new PackageAssemblyLoadContext(assemblyPath, PackageSessionKey.Create("bst-export-test"));
        try
        {
            var assembly = context.LoadFromAssemblyPath(assemblyPath);
            var entryType = assembly.GetTypes().Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract);
            var package = (IRoutinePackage)Activator.CreateInstance(entryType)!;
            var info = package.GetRotations().Single(r => r.SupportedJobs.Contains(JobId.Beastmaster));
            var rotation = package.CreateRotation(info.RotationId);
            var manifest = AcrCapabilityExporter.FromRotation(info, rotation, pack);
            var frozen = rotation.Freeze();
            return (info, rotation, frozen, manifest);
        }
        finally
        {
            context.Unload();
        }
    }

    private static CombatFrame BuildFrameForPack(ActionCatalog catalog, uint statusId)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = new PlayerSnapshot(
            1, JobId.Beastmaster, 50, Vector3.Zero, 0f, 10_000, 10_000, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: Enemy);
        harness.CurrentTarget = new CurrentTargetSnapshot(Enemy);
        harness.Encounter = new EncounterSnapshot(true, 5_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 50);
        harness.Gauge = new JobGaugePayload(JobGaugeKind.Beastmaster, 1, null)
        {
            Beastmaster = new BeastmasterGauge(0, 0, 0, 1, 0, BeastmasterAffinity.None, 0, 0x11, 0)
        };
        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            Enemy, (uint)Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 0.5f, 0,
            null, false, null, null, true, true, false, true, 100_000, 100_000, 0, 0, null));
        harness.Party.Clear();
        harness.Party.Add(new PartyMemberSnapshot(1, 1, JobId.Beastmaster, 50, 10_000, 10_000, 10_000, 10_000, false)
        {
            Role = JobRole.MeleeDps,
            PositionYalms = Vector3.Zero,
            IsTargetable = true
        });
        harness.Statuses.Clear();
        harness.Statuses.Add(new StatusSnapshot(1, statusId, 1, 30_000, 1));
        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));
        return captured;
    }

    /// <summary>测试用职业量谱来源替身。</summary>
    private sealed class StubGaugeSource(BeastmasterGauge gauge) : IJobGaugeSource
    {
        public PaladinGauge Paladin => default;
        public WarriorGauge Warrior => default;
        public DarkKnightGauge DarkKnight => default;
        public GunbreakerGauge Gunbreaker => default;
        public MonkGauge Monk => default;
        public DragoonGauge Dragoon => default;
        public NinjaGauge Ninja => default;
        public SamuraiGauge Samurai => default;
        public ReaperGauge Reaper => default;
        public ViperGauge Viper => default;
        public BardGauge Bard => default;
        public MachinistGauge Machinist => default;
        public DancerGauge Dancer => default;
        public BlackMageGauge BlackMage => default;
        public SummonerGauge Summoner => default;
        public RedMageGauge RedMage => default;
        public PictomancerGauge Pictomancer => default;
        public WhiteMageGauge WhiteMage => default;
        public ScholarGauge Scholar => default;
        public AstrologianGauge Astrologian => default;
        public SageGauge Sage => default;
        public BeastmasterGauge Beastmaster => gauge;
    }

    /// <summary>测试用减伤回调上下文替身。</summary>
    private sealed class StubCallbackContext : ICallbackContext
    {
        public long ExecutionEpoch => 1;
        public InvocationIdentity Invocation => default;
        public bool TryGetSetting(string key, out SettingValue value)
        {
            value = default;
            return false;
        }
    }

    /// <summary>测试用静态时间轴替身。</summary>
    private sealed class StaticTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }

    /// <summary>离线环境热键空输入。</summary>
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }
}
