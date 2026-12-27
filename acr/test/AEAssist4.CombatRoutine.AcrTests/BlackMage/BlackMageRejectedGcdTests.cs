using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>黑魔通晓技能在本地连续提交失败时，常规 GCD 仍可继续。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class BlackMageRejectedGcdTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 16507u)]
    [InlineData(3, 7422u)]
    public void RejectedPolyglotGcdYieldsToAnotherSpell(int enemyCount, uint refusedId)
    {
        const ulong targetId = 10;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.BlackMage, Level = 100, Role = JobRole.MagicDps });
        world.DeclareRange(JobCatalog.For(JobId.BlackMage)!.World.ActionsForLevel(100));
        world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 10_000 });
        world.SetCurrentTarget(targetId);
        world.SetUserTargetObservation(TargetObservationOrigin.User, targetId, CombatEntityCategory.Hostile);
        var player = new SimEntity(new(world.Player.ObjectId, 0, CombatEntityCategory.Friendly, Vector3.Zero, 0.5f,
            0, false, false, null, null, true, false, false, true, 100_000, 100_000, 10_000, 10_000, null), "Player");
        var enemies = Enumerable.Range(0, enemyCount).Select(index => new SimEntity(
            new(targetId + (ulong)index, (uint)(1 + index), CombatEntityCategory.Hostile,
                new Vector3(5, 0, index), 0.5f, 0,
                false, false, null, null, true, true, false, true, 10_000_000, 10_000_000, 0, 0, null,
                IsDummy: index == 0), $"Enemy {index}"));
        world.SetEntities([player, .. enemies]);
        world.SetGauge(new(JobGaugeKind.BlackMage, 1, null)
        {
            BlackMage = new(3, 0, 3, 3, 0, 2_000, false, false, true, true)
        });
        Assert.True(world.IsReady(refusedId));

        var rejectedAt = new List<long>();
        var remainingAtRejection = new List<float>();
        using var directory = new TemporaryDirectory();
        using var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new RecordingInput
            {
                State = new(true, false, false, false, new HashSet<int>(), false, false, false)
            });
            var simulatedActions = overrides.Select(descriptor => descriptor.ImplementationInstance)
                .OfType<MockMemApiAction>().Single();
            overrides.RemoveAll<IMemApiAction>();
            overrides.AddSingleton(DispatchProxyStub.Create<IMemApiAction>((method, args) =>
            {
                if (method.Name == nameof(IMemApiAction.TryUseAction) && args![0] is uint actualId && actualId == refusedId)
                {
                    rejectedAt.Add(world.Clock.ElapsedMs);
                    remainingAtRejection.Add(simulatedActions.GetRemainingGCDMs());
                    return ActionUseResult.Fail(ActionUseFailureKind.UseActionFailed, "Simulated local action rejection");
                }
                return method.Invoke(simulatedActions, args);
            }));
        });
        var manager = App.Resolve<RotationManager>();
        BlackMageCombatRunTests.InstallBlackMagePackageInto(manager.AcrRootDirectory);
        manager.ReloadAll();
        Assert.True(manager.SelectRotationByKey("AEAssist.ACR.BlackMageAI::ai.blm"));
        var configuration = App.Resolve<Configuration>();
        configuration.TargetSelector.Enabled = false;
        configuration.Mechanics.Enabled = false;

        var combat = App.Resolve<ICombatRoutineService>();
        combat.IsEnabled = false;
        host.MockFramework.TriggerFrame();
        combat.IsEnabled = true;
        combat.IsAoeEnabled = enemyCount > 1;
        combat.IsBurstEnabled = false;
        long? firstAlternativeAt = null;
        uint? firstAlternativeId = null;
        var sawLocalRejection = false;
        for (var frame = 0; frame < 60; frame++)
        {
            world.Advance(50);
            host.MockFramework.TriggerFrame();
            var snapshot = combat.Snapshot;
            sawLocalRejection |= snapshot.LastResult.ErrorCode == ContractErrorCode.RequestNotAccepted;
            Assert.DoesNotContain(snapshot.Attempts, attempt => attempt.ActualId == refusedId);
            if (firstAlternativeAt is null)
                foreach (var attempt in snapshot.Attempts)
                    if (attempt.ActionKind == ContractActionKind.Gcd)
                    {
                        firstAlternativeId = attempt.ActualId;
                        firstAlternativeAt = world.Clock.ElapsedMs;
                        break;
                    }
        }

        output.WriteLine($"Rejected {refusedId} at ms [{string.Join(',', rejectedAt)}], remaining GCD [{string.Join(',', remainingAtRejection)}], next GCD {firstAlternativeId} at {firstAlternativeAt} ms.");
        Assert.True(sawLocalRejection, $"Action {refusedId} returned no local rejection. Rejected requests: {rejectedAt.Count}.");
        Assert.True(firstAlternativeAt.HasValue,
            $"Action {refusedId} was rejected {rejectedAt.Count} times over 60 frames and no alternative GCD was submitted.");
        var firstAlternative = firstAlternativeAt.GetValueOrDefault();
        Assert.InRange(rejectedAt.Count, 3, 12);
        Assert.True(firstAlternative > rejectedAt[2]);
        Assert.InRange(firstAlternative - rejectedAt[0], 1L, 500L);
    }
}
