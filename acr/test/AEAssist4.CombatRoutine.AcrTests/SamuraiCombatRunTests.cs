using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.NativeActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过宿主动态加载武士职业定义与 ACR，验证连击、三闪居合、天道/燕回返、团伤减伤与命令控制面。</summary>
[Collection("CoreLogger Dalamud sink")]
public sealed class SamuraiCombatRunTests
{
    private const ulong Enemy = 10;
    private const string PackageFolder = "SamuraiAI";
    private const string RotationKey = "AEAssist.ACR.SamuraiAI::ai.sam";

    private const uint HakazeId = 7477;
    private const uint JinpuId = 7478;
    private const uint ShifuId = 7479;
    private const uint YukikazeId = 7480;
    private const uint GekkoId = 7481;
    private const uint KashaId = 7482;
    private const uint FugaId = 7483;
    private const uint MangetsuId = 7484;
    private const uint OkaId = 7485;
    private const uint EnpiId = 7486;
    private const uint MidareSetsugekkaId = 7487;
    private const uint TenkaGokenId = 7488;
    private const uint HiganbanaId = 7489;
    private const uint ShintenId = 7490;
    private const uint KyutenId = 7491;
    private const uint GurenId = 7496;
    private const uint ThirdEyeId = 7498;
    private const uint MeikyoShisuiId = 7499;
    private const uint ArmsLengthId = 7548;
    private const uint FeintId = 7549;
    private const uint TrueNorthId = 7546;
    private const uint SeneiId = 16481;
    private const uint IkishotenId = 16482;
    private const uint KaeshiGokenId = 16485;
    private const uint KaeshiSetsugekkaId = 16486;
    private const uint ShohaId = 16487;
    private const uint FukoId = 25780;
    private const uint OgiNamikiriId = 25781;
    private const uint KaeshiNamikiriId = 25782;
    private const uint TengentsuId = 36962;
    private const uint GyofuId = 36963;
    private const uint ZanshinId = 36964;
    private const uint TendoGokenId = 36965;
    private const uint TendoSetsugekkaId = 36966;
    private const uint TendoKaeshiGokenId = 36967;
    private const uint TendoKaeshiSetsugekkaId = 36968;

    private const uint HiganbanaStatus = 1228;
    private const uint FugetsuStatus = 1298;
    private const uint FukaStatus = 1299;
    private const uint FeintStatus = 1195;

    [Theory]
    [InlineData(93, 120_000)]
    [InlineData(94, 60_000)]
    public void EnhancedHissatsuShortensTheSharedCooldown(byte level, int cooldownMs)
    {
        var actions = JobCatalog.For(JobId.Samurai)!.World.ActionsForLevel(level);
        var guren = actions.Single(a => a.ActionId == GurenId);
        var senei = actions.Single(a => a.ActionId == SeneiId);
        Assert.NotNull(guren.RecastGroup);
        Assert.Equal(guren.RecastGroup, senei.RecastGroup);
        Assert.Equal((float)cooldownMs, guren.RecastMs);
        Assert.Equal((float)cooldownMs, senei.RecastMs);
    }

    [Fact]
    public void JobDefinitionExposesMatchingFactsHashAndCustomGaugeFields()
    {
        var pack = JobCatalog.For(JobId.Samurai)!;
        Assert.Equal("samurai", pack.Id);
        Assert.Equal(JobId.Samurai, pack.Job);
        Assert.Equal(JobGaugeKind.Samurai, pack.GaugeKind);

        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.Samurai.SamuraiJobFacts", throwOnError: true)!;
        var compute = factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!;
        var computed = Assert.IsType<string>(compute.Invoke(null, null));
        Assert.Equal(computed, pack.FactsHash);

        var model = pack.World.CreateGaugeModel();
        Assert.Equal(4, model.CustomGaugeFields.Count);
        model.SetPayload(new(JobGaugeKind.Samurai, 1, null)
        {
            Samurai = new(120, 5, SamuraiSen.Setsu | SamuraiSen.Getsu, SamuraiKaeshi.Namikiri)
        });
        Assert.True(model.TryReadCustomField(0, out var kenki));
        Assert.True(model.TryReadCustomField(1, out var meditation));
        Assert.True(model.TryReadCustomField(2, out var sen));
        Assert.True(model.TryReadCustomField(3, out var kaeshi));
        Assert.Equal(100, kenki);
        Assert.Equal(3, meditation);
        Assert.Equal((int)(SamuraiSen.Setsu | SamuraiSen.Getsu), sen);
        Assert.Equal((int)SamuraiKaeshi.Namikiri, kaeshi);

        var clone = model.Clone();
        Assert.True(model.TryWriteCustomField(0, 50));
        Assert.True(clone.TryReadCustomField(0, out var cloneKenki));
        Assert.Equal(100, cloneKenki);
    }

    [Theory]
    [InlineData(15, new uint[] { HakazeId, JinpuId, HakazeId })]
    [InlineData(50, new uint[] { HakazeId, JinpuId, GekkoId })]
    [InlineData(92, new uint[] { GyofuId, JinpuId, GekkoId })]
    public void LevelSyncChoosesAvailableSingleTargetComboStarterAndFinishers(byte level, uint[] expectedPrefix)
    {
        var world = World(level);
        if (level >= 50)
            world.PutOnRecast(MeikyoShisuiId, 0);
        if (level >= 68)
            world.PutOnRecast(IkishotenId, 0);

        var gcds = Run(world, 7_500)
            .Where(a => a.ActionKind == ActionKind.Gcd)
            .Take(expectedPrefix.Length)
            .Select(a => a.ActualId)
            .ToArray();

        Assert.Equal(expectedPrefix, gcds);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(49)]
    public void TwoSenBeforeYukikazeAreSpentEvenOnOneTarget(byte level)
    {
        var world = World(level);
        world.SetGauge(new(JobGaugeKind.Samurai, 1, null)
        {
            Samurai = new(0, 0, SamuraiSen.Getsu | SamuraiSen.Ka, SamuraiKaeshi.None)
        });

        var attempts = Run(world, 5_000);
        Assert.Equal(TenkaGokenId, attempts.First(a => a.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Fact]
    public void Level100OpenerExecutesTendoSetsugekkaOgiZanshinSeneiAndHiganbana()
    {
        var world = World();
        var attempts = Run(world, 32_000);

        var meikyo = attempts.First(a => a.ActualId == MeikyoShisuiId);
        var ikishoten = Assert.Single(attempts, a => a.ActualId == IkishotenId);
        var tendo = attempts.First(a => a.ActualId == TendoSetsugekkaId);
        var tendoKaeshi = attempts.First(a => a.ActualId == TendoKaeshiSetsugekkaId);
        var ogi = Assert.Single(attempts, a => a.ActualId == OgiNamikiriId);
        var kaeshiNamikiri = Assert.Single(attempts, a => a.ActualId == KaeshiNamikiriId);
        var zanshin = Assert.Single(attempts, a => a.ActualId == ZanshinId);
        var senei = Assert.Single(attempts, a => a.ActualId == SeneiId);
        var higanbana = attempts.First(a => a.ActualId == HiganbanaId);

        Assert.True(tendo.SubmittedAtMs < tendoKaeshi.SubmittedAtMs);
        Assert.True(ogi.SubmittedAtMs < kaeshiNamikiri.SubmittedAtMs);
        Assert.True(ikishoten.SubmittedAtMs < zanshin.SubmittedAtMs);
        Assert.True(ikishoten.SubmittedAtMs < ogi.SubmittedAtMs);
        Assert.True(meikyo.SubmittedAtMs < tendo.SubmittedAtMs);
        Assert.True(senei.SubmittedAtMs > 0);
        Assert.True(higanbana.SubmittedAtMs > 0);
        Assert.True(world.TryGetStatus(FugetsuStatus, (uint)world.Player.ObjectId, out _));
        Assert.True(world.TryGetStatus(FukaStatus, (uint)world.Player.ObjectId, out _));
    }

    [Fact]
    public void Level74KaeshiSetsugekkaFollowsMidareSetsugekka()
    {
        var world = World(level: 74);
        world.PutOnRecast(MeikyoShisuiId, 0);
        world.PutOnRecast(IkishotenId, 0);

        var attempts = Run(world, 35_000);
        var midare = attempts.First(a => a.ActualId == MidareSetsugekkaId);
        var kaeshi = attempts.First(a => a.ActualId == KaeshiSetsugekkaId);
        Assert.True(midare.SubmittedAtMs < kaeshi.SubmittedAtMs);
    }

    [Fact]
    public void SpendsShohaAtThreeMeditationAndPreventsKenkiOvercap()
    {
        var world = World();
        world.SetGauge(new(JobGaugeKind.Samurai, 1, null) { Samurai = new(90, 3, SamuraiSen.None, SamuraiKaeshi.None) });
        world.SetStatuses([
            new(world.Player.ObjectId, FugetsuStatus, world.Player.ObjectId, 30_000, 1),
            new(world.Player.ObjectId, FukaStatus, world.Player.ObjectId, 30_000, 1)
        ]);
        world.PutOnRecast(MeikyoShisuiId, 0);
        world.PutOnRecast(IkishotenId, 0);
        world.PutOnRecast(SeneiId, 0);

        var attempts = Run(world, 6_000);
        Assert.Contains(attempts, a => a.ActualId == ShohaId);
        Assert.Contains(attempts, a => a.ActualId == ShintenId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HiganbanaRespectsTimelineDotBlacklist(bool blacklisted)
    {
        var world = World();
        world.SetStatuses([
            new(world.Player.ObjectId, FugetsuStatus, world.Player.ObjectId, 35_000, 1),
            new(world.Player.ObjectId, FukaStatus, world.Player.ObjectId, 35_000, 1)
        ]);
        world.SetGauge(new(JobGaugeKind.Samurai, 1, null) { Samurai = new(0, 0, SamuraiSen.Setsu, SamuraiKaeshi.None) });
        world.PutOnRecast(MeikyoShisuiId, 0);
        world.PutOnRecast(IkishotenId, 0);

        var schedule = new TimelineSchedule(
            lengthMs: 120_000,
            segments: [],
            dotBlacklist: blacklisted ? [new TimelineDotBlacklistEntry((uint)Enemy, "Immune")] : [],
            targets: [],
            burstWindows: []);

        var attempts = RunWithTimeline(world, schedule, 4_000, null);
        if (blacklisted)
            Assert.DoesNotContain(attempts, a => a.ActualId == HiganbanaId);
        else
            Assert.Contains(attempts, a => a.ActualId == HiganbanaId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GurenRequiresASecondTargetInItsLineWhenSeneiIsAvailable(bool aligned)
    {
        var world = World();
        world.SetEntities([
            Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100),
            Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000),
            Entity(Enemy + 1, CombatEntityCategory.Hostile, new Vector3(aligned ? 9 : -5, 0, 0), 100_000),
            Entity(Enemy + 2, CombatEntityCategory.Hostile, new Vector3(0, 0, 6), 100_000)
        ]);

        var attempts = Run(world, 24_000);
        Assert.Equal(aligned ? GurenId : SeneiId, attempts.First(a => a.ActualId is GurenId or SeneiId).ActualId);
    }

    [Fact]
    public void AreaPackUsesFukoMangetsuOkaGokenKyutenAndGurenAndRespectsAoeDisable()
    {
        var aoeAttempts = Run(World(enemies: 4), 45_000);
        Assert.Contains(aoeAttempts, a => a.ActualId == FukoId);
        Assert.Contains(aoeAttempts, a => a.ActualId is MangetsuId or OkaId);
        Assert.Contains(aoeAttempts, a => a.ActualId is TenkaGokenId or TendoGokenId);
        Assert.Contains(aoeAttempts, a => a.ActualId is KaeshiGokenId or TendoKaeshiGokenId);
        Assert.Contains(aoeAttempts, a => a.ActualId == GurenId);
        Assert.Contains(aoeAttempts, a => a.ActualId == KyutenId);

        var stAttempts = RunWithFrames(World(enemies: 4), 16_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<ICombatRoutineService>().IsAoeEnabled = false;
        });
        Assert.DoesNotContain(stAttempts, a => a.ActualId is FugaId or FukoId or MangetsuId or OkaId
            or TenkaGokenId or TendoGokenId or KaeshiGokenId or TendoKaeshiGokenId or KyutenId or GurenId
            or OgiNamikiriId or KaeshiNamikiriId or ZanshinId or ShohaId);
        Assert.Contains(stAttempts, a => a.ActualId is GyofuId or GekkoId or KashaId);
    }

    [Fact]
    public void OutsideMeleeUsesEnpiFallback()
    {
        var world = World(distance: 12f);
        var attempts = Run(world, 3_500);
        Assert.Contains(attempts, a => a.ActualId == EnpiId && a.TargetObjectId == Enemy);
        Assert.DoesNotContain(attempts, a => a.ActualId == GyofuId);
    }

    [Fact]
    public void StandardizedCommandsAndMitigationHandlerWorkEndToEnd()
    {
        var pack = JobCatalog.For(JobId.Samurai)!;
        var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        var assemblyPath = Path.Combine(packageDir, "SamuraiAI.dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes().Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var rotation = package.CreateRotation(info.RotationId);
        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, pack);
        var frozen = rotation.Freeze();

        string[] expectedCommands = ["mit.party.feint", "mit.self.tengentsu", "util.true_north", "util.anti_kb"];
        foreach (var cmd in expectedCommands)
        {
            Assert.Contains(cmd, manifest.CommandNames);
            Assert.True(frozen.CommandHandlers.ContainsKey(cmd), $"Missing command handler: {cmd}");
        }

        var ui = Assert.IsType<RotationUi>(frozen.Ui);
        Assert.Contains(ui.Controls, c => c.Key == "auto-true-north");
        Assert.Contains(ui.Controls, c => c.Key == "potion");
        Assert.Contains(ui.Controls, c => c.Key == "countdown-pull");
        Assert.NotEmpty(ui.Changelog);

        var panel = Assert.Single(frozen.StandalonePanels);
        Assert.Equal("sam.debug", panel.PanelKey);

        var zhResource = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith(".loc.zh-CN.json", StringComparison.OrdinalIgnoreCase));
        var enResource = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith(".loc.en.json", StringComparison.OrdinalIgnoreCase));
        using var zhDoc = JsonDocument.Parse(assembly.GetManifestResourceStream(zhResource)!);
        using var enDoc = JsonDocument.Parse(assembly.GetManifestResourceStream(enResource)!);
        var zhKeys = zhDoc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(s => s).ToArray();
        var enKeys = enDoc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(s => s).ToArray();
        Assert.Equal(zhKeys, enKeys);

        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = new PlayerSnapshot(
            1, JobId.Samurai, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: Enemy);
        harness.Encounter = new EncounterSnapshot(true, 5_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.CurrentTarget = new CurrentTargetSnapshot(Enemy);
        harness.Entities.Clear();
        harness.Entities.Add(Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(3, 0, 0), 100_000).Snapshot);
        harness.ConfigureActions(frozen.ActionCatalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame frame = default;
        Assert.True(harness.Publish(f => frame = f));
        var cmdCtx = new NamedCommandContext(0, default);

        var feint = frozen.CommandHandlers["mit.party.feint"](frame, cmdCtx);
        Assert.Equal(NamedCommandOutcome.Execute, feint.Outcome);
        Assert.Equal("feint", feint.Intent.ActionKey.Value);

        var tengentsu = frozen.CommandHandlers["mit.self.tengentsu"](frame, cmdCtx);
        Assert.Equal(NamedCommandOutcome.Execute, tengentsu.Outcome);
        Assert.Equal("third-eye", tengentsu.Intent.ActionKey.Value);

        var trueNorth = frozen.CommandHandlers["util.true_north"](frame, cmdCtx);
        Assert.Equal(NamedCommandOutcome.Execute, trueNorth.Outcome);
        Assert.Equal("true-north", trueNorth.Intent.ActionKey.Value);

        var antiKb = frozen.CommandHandlers["util.anti_kb"](frame, cmdCtx);
        Assert.Equal(NamedCommandOutcome.Execute, antiKb.Outcome);
        Assert.Equal("arms-length", antiKb.Intent.ActionKey.Value);

        var mitFeint = frozen.Mitigation!(frame, cmdCtx, new MitigationRequest(Enemy, 42, 7_000));
        Assert.Equal("feint", mitFeint?.ActionKey.Value);

        var coveredFrame = frame with
        {
            Statuses = new[] { new StatusSnapshot(Enemy, FeintStatus, 2, 5_000, 1) }
        };
        var mitTengentsu = frozen.Mitigation!(coveredFrame, cmdCtx, new MitigationRequest(Enemy, 42, 7_000));
        Assert.Equal("third-eye", mitTengentsu?.ActionKey.Value);
    }

    internal static void InstallBuiltSamuraiPackage(string acrRootDirectory)
    {
        var sourceDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        if (!File.Exists(Path.Combine(sourceDir, "SamuraiAI.dll")))
            throw new FileNotFoundException($"Built package '{PackageFolder}' not found.", Path.Combine(sourceDir, "SamuraiAI.dll"));

        var destDir = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destDir);
        foreach (var source in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDir, source);
            var target = Path.Combine(destDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
    }

    private static SimulatedCombatWorld World(byte level = 100, int enemies = 1, float distance = 2.5f, uint hp = 100)
    {
        var pack = JobCatalog.For(JobId.Samurai)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Samurai, Level = 100, Role = JobRole.MeleeDps, CurrentHp = hp });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers(pack.World.DamageModifiers.ToArray());
        world.SetGauge(pack.World.CreateGaugeModel().GetPayload());
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        var hostiles = Enumerable.Range(0, enemies).Select(index =>
            Entity(Enemy + (ulong)index, CombatEntityCategory.Hostile, new Vector3(distance, 0, index - 1), 100_000));
        world.SetEntities([Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, hp), .. hostiles]);
        return world;
    }

    private static SimEntity Entity(ulong id, CombatEntityCategory category, Vector3 position, uint hp) =>
        new(new(id, (uint)id, category, position, 0.5f, 0, null, false, null, null, true,
            category == CombatEntityCategory.Hostile, false, true, hp, Math.Max(100, hp),
            10_000, 10_000, null, IsDummy: id == Enemy), $"Actor {id}");

    private static ActionAttempt[] Run(SimulatedCombatWorld world, int duration, params (string Key, bool Enabled)[] toggles) =>
        RunWithFrames(world, duration, null, toggles);

    private static ActionAttempt[] RunWithFrames(SimulatedCombatWorld world, int duration,
        Action<SimulatedCombatWorld, int>? beforeFrame, params (string Key, bool Enabled)[] toggles) =>
        RunWithTimeline(world, null, duration, beforeFrame, toggles);

    private static ActionAttempt[] RunWithTimeline(SimulatedCombatWorld world, TimelineSchedule? timeline, int duration,
        Action<SimulatedCombatWorld, int>? beforeFrame, params (string Key, bool Enabled)[] toggles) =>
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
            Assert.DoesNotContain(combat.Snapshot.Attempts,
                attempt => attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            return combat.Snapshot.Attempts.Where(a => a.State is ActionAttemptState.Confirmed or ActionAttemptState.Submitted).ToArray();
        }, timeline: timeline);

    private static T InRotation<T>(SimulatedCombatWorld world, Func<MockDalamudHost, LoadedRotation, T> run,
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
            InstallBuiltSamuraiPackage(manager.AcrRootDirectory);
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

    private sealed class StaticTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, Control: false, Shift: false, Alt: false);
    }
}
