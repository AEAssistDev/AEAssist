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
using MemActionKind = AEAssist4.Framework.MemApi.NativeActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过宿主动态加载武僧职业包与 MonkAI，验证身形功力、震脚必杀技、团辅、时间轴、减伤与标准命令。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class MonkCombatRunTests
{
    private const ulong Enemy = 10;
    private const string PackageFolder = "MonkAI";
    private const string RotationKey = "AEAssist.ACR.MonkAI::ai.mnk";

    private const uint BootshineId = 53;
    private const uint TrueStrikeId = 54;
    private const uint SnapPunchId = 56;
    private const uint TwinSnakesId = 61;
    private const uint ArmOfTheDestroyerId = 62;
    private const uint MantraId = 65;
    private const uint DemolishId = 66;
    private const uint PerfectBalanceId = 69;
    private const uint RockbreakerId = 70;
    private const uint DragonKickId = 74;
    private const uint ForbiddenChakraId = 3547;
    private const uint FormShiftId = 4262;
    private const uint RiddleOfEarthId = 7394;
    private const uint RiddleOfFireId = 7395;
    private const uint BrotherhoodId = 7396;
    private const uint FourPointFuryId = 16473;
    private const uint EnlightenmentId = 16474;
    private const uint SixSidedStarId = 16476;
    private const uint SteelPeakId = 25761;
    private const uint RiddleOfWindId = 25766;
    private const uint ShadowOfTheDestroyerId = 25767;
    private const uint RisingPhoenixId = 25768;
    private const uint PhantomRushId = 25769;
    private const uint SteeledMeditationId = 36940;
    private const uint EnlightenedMeditationId = 36943;
    private const uint LeapingOpoId = 36945;
    private const uint RisingRaptorId = 36946;
    private const uint PouncingCoeurlId = 36947;
    private const uint ElixirBurstId = 36948;
    private const uint WindsReplyId = 36949;
    private const uint FiresReplyId = 36950;
    private const uint TrueNorthId = 7546;
    private const uint ArmsLengthId = 7548;
    private const uint FeintId = 7549;

    private const uint OpoOpoFormStatus = 107;
    private const uint RaptorFormStatus = 108;
    private const uint CoeurlFormStatus = 109;
    private const uint RiddleOfEarthStatus = 1179;
    private const uint RiddleOfFireStatus = 1181;
    private const uint FeintStatus = 1195;
    private const uint FormlessFistStatus = 2513;

    [Theory]
    [InlineData(5, new uint[] { BootshineId, TrueStrikeId, BootshineId }, false)]
    [InlineData(35, new uint[] { BootshineId, TwinSnakesId, DemolishId }, false)]
    [InlineData(70, new uint[] { DragonKickId, TwinSnakesId, DemolishId }, true)]
    [InlineData(100, new uint[] { DragonKickId, TwinSnakesId, DemolishId }, true)]
    public void LevelSyncChoosesAvailableFormComboAndBurstActions(byte level, uint[] expected, bool expectBurst)
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var world = World(level);
            if (level >= 50)
                world.PutOnRecast(PerfectBalanceId, 0);
            var attempts = Run(world, 10_000);
            var formGcds = attempts.Where(a => a.ActualId is BootshineId or TrueStrikeId or SnapPunchId
                or DragonKickId or TwinSnakesId or DemolishId or LeapingOpoId or RisingRaptorId or PouncingCoeurlId);
            Assert.Equal(expected, formGcds.Take(expected.Length).Select(a => a.ActualId));

            var hasRof = attempts.Any(a => a.ActualId == RiddleOfFireId);
            var hasBh = attempts.Any(a => a.ActualId == BrotherhoodId);
            Assert.Equal(expectBurst, hasRof && hasBh);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void FuryStacksAlternateBetweenBuildersAndSpenders()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var world = World(100);
            world.SetStatuses([new(world.Player.ObjectId, FormlessFistStatus, world.Player.ObjectId, 30_000, 1)]);
            world.PutOnRecast(PerfectBalanceId, 0);
            world.PutOnRecast(RiddleOfFireId, 0);
            world.PutOnRecast(BrotherhoodId, 0);
            world.PutOnRecast(RiddleOfWindId, 0);

            var attempts = Run(world, 14_500);
            var gcds = attempts.Where(a => a.ActionKind == ActionKind.Gcd).Select(a => a.ActualId).ToArray();

            // 第 1 轮：双龙脚 -> 双掌打 -> 破碎拳（积攒 1/1/2 功力）
            // 第 2 轮：猿舞连击 -> 龙颚正拳 -> 豹袭崩拳（消耗 1/1/1 功力）
            Assert.Equal(
                new[] { DragonKickId, TwinSnakesId, DemolishId, LeapingOpoId, RisingRaptorId, PouncingCoeurlId },
                gcds.Take(6));
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void PerfectBalanceBuildsLunarSolarAndPhantomRushInSequence()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var world = World(100);
            var attempts = Run(world, 85_000);

            var elixirIndex = Array.FindIndex(attempts, a => a.ActualId == ElixirBurstId);
            var phoenixIndex = Array.FindIndex(attempts, a => a.ActualId == RisingPhoenixId);
            var phantomIndex = Array.FindIndex(attempts, a => a.ActualId == PhantomRushId);

            Assert.True(elixirIndex >= 0, "Expected Elixir Burst to execute.");
            Assert.True(phoenixIndex > elixirIndex, "Expected Rising Phoenix after Elixir Burst.");
            Assert.True(phantomIndex > phoenixIndex, "Expected Phantom Rush after both Lunar and Solar Nadi are open.");
            Assert.Contains(attempts, a => a.ActualId == FiresReplyId);
            Assert.Contains(attempts, a => a.ActualId == WindsReplyId);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void ChakraSpenderFiresForbiddenChakraAtFiveAndEnlightenmentInAoe()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var single = World(100, enemies: 1);
            single.SetGauge(new(JobGaugeKind.Monk, 1, null)
            {
                Monk = new(5, MonkBeastChakra.None, MonkBeastChakra.None, MonkBeastChakra.None, MonkNadi.None, 0, 0, 0, 0)
            });
            var singleAttempts = Run(single, 3_000);
            Assert.Contains(singleAttempts, a => a.ActualId == ForbiddenChakraId && a.TargetObjectId == Enemy);

            var aoe = World(100, enemies: 4);
            aoe.SetGauge(new(JobGaugeKind.Monk, 1, null)
            {
                Monk = new(5, MonkBeastChakra.None, MonkBeastChakra.None, MonkBeastChakra.None, MonkNadi.None, 0, 0, 0, 0)
            });
            var aoeAttempts = Run(aoe, 3_000);
            Assert.Contains(aoeAttempts, a => a.ActualId == EnlightenmentId);
            Assert.Contains(aoeAttempts, a => a.ActualId == ShadowOfTheDestroyerId);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void DisablingFrameworkAoeKeepsMonkOnSingleTargetInAPack()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var attempts = RunWithFrames(World(100, enemies: 4), 12_000, (_, elapsed) =>
            {
                if (elapsed == 100)
                    App.Resolve<ICombatRoutineService>().IsAoeEnabled = false;
            });

            Assert.DoesNotContain(attempts, a => a.ActualId is ArmOfTheDestroyerId or ShadowOfTheDestroyerId
                or FourPointFuryId or RockbreakerId or EnlightenmentId
                or ElixirBurstId or RisingPhoenixId or PhantomRushId or FiresReplyId or WindsReplyId);
            Assert.Contains(attempts, a => a.ActualId is DragonKickId or LeapingOpoId);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void PrePullMeditationFormShiftAndCountdownPullExecuteInOrder()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var world = World(100);
            world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = 6_000 });

            var attempts = Run(world, 6_500, ("countdown-pull", true));
            Assert.Contains(attempts, a => a.ActualId == EnlightenedMeditationId && a.SubmittedAtMs < 6_000);
            Assert.Contains(attempts, a => a.ActualId == FormShiftId && a.SubmittedAtMs < 6_000);
            Assert.Contains(attempts, a => a.ActualId == DragonKickId && a.SubmittedAtMs is >= 5_500 and < 6_000);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void TimelineFightEndUsesSixSidedStarOnFinalGcd()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var world = World(100);
            world.SetGauge(new(JobGaugeKind.Monk, 1, null)
            {
                Monk = new(5, MonkBeastChakra.None, MonkBeastChakra.None, MonkBeastChakra.None, MonkNadi.None, 0, 0, 0, 0)
            });
            world.PutOnRecast(PerfectBalanceId, 0);
            world.PutOnRecast(RiddleOfFireId, 0);
            world.PutOnRecast(BrotherhoodId, 0);
            world.PutOnRecast(RiddleOfWindId, 0);
            world.SetEncounter(world.Encounter with { CombatElapsedMs = 100_000 });

            var schedule = new TimelineSchedule(
                lengthMs: 102_000,
                segments: [],
                dotBlacklist: [],
                targets: [],
                burstWindows: []);

            var attempts = RunWithTimeline(world, schedule, 2_000, (scenario, elapsed) =>
                scenario.SetEncounter(scenario.Encounter with { CombatElapsedMs = 100_000 + elapsed }));

            Assert.Contains(attempts, a => a.ActualId == SixSidedStarId && a.TargetObjectId == Enemy);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Theory]
    [InlineData(3f, false, false, "feint")]
    [InlineData(15f, false, false, "riddle-of-earth")]
    [InlineData(15f, true, false, "mantra")]
    [InlineData(3f, false, true, null)]
    public void PartyMitigationSelectsFeintRiddleOfEarthAndMantra(
        float distance,
        bool roeOnCd,
        bool feintCovered,
        string? expected)
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            InRotation(World(100), (_, loaded) =>
            {
                var rotation = loaded.Rotation;
                var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is FeintId or RiddleOfEarthId or MantraId);
                var frame = default(CombatFrame) with
                {
                    Header = new(500, 1, 1),
                    Player = default(PlayerSnapshot) with
                    {
                        JobId = JobId.Monk, IsDead = false, ObjectId = 1, Level = 100,
                        PositionYalms = Vector3.Zero, HitboxRadiusYalms = 0.5f
                    },
                    Party = new[]
                    {
                        new PartyMemberSnapshot(2, 20, JobId.WhiteMage, 100, 100_000, 100_000, 10_000, 10_000, false)
                        {
                            PositionYalms = new Vector3(3, 0, 0), HitboxRadiusYalms = 0.5f, IsTargetable = true
                        }
                    },
                    Entities = new[] { Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 100_000).Snapshot },
                    EnemyList = new(Availability.Available, new[] { new EnemyListEntry(Enemy, 0) }),
                    Statuses = feintCovered ? new[] { new StatusSnapshot(Enemy, FeintStatus, 11, 5_000, 1) } : Array.Empty<StatusSnapshot>(),
                    ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                    {
                        ActionKey = entry.Key,
                        Availability = Availability.Available,
                        CanonicalId = entry.CanonicalId,
                        ResolvedId = entry.CanonicalId,
                        IsUnlocked = true,
                        IsUsable = !(entry.CanonicalId == RiddleOfEarthId && roeOnCd)
                    }).ToArray()
                };

                var action = rotation.ResolveMitigation(frame, new MitigationRequest(Enemy, 1000, 2_500), 1);
                Assert.Equal(expected, action?.ActionKey.Value);
                return true;
            });
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void StandardizedCommandsAndOverlayPanesWork()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        EnsureMonkJobPackRegistered();
        try
        {
            var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
            var assemblyPath = Path.Combine(packageDir, "MonkAI.dll");
            Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
            var packageType = assembly.GetTypes().Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
            var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
            var info = Assert.Single(package.GetRotations());
            var rotation = package.CreateRotation(info.RotationId);
            var pack = JobPackRegistry.For(JobId.Monk)!;
            var manifest = AcrCapabilityExporter.FromRotation(info, rotation, pack);
            var frozen = rotation.Freeze();

            string[] expectedCommands = ["mit.party.feint", "mit.party.mantra", "mit.self.riddle_of_earth", "util.true_north", "util.anti_kb"];
            foreach (var cmd in expectedCommands)
            {
                Assert.Contains(cmd, manifest.CommandNames);
                Assert.True(frozen.CommandHandlers.ContainsKey(cmd), $"Missing command handler '{cmd}'.");
            }

            var harness = new HeadlessCombatHarness { NowMs = 5_000 };
            harness.Player = new PlayerSnapshot(
                1, JobId.Monk, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000,
                IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
                IsDead: false, InCombat: true, CurrentTargetObjectId: 7);
            harness.Encounter = new EncounterSnapshot(true, 5_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
            harness.Entities.Clear();
            harness.Entities.Add(new EntitySnapshot(7, 7, CombatEntityCategory.Hostile, new Vector3(3, 0, 0), 0.5f, 0f,
                false, false, null, null, true, true, false, true, 100_000, 100_000, 0, 0, null));
            harness.ConfigureActions(frozen.ActionCatalog.Entries.Select(static e =>
                new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

            CombatFrame frame = default;
            Assert.True(harness.Publish(f => frame = f));
            var ctx = new NamedCommandContext(0, default);

            Assert.Equal("feint", frozen.CommandHandlers["mit.party.feint"](frame, ctx).Intent.ActionKey.Value);
            Assert.Equal("mantra", frozen.CommandHandlers["mit.party.mantra"](frame, ctx).Intent.ActionKey.Value);
            Assert.Equal("riddle-of-earth", frozen.CommandHandlers["mit.self.riddle_of_earth"](frame, ctx).Intent.ActionKey.Value);
            Assert.Equal("true-north", frozen.CommandHandlers["util.true_north"](frame, ctx).Intent.ActionKey.Value);
            Assert.Equal("arms-length", frozen.CommandHandlers["util.anti_kb"](frame, ctx).Intent.ActionKey.Value);

            Assert.NotNull(frozen.Ui);
            var controlsPane = Assert.Single(frozen.Ui!.Panes, p => p.Kind == OverlayPaneKind.Controls);
            var hotkeysPane = Assert.Single(frozen.Ui.Panes, p => p.Kind == OverlayPaneKind.Hotkeys);
            Assert.Contains("auto-meditation", controlsPane.ItemKeys);
            Assert.Contains("auto-form-shift", controlsPane.ItemKeys);
            Assert.Contains("potion", controlsPane.ItemKeys);
            Assert.Equal(5, hotkeysPane.ItemKeys.Count);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    [Fact]
    public void MonkJobPackExposesGaugeFieldsAndMatchingFactsHash()
    {
        var hadMonk = JobPackRegistry.Has(JobId.Monk);
        var pack = EnsureMonkJobPackRegistered();
        try
        {
            Assert.Equal("monk", pack.Id);
            Assert.Equal(JobId.Monk, pack.Job);
            Assert.Equal(JobGaugeKind.Monk, pack.GaugeKind);

            var factsType = pack.GetType().Assembly.GetType("AEAssist4.JobPack.Monk.MonkJobFacts")!;
            var computed = (string)factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
            Assert.Equal(computed, pack.FactsHash);

            string[] expectedFields =
            [
                "chakra", "beastChakra1", "beastChakra2", "beastChakra3", "nadi",
                "opoOpoFury", "raptorFury", "coeurlFury", "blitzRemainingMs"
            ];
            Assert.Equal(expectedFields, pack.World.CustomGaugeFields.Select(f => f.Name));
            Assert.Equal(expectedFields, pack.Client.TimelineGaugeFields);

            var model = pack.World.CreateGaugeModel();
            model.SetPayload(new JobGaugePayload(JobGaugeKind.Monk, 1, null)
            {
                Monk = new MonkGauge(3, MonkBeastChakra.OpoOpo, MonkBeastChakra.Raptor, MonkBeastChakra.None, MonkNadi.Lunar, 1, 0, 2, 12_000)
            });
            Assert.True(model.TryReadCustomField(0, out var chakra) && chakra == 3);
            Assert.True(model.TryReadCustomField(4, out var nadi) && nadi == 1);
            Assert.True(model.TryReadCustomField(7, out var coeurlFury) && coeurlFury == 2);
            Assert.True(model.TryWriteCustomField(0, 5));
            Assert.False(model.TryWriteCustomField(0, 6));
            var clone = model.Clone();
            Assert.True(clone.TryReadCustomField(0, out var clonedChakra) && clonedChakra == 5);
        }
        finally
        {
            if (!hadMonk)
                JobPackRegistry.Unregister(JobId.Monk);
        }
    }

    internal static IJobPack EnsureMonkJobPackRegistered()
    {
        if (JobPackRegistry.For(JobId.Monk) is { } existing)
            return existing;

        var packPath = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder, "MonkAI.jobpack.dll");
        if (!File.Exists(packPath))
            throw new FileNotFoundException("Built Monk JobPack assembly not found.", packPath);

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(packPath);
        var packType = assembly.GetTypes().Single(t => typeof(IJobPack).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var pack = (IJobPack)Activator.CreateInstance(packType)!;
        JobPackRegistry.Register(pack);
        return pack;
    }

    internal static void InstallMonkPackage(string acrRootDirectory)
    {
        var sourceRoot = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        if (!File.Exists(Path.Combine(sourceRoot, "MonkAI.dll")))
            throw new FileNotFoundException("Built MonkAI package assembly not found.", Path.Combine(sourceRoot, "MonkAI.dll"));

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

    private static SimulatedCombatWorld World(byte level = 100, int enemies = 1, float distance = 2.5f)
    {
        var pack = EnsureMonkJobPackRegistered();
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Monk, Level = 100, Role = JobRole.MeleeDps });
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 0, IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers([.. pack.World.DamageModifiers]);
        world.SetGauge(pack.World.CreateGaugeModel().GetPayload());
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        var hostiles = Enumerable.Range(0, enemies).Select(index =>
            Entity(Enemy + (ulong)index, CombatEntityCategory.Hostile, new Vector3(distance, 0, index - (enemies > 1 ? 1 : 0)), 100_000));
        world.SetEntities([Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100), .. hostiles]);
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
            InstallMonkPackage(manager.AcrRootDirectory);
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
            JobPacks.RegisterAll();
            EnsureMonkJobPackRegistered();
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
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }
}
