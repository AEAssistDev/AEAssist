using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Game.ClientState.Objects.Enums;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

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
    public void SelectorWaitsForDutyStartAndRecommencementBeforeAcquiringOrSwitchingTargets()
    {
        var world = World(inCombat: false);
        var waiting = world.Encounter with { DutyState = DutyState.InProgress, IsDutyStarted = false };
        var started = waiting with { IsDutyStarted = true };
        world.SetEncounter(waiting);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        var settings = provider.GetRequiredService<Configuration>().TargetSelector;
        settings.Enabled = true;

        Publish(provider, routine);
        world.Advance(1_500);
        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        world.SetEncounter(started);
        world.Advance(16);
        Publish(provider, routine);
        Assert.Equal(11UL, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);

        world.SetEncounter(waiting);
        settings.Priority = TargetSelectorPriority.HighestCurrentHp;
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        world.SetEncounter(started);
        world.Advance(16);
        Publish(provider, routine);
        Assert.Equal(12UL, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectorAcquiresOrSwitchesHardTargetWhileCasting(bool previousTargetCleared)
    {
        const uint spellId = 1;
        var world = World();
        world.Declare(SimulatedActionSpec.Gcd(spellId, castMs: 1_500));
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        provider.GetRequiredService<Configuration>().TargetSelector.Enabled = true;

        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);
        Assert.True(world.TryUseAction(spellId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(11)).Succeeded);

        world.SetEnemyList([12]);
        if (previousTargetCleared)
            world.SetCurrentTarget(null);

        world.Advance(previousTargetCleared ? 16 : 160);
        Publish(provider, routine);

        Assert.Equal(12UL, world.CurrentTargetObjectId);
        Assert.Equal(12UL, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);
        Assert.True(routine.Snapshot.LastFrame.Player.IsCasting);
        Assert.Equal(spellId, world.CastingActionId);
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

    [Theory]
    [InlineData(1290u, 1041u, 18666u, 18667u, 18668u)]
    [InlineData(1333u, 1065u, 18666u, 18667u, 18668u)]
    [InlineData(1333u, 1065u, 18670u, 18671u, 18672u)]
    [InlineData(1311u, 1063u, 18670u, 18671u, 18672u)]
    public void VengeanceDutiesSwitchBossesWhenThePlayersVengeanceChanges(
        uint territoryId, uint contentId, uint griefDataId, uint eaterDataId, uint minionDataId)
    {
        const ulong griefId = 1073754281;
        const ulong eaterId = 1073754285;
        var grief = EnemyTargetRankerTests.Enemy(griefId, 5) with { DataId = griefDataId };
        var eater = EnemyTargetRankerTests.Enemy(eaterId, 10) with { DataId = eaterDataId };
        var world = World();
        world.SetHeader(territoryId, 1);
        world.SetEncounter(world.Encounter with { ContentId = contentId });
        world.SetEntities([new(grief, "Eminent Grief"), new(eater, "Devoured Eater")]);
        world.SetEnemyList([griefId, eaterId]);
        world.SetStatuses([new(2, 4560, null, 180_000, null)]);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        provider.GetRequiredService<Configuration>().TargetSelector.Enabled = true;

        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        world.Advance(2_358);
        world.SetStatuses([new(world.Player.ObjectId, 4560, null, 180_000, null)]);
        Publish(provider, routine);
        Assert.Equal(griefId, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);

        world.Advance(21_092 - 2_358);
        world.SetStatuses([new(world.Player.ObjectId, 4559, null, 180_000, null)]);
        Publish(provider, routine);
        Assert.Equal(eaterId, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);

        world.Advance(70_607 - 21_092);
        world.SetStatuses([new(world.Player.ObjectId, 4560, null, 180_000, null)]);
        Publish(provider, routine);
        Assert.Equal(griefId, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);

        var minion = EnemyTargetRankerTests.Enemy(13, 15) with { DataId = minionDataId };
        world.SetEntities([new(grief with { CurrentHp = 1 }, "Eminent Grief"),
            new(eater, "Devoured Eater"), new(minion, "Vodoriga Minion")]);
        world.SetEnemyList([griefId, eaterId, minion.ObjectId]);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(minion.ObjectId, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);
    }

    [Theory]
    [InlineData(4542u, 11UL)]
    [InlineData(4543u, 12UL)]
    [InlineData(4544u, 13UL)]
    [InlineData(4545u, 14UL)]
    public void MesoTerminalSelectsTheAssignedHeadsmanUntilTheLocalPlayerEscapes(uint assignment, ulong expectedTarget)
    {
        var world = World();
        world.SetHeader(1292, 1);
        world.SetEncounter(world.Encounter with { ContentId = 1028 });
        world.SetEntities([
            new(EnemyTargetRankerTests.Enemy(11, 5) with { DataId = 18576 }, "Bloody Headsman"),
            new(EnemyTargetRankerTests.Enemy(12, 6) with { DataId = 18577 }, "Pale Headsman"),
            new(EnemyTargetRankerTests.Enemy(13, 7) with { DataId = 18578 }, "Ravenous Headsman"),
            new(EnemyTargetRankerTests.Enemy(14, 8) with { DataId = 18579 }, "Pestilent Headsman")
        ]);
        world.SetEnemyList([11, 12, 13, 14]);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        provider.GetRequiredService<Configuration>().TargetSelector.Enabled = true;

        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        StatusSnapshot[] captors = [new(11, 4546, null, 0, null), new(12, 4547, null, 0, null),
            new(13, 4548, null, 0, null), new(14, 4549, null, 0, null)];
        world.SetCurrentTarget(null);
        world.Advance(160);
        world.SetStatuses(captors);
        Publish(provider, routine);
        Assert.Null(world.CurrentTargetObjectId);

        var playerId = world.Player.ObjectId;
        world.Advance(160);
        world.SetStatuses([.. captors, new(playerId, assignment, null, 0, null), new(2, 4550, null, 0, null)]);
        Publish(provider, routine);
        Assert.Equal(expectedTarget, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);

        world.SetEnemyList(expectedTarget == 11 ? [12, 13, 14] : [11, 12, 13, 14]);
        world.SetCurrentTarget(null);
        world.Advance(160);
        world.SetStatuses([.. captors, new(playerId, 4550, null, 0, null)]);
        Publish(provider, routine);
        Assert.Equal(expectedTarget == 11 ? 12UL : 11UL, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);
    }

    [Fact]
    public void MesoTerminalSelectsItsNeutralHellmakerOutsideTheEnemyListAndReturnsToTheBossAfterward()
    {
        var world = World();
        world.SetHeader(1292, 1);
        world.SetEncounter(world.Encounter with { ContentId = 1028 });
        var boss = EnemyTargetRankerTests.Enemy(11, 12) with { DataId = 18579 };
        var own = EnemyTargetRankerTests.Enemy(12, 22) with
        {
            DataId = 18642, Category = CombatEntityCategory.Friendly, IsHostile = false, InCombat = false
        };
        var other = own with { ObjectId = 13, PositionYalms = new(-16, 0, 0) };
        var friendly = own with { ObjectId = 14, DataId = 10490, CurrentHp = 1 };
        var bossEntity = new SimEntity(boss, "Pestilent Headsman");
        var ownEntity = new SimEntity(own, "Own Hellmaker") { ObjectKind = ObjectKind.BattleNpc };
        var otherEntity = new SimEntity(other, "Other Hellmaker") { ObjectKind = ObjectKind.BattleNpc };
        var friendlyEntity = new SimEntity(friendly, "Friendly NPC") { ObjectKind = ObjectKind.BattleNpc };
        world.SetEntities([bossEntity, otherEntity, friendlyEntity]);
        world.SetEnemyList([11]);
        world.SetStatuses([new(world.Player.ObjectId, 4545, null, null, null)]);
        using var provider = Services(world);
        var routine = provider.GetRequiredService<CombatRoutineService>();
        provider.GetRequiredService<Configuration>().TargetSelector.Enabled = true;

        Publish(provider, routine);
        Assert.Equal(11UL, world.CurrentTargetObjectId);

        world.SetEntities([bossEntity, ownEntity, otherEntity, friendlyEntity]);
        world.SetEnemyList([]);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(12UL, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);

        world.SetEntities([bossEntity, ownEntity with { Snapshot = own with { CurrentHp = 0, IsDead = true } },
            otherEntity, friendlyEntity]);
        world.SetEnemyList([11]);
        world.Advance(160);
        Publish(provider, routine);
        Assert.Equal(11UL, routine.Snapshot.LastFrame.CurrentTarget.ObjectId);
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
            host.Condition, null!, null!, null!, world, combat, targets, null!, world.Clock, null!);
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
