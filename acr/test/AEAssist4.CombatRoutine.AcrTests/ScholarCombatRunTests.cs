using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过真实包加载与宿主调度验证学者从选招到提交的完整行为。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class ScholarCombatRunTests
{
    private const ulong Enemy = 10;
    private const ulong FirstAlly = 20;
    private const string PackageFolder = "ScholarAI";
    private const string RotationKey = "AEAssist.ACR.ScholarAI::ai.sch";

    [Fact]
    public void OutOfCombatSummonsEosWhenFairyMissing()
    {
        var world = World();
        world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null });
        var entities = world.Entities.ToArray();
        for (var index = 0; index < entities.Length; index++)
            if (entities[index].Snapshot.Category == CombatEntityCategory.Hostile)
                entities[index] = entities[index] with { Snapshot = entities[index].Snapshot with { InCombat = false } };
        world.SetEntities(entities);
        world.SetGauge(new(JobGaugeKind.Scholar, 1, null)
        {
            Scholar = new(0, 0, 0, ScholarDismissedFairy.None) { HasPet = false }
        });

        var run = Run(world, 3_000);

        Assert.Contains(run, a => a.ActualId == 17215u); // 朝日召唤
        Assert.DoesNotContain(run, a => a.ActualId != 17215u && a.ActionKind == ActionKind.Gcd);
    }

    [Theory]
    [InlineData(1, 17869u, 0u)]
    [InlineData(46, 17869u, 17865u)]
    [InlineData(72, 16541u, 16540u)]
    [InlineData(100, 25865u, 16540u)]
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
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void ArtOfWarIIWeighsNearbyEnemiesAtTwoPlusTargets(int enemyCount, bool expectedAoe)
    {
        var world = World();
        var enemies = Enumerable.Range(0, enemyCount).Select(index => Hostile(Enemy + (ulong)index, 3 + index)).ToArray();
        world.SetEntities([Self(), .. enemies]);
        world.SetEnemyList(enemies.Select(e => e.Snapshot.ObjectId).ToArray());
        // 已有满额蛊毒法时检验填充技能选择：2+ 目标选裂阵法（25866），单目标选极炎法（25865）。
        world.SetStatuses(enemies.Select(e => new StatusSnapshot(e.Snapshot.ObjectId, 1895, world.Player.ObjectId, 28_000, 1)).ToArray());

        var run = Run(world, 2_500);

        Assert.Equal(expectedAoe, run.Any(a => a.ActualId == 25866u && a.TargetObjectId == world.Player.ObjectId));
        if (!expectedAoe)
            Assert.Contains(run, a => a.ActualId == 25865u && a.TargetObjectId == Enemy);
    }

    [Fact]
    public void FourTargetsReceiveBiolysisBeforeArtOfWar()
    {
        var world = World();
        var enemies = Enumerable.Range(0, 4).Select(i => Hostile(Enemy + (ulong)i, 1 + i)).ToArray();
        world.SetEntities([Self(), .. enemies]);
        world.SetEnemyList(enemies.Select(e => e.Snapshot.ObjectId).ToArray());

        var run = Run(world, 14_000);

        var firstArt = run.First(a => a.ActualId == 25866u);
        foreach (var enemy in enemies)
            Assert.Contains(run, a => a.ActualId == 16540u && a.TargetObjectId == enemy.Snapshot.ObjectId
                && a.SubmittedAtMs < firstArt.SubmittedAtMs);
    }

    [Theory]
    [InlineData(100, 5, 60_000)]
    [InlineData(100, 4, 18_000)]
    [InlineData(90, 4, 60_000)]
    public void ArtOfWarWinsWhenBiolysisCannotRepayItsGcd(byte level, int count, int duration)
    {
        var world = World(level);
        var enemies = Enumerable.Range(0, count).Select(i => Hostile(Enemy + (ulong)i, 1 + i)).ToArray();
        world.SetEntities([Self(), .. enemies]);
        world.SetEnemyList(enemies.Select(e => e.Snapshot.ObjectId).ToArray());
        var timeline = new TimelineSchedule(duration, [], [], [], []);
        world.SetSchedule(new FightSchedule(timeline));

        var run = Run(world, 2_000, timeline: new StaticCombatTimeline(timeline));

        Assert.Contains(run, a => a.ActualId == 25866u);
        Assert.DoesNotContain(run, a => a.ActualId == 16540u);
    }

    [Fact]
    public void AetherflowRestoresMpAndEnergyDrainGrantsFairyGauge()
    {
        var world = World();
        world.SetPlayer(world.Player with { CurrentMp = 5_000 });
        world.DeclareParty(SimulatedPartySpec.Default);

        var run = Run(world, 20_000);

        Assert.Contains(run, a => a.ActualId == 166u); // 以太超流
        Assert.Contains(run, a => a.ActualId == 167u && a.TargetObjectId == Enemy); // 能量吸收
        Assert.Contains(run, a => a.ActualId == 7436u && a.TargetObjectId == Enemy); // 连环计
        Assert.Contains(run, a => a.ActualId == 37012u && a.TargetObjectId == Enemy); // 埋伏之毒
        Assert.True(Gauge(world).FairyGauge > 0, "Expected Energy Drain to build Fairy Gauge at Lv100.");
        Assert.True(world.PartyBuffDamage > 0, "Expected Chain Stratagem +10% crit to increase party buff damage.");
        Assert.True(world.Player.CurrentMp > 5_000, $"Expected Aetherflow (+2000 MP) to boost MP, got {world.Player.CurrentMp}.");
    }

    [Fact]
    public void MovingCastsRuinIIInsteadOfCastingBroilIV()
    {
        var world = World();
        world.SetPlayer(world.Player with { IsMoving = true });
        world.SetStatuses([new StatusSnapshot(Enemy, 1895, world.Player.ObjectId, 25_000, 1)]);

        var run = Run(world, 2_600);

        Assert.DoesNotContain(run, a => a.ActualId == 25865u);
        Assert.Contains(run, a => a.ActualId == 17870u && a.TargetObjectId == Enemy);
    }

    [Fact]
    public void GroupHealUsesFairyAndIndomAndDispelTargetsDebuff()
    {
        var first = Ally(FirstAlly, 2, 60, 4);
        var world = World(100, first, Ally(FirstAlly + 1, 3, 62, 5), Ally(FirstAlly + 2, 4, 64, 6));
        world.SetGauge(new(JobGaugeKind.Scholar, 1, null) { Scholar = new(3, 0, 0, ScholarDismissedFairy.None) { HasPet = true } });
        world.SetStatuses([new StatusSnapshot(first.ObjectId, 999, Enemy, 15_000, 1) { CanDispel = true }]);

        var run = Run(world, 6_000);

        Assert.Contains(run, a => a.ActualId == 7568u && a.TargetObjectId == first.ObjectId);
        Assert.Contains(run, a => a.ActualId is 16537u or 16543u or 3583u or 37013u);
        Assert.False(world.TryGetStatus(999, (uint)first.ObjectId, out _));
        Assert.Equal(Enemy, world.CurrentTargetObjectId);
    }

    [Fact]
    public void EmergencyTankHealUsesExcogitationAndLustrateWithoutDroppingEnemyTarget()
    {
        var tank = Ally(FirstAlly, 2, 30, 5);
        var world = World(100, tank);
        world.SetGauge(new(JobGaugeKind.Scholar, 1, null) { Scholar = new(2, 0, 0, ScholarDismissedFairy.None) { HasPet = true } });

        var run = Run(world, 4_500);

        Assert.Contains(run, a => a.ActualId is 7434u or 189u && a.TargetObjectId == tank.ObjectId);
        Assert.Equal(Enemy, world.CurrentTargetObjectId);
    }

    [Fact]
    public void DisablingFrameworkAoeHoldsArtOfWarAndBanefulImpaction()
    {
        var world = World();
        world.SetEntities([Self(), Hostile(Enemy, 3), Hostile(Enemy + 1, 4), Hostile(Enemy + 2, 5)]);
        world.SetEnemyList([Enemy, Enemy + 1, Enemy + 2]);
        world.SetStatuses([new StatusSnapshot(world.Player.ObjectId, 3882, world.Player.ObjectId, 20_000, 1)]);

        var run = Run(world, 8_000, aoeEnabled: false);

        Assert.DoesNotContain(run, a => a.ActualId is 16539u or 25866u or 37012u);
        Assert.Contains(run, a => a.ActualId == 25865u && a.TargetObjectId == Enemy);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(19)]
    [InlineData(100)]
    public void MissingFairyIsSummonedOnceEvenWithoutReadyFairyAbilities(byte level)
    {
        var world = World(level);
        world.SetGauge(new(JobGaugeKind.Scholar, 1, null) { Scholar = new(0, 0, 0, ScholarDismissedFairy.Eos) });
        var run = Run(world, 8_000, burstEnabled: false);
        Assert.Single(run, a => a.ActualId == 17215);
        Assert.True(Gauge(world).HasPet);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(100)]
    public void DissipationReturnsFairyAtExpiry(byte level)
    {
        var world = World(level);
        Assert.True(world.TryUseAction(3587, Framework.MemApi.NativeActionKind.Action,
            Framework.MemApi.ResolvedActionTarget.ForObjectId(world.Player.ObjectId)).Succeeded);
        Assert.False(Gauge(world).HasPet);
        world.Advance(29_999);
        Assert.False(Gauge(world).HasPet);
        world.Advance(1);
        Assert.True(Gauge(world).HasPet);
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, true, false)]
    public void AutoSummonEosFiresOnlyWhenFairyIsMissingAndNotDissipated(
        bool fairyAbilitiesBlocked, bool dissipated, bool petPresent, bool expectedSummon)
    {
        InRotation(World(), mitigate: false, heal: true, (_, _, rotation) =>
        {
            var entries = rotation.ActionCatalog.Entries;
            var actionStates = entries.Select(entry =>
            {
                var usable = entry.CanonicalId switch
                {
                    16537 or 16538 or 16543 or 16545 => !fairyAbilitiesBlocked && !dissipated,
                    _ => true
                };
                return default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key,
                    Availability = Availability.Available,
                    CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId,
                    IsUnlocked = true,
                    IsOffCooldown = fairyAbilitiesBlocked || entry.CanonicalId is not (16537 or 16538 or 16543 or 16545),
                    IsUsable = usable,
                    IsResourceSufficient = true
                };
            }).ToArray();

            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = new PlayerSnapshot(
                    1, JobId.Scholar, 100, Vector3.Zero, 0f,
                    100_000, 100_000, 10_000, 10_000,
                    IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
                    IsDead: false, InCombat: true, CurrentTargetObjectId: null),
                JobGauge = new(JobGaugeKind.Scholar, 1, null)
                {
                    Scholar = new(0, 0, 0, ScholarDismissedFairy.Eos)
                    {
                        HasPet = petPresent
                    }
                },
                Statuses = dissipated
                    ? new[] { new StatusSnapshot(1, 791, 1, 20_000, 1) }
                    : Array.Empty<StatusSnapshot>(),
                ActionStates = actionStates,
                ExecutionWindow = new ExecutionWindow(0, 2500, 0, 1, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, true, false, false, false, false)
            };

            var gcdKey = rotation.ResolverRegistrations.Single(r => r.Lane == ResolverLane.Gcd).Key;
            var decision = rotation.Resolve(frame, gcdKey, 1);
            if (expectedSummon)
            {
                Assert.Equal(ResolverOutcome.Execute, decision.Outcome);
                Assert.Equal("summon-eos", decision.Intent.ActionKey.Value);
            }
            else
            {
                Assert.NotEqual("summon-eos", decision.Intent.ActionKey.Value);
            }

            return true;
        });
    }

    [Fact]
    public void StandardizedCommandsAndMitigationHandlerScheduleMitigations()
    {
        var ally = Ally(FirstAlly, 2, 100, 5);
        InRotation(World(100, ally), mitigate: true, heal: true, (_, combat, rotation) =>
        {
            var expectedCommands = new[]
            {
                "mit.party.sacred_soil",
                "mit.party.expedient",
                "mit.party.fey_illumination",
                "mit.party.seraph",
                "mit.party.seraphism",
                "mit.ally.excogitation",
                "mit.ally.protraction",
                "util.anti_kb"
            };
            var pack = JobCatalog.For(JobId.Scholar)!;
            var entryAsmPath = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder, $"{PackageFolder}.dll");
            var entryAsm = AssemblyLoadContext.Default.LoadFromAssemblyPath(entryAsmPath);
            var pkgType = entryAsm.GetTypes().Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
            var pkg = (IRoutinePackage)Activator.CreateInstance(pkgType)!;
            var info = Assert.Single(pkg.GetRotations());
            var rawRotation = pkg.CreateRotation(info.RotationId);
            var manifest = AcrCapabilityExporter.FromRotation(info, rawRotation, pack);
            foreach (var cmd in expectedCommands)
            {
                Assert.Contains(cmd, manifest.CommandNames);
                Assert.Contains(rotation.NamedCommands, c => c.Name == cmd);
            }

            var states = rotation.ActionCatalog.Entries.Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key,
                Availability = Availability.Available,
                CanonicalId = entry.CanonicalId,
                ResolvedId = entry.CanonicalId,
                IsUnlocked = true,
                IsOffCooldown = true,
                IsUsable = true,
                IsResourceSufficient = true
            }).ToArray();

            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = new PlayerSnapshot(
                    1, JobId.Scholar, 100, Vector3.Zero, 0f,
                    100_000, 100_000, 10_000, 10_000,
                    IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
                    IsDead: false, InCombat: true, CurrentTargetObjectId: 7),
                Party = new[] { ally },
                JobGauge = new(JobGaugeKind.Scholar, 1, null) { Scholar = new(3, 50, 0, ScholarDismissedFairy.None) { HasPet = true } },
                ActionStates = states
            };

            var epoch = combat.Snapshot.Epoch;
            Assert.Equal("sacred-soil", rotation.InvokeNamedCommand(frame, "mit.party.sacred_soil", epoch).Intent.ActionKey.Value);
            Assert.Equal("expedient", rotation.InvokeNamedCommand(frame, "mit.party.expedient", epoch).Intent.ActionKey.Value);
            Assert.Equal("fey-illumination", rotation.InvokeNamedCommand(frame, "mit.party.fey_illumination", epoch).Intent.ActionKey.Value);
            Assert.Equal("summon-seraph", rotation.InvokeNamedCommand(frame, "mit.party.seraph", epoch).Intent.ActionKey.Value);
            Assert.Equal("seraphism", rotation.InvokeNamedCommand(frame, "mit.party.seraphism", epoch).Intent.ActionKey.Value);
            Assert.Equal("excogitation", rotation.InvokeNamedCommand(frame, "mit.ally.excogitation", epoch).Intent.ActionKey.Value);
            Assert.Equal("protraction", rotation.InvokeNamedCommand(frame, "mit.ally.protraction", epoch).Intent.ActionKey.Value);
            Assert.Equal("surecast", rotation.InvokeNamedCommand(frame, "util.anti_kb", epoch).Intent.ActionKey.Value);

            var multiHit = new MitigationRequest(0, 0, 4_000) { MarkerKind = DamageMarkerKind.MultiHitStack, MarkerTargetObjectId = ally.ObjectId };
            var multiAction = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(frame, multiHit, combat.Snapshot.Epoch));
            Assert.Equal("summon-seraph", multiAction.ActionKey.Value);
            Assert.True(multiAction.IsPreparation);
            var summoned = frame with
            {
                Header = new(1_500, 1, 1),
                JobGauge = new(JobGaugeKind.Scholar, 1, null) { Scholar = new(3, 50, 20_000, ScholarDismissedFairy.None) { HasPet = true } }
            };
            var shield = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(summoned, multiHit, epoch));
            Assert.Equal("consolation", shield.ActionKey.Value);
            Assert.False(shield.IsPreparation);

            var stack = new MitigationRequest(0, 0, 4_000) { MarkerKind = DamageMarkerKind.Stack, MarkerTargetObjectId = ally.ObjectId };
            var stackAction = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(frame, stack, combat.Snapshot.Epoch));
            Assert.Equal("sacred-soil", stackAction.ActionKey.Value);
            Assert.Equal(ActionTarget.ForLocation(ally.PositionYalms!.Value), stackAction.Target);

            return true;
        });
    }

    [Fact]
    public void SimulatedGaugeFactsHashAndProbeAreConsistent()
    {
        var pack = JobCatalog.For(JobId.Scholar)!;
        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.Scholar.ScholarJobFacts", throwOnError: true)!;
        var computed = (string)factsType.GetMethod("ComputeFactsHash")!.Invoke(null, null)!;
        Assert.Equal(pack.FactsHash, computed);

        var world = World();
        Assert.True(world.TryUseAction(166, Framework.MemApi.NativeActionKind.Action,
            Framework.MemApi.ResolvedActionTarget.ForObjectId(world.Player.ObjectId)).Succeeded);
        world.Advance(1000);
        Assert.True(world.TryUseAction(16545, Framework.MemApi.NativeActionKind.Action,
            Framework.MemApi.ResolvedActionTarget.ForObjectId(world.Player.ObjectId)).Succeeded);

        Assert.True(world.TryReadGauge(out var payload));
        Assert.True(pack.Client.TryReadTimelineField(payload, "aetherflow", out var aetherflow));
        Assert.Equal(3, aetherflow);
        Assert.True(pack.Client.TryReadTimelineField(payload, "seraphTimerMs", out var seraphMs));
        Assert.Equal(22_000, seraphMs);

        var sink = new ProbeSink();
        pack.Client.CreateProbeTracker().Observe(new() { Trigger = JobProbeTrigger.Frame, HasGauge = true, Gauge = payload }, sink);
        var line = Assert.Single(sink.Rows);
        Assert.Contains("gauge=Scholar", line);
        Assert.Contains("aetherflow=3", line);
        Assert.Contains("seraphTimerMs=22000", line);
        Assert.Contains("hasPet=1", line);
        world.Advance(22_000);
        Assert.Equal(0, Gauge(world).SeraphRemainingMs);
        Assert.True(Gauge(world).HasPet);
    }

    [Fact]
    public void TimelineBurstWindowsGateChainStratagemAndDotBlacklistSkipsBiolysis()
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

        Assert.DoesNotContain(run, a => a.ActualId == 16540u);
        var chain = Assert.Single(run, a => a.ActualId == 7436u);
        Assert.True(chain.SubmittedAtMs >= 10_000, $"Expected Chain Stratagem to wait until allowed burst window at 10s, fired at {chain.SubmittedAtMs}ms.");
    }

    internal static void InstallScholarPackage(string acrRootDirectory)
    {
        var sourceRoot = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        Assert.True(Directory.Exists(sourceRoot), $"Built package folder not found: {sourceRoot}");
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    private static ScholarGauge Gauge(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var payload));
        return Assert.IsType<ScholarGauge>(payload.Scholar);
    }

    [Fact]
    public void ReservesAetherflowAndSkipsDissipationBeforeIncomingHighRaidwideAndPreMitigatesTankBuster()
    {
        var tank = Ally(FirstAlly, 2, 100, 4);
        var timeline = new TimelineSchedule(
            60_000,
            [],
            [],
            [],
            [new TimelineBurstWindow(0, 25_000, TimelineBurstMode.Allowed)],
            [
                new TimelineEncounterEvent("tb-1", 1_000, 9001, "Buster", 2_500, 3_500,
                    TimelineEncounterEventKind.TankBuster, TimelineDamageType.Physical, TimelineEventSeverity.High),
                new TimelineEncounterEvent("rw-1", 3_000, 9002, "Heavy Raidwide", 3_000, 6_000,
                    TimelineEncounterEventKind.Raidwide, TimelineDamageType.Magical, TimelineEventSeverity.High)
            ]);
        var world = World(100, tank);
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 0 });
        world.SetGauge(new(JobGaugeKind.Scholar, 1, null) { Scholar = new(3, 0, 0, ScholarDismissedFairy.None) { HasPet = true } });

        var run = Run(world, 4_500, mitigate: true, heal: true, timeline: new StaticCombatTimeline(timeline));

        Assert.Contains(run, a => a.ActualId == 7434u && a.TargetObjectId == tank.ObjectId);
        Assert.Contains(run, a => a.ActualId == 188u);
        Assert.DoesNotContain(run, a => a.ActualId == 3587u);
        Assert.True(run.Count(a => a.ActualId == 167u) <= 2, "Expected at least 1 Aetherflow stack reserved for incoming High raidwide.");
    }

    private static SimulatedCombatWorld World(byte level = 100, params PartyMemberSnapshot[] allies)
    {
        var pack = JobCatalog.For(JobId.Scholar)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Scholar, Level = 100, Role = JobRole.Healer });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        if (level >= 4)
            world.SetGauge(new(JobGaugeKind.Scholar, 1, null) { Scholar = new(0, 0, 0, ScholarDismissedFairy.None) { HasPet = true } });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareRateModifiers([.. pack.World.RateModifiers]);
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
            var trackElapsed = world.Encounter.CombatElapsedMs == 0;
            for (var elapsed = 0; elapsed < duration; elapsed += 100)
            {
                world.Advance(100);
                if (trackElapsed)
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
            InstallScholarPackage(manager.AcrRootDirectory);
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

    private static PartyMemberSnapshot Ally(ulong id, byte slot, uint hp, float x) =>
        new(slot, id, JobId.Paladin, 100, hp, 100, 10_000, 10_000, hp == 0)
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

    /// <summary>记录测试中产生的量谱探针行。</summary>
    private sealed class ProbeSink : IJobProbeSink
    {
        public List<string> Rows { get; } = [];
        public void Append(string channel, string line) => Rows.Add(line);
    }

    /// <summary>离线帧不从键盘读取热键。</summary>
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }

    /// <summary>为学者时间轴集成单测提供静态时间轴快照。</summary>
    private sealed class StaticCombatTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }
}
