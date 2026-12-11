using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过真实包加载和宿主调度验证占星术士从选招、抽卡/发卡到减伤命令与时间轴联动的全链路行为。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class AstrologianCombatRunTests
{
    private const ulong Enemy = 10;
    private const ulong FirstAlly = 20;
    private const string PackageFolder = "AstrologianAI";
    private const string RotationKey = "AEAssist.ACR.AstrologianAI::ai.ast";

    private const uint MaleficId = 3596;
    private const uint MaleficIVId = 16555;
    private const uint FallMaleficId = 25871;
    private const uint CombustIIId = 3608;
    private const uint CombustIIIId = 16554;
    private const uint GravityIIId = 25872;
    private const uint LightspeedId = 3606;
    private const uint DivinationId = 16552;
    private const uint OracleId = 37029;
    private const uint AstralDrawId = 37017;
    private const uint PlayIId = 37019;
    private const uint MinorArcanaId = 37022;
    private const uint EarthlyStarId = 7439;
    private const uint StellarDetonationId = 8324;
    private const uint EssentialDignityId = 3614;
    private const uint CelestialOppositionId = 16553;
    private const uint CelestialIntersectionId = 16556;
    private const uint ExaltationId = 25873;
    private const uint CollectiveUnconsciousId = 3613;
    private const uint NeutralSectId = 16559;
    private const uint SunSignId = 37031;
    private const uint MacrocosmosId = 25874;
    private const uint BeneficIIId = 3610;
    private const uint HeliosConjunctionId = 37030;
    private const uint EsunaId = 7568;
    private const uint SurecastId = 7559;

    private const uint CombustIIIStatus = 1881;
    private const uint DiviningStatus = 3893;
    private const uint BalanceStatus = 3887;
    private const uint SpearStatus = 3889;
    private const uint EarthlyDominanceStatus = 1224;
    private const uint SuntouchedStatus = 3895;

    [Fact]
    public void JobPackExposesMatchingFactsHashGaugeClientTimelineFieldsAndProbe()
    {
        var pack = LoadJobPack();
        Assert.Equal("astrologian", pack.Id);
        Assert.Equal(JobId.Astrologian, pack.Job);
        Assert.Equal(JobGaugeKind.Astrologian, pack.GaugeKind);

        var factsType = pack.GetType().Assembly.GetType("AEAssist4.JobPack.Astrologian.AstrologianJobFacts", throwOnError: true)!;
        var computeMethod = factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!;
        var computedHash = Assert.IsType<string>(computeMethod.Invoke(null, null));
        Assert.True(string.Equals(computedHash, pack.FactsHash, StringComparison.Ordinal),
            $"FactsHash mismatch. Expected '{computedHash}', actual '{pack.FactsHash}'.");

        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Astrologian, Level = 100, Role = JobRole.Healer });
        world.DeclareRange(pack.World.ActionsForLevel(100));
        world.SetGauge(new(JobGaugeKind.Astrologian, 1, null)
        {
            Astrologian = new(AstrologianCard.Balance, AstrologianCard.Arrow, AstrologianCard.Spire, AstrologianCard.Lord, AstrologianDraw.Umbral)
        });

        Assert.True(world.TryReadGauge(out var payload));
        Assert.True(pack.Client.TryReadTimelineField(payload, "card1", out var card1));
        Assert.Equal((long)AstrologianCard.Balance, card1);
        Assert.True(pack.Client.TryReadTimelineField(payload, "crownCard", out var crown));
        Assert.Equal((long)AstrologianCard.Lord, crown);
        Assert.True(pack.Client.TryReadTimelineField(payload, "activeDraw", out var draw));
        Assert.Equal((long)AstrologianDraw.Umbral, draw);
        Assert.False(pack.Client.TryReadTimelineField(default, "card1", out _));

        var sink = new ProbeSink();
        pack.Client.CreateProbeTracker().Observe(new() { Trigger = JobPack.JobProbeTrigger.Frame, HasGauge = true, Gauge = payload }, sink);
        Assert.Contains("gauge=Astrologian | card1=1 | card2=3 | card3=6 | crownCard=7 | activeDraw=1", Assert.Single(sink.Rows));
    }

    [Theory]
    [InlineData(1, MaleficId, 0u)]
    [InlineData(46, MaleficId, CombustIIId)]
    [InlineData(72, MaleficIVId, CombustIIIId)]
    [InlineData(100, FallMaleficId, CombustIIIId)]
    public void LevelSyncUsesNativeRanksAndKeepsDotOnEnemy(byte level, uint filler, uint dot)
    {
        var run = Run(World(level), 15_000);
        Assert.True(run.Any(a => a.ActualId == filler && a.TargetObjectId == Enemy),
            string.Join(", ", run.Select(a => $"{a.ActualId}@{a.SubmittedAtMs}:{a.TargetObjectId}")));
        if (dot != 0)
            Assert.Single(run, a => a.ActualId == dot && a.TargetObjectId == Enemy);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void GravityIIRequiresThreeOrMoreTargets(int enemyCount, bool expectedGravity)
    {
        var world = World();
        var enemies = Enumerable.Range(0, enemyCount).Select(i => Hostile(Enemy + (ulong)i, 3 + i)).ToArray();
        world.SetEntities([Self(), .. enemies]);
        world.SetEnemyList(enemies.Select(e => e.Snapshot.ObjectId).ToArray());
        world.SetStatuses([new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 20_000, 1)]);

        var run = Run(world, 3_000);

        Assert.Equal(expectedGravity, run.Any(a => a.ActualId == GravityIIId));
    }

    [Fact]
    public void DisablingFrameworkAoeHoldsGravityOracleEarthlyStarAndLordOfCrowns()
    {
        var world = World();
        world.SetEntities([Self(), Hostile(Enemy, 3), Hostile(Enemy + 1, 4), Hostile(Enemy + 2, 5)]);
        world.SetEnemyList([Enemy, Enemy + 1, Enemy + 2]);
        world.SetGauge(new(JobGaugeKind.Astrologian, 1, null)
        {
            Astrologian = new(AstrologianCard.Balance, AstrologianCard.Arrow, AstrologianCard.Spire, AstrologianCard.Lord, AstrologianDraw.Umbral)
        });
        world.SetStatuses([
            new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 20_000, 1),
            new StatusSnapshot(world.Player.ObjectId, DiviningStatus, world.Player.ObjectId, 20_000, 1)
        ]);

        var run = Run(world, 8_000, aoeEnabled: false);

        Assert.DoesNotContain(run, a => a.ActualId is 3615u or GravityIIId or OracleId or MinorArcanaId or EarthlyStarId or StellarDetonationId);
        Assert.Contains(run, a => a.ActualId == FallMaleficId && a.TargetObjectId == Enemy);
        Assert.Contains(run, a => a.ActualId == PlayIId);
    }

    [Fact]
    public void AstralAndUmbralDrawCycleCardsAndPlayToPreferredRoles()
    {
        var dragoon = Ally(FirstAlly, 2, 100, 5, JobId.Dragoon, JobRole.MeleeDps);
        var bard = Ally(FirstAlly + 1, 3, 100, 6, JobId.Bard, JobRole.RangedDps);
        var tank = Ally(FirstAlly + 2, 4, 100, 7, JobId.Paladin, JobRole.Tank);
        var world = World(100, dragoon, bard, tank);
        world.SetStatuses([new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 25_000, 1)]);

        // 运行 65 秒覆盖起手星极抽卡（0s）与第二轮灵极抽卡（55s）。
        var run = Run(world, 65_000);

        Assert.True(run.Count(a => a.ActualId == AstralDrawId) >= 2);
        var playEvents = run.Where(a => a.ActualId == PlayIId).ToArray();
        Assert.True(playEvents.Length >= 2);
        Assert.Equal(dragoon.ObjectId, playEvents[0].TargetObjectId);
        Assert.Equal(bard.ObjectId, playEvents[1].TargetObjectId);
        Assert.Contains(run, a => a.ActualId == MinorArcanaId);
        Assert.True(world.TryGetStatus(SpearStatus, (uint)bard.ObjectId, out _) || playEvents[1].TargetObjectId == bard.ObjectId);
    }

    [Theory]
    [InlineData(true, 1, 1)]
    [InlineData(false, 0, 0)]
    public void FrameworkBurstControlsDivinationAndOracleFollowup(bool burstEnabled, int divinationCount, int oracleCount)
    {
        var world = World();
        world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0 });
        world.SetStatuses([new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 25_000, 1)]);
        var run = Run(world, 12_000, burstEnabled: burstEnabled);

        Assert.Equal(divinationCount, run.Count(a => a.ActualId == DivinationId));
        Assert.Equal(oracleCount, run.Count(a => a.ActualId == OracleId));
        if (divinationCount > 0)
        {
            var div = Assert.Single(run, a => a.ActualId == DivinationId);
            var oracle = Assert.Single(run, a => a.ActualId == OracleId);
            Assert.True(div.SubmittedAtMs >= 4_400, $"Expected opener Divination around 4.5s, fired at {div.SubmittedAtMs}ms.");
            Assert.True(oracle.SubmittedAtMs >= div.SubmittedAtMs);
        }
    }

    [Fact]
    public void LightspeedEnablesInstantFallMaleficWhileMoving()
    {
        var world = World();
        world.SetPlayer(world.Player with { IsMoving = true });
        world.SetStatuses([new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 25_000, 1)]);

        var run = Run(world, 6_000);

        Assert.Contains(run, a => a.ActualId == LightspeedId);
        Assert.Contains(run, a => a.ActualId == FallMaleficId && a.TargetObjectId == Enemy);
    }

    [Fact]
    public void GroupHealingAndEsunaWorkWithoutChangingHostileTarget()
    {
        var first = Ally(FirstAlly, 2, 60, 4, JobId.Paladin, JobRole.Tank);
        var second = Ally(FirstAlly + 1, 3, 60, 5, JobId.Dragoon, JobRole.MeleeDps);
        var third = Ally(FirstAlly + 2, 4, 62, 6, JobId.Bard, JobRole.RangedDps);
        var world = World(100, first, second, third);
        world.SetStatuses([
            new StatusSnapshot(first.ObjectId, 999, Enemy, 15_000, 1) { CanDispel = true },
            new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 25_000, 1)
        ]);

        var run = Run(world, 6_000);

        Assert.Contains(run, a => a.ActualId == EsunaId && a.TargetObjectId == first.ObjectId);
        Assert.Contains(run, a => a.ActualId is CelestialOppositionId or HeliosConjunctionId);
        Assert.False(world.TryGetStatus(999, (uint)first.ObjectId, out _));
        Assert.Equal(Enemy, world.CurrentTargetObjectId);
    }

    [Fact]
    public void EmergencySingleHealPrioritizesEssentialDignityAndBeneficII()
    {
        var critical = Ally(FirstAlly, 2, 25, 4, JobId.Paladin, JobRole.Tank);
        var world = World(100, critical);
        world.SetStatuses([new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 25_000, 1)]);

        var run = Run(world, 3_000);

        Assert.Contains(run, a => a.ActualId == EssentialDignityId && a.TargetObjectId == critical.ObjectId);
        Assert.Contains(run, a => a.ActualId == BeneficIIId && a.TargetObjectId == critical.ObjectId);
        Assert.Equal(Enemy, world.CurrentTargetObjectId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AllyMitigationUsesHostSettingIndependentlyOfHealing(bool mitigate, bool heal)
    {
        var tank = Ally(FirstAlly, 2, 50, 5, JobId.Paladin, JobRole.Tank);
        var world = World(100, tank);
        world.SetStatuses([new StatusSnapshot(Enemy, CombustIIIStatus, world.Player.ObjectId, 25_000, 1)]);

        var run = Run(world, 4_000, mitigate, heal);
        var protection = run.Where(a => a.ActualId is ExaltationId or CelestialIntersectionId).ToArray();
        var recovery = run.Where(a => a.ActualId is EssentialDignityId or BeneficIIId).ToArray();

        Assert.Equal(mitigate, protection.Length != 0);
        Assert.Equal(heal, recovery.Length != 0);
        Assert.All(protection.Concat(recovery), a => Assert.Equal(tank.ObjectId, a.TargetObjectId));
    }

    [Theory]
    [InlineData(DamageMarkerKind.MultiHitStack, false, "macrocosmos")]
    [InlineData(DamageMarkerKind.Stack, false, "collective-unconscious")]
    [InlineData(DamageMarkerKind.Stack, true, "sun-sign")]
    public void MitigationSelectsMacrocosmosCollectiveUnconsciousOrSunSign(
        DamageMarkerKind markerKind, bool hasSuntouched, string expectedKey)
    {
        InRotation(World(), mitigate: true, heal: true, (_, combat, rotation) =>
        {
            var entries = rotation.ActionCatalog.Entries
                .Where(e => e.CanonicalId is MacrocosmosId or CollectiveUnconsciousId or SunSignId or NeutralSectId);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.Astrologian,
                    IsDead = false,
                    ObjectId = 1,
                    Level = 100,
                    PositionYalms = Vector3.Zero
                },
                Statuses = hasSuntouched
                    ? new[] { new StatusSnapshot(1, SuntouchedStatus, 1, 15_000, 1) }
                    : Array.Empty<StatusSnapshot>(),
                ActionStates = entries.Select(e => default(ActionStateSnapshot) with
                {
                    ActionKey = e.Key,
                    Availability = Availability.Available,
                    CanonicalId = e.CanonicalId,
                    ResolvedId = e.CanonicalId,
                    IsUnlocked = true,
                    IsUsable = e.CanonicalId != SunSignId || hasSuntouched
                }).ToArray()
            };
            var request = new MitigationRequest(0, 0, 5_000) { MarkerKind = markerKind, MarkerTargetObjectId = 1 };
            var action = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(frame, request, combat.Snapshot.Epoch));
            Assert.Equal(expectedKey, action.ActionKey.Value);
            return true;
        });
    }

    [Fact]
    public void StandardizedCommandsRegisterCommandSpecAndExecuteCleanly()
    {
        var packageDir = PackageDirectory();
        var assemblyPath = Path.Combine(packageDir, "AstrologianAI.dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes()
            .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var rotation = package.CreateRotation(info.RotationId);
        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, LoadJobPack());
        var frozen = rotation.Freeze();

        string[] expectedCommands =
        [
            "mit.party.collective_unconscious",
            "mit.party.neutral_sect",
            "mit.party.macrocosmos",
            "mit.party.earthly_star",
            "mit.ally.exaltation",
            "mit.ally.celestial_intersection",
            "util.anti_kb"
        ];

        foreach (var cmd in expectedCommands)
        {
            Assert.Contains(cmd, manifest.CommandNames);
            Assert.True(frozen.CommandHandlers.ContainsKey(cmd), $"Missing command handler for {cmd}");
            var decl = frozen.Commands.Single(c => c.Name == cmd);
            Assert.NotNull(decl.Spec);
        }

        var tank = Ally(FirstAlly, 2, 80, 5, JobId.Paladin, JobRole.Tank);
        var frame = default(CombatFrame) with
        {
            Header = new(1, 1, 1),
            Player = default(PlayerSnapshot) with
            {
                JobId = JobId.Astrologian,
                IsDead = false,
                ObjectId = 1,
                Level = 100,
                PositionYalms = Vector3.Zero
            },
            Party = new[] { tank },
            ActionStates = frozen.ActionCatalog.Entries.Select(e => default(ActionStateSnapshot) with
            {
                ActionKey = e.Key,
                Availability = Availability.Available,
                CanonicalId = e.CanonicalId,
                ResolvedId = e.CanonicalId,
                IsUnlocked = true,
                IsUsable = true,
                IsOffCooldown = true,
                IsResourceSufficient = true
            }).ToArray()
        };

        var emptyCtx = new NamedCommandContext(0, default);
        Assert.Equal("collective-unconscious", frozen.CommandHandlers["mit.party.collective_unconscious"](frame, emptyCtx).Intent.ActionKey.Value);
        Assert.Equal("neutral-sect", frozen.CommandHandlers["mit.party.neutral_sect"](frame, emptyCtx).Intent.ActionKey.Value);
        Assert.Equal("macrocosmos", frozen.CommandHandlers["mit.party.macrocosmos"](frame, emptyCtx).Intent.ActionKey.Value);
        Assert.Equal("earthly-star", frozen.CommandHandlers["mit.party.earthly_star"](frame, emptyCtx).Intent.ActionKey.Value);
        Assert.Equal("exaltation", frozen.CommandHandlers["mit.ally.exaltation"](frame, emptyCtx).Intent.ActionKey.Value);
        Assert.Equal("celestial-intersection", frozen.CommandHandlers["mit.ally.celestial_intersection"](frame, emptyCtx).Intent.ActionKey.Value);
        Assert.Equal("surecast", frozen.CommandHandlers["util.anti_kb"](frame, emptyCtx).Intent.ActionKey.Value);
    }

    [Fact]
    public void TimelineBurstWindowsGateDivinationAndDotBlacklistSkipsDot()
    {
        var world = World();
        var timeline = new TimelineSchedule(
            30_000,
            [],
            [new TimelineDotBlacklistEntry((uint)Enemy, "blacklisted")],
            [],
            [new TimelineBurstWindow(10_000, 25_000, TimelineBurstMode.Allowed)]);
        world.SetSchedule(new FightSchedule(timeline));

        var run = Run(world, 15_000, timeline: new StaticCombatTimeline(timeline));

        Assert.DoesNotContain(run, a => a.ActualId == CombustIIIId);
        var div = Assert.Single(run, a => a.ActualId == DivinationId);
        Assert.True(div.SubmittedAtMs >= 10_000, $"Expected Divination to wait until allowed burst window at 10s, fired at {div.SubmittedAtMs}ms.");
    }

    [Fact]
    public void TimelineFightEndSkipsDotAndDetonatesEarthlyStar()
    {
        var world = World();
        world.SetStatuses([new StatusSnapshot(world.Player.ObjectId, EarthlyDominanceStatus, world.Player.ObjectId, 15_000, 1)]);
        var timeline = new TimelineSchedule(
            2_000,
            [],
            [],
            [],
            [new TimelineBurstWindow(10_000, 25_000, TimelineBurstMode.Allowed)]);
        world.SetSchedule(new FightSchedule(timeline));

        var run = Run(world, 2_000, timeline: new StaticCombatTimeline(timeline));

        Assert.DoesNotContain(run, a => a.ActualId == CombustIIIId);
        Assert.Contains(run, a => a.ActualId == StellarDetonationId);
    }

    [Fact]
    public void BuiltPackageDirectoryContainsOnlySelfContainedArtifactsAndNoForbiddenHostFiles()
    {
        var packageDir = PackageDirectory();
        var files = Directory.EnumerateFiles(packageDir, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToArray();

        Assert.Contains("AstrologianAI.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("AstrologianAI.jobpack.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("AEAssist4.ACR.Common.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("timeline-api.json", files, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.Contracts.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("AEAssist4.JobPack.Contracts.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("AEAssist4.ImGuiEx.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(files, f => f.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase));
    }

    internal static IJobPack LoadJobPack()
    {
        var path = Path.Combine(PackageDirectory(), "AstrologianAI.jobpack.dll");
        Assert.True(File.Exists(path), $"Built jobpack not found: {path}");
        var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var packType = asm.GetTypes()
            .Single(t => typeof(IJobPack).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        return (IJobPack)Activator.CreateInstance(packType)!;
    }

    internal static string PackageDirectory() =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    internal static void InstallPackageInto(string acrRootDirectory)
    {
        var sourceRoot = PackageDirectory();
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
    }

    private static SimulatedCombatWorld World(byte level = 100, params PartyMemberSnapshot[] allies)
    {
        var pack = LoadJobPack();
        JobPackRegistry.Register(pack);
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Astrologian, Level = 100, Role = JobRole.Healer });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers([.. pack.World.DamageModifiers]);
        world.SetGauge(pack.World.CreateGaugeModel().GetPayload());
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        world.SetParty(allies);
        world.SetEntities([Self(), Hostile(Enemy, 3, dummy: true), .. allies.Select(PartyEntity)]);
        return world;
    }

    private static ActionAttempt[] Run(SimulatedCombatWorld world, int duration, bool mitigate = false, bool heal = true,
        int? lucidThreshold = null, bool burstEnabled = true, bool aoeEnabled = true, ICombatTimeline? timeline = null) =>
        InRotation(world, mitigate, heal, (host, combat, _) =>
        {
            App.Resolve<Configuration>().CombatRoutine.LucidDreamingMpThresholdPercent = lucidThreshold;
            combat.IsBurstEnabled = burstEnabled;
            combat.IsAoeEnabled = aoeEnabled;
            combat.IsEnabled = true;
            for (var elapsed = 0; elapsed < duration; elapsed += 100)
            {
                world.Advance(100);
                if (world.Encounter.InCombat == true && (timeline is not null || world.Encounter.CombatElapsedMs is not null))
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
            }

            Assert.Equal(0u, world.LastFailureActionId);
            Assert.DoesNotContain(combat.Snapshot.Attempts, attempt => attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            return combat.Snapshot.Attempts.Where(a => a.State is ActionAttemptState.Confirmed or ActionAttemptState.Submitted).ToArray();
        }, timeline);

    private static T InRotation<T>(SimulatedCombatWorld world, bool mitigate, bool heal,
        Func<MockDalamudHost, ICombatRoutineService, IRotationCallbackHost, T> run, ICombatTimeline? timeline = null)
    {
        var pack = LoadJobPack();
        JobPackRegistry.Register(pack);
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
            InstallPackageInto(manager.AcrRootDirectory);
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
            JobPackRegistry.Unregister("astrologian");
            JobPacks.RegisterAll();
        }
    }

    private static PartyMemberSnapshot Ally(ulong id, byte slot, uint hp, float x,
        JobId job = JobId.Paladin, JobRole role = JobRole.Tank) =>
        new(slot, id, job, 100, hp, 100, 10_000, 10_000, hp == 0)
        { IsTargetable = true, HitboxRadiusYalms = 0.5f, PositionYalms = new Vector3(x, 0, 0), Role = role };

    private static SimEntity Self() => Entity(SimulatedPlayer.Default.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100);

    private static SimEntity Hostile(ulong id, float x, bool dummy = false) =>
        Entity(id, CombatEntityCategory.Hostile, new Vector3(x, 0, 0), 100_000, dummy);

    private static SimEntity PartyEntity(PartyMemberSnapshot member) =>
        Entity(member.ObjectId, CombatEntityCategory.PartyMember, member.PositionYalms!.Value, member.CurrentHp!.Value);

    private static SimEntity Entity(ulong id, CombatEntityCategory category, Vector3 position, uint hp, bool dummy = false) =>
        new(new(id, (uint)id, category, position, 0.5f, 0, null, false, null, null, true,
            category == CombatEntityCategory.Hostile, hp == 0, true, hp, Math.Max(100, hp),
            10_000, 10_000, null, IsDummy: dummy), $"Actor {id}");

    private sealed class ProbeSink : JobPack.IJobProbeSink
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
