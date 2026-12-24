using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Jobs.Paladin;
using AEAssist4.Jobs.Summoner;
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
            Assert.NotNull(frozen.AoeTargeting);
            Assert.NotNull(frozen.Mitigation);
            Assert.NotNull(frozen.Ui);
            Assert.NotEmpty(frozen.Ui.Changelog);
            Assert.NotEmpty(frozen.StandalonePanels);
            Assert.Contains(frozen.StandalonePanels, panel => panel.TitleKey == "ai.bc.debug.title");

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

    [Theory]
    [MemberData(nameof(BaseRotations))]
    public void BaseClassActionCatalogContainsOnlyLevel30OrLowerActionsAndPotions(
        JobId job, string rotationId, string displayName)
    {
        _ = displayName;
        var mappedJob = JobBaseClassFacts.Resolve(job);
        var definition = JobCatalog.For(mappedJob);
        Assert.NotNull(definition);

        var allowed = new HashSet<uint>();
        foreach (var action in definition.World.ActionsForLevel(30))
        {
            if (action.Level > 30)
                continue;
            allowed.Add(action.ActionId);
            if (action.CanonicalId != 0)
                allowed.Add(action.CanonicalId);
            if (action.ReplacementInto != 0 && action.ReplacementMinLevel <= 30)
                allowed.Add(action.ReplacementInto);
        }

        var (context, package) = LoadBaseClassPackage();
        try
        {
            var frozen = package.CreateRotation(new RotationId(rotationId)).Freeze();
            Assert.NotEmpty(frozen.ActionCatalog.Entries);
            foreach (var entry in frozen.ActionCatalog.Entries)
            {
                Assert.True(
                    entry.Kind == ActionKind.Potion || allowed.Contains(entry.CanonicalId),
                    $"{job} catalog entry '{entry.Key.Value}' ({entry.CanonicalId}) should not be present at level 30.");
            }

            if (job == JobId.Gladiator)
            {
                Assert.Contains(
                    frozen.ActionCatalog.Entries,
                    entry => entry.CanonicalId == PaladinActions.RageOfHalone.CanonicalId);
            }

            frozen.Dispose?.Invoke();
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void ArcanistUsesOffensiveGcdWithoutGaugeAndFollowsLiveSummonerGauge()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var frozen = package.CreateRotation(new RotationId("ai.acn")).Freeze();
            var catalog = frozen.ActionCatalog.Entries.Select(static entry =>
                new ActionSamplerEntry(entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution)).ToArray();

            var noGaugeAction = RunSingleGcd(frozen, JobId.Arcanist, catalog, gauge: null, mp: 10_000);
            Assert.NotNull(noGaugeAction);
            Assert.NotEqual(SummonerActions.SummonCarbuncle.Key, noGaugeAction);

            var noPetGauge = new JobGaugePayload(JobGaugeKind.Summoner, 1, null)
            {
                Summoner = new SummonerGauge(
                    0, 0, 0, 0, false,
                    SummonerPet.None, SummonerPetGlam.None, SummonerAttunement.None,
                    false, false, false, false, false, false, false, false)
                {
                    HasPet = false,
                },
            };
            var missingPetAction = RunSingleGcd(frozen, JobId.Arcanist, catalog, noPetGauge, mp: 10_000);
            Assert.Equal(SummonerActions.SummonCarbuncle.Key, missingPetAction);

            var withPetGauge = noPetGauge with
            {
                Summoner = noPetGauge.Summoner!.Value with { HasPet = true },
            };
            var withPetAction = RunSingleGcd(frozen, JobId.Arcanist, catalog, withPetGauge, mp: 10_000);
            Assert.NotNull(withPetAction);
            Assert.NotEqual(SummonerActions.SummonCarbuncle.Key, withPetAction);

            frozen.Dispose?.Invoke();
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void ThaumaturgePreservesLiveBlackMageGaugeWhenLowMpInAstralFire()
    {
        var (context, package) = LoadBaseClassPackage();
        try
        {
            var frozen = package.CreateRotation(new RotationId("ai.thm")).Freeze();
            var catalog = frozen.ActionCatalog.Entries.Select(static entry =>
                new ActionSamplerEntry(entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution)).ToArray();

            var fireLowMpGauge = new JobGaugePayload(JobGaugeKind.BlackMage, 1, null)
            {
                BlackMage = new BlackMageGauge(
                    PolyglotStacks: 0,
                    UmbralIceStacks: 0,
                    AstralFireStacks: 1,
                    UmbralHearts: 0,
                    AstralSoulStacks: 0,
                    EnochianRemainingMs: 12_000,
                    IsParadoxActive: false,
                    InUmbralIce: false,
                    InAstralFire: true,
                    IsEnochianActive: true),
            };
            var noGaugeChosen = RunSingleGcd(frozen, JobId.Thaumaturge, catalog, gauge: null, mp: 500);
            Assert.Equal(BlackMageActions.Blizzard.Key, noGaugeChosen);

            // 有真实星极火量谱且 30 级魔泉就绪时，应等待魔泉而非被默认无属性量谱覆盖成冰结。
            var chosen = RunSingleGcd(frozen, JobId.Thaumaturge, catalog, fireLowMpGauge, mp: 500);
            Assert.Null(chosen);

            frozen.Dispose?.Invoke();
            frozen.ClearDelegates();
        }
        finally
        {
            context.Unload();
        }
    }

    private static ActionCatalogKey? RunSingleGcd(
        FrozenRotation frozen,
        JobId job,
        ActionSamplerEntry[] catalog,
        JobGaugePayload? gauge,
        uint mp)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Gauge = gauge;
        harness.Player = new PlayerSnapshot(
            1, job, 30, Vector3.Zero, 0f, 100_000, 100_000, mp, 10_000,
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
        harness.ConfigureActions(catalog);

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
        frozen.Update?.Invoke(frame, new LifecycleContext(1, default));
        foreach (var registration in frozen.Resolvers.Where(static resolver => resolver.Lane == ResolverLane.Gcd))
        {
            if (!frozen.ResolverHandlers.TryGetValue(registration.Key, out var handler))
                continue;
            var result = handler(frame, resolverContext);
            if (result.Outcome == ResolverOutcome.Execute)
                return result.Intent.ActionKey;
        }

        return null;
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
