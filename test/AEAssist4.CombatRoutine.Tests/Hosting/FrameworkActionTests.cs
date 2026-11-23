using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 通过正式调度入口验证框架能在没有 ACR 和敌方目标时使用共通技能。
public sealed class FrameworkActionTests
{
    private const uint SecondWind = 7541;

    [Theory]
    [InlineData(JobRole.MeleeDps, 300u, 30, true, false, 100, true, false, false, true)]
    [InlineData(JobRole.RangedDps, 300u, null, true, false, 100, true, false, false, true)]
    [InlineData(JobRole.RangedDps, 301u, 30, true, false, 100, true, false, false, false)]
    [InlineData(JobRole.RangedDps, 100u, 0, true, false, 100, true, false, false, false)]
    [InlineData(JobRole.Tank, 100u, 30, true, false, 100, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, false, false, 100, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, true, 100, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 7, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 100, false, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 100, true, true, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 100, true, false, true, false)]
    public void SchedulesSecondWindFromTheFrameworkWithoutARotation(
        JobRole role, uint hp, int? threshold, bool inCombat, bool pvp, byte syncedLevel,
        bool enabled, bool paused, bool cooldown, bool expected)
    {
        var world = new SimulatedCombatWorld();
        var job = role switch { JobRole.MeleeDps => JobId.Monk, JobRole.Tank => JobId.Warrior, _ => JobId.Bard };
        world.SetPlayer(world.Player with { Job = job, Role = role, Level = 100, CurrentHp = hp, MaxHp = 1_000 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player")]);
        world.SetCurrentTarget(null);
        world.SetEncounter(world.Encounter with { InCombat = inCombat, IsPvp = pvp, IsLevelSynced = true, SyncedLevel = syncedLevel });
        world.DeclareRange([SimulatedActionSpec.Ogcd(SecondWind, recastMs: 120_000, rangeYalms: 0) with { Level = 8 }]);
        if (cooldown)
            world.PutOnRecast(SecondWind, 0);

        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(world));
        ServiceRegistrar.Register(services);
        SimulatorEnvironment.Apply(services, world);
        services.AddSingleton(new Configuration
        {
            Probe = new ProbeSettings { Enabled = false },
            CombatRoutine = new() { IsEnabled = enabled, SecondWindHpThresholdPercent = threshold },
        });
        using var provider = services.BuildServiceProvider();
        var routine = provider.GetRequiredService<CombatRoutineService>();
        routine.IsPaused = paused;
        var hotkeys = provider.GetRequiredService<CombatRoutineHotkeys>();
        var timeline = provider.GetRequiredService<TimelineInterpreter>();
        var dispatcher = provider.GetRequiredService<IBindingDispatcher>();
        for (var frame = 0; frame < 10; frame++)
        {
            world.Advance(100);
            routine.ProcessFrame(hotkeys, timeline, dispatcher);
        }

        Assert.Null(routine.Snapshot.CurrentRotationKey);
        Assert.Equal(expected ? 1 : 0, world.ActionRequests);
        if (expected)
        {
            var attempt = Assert.Single(routine.Snapshot.Attempts);
            Assert.Equal(SecondWind, attempt.ActualId);
            Assert.Equal(world.Player.ObjectId, attempt.TargetObjectId);
            Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        }
    }
}
