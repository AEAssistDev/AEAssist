using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>经宿主加载黑魔法师 ACR 与职业定义，验证起手、循环、等级同步、AoE、减伤与命令控制面。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class BlackMageCombatRunTests
{
    private const ulong Dummy = 10;
    private const int FrameMs = 10;
    private const string PackageFolder = "BlackMageAI";
    private const string PackageAssembly = "BlackMageAI.dll";
    private const string RotationKey = "AEAssist.ACR.BlackMageAI::ai.blm";

    [Fact]
    public void FactsHashMatchesComputeFactsHash()
    {
        var pack = JobCatalog.For(JobId.BlackMage)!;
        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.BlackMage.BlackMageJobFacts", throwOnError: true)!;
        var expected = (string)factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        Assert.Equal(expected, pack.FactsHash);
    }

    [Fact]
    public void ProactiveAttackOpensWithFireIIIOnAnUnengagedTarget()
    {
        var attempts = Run(100, enemyCount: 1, duration: 5_000, startsOutOfCombat: true, proactiveAttack: true);
        Assert.Equal(152u, attempts.First().ActualId);
    }

    [Fact]
    public void UnengagedTargetIsNotAttackedByDefault()
    {
        Assert.Empty(Run(100, enemyCount: 1, duration: 5_000, startsOutOfCombat: true));
    }

    [Fact]
    public void CountdownPrecastsFireIIIAndOpensWithThunderLeyLinesTriplecastAndFlareStar()
    {
        var attempts = Run(100, enemyCount: 1, duration: 62_000, countdownMs: 15_000);
        var gcds = attempts.Where(x => x.ActionKind == ActionKind.Gcd).ToArray();
        Assert.Equal(152u, gcds[0].ActualId);
        Assert.Equal(36986u, gcds[1].ActualId);
        Assert.Contains(attempts, x => x.ActualId == 3573);
        Assert.Contains(attempts, x => x.ActualId == 7421);
        Assert.Contains(attempts, x => x.ActualId == 158);
        Assert.Contains(gcds, x => x.ActualId == 3577);
        Assert.Contains(gcds, x => x.ActualId == 36989);
        Assert.Contains(gcds, x => x.ActualId == 25797);
        Assert.Contains(gcds, x => x.ActualId == 16505);
        Assert.Contains(gcds, x => x.ActualId == 154);
        Assert.Contains(gcds, x => x.ActualId == 3576);
    }

    [Fact]
    public void SustainedCombatRepeatsManafontLeyLinesAndPolyglotWithoutFailures()
    {
        var attempts = Run(100, enemyCount: 1, duration: 185_000, countdownMs: 15_000);
        Assert.True(attempts.Count(x => x.ActualId == 36989) >= 3);
        Assert.True(attempts.Count(x => x.ActualId == 158) >= 2);
        Assert.True(attempts.Count(x => x.ActualId == 3573) >= 2);
        Assert.Contains(attempts, x => x.ActualId == 16507);
        Assert.Contains(attempts, x => x.ActualId == 25796);
    }

    [Theory]
    [InlineData(1, new uint[] { 142 })]
    [InlineData(30, new uint[] { 141, 144 })]
    [InlineData(50, new uint[] { 152, 153, 154 })]
    [InlineData(70, new uint[] { 152, 153, 3577 })]
    [InlineData(100, new uint[] { 152, 36986, 3577, 36989 })]
    public void LevelSyncSelectsUnlockedSpellsAcrossBrackets(byte level, uint[] expectedIds)
    {
        var attempts = Run(level, enemyCount: 1, duration: 38_000);
        var actualIds = attempts.Select(x => x.ActualId).ToHashSet();
        foreach (var expected in expectedIds)
            Assert.Contains(expected, actualIds);
    }

    [Fact]
    public void AoeClusterUsesHighBlizzardFreezeHighFireFlareAndFlareStar()
    {
        var attempts = Run(100, enemyCount: 3, duration: 65_000);
        var ids = attempts.Select(x => x.ActualId).ToHashSet();
        Assert.Contains(25794u, ids);
        Assert.Contains(162u, ids);
        Assert.Contains(36989u, ids);
        Assert.Contains(25795u, ids);
        Assert.Contains(159u, ids);
        Assert.Contains(36987u, ids);
        Assert.Contains(7422u, ids);
    }

    [Fact]
    public void DisableAoeSuppressesAoeSpellsOnMultiTargetPack()
    {
        var attempts = Run(100, enemyCount: 3, duration: 28_000, disableAoe: true);
        var gcds = attempts.Where(x => x.ActionKind == ActionKind.Gcd).Select(x => x.ActualId).ToArray();
        Assert.DoesNotContain(25794u, gcds);
        Assert.DoesNotContain(25795u, gcds);
        Assert.DoesNotContain(162u, gcds);
        Assert.DoesNotContain(159u, gcds);
        Assert.DoesNotContain(7422u, gcds);
        Assert.DoesNotContain(36987u, gcds);
        Assert.Contains(3577u, gcds);
    }

    [Fact]
    public void AreaFillerFindsAClusterEvenWhenTheCurrentTargetIsAlone()
    {
        var attempts = Run(100, enemyCount: 7, duration: 2_000, dutyTargeting: true, prepare: world =>
        {
            world.SetGauge(new(JobGaugeKind.BlackMage, 1, null)
            {
                BlackMage = new(3, 0, 3, 0, 0, 2_000, false, false, true, true)
            });
        });
        var foul = Assert.Single(attempts, a => a.ActualId == 7422);
        Assert.Equal(11ul, foul.TargetObjectId);
    }

    [Fact]
    public void MarkedEnemyMakesTheCloserCircleClusterIneligible()
    {
        var attempts = Run(100, enemyCount: 10, duration: 2_000, dutyTargeting: true, prepare: world =>
        {
            world.SetGauge(new(JobGaugeKind.BlackMage, 1, null)
            {
                BlackMage = new(3, 0, 3, 0, 0, 2_000, false, false, true, true)
            });
        }, inspect: world =>
        {
            Assert.Equal(Dummy, world.CurrentTargetObjectId);
            Assert.Equal(new ulong[] { 17, 18, 19 }, world.DamageLog.Where(damage => damage.SourceId == 7422)
                .Select(damage => damage.TargetObjectId).Order());
        });
        Assert.Equal(17ul, Assert.Single(attempts, a => a.ActualId == 7422).TargetObjectId);
    }

    [Fact]
    public void DotBlacklistSkipsThunderWithoutFailedActions()
    {
        var schedule = new TimelineSchedule(30_000, [], [new TimelineDotBlacklistEntry(1u)], [], []);
        var attempts = Run(100, enemyCount: 1, duration: 24_000, timeline: schedule);
        Assert.DoesNotContain(attempts, x => x.ActualId is 144 or 153 or 36986 or 7447 or 7420 or 36987);
        Assert.Contains(attempts, x => x.ActualId == 3577);
    }

    [Fact]
    public void StandardizedControlSurfaceManifestAndCommandsWork()
    {
        var pack = JobCatalog.For(JobId.BlackMage)!;
        var packageDir = PackageDirectory();
        var assemblyPath = Path.Combine(packageDir, PackageAssembly);
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes()
            .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var rotation = package.CreateRotation(info.RotationId);
        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, pack);
        var frozen = rotation.Freeze();

        Assert.Equal("ai.blm", manifest.AcrId);
        Assert.Contains("mit.party.addle", manifest.CommandNames);
        Assert.Contains("mit.self.manaward", manifest.CommandNames);
        Assert.Contains("util.anti_kb", manifest.CommandNames);
        Assert.Contains("polyglot", manifest.JobGaugeFields);
        Assert.Contains("astralSoul", manifest.JobGaugeFields);
        Assert.Contains("paradox", manifest.JobGaugeFields);

        var frame = BuildCommandFrame(frozen.ActionCatalog);
        var ctx = new NamedCommandContext(0, default);

        var addle = frozen.CommandHandlers["mit.party.addle"](frame, ctx);
        Assert.Equal(NamedCommandOutcome.Execute, addle.Outcome);
        Assert.Equal("addle", addle.Intent.ActionKey.Value);

        var manaward = frozen.CommandHandlers["mit.self.manaward"](frame, ctx);
        Assert.Equal(NamedCommandOutcome.Execute, manaward.Outcome);
        Assert.Equal("manaward", manaward.Intent.ActionKey.Value);

        var antiKb = frozen.CommandHandlers["util.anti_kb"](frame, ctx);
        Assert.Equal(NamedCommandOutcome.Execute, antiKb.Outcome);
        Assert.Equal("surecast", antiKb.Intent.ActionKey.Value);
    }

    [Fact]
    public void ManafontPendingGracePreventsBlizzardIIITransition()
    {
        var frozen = LoadFrozenRotation();
        var lifecycleCtx = new LifecycleContext(1, default);
        var resolverCtx = new ResolverContext(1, default);
        var gauge = new BlackMageGauge(1, 0, 3, 0, 5, 16_000, false, false, true, true);

        var pendingFrame = BuildResolverFrame(frozen.ActionCatalog, gauge, mp: 0, inCombat: true,
            actionOverride: state => state.ActionKey.Value == "manafont"
                ? state with { IsOffCooldown = false, CooldownDurationMs = 100_000, CooldownRemainingMs = 99_900 }
                : state);
        frozen.Update?.Invoke(pendingFrame, lifecycleCtx);
        var duringGrace = frozen.ResolverHandlers["Gcd:blackmage-gcd"](pendingFrame, resolverCtx);
        Assert.Equal(ResolverOutcome.NoDecision, duringGrace.Outcome);

        var pastGraceFrame = BuildResolverFrame(frozen.ActionCatalog, gauge, mp: 0, inCombat: true,
            nowMs: 6_000,
            actionOverride: state => state.ActionKey.Value == "manafont"
                ? state with { IsUsable = false, IsOffCooldown = false, CooldownDurationMs = 100_000, CooldownRemainingMs = 50_000 }
                : state);
        frozen.Update?.Invoke(pastGraceFrame, lifecycleCtx);
        var afterGrace = frozen.ResolverHandlers["Gcd:blackmage-gcd"](pastGraceFrame, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, afterGrace.Outcome);
        Assert.Equal("blizzard-iii", afterGrace.Intent.ActionKey.Value);
    }

    [Fact]
    public void BlizzardIVHardcastMpDelayDoesNotDoubleCastBlizzardIV()
    {
        var frozen = LoadFrozenRotation();
        var lifecycleCtx = new LifecycleContext(1, default);
        var resolverCtx = new ResolverContext(1, default);

        var frameBefore = BuildResolverFrame(frozen.ActionCatalog,
            new BlackMageGauge(2, 3, 0, 0, 0, 12_000, true, true, false, true),
            mp: 200, inCombat: true, nowMs: 5_000);
        frozen.Update?.Invoke(frameBefore, lifecycleCtx);

        var frameAfterUhGain = BuildResolverFrame(frozen.ActionCatalog,
            new BlackMageGauge(2, 3, 0, 3, 0, 7_600, true, true, false, true),
            mp: 400, inCombat: true, nowMs: 5_500);
        frozen.Update?.Invoke(frameAfterUhGain, lifecycleCtx);

        var decision = frozen.ResolverHandlers["Gcd:blackmage-gcd"](frameAfterUhGain, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, decision.Outcome);
        Assert.Equal("paradox", decision.Intent.ActionKey.Value);
    }

    [Theory]
    [InlineData(6400u, "xenoglossy")]
    [InlineData(800u, "despair")]
    public void MovementPreservesFireIvManaUntilTheFireTail(uint mp, string expected)
    {
        var frozen = LoadFrozenRotation();
        var gauge = new BlackMageGauge(1, 0, 3, 0, 2, 15_000, false, false, true, true);
        var frame = BuildResolverFrame(frozen.ActionCatalog, gauge, mp, inCombat: true, moving: true,
            actionOverride: state => state with
            {
                CastTimeMs = state.ActionKey.Value is "despair" or "xenoglossy" ? 0 : 2_000
            });
        frozen.Update?.Invoke(frame, new LifecycleContext(1, default));
        var decision = frozen.ResolverHandlers["Gcd:blackmage-gcd"](frame, new ResolverContext(1, default));
        Assert.Equal(ResolverOutcome.Execute, decision.Outcome);
        Assert.Equal(expected, decision.Intent.ActionKey.Value);
    }

    [Fact]
    public void TriplecastAndSwiftcastAreNotSpentOnEndOfFireTail()
    {
        var frozen = LoadFrozenRotation();
        var lifecycleCtx = new LifecycleContext(1, default);
        var resolverCtx = new ResolverContext(1, default);
        var gauge = new BlackMageGauge(3, 0, 3, 0, 0, 15_000, true, false, true, true);
        var frame = BuildResolverFrame(frozen.ActionCatalog, gauge, mp: 2_800, inCombat: true,
            statuses: [new(1, 737, 1, 10_000, 1)],
            canSubmitGcd: false, canSubmitOgcd: true);
        frozen.Update?.Invoke(frame, lifecycleCtx);

        var decision = frozen.ResolverHandlers["Ogcd:blackmage-ogcd"](frame, resolverCtx);
        Assert.Equal(ResolverOutcome.NoDecision, decision.Outcome);
    }

    [Fact]
    public void UmbralIceThreeTransposesBeforeFirestarterFireIII()
    {
        var frozen = LoadFrozenRotation();
        var lifecycleCtx = new LifecycleContext(1, default);
        var resolverCtx = new ResolverContext(1, default);
        var gauge = new BlackMageGauge(3, 3, 0, 3, 0, 15_000, false, true, false, true);
        var frame = BuildResolverFrame(frozen.ActionCatalog, gauge, mp: 10_000, inCombat: true,
            statuses: [new(1, 165, 1, 20_000, 1)],
            canSubmitGcd: false, canSubmitOgcd: true);
        frozen.Update?.Invoke(frame, lifecycleCtx);

        var decision = frozen.ResolverHandlers["Ogcd:blackmage-ogcd"](frame, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, decision.Outcome);
        Assert.Equal("transpose", decision.Intent.ActionKey.Value);
    }

    [Fact]
    public void PrecombatDoesNotDoubleCastFireIIIAfterPrecast()
    {
        var frozen = LoadFrozenRotation();
        var lifecycleCtx = new LifecycleContext(1, default);
        var resolverCtx = new ResolverContext(1, default);
        var gauge = new BlackMageGauge(0, 0, 3, 0, 0, 29_000, false, false, true, true);
        var frame = BuildResolverFrame(frozen.ActionCatalog, gauge, mp: 8_000, inCombat: false,
            statuses: [new(1, 3870, 1, 25_000, 1)],
            targetInCombat: true);
        frozen.Update?.Invoke(frame, lifecycleCtx);

        var decision = frozen.ResolverHandlers["Gcd:blackmage-gcd"](frame, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, decision.Outcome);
        Assert.Equal("high-thunder", decision.Intent.ActionKey.Value);
    }

    private static FrozenRotation LoadFrozenRotation()
    {
        var assemblyPath = Path.Combine(PackageDirectory(), PackageAssembly);
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes()
            .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        return package.CreateRotation(info.RotationId).Freeze();
    }

    private static CombatFrame BuildResolverFrame(
        ActionCatalog catalog,
        BlackMageGauge gauge,
        uint mp,
        bool inCombat,
        long nowMs = 5_000,
        StatusSnapshot[]? statuses = null,
        bool canSubmitGcd = true,
        bool canSubmitOgcd = false,
        bool targetInCombat = true,
        Func<ActionStateSnapshot, ActionStateSnapshot>? actionOverride = null,
        bool moving = false)
    {
        var harness = new HeadlessCombatHarness { NowMs = nowMs };
        harness.Player = new PlayerSnapshot(
            1, JobId.BlackMage, 100, Vector3.Zero, 0f, 100_000, 100_000, mp, 10_000,
            IsMoving: moving, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: inCombat, CurrentTargetObjectId: 7);
        harness.Gauge = new(JobGaugeKind.BlackMage, 1, null) { BlackMage = gauge };
        harness.Encounter = new EncounterSnapshot(inCombat, inCombat ? nowMs : null, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            7, 1, CombatEntityCategory.Hostile, new Vector3(0, 0, 5), 0.5f, 0f,
            false, false, null, null, true, true, false, targetInCombat, 10_000_000, 10_000_000, 0, 0, null));
        harness.Statuses.Clear();
        if (statuses is not null)
            harness.Statuses.AddRange(statuses);
        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));

        if (actionOverride is not null)
        {
            var overridden = captured.ActionStates.ToArray();
            for (var i = 0; i < overridden.Length; i++)
                overridden[i] = actionOverride(overridden[i]);
            captured = captured with { ActionStates = overridden };
        }

        return captured with
        {
            ExecutionWindow = new ExecutionWindow(
                GcdCycle: 1,
                GcdDurationMs: 2_380,
                GcdRemainingMs: canSubmitGcd ? 0 : 1_200,
                GcdQueueOpenMs: 500,
                AnimationLockRemainingMs: 0,
                EstimatedLatencyMs: 50,
                SafetyMarginMs: 100,
                WeaveLockBudgetMs: 600,
                WeavesThatFit: canSubmitOgcd ? 2 : 0,
                AllowedWeaves: canSubmitOgcd ? 2 : 0,
                ConfirmedWeaveCount: 0,
                SubmittedWeaveReservations: 0,
                SubmittedReservations: 0,
                RemainingWeaveCapacity: canSubmitOgcd ? 2 : 0,
                CanSubmitGcd: canSubmitGcd,
                OgcdQueueOpen: canSubmitOgcd,
                CanSubmitOgcd: canSubmitOgcd,
                SecondHalfOpen: false,
                ClosedForCycle: false)
        };
    }

    internal static string PackageDirectory() =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    internal static void InstallBlackMagePackageInto(string acrRootDirectory)
    {
        var sourceRoot = PackageDirectory();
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

    private static CombatFrame BuildCommandFrame(ActionCatalog catalog)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = new PlayerSnapshot(
            1, JobId.BlackMage, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 7);
        harness.Encounter = new EncounterSnapshot(true, 5_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            7, 1, CombatEntityCategory.Hostile, new Vector3(0, 0, 5), 0.5f, 0f,
            false, false, null, null, true, true, false, true, 10_000_000, 10_000_000, 0, 0, null));
        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));
        return captured;
    }

    private static ActionAttempt[] Run(byte level, int enemyCount, int duration, int? countdownMs = null,
        bool disableAoe = false, bool dutyTargeting = false, Action<SimulatedCombatWorld>? prepare = null,
        Action<SimulatedCombatWorld>? inspect = null, TimelineSchedule? timeline = null,
        bool startsOutOfCombat = false, bool proactiveAttack = false)
    {
        var pack = JobCatalog.For(JobId.BlackMage)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.BlackMage, Level = 100, Role = JobRole.MagicDps });
        world.SetSpellSpeed(850);
        var inCombat = !startsOutOfCombat && countdownMs is null;
        world.SetEncounter(world.Encounter with
        {
            InCombat = inCombat,
            CombatElapsedMs = inCombat ? 0 : null,
            CountdownRemainingMs = countdownMs,
            IsLevelSynced = level < 100,
            SyncedLevel = level < 100 ? level : null
        });
        var jobWorld = pack.World;
        world.DeclareRange(jobWorld.ActionsForLevel(level));
        world.DeclareDamageModifiers([.. jobWorld.DamageModifiers]);
        if (enemyCount > 0)
        {
            world.SetCurrentTarget(Dummy);
            world.SetUserTargetObservation(TargetObservationOrigin.User, Dummy, CombatEntityCategory.Hostile);
        }

        var hostiles = Enumerable.Range(0, enemyCount).Select(index => new SimEntity(
            new((ulong)index + Dummy, (uint)index + 1, CombatEntityCategory.Hostile,
                dutyTargeting ? PackPosition(index) : new Vector3(5, 0, index), 0.5f,
                0, false, false, null, null, true, true, false, inCombat, 10_000_000, 10_000_000,
                0, 0, null, IsDummy: !dutyTargeting && index == 0)
            { HasIgnoreMarker = dutyTargeting && enemyCount == 10 && index == 3 }, $"Enemy {index}"));
        var self = new SimEntity(new(world.Player.ObjectId, 0, CombatEntityCategory.Friendly, Vector3.Zero, 0.5f,
            0, false, false, null, null, true, false, false, inCombat, 100, 100, 10_000, 10_000, null), "Player");
        world.SetEntities([self, .. hostiles]);
        if (dutyTargeting)
        {
            world.SetHeader(70, 1);
            world.SetEncounter(world.Encounter with { DutyState = DutyState.InProgress });
            world.SetEnemyList(Enumerable.Range(0, enemyCount).Select(index => Dummy + (ulong)index).ToArray());
        }
        prepare?.Invoke(world);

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
                overrides.AddSingleton<ICombatTimeline>(new StaticCombatTimeline(timeline));
            }
        });

        try
        {
            var manager = App.Resolve<RotationManager>();
            InstallBlackMagePackageInto(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var settings = App.Resolve<AEAssist4.Config.Configuration>().TargetSelector;
            settings.Enabled = dutyTargeting;
            settings.KeepCurrentTarget = true;
            settings.ExcludeIgnoreMarkedTargets = true;

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;
            if (proactiveAttack)
                combat.IsProactiveAttackEnabled = true;
            combat.IsAoeEnabled = !disableAoe;
            combat.IsBurstEnabled = !dutyTargeting;

            var confirmed = new Dictionary<AttemptId, ActionAttempt>();
            for (var elapsed = 0; elapsed < duration; elapsed += FrameMs)
            {
                world.Advance(FrameMs);
                if (timeline is not null && world.Encounter.InCombat == true)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                if (countdownMs is { } countdown && elapsed < countdown && elapsed + FrameMs >= countdown)
                    world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0, CountdownRemainingMs = null });
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
                foreach (var attempt in combat.Snapshot.Attempts)
                {
                    if (attempt.State == ActionAttemptState.Confirmed)
                        confirmed.TryAdd(attempt.Id, attempt);
                }
            }

            Assert.Equal(0u, world.LastFailureActionId);
            Assert.DoesNotContain(combat.Snapshot.Attempts,
                action => action.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            inspect?.Invoke(world);
            return confirmed.Values.OrderBy(x => x.SubmittedAtMs).ToArray();
        }
        finally
        {
            core.Dispose();
        }
    }

    private static Vector3 PackPosition(int index) => index switch
    {
        0 => new(-7, 0, 0),
        1 => new(8, 0, 0), 2 => new(10, 0, 3.5f), 3 => new(10, 0, -3.5f),
        4 => new(0, 0, 8), 5 => new(0.5f, 0, 15), 6 => new(-0.5f, 0, 22),
        7 => new(0, 0, -12), 8 => new(3.5f, 0, -14), _ => new(-3.5f, 0, -14)
    };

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
