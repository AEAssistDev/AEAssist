using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>独立基础职业包：九个 rotation 的注册元数据、复用特职策略与 30 级无量谱 GCD 可用性。</summary>
public sealed class BaseClassAcrTests
{
    public static TheoryData<JobId, string, string> BaseRotations => new()
    {
        { JobId.Gladiator, "ai.gla", "Gladiator" },
        { JobId.Pugilist, "ai.pgl", "Pugilist" },
        { JobId.Marauder, "ai.mrd", "Marauder" },
        { JobId.Lancer, "ai.lnc", "Lancer" },
        { JobId.Archer, "ai.arc", "Archer" },
        { JobId.Conjurer, "ai.cnj", "Conjurer" },
        { JobId.Thaumaturge, "ai.thm", "Thaumaturge" },
        { JobId.Arcanist, "ai.acn", "Arcanist" },
        { JobId.Rogue, "ai.rog", "Rogue" },
    };

    [Fact]
    public void PackageRegistersAllBaseRotationsInOnePackage()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            Assert.Equal(new PackageId("AEAssist.ACR.BaseClassAI"), package.PackageId);
            Assert.Equal(9, package.GetRotations().Count);
            Assert.All(package.GetRotations(), rotation =>
            {
                Assert.Equal(1, rotation.MinLevel);
                Assert.Equal(30, rotation.MaxLevel);
                Assert.Single(rotation.SupportedJobs);
            });
        }
        finally
        {
            context.Unload();
        }
    }

    [Theory]
    [MemberData(nameof(BaseRotations))]
    public void BaseClassRotationProducesGcdAtLevel30WithoutGauge(
        JobId job, string rotationId, string displayName)
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var info = Assert.Single(package.GetRotations(), rotation => rotation.RotationId == new RotationId(rotationId));
            Assert.Equal(displayName, info.Name);
            Assert.Contains(job, info.SupportedJobs);
            Assert.Equal(1, info.MinLevel);
            Assert.Equal(30, info.MaxLevel);

            var frozen = package.CreateRotation(info.RotationId).Freeze();
            Assert.NotEmpty(frozen.ActionCatalog.Entries);
            Assert.NotNull(frozen.Ui);
            Assert.NotEmpty(frozen.Ui.Changelog);
            Assert.NotEmpty(frozen.Ui.Panes);
            Assert.All(frozen.Ui.Panes, pane => Assert.NotEmpty(pane.ItemKeys));
            foreach (var hotkey in frozen.Ui.Hotkeys)
            {
                Assert.Contains(frozen.ActionCatalog.Entries, entry => entry.CanonicalId == hotkey.IconActionId);
                Assert.Contains(frozen.Commands, command => command.Name == hotkey.Binding.Name);
            }

            var harness = new HeadlessCombatHarness { NowMs = 5_000 };
            harness.Gauge = null;
            harness.Player = new PlayerSnapshot(
                1, job, 30, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000,
                IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
                IsDead: false, InCombat: true, CurrentTargetObjectId: 7);
            harness.CurrentTarget = new CurrentTargetSnapshot(7);
            harness.Encounter = new EncounterSnapshot(
                InCombat: true, CombatElapsedMs: 5_000, CountdownRemainingMs: null, TerritoryId: 1, ContentId: 1,
                DutyState: DutyState.InProgress, WeatherId: 1, IsPvp: false, IsHighEndDuty: false, IsLevelSynced: false, SyncedLevel: 100);
            harness.Entities.Clear();
            harness.Entities.Add(new EntitySnapshot(
                7, 7, CombatEntityCategory.Hostile, new Vector3(2f, 0f, 0f), 0.5f, 0f,
                false, false, null, null, true, true, false, true, 100_000, 100_000, 0, 0, null));
            harness.ConfigureActions(frozen.ActionCatalog.Entries.Select(static entry =>
                new ActionSamplerEntry(entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution)).ToArray());

            CombatFrame frame = default;
            Assert.True(harness.Publish(captured => frame = captured));
            frame = frame with
            {
                AutoTrueNorthEnabled = true,
                ExecutionWindow = new ExecutionWindow(
                    GcdCycle: 1, GcdDurationMs: 2_500, GcdRemainingMs: 0, GcdQueueOpenMs: 500,
                    AnimationLockRemainingMs: 0, EstimatedLatencyMs: 50, SafetyMarginMs: 100,
                    WeaveLockBudgetMs: 600, WeavesThatFit: 0, AllowedWeaves: 0,
                    ConfirmedWeaveCount: 0, SubmittedWeaveReservations: 0, SubmittedReservations: 0,
                    RemainingWeaveCapacity: 0, CanSubmitGcd: true, OgcdQueueOpen: false,
                    CanSubmitOgcd: false, SecondHalfOpen: false, ClosedForCycle: false),
            };

            frozen.Enter?.Invoke(new LifecycleContext(1, default));
            var resolverContext = new ResolverContext(1, default);
            var executed = false;
            foreach (var registration in frozen.Resolvers.Where(static resolver => resolver.Lane == ResolverLane.Gcd))
            {
                if (!frozen.ResolverHandlers.TryGetValue(registration.Key, out var handler))
                    continue;
                if (handler(frame, resolverContext).Outcome == ResolverOutcome.Execute)
                {
                    executed = true;
                    break;
                }
            }

        Assert.True(executed, $"{job} level 30 without gauge produced no GCD decision.");
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void BaseClassCatalogsKeepLevel30ActionsAndDropHigherLevelActions()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var gladiator = package.CreateRotation(new RotationId("ai.gla")).Freeze();
            Assert.Contains(gladiator.ActionCatalog.Entries, entry => entry.Key.Value == "rage-of-halone");
            Assert.DoesNotContain(gladiator.ActionCatalog.Entries, entry => entry.Key.Value == "confiteor");

            var pugilist = package.CreateRotation(new RotationId("ai.pgl")).Freeze();
            Assert.Contains(pugilist.ActionCatalog.Entries, entry => entry.Key.Value == "demolish");
            Assert.DoesNotContain(pugilist.ActionCatalog.Entries, entry => entry.Key.Value == "masterful-blitz");

            var arcanist = package.CreateRotation(new RotationId("ai.acn")).Freeze();
            Assert.Contains(arcanist.ActionCatalog.Entries, entry => entry.Key.Value == "summon-carbuncle");
            Assert.Contains(arcanist.ActionCatalog.Entries, entry => entry.Key.Value == "outburst");
            Assert.DoesNotContain(arcanist.ActionCatalog.Entries, entry => entry.Key.Value == "summon-bahamut");

            var thaumaturge = package.CreateRotation(new RotationId("ai.thm")).Freeze();
            Assert.Contains(thaumaturge.ActionCatalog.Entries, entry => entry.Key.Value == "blizzard");
            Assert.Contains(thaumaturge.ActionCatalog.Entries, entry => entry.Key.Value == "fire");
            Assert.Contains(thaumaturge.ActionCatalog.Entries, entry => entry.Key.Value == "transpose");
            Assert.DoesNotContain(thaumaturge.ActionCatalog.Entries, entry => entry.Key.Value == "fire-iv");
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void ArcanistUsesPetGaugeWithoutRepeatedSummon()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var frozen = package.CreateRotation(new RotationId("ai.acn")).Freeze();
            var harness = CreateHarness(JobId.Arcanist, 30);
            Configure(harness, frozen);
            var gauge = new SummonerGauge(0, 0, 0, 0, false, SummonerPet.None, SummonerPetGlam.None,
                SummonerAttunement.None, false, false, false, false, false, false, false, false);
            var frame = Publish(harness, new JobGaugePayload(JobGaugeKind.Summoner, 1, null) { Summoner = gauge });
            Assert.Equal("summon-carbuncle", Resolve(frozen, ResolverLane.Gcd, frame).Intent.ActionKey.Value);

            var withPet = gauge with { HasPet = true };
            frame = Publish(harness, new JobGaugePayload(JobGaugeKind.Summoner, 1, null) { Summoner = withPet });
            var petGcd = Resolve(frozen, ResolverLane.Gcd, frame);
            Assert.NotEqual("summon-carbuncle", petGcd.Intent.ActionKey.Value);

            var attuned = withPet with
            {
                Attunement = 2,
                AttunementType = SummonerAttunement.Ifrit,
            };
            frame = Publish(harness, new JobGaugePayload(JobGaugeKind.Summoner, 1, null) { Summoner = attuned });
            Assert.StartsWith("ruby-", Resolve(frozen, ResolverLane.Gcd, frame).Intent.ActionKey.Value);

            var fester = attuned with { AetherflowStacks = 1, HasAetherflowStacks = true };
            frame = Publish(harness, new JobGaugePayload(JobGaugeKind.Summoner, 1, null) { Summoner = fester });
            Assert.Equal("fester", Resolve(frozen, ResolverLane.Ogcd, frame).Intent.ActionKey.Value);

            var drain = attuned with { AetherflowStacks = 0, HasAetherflowStacks = false };
            frame = Publish(harness, new JobGaugePayload(JobGaugeKind.Summoner, 1, null) { Summoner = drain });
            Assert.Equal("energy-drain", Resolve(frozen, ResolverLane.Ogcd, frame).Intent.ActionKey.Value);
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void ThaumaturgeUsesRealGaugeToTransposeAndEnterIce()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var frozen = package.CreateRotation(new RotationId("ai.thm")).Freeze();
            var harness = CreateHarness(JobId.Thaumaturge, 30, currentMp: 500);
            Configure(harness, frozen);
            harness.Statuses.Add(new StatusSnapshot(7, BlackMageJobFacts.ThunderStatus, 1, 20_000, 1));
            var fire = new BlackMageGauge(
                PolyglotStacks: 0, UmbralIceStacks: 0, AstralFireStacks: 1, UmbralHearts: 0,
                AstralSoulStacks: 0, EnochianRemainingMs: 0, IsParadoxActive: false,
                InUmbralIce: false, InAstralFire: true, IsEnochianActive: false);
            var frame = Publish(harness, new JobGaugePayload(JobGaugeKind.BlackMage, 1, null) { BlackMage = fire });
            Assert.Equal(ResolverOutcome.NoDecision, Resolve(frozen, ResolverLane.Gcd, frame).Outcome);
            Assert.Equal("transpose", Resolve(frozen, ResolverLane.Ogcd, frame).Intent.ActionKey.Value);

            var ice = fire with { InAstralFire = false, InUmbralIce = true, AstralFireStacks = 0, UmbralIceStacks = 1 };
            frame = Publish(harness, new JobGaugePayload(JobGaugeKind.BlackMage, 1, null) { BlackMage = ice });
            Assert.Equal("blizzard", Resolve(frozen, ResolverLane.Gcd, frame).Intent.ActionKey.Value);
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void PugilistUsesRealChakraGaugeForSteelPeak()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var frozen = package.CreateRotation(new RotationId("ai.pgl")).Freeze();
            var harness = CreateHarness(JobId.Pugilist, 30);
            Configure(harness, frozen);
            var gauge = new MonkGauge(5, MonkBeastChakra.None, MonkBeastChakra.None, MonkBeastChakra.None,
                MonkNadi.None, 0, 0, 0, 0);
            var frame = Publish(harness, new JobGaugePayload(JobGaugeKind.Monk, 1, null) { Monk = gauge });
            Assert.Equal("steel-peak", Resolve(frozen, ResolverLane.Ogcd, frame).Intent.ActionKey.Value);
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    private static HeadlessCombatHarness CreateHarness(JobId job, byte level, uint currentMp = 10_000)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = new PlayerSnapshot(
            1, job, level, Vector3.Zero, 0f, 100_000, 100_000, currentMp, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 7);
        harness.CurrentTarget = new CurrentTargetSnapshot(7);
        harness.Encounter = new EncounterSnapshot(
            InCombat: true, CombatElapsedMs: 5_000, CountdownRemainingMs: null, TerritoryId: 1, ContentId: 1,
            DutyState: DutyState.InProgress, WeatherId: 1, IsPvp: false, IsHighEndDuty: false, IsLevelSynced: false, SyncedLevel: 100);
        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            7, 7, CombatEntityCategory.Hostile, new Vector3(2f, 0f, 0f), 0.5f, 0f,
            false, false, null, null, true, true, false, true, 100_000, 100_000, 0, 0, null));
        return harness;
    }

    private static CombatFrame Publish(HeadlessCombatHarness harness, JobGaugePayload? gauge)
    {
        harness.Gauge = gauge;
        CombatFrame frame = default;
        Assert.True(harness.Publish(captured => frame = captured));
        return frame with
        {
            AutoTrueNorthEnabled = true,
            ExecutionWindow = new ExecutionWindow(
                GcdCycle: 1, GcdDurationMs: 2_500, GcdRemainingMs: 0, GcdQueueOpenMs: 500,
                AnimationLockRemainingMs: 0, EstimatedLatencyMs: 50, SafetyMarginMs: 100,
                WeaveLockBudgetMs: 600, WeavesThatFit: 1, AllowedWeaves: 1,
                ConfirmedWeaveCount: 0, SubmittedWeaveReservations: 0, SubmittedReservations: 0,
                RemainingWeaveCapacity: 1, CanSubmitGcd: true, OgcdQueueOpen: true,
                CanSubmitOgcd: true, SecondHalfOpen: false, ClosedForCycle: false),
        };
    }

    private static void Configure(HeadlessCombatHarness harness, FrozenRotation frozen)
        => harness.ConfigureActions(frozen.ActionCatalog.Entries.Select(static entry =>
            new ActionSamplerEntry(entry.Key, entry.CanonicalId, (byte)entry.Kind,
                (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution)).ToArray());

    private static ResolverResult Resolve(FrozenRotation frozen, ResolverLane lane, CombatFrame frame)
    {
        foreach (var registration in frozen.Resolvers.Where(item => item.Lane == lane))
        {
            if (frozen.ResolverHandlers.TryGetValue(registration.Key, out var handler))
                return handler(frame, new ResolverContext(1, default));
        }
        return ResolverResult.NoDecision;
    }

    private static (PackageAssemblyLoadContext Context, IRoutinePackage Package) LoadBaseClassPackage()
    {
        var assemblyPath = Path.Combine(
            RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", "BaseClassAI", "BaseClassAI.dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");
        var context = new PackageAssemblyLoadContext(assemblyPath, PackageSessionKey.Create("base-class-acr-test"));
        var assembly = context.ResolveManagedAssembly(new AssemblyName("BaseClassAI"))!;
        var packageType = assembly.GetTypes().Single(type =>
            typeof(IRoutinePackage).IsAssignableFrom(type) && !type.IsAbstract && !type.IsInterface);
        return (context, (IRoutinePackage)Activator.CreateInstance(packageType)!);
    }
}
