using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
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
