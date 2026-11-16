using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 使用真实的目标适配器、DI 和发布回调验证框架内切换。
public sealed class TargetSelectorIntegrationTests
{
    [Fact]
    public void SelectorRunsWithSchedulerDisabledAndPublishesConfirmedTargetInTheSameFrame()
    {
        var world = World();
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        var settings = provider.GetRequiredService<Configuration>().TargetSelector;
        Assert.Contains(provider.GetServices<IModule>(), module => module.Info.Id == "targetselector");
        Assert.False(routine.IsEnabled);

        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        settings.Enabled = true;
        var encounter = world.Encounter;
        world.SetEncounter(encounter with { CountdownRemainingMs = 0 });
        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        world.SetEncounter(encounter with { IsBetweenAreas = true });
        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        world.SetEncounter(encounter);
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);
        var frame = routine.Snapshot.LastFrame;
        Assert.Equal(world.CurrentTargetObjectId, frame.CurrentTarget.ObjectId);
        Assert.Equal(world.CurrentTargetObjectId, frame.Player.CurrentTargetObjectId);

        world.SetCurrentTarget(12);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(12UL, world.CurrentTargetObjectId);
        world.Advance(1_250);
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);
    }

    [Fact]
    public void MasterSwitchEnablesAcquisitionAndPriorityChangesOutsideCombat()
    {
        var world = World(inCombat: false);
        world.SetEnemyList([]);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        var settings = provider.GetRequiredService<Configuration>().TargetSelector;
        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        settings.Enabled = true;
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        settings.Priority = TargetSelectorPriority.HighestCurrentHp;
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(12UL, world.CurrentTargetObjectId);

        settings.Enabled = false;
        world.SetCurrentTarget(null);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);
    }

    [Fact]
    public void LiveSetterRejectsChangedCurrentTargetAndRecycledEntityIdentity()
    {
        var world = World();
        using var provider = Services(world);
        var targets = provider.GetRequiredService<IMemApiTarget>();
        world.SetCurrentTarget(12);

        Assert.False(targets.TrySetHostileTarget(11, 11, null));
        Assert.False(targets.TrySetHostileTarget(11, 42, 12));
        Assert.Equal(12UL, world.CurrentTargetObjectId);
        Assert.True(targets.TrySetHostileTarget(11, 11, 12));
        Assert.Equal(11UL, world.CurrentTargetObjectId);
    }

    [Theory]
    [InlineData(false, 11UL)]
    [InlineData(true, 12UL)]
    public void ExcludeTrainingDummiesUsesThePublishedDummyFlag(bool exclude, ulong expectedTarget)
    {
        var world = World();
        world.SetEntities([
            new(EnemyTargetRankerTests.Enemy(11, 5) with { IsDummy = true }, "Training dummy"),
            new(EnemyTargetRankerTests.Enemy(12, 12) with { IsDummy = false }, "Enemy")
        ]);
        using var provider = Services(world);
        var settings = provider.GetRequiredService<Configuration>().TargetSelector;
        Assert.False(settings.ExcludeTrainingDummies);
        settings.Enabled = true;
        settings.ExcludeTrainingDummies = exclude;

        Publish(provider, provider.GetRequiredService<CombatRoutineService>());

        Assert.Equal(expectedTarget, world.CurrentTargetObjectId);
    }

    [Fact]
    public void OptionsKeepAManuallySelectedDummyAndSkipItAfterTheTargetIsCleared()
    {
        var world = World();
        world.SetEntities([
            new(EnemyTargetRankerTests.Enemy(11, 5) with { IsDummy = true }, "Training dummy"),
            new(EnemyTargetRankerTests.Enemy(12, 12) with { IsDummy = false }, "Enemy")
        ]);
        world.SetCurrentTarget(11);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        var settings = provider.GetRequiredService<Configuration>().TargetSelector;
        settings.Enabled = settings.ExcludeTrainingDummies = settings.KeepCurrentTarget = true;

        Publish(provider, routine);
        world.Advance(1_500);
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        world.SetCurrentTarget(null);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(12UL, world.CurrentTargetObjectId);
    }

    [Theory]
    [InlineData(true, 12UL)]
    [InlineData(false, 12UL)]
    [InlineData(true, 999UL)]
    [InlineData(false, 999UL)]
    public void KeepCurrentTargetWaitsForAnEmptySlotAndAlsoKeepsAutomaticTargets(bool inCombat, ulong currentTarget)
    {
        var world = World(inCombat);
        world.SetCurrentTarget(currentTarget);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        var settings = provider.GetRequiredService<Configuration>().TargetSelector;
        Assert.False(settings.KeepCurrentTarget);
        settings.Enabled = true;
        settings.KeepCurrentTarget = true;

        Publish(provider, routine);
        world.Advance(1_500);
        Publish(provider, routine);
        Assert.Equal(currentTarget, world.CurrentTargetObjectId);

        world.SetCurrentTarget(null);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        settings.Priority = TargetSelectorPriority.HighestCurrentHp;
        world.Advance(1_500);
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        settings.KeepCurrentTarget = false;
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(12UL, world.CurrentTargetObjectId);
    }

    [Fact]
    public void ProgrammaticTargetDoesNotOverwriteTheLastManualTarget()
    {
        var world = World();
        var host = new MockDalamudHost(world);
        var combat = new MemApiCombat(host.ObjectTable, host.DataManager, host.CommandManager);
        var targets = new MemApiTarget(host.TargetManager, host.ObjectTable, new MockTargetFacts(world), combat);
        var source = new MemApiCombatFrameSnapshotSource(
            host.ClientState, host.PlayerState, host.ObjectTable, host.PartyList, host.TargetManager,
            host.Condition, null!, null!, null!, world, combat, targets, null!, world.Clock);
        var header = source.ReadHeader(world.MonotonicTimeMs);
        var memory = new TargetMemory();

        Assert.False(source.TryReadUserTargetObservation(out _));
        world.SetCurrentTarget(12);
        Assert.True(source.TryReadUserTargetObservation(out var user));
        memory.Observe(user, header.TerritoryId, header.RuntimeSessionId);

        Assert.True(targets.TrySetHostileTarget(11, 11, 12));
        source.OnProgrammaticTargetSelected(11);
        Assert.False(source.TryReadUserTargetObservation(out _));
        Assert.Equal(12UL, memory.Snapshot.Hostile?.ObjectId);

        // 再次手动选回同一个敌人仍然是新观察。
        world.SetCurrentTarget(12);
        Assert.True(source.TryReadUserTargetObservation(out var selectedAgain));
        Assert.Equal(TargetObservationOrigin.User, selectedAgain.Origin);
        Assert.Equal(12UL, selectedAgain.ObjectId);
    }

    private static SimulatedCombatWorld World(bool inCombat = true)
    {
        var world = new SimulatedCombatWorld();
        world.SetCurrentTarget(null);
        world.SetEntities([
            new(EnemyTargetRankerTests.Enemy(11, 5, hp: 50) with { InCombat = inCombat }, "Near"),
            new(EnemyTargetRankerTests.Enemy(12, 12) with { InCombat = inCombat }, "Far")
        ]);
        world.SetEnemyList([11, 12]);
        world.SetEncounter(default(EncounterSnapshot) with { InCombat = inCombat, IsPvp = false });
        return world;
    }

    private static ServiceProvider Services(SimulatedCombatWorld world)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(world));
        ServiceRegistrar.Register(services);
        SimulatorEnvironment.Apply(services, world);
        services.AddSingleton(new Configuration { Probe = new ProbeSettings { Enabled = false } });
        return services.BuildServiceProvider();
    }

    private static void Publish(ServiceProvider provider, CombatRoutineService routine) =>
        routine.ProcessFrame(provider.GetRequiredService<CombatRoutineHotkeys>(),
            provider.GetRequiredService<TimelineInterpreter>(), provider.GetRequiredService<IBindingDispatcher>());
}
