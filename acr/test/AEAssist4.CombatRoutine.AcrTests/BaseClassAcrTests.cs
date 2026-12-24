using System.Numerics;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>九个基础职业的独立 rotation：注册元数据与 30 级无量谱帧上的 GCD 可用性。</summary>
public sealed class BaseClassAcrTests
{
    public static TheoryData<string, JobId, string, string> BaseRotations => new()
    {
        { "PaladinAI", JobId.Gladiator, "ai.gla", "Gladiator" },
        { "MonkAI", JobId.Pugilist, "ai.pgl", "Pugilist" },
        { "WarriorAI", JobId.Marauder, "ai.mrd", "Marauder" },
        { "DragoonAI", JobId.Lancer, "ai.lnc", "Lancer" },
        { "BardAI", JobId.Archer, "ai.arc", "Archer" },
        { "WhiteMageAI", JobId.Conjurer, "ai.cnj", "Conjurer" },
        { "BlackMageAI", JobId.Thaumaturge, "ai.thm", "Thaumaturge" },
        { "SummonerAI", JobId.Arcanist, "ai.acn", "Arcanist" },
        { "NinjaAI", JobId.Rogue, "ai.rog", "Rogue" },
    };

    [Theory]
    [MemberData(nameof(BaseRotations))]
    public void BaseClassRotationProducesGcdAtLevel30WithoutGauge(
        string folder, JobId job, string rotationId, string displayName)
    {
        var assemblyPath = Path.Combine(
            RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder, folder + ".dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes().Single(type =>
            typeof(IRoutinePackage).IsAssignableFrom(type) && !type.IsAbstract && !type.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations(), rotation => rotation.RotationId == new RotationId(rotationId));
        Assert.Equal(displayName, info.Name);
        Assert.Contains(job, info.SupportedJobs);
        Assert.Equal(1, info.MinLevel);
        Assert.Equal(30, info.MaxLevel);

        var frozen = package.CreateRotation(info.RotationId).Freeze();
        Assert.NotEmpty(frozen.ActionCatalog.Entries);
        Assert.NotNull(frozen.AoeTargeting);
        Assert.NotNull(frozen.Mitigation);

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
        var context = new ResolverContext(1, default);
        var executed = false;
        foreach (var registration in frozen.Resolvers.Where(static resolver => resolver.Lane == ResolverLane.Gcd))
        {
            if (!frozen.ResolverHandlers.TryGetValue(registration.Key, out var handler))
                continue;
            if (handler(frame, context).Outcome == ResolverOutcome.Execute)
            {
                executed = true;
                break;
            }
        }

        Assert.True(executed, $"{job} level 30 without gauge produced no GCD decision.");
    }
}
