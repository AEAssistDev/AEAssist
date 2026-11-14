using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using AEAssist4.Simulator;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AEAssist4.CombatRoutine.Ai.MachinistJobFacts;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过生产包加载、决策、提交与确认验收机工的单体循环和等级同步。</summary>
[Collection("CoreLogger Dalamud sink")]
public sealed class MachinistCombatRunTests
{
    private const ulong DummyId = 10;
    private const string PackageFolder = "AEAssist.ACR.MachinistAI";
    private const string RotationKey = PackageFolder + "::ai.mch";
    private static readonly uint[] ComboActions = [SplitShot, SlugShot, CleanShot, HeatedSplitShot, HeatedSlugShot, HeatedCleanShot];

    [Fact]
    public void RunsTheSingleTargetLoopThroughTheProductionScheduler()
    {
        var free = Run(120_000, enableBurst: true);
        var repeated = Run(120_000, enableBurst: true);
        Assert.Equal(free, repeated);

        var gcds = free.Where(x => x.Kind == SimulatedActionKind.Gcd).ToArray();
        Assert.True(gcds.Length >= 48, $"GCDs: {gcds.Length}. Trace: {string.Join(", ", free.Select(x => $"{x.Id}@{x.Ms}"))}");
        Assert.Equal(new[] { HeatedSplitShot, HeatedSlugShot, HeatedCleanShot },
            gcds.Where(x => x.Id is HeatedSplitShot or HeatedSlugShot or HeatedCleanShot).Take(3).Select(x => x.Id));
        foreach (var required in new[] { Drill, AirAnchor, ChainSaw, Excavator, FullMetalField, BlazingShot,
                     BarrelStabilizer, Hypercharge, Wildfire, AutomatonQueen, Reassemble, DoubleCheck, Checkmate })
            Assert.True(free.Any(x => x.Id == required), $"Missing action {required}.");

        var wildfire = free.First(x => x.Id == Wildfire);
        Assert.Equal(6, gcds.Count(x => x.Ms > wildfire.Ms && x.Ms < wildfire.Ms + WildfireDurationMs));

        var firstHeat = Array.FindIndex(free, x => x.Id == Hypercharge);
        var fiveGcds = free.Skip(firstHeat + 1).Where(x => x.Kind == SimulatedActionKind.Gcd).Take(5).ToArray();
        Assert.Equal(Enumerable.Repeat(BlazingShot, 5), fiveGcds.Select(x => x.Id));
        for (var i = 1; i < fiveGcds.Length; i++)
            Assert.InRange(fiveGcds[i].Ms - fiveGcds[i - 1].Ms, BlazingGcdMs, BlazingGcdMs + 100);

        var held = Run(120_000, enableBurst: false);
        Assert.DoesNotContain(held, x => x.Id is Wildfire or BarrelStabilizer or Reassemble);
        Assert.Contains(held, x => x.Id == Drill);
        Assert.Contains(held, x => x.Id == DoubleCheck);
        Assert.Contains(held, x => x.Id == Hypercharge);
        Assert.Contains(held, x => x.Id == AutomatonQueen);
    }

    [Theory]
    [InlineData(28_000, 0, AirAnchor, FullMetalField)]
    [InlineData(2_000, 0, FullMetalField, AirAnchor)]
    [InlineData(28_000, 2_000, FullMetalField, AirAnchor)]
    public void FitsAirAnchorAndFullMetalIntoTheBurstWithoutLosingWildfireHits(
        long fullMetalRemainingMs, long airAnchorRemainingMs, uint firstGcd, uint secondGcd)
    {
        var trace = Run(18_000, enableBurst: true, prepare: world =>
        {
            // 复现两分钟爆发中的抉择：刚插枪管加热，野火与回转飞锯即将转好。
            var playerId = SimulatedPlayer.Default.ObjectId;
            world.SetStatuses([
                new StatusSnapshot(playerId, FullMetalMachinist, playerId, fullMetalRemainingMs, 0),
                new StatusSnapshot(playerId, Hypercharged, playerId, ReadyDurationMs, 0),
            ]);
            world.PutOnRecast(BarrelStabilizer, 2_000);
            world.PutOnRecast(Drill, DrillRecastMs - 5_000);
            world.PutOnRecast(Reassemble, 0);
            world.PutOnRecast(AirAnchor, AirAnchorRecastMs - airAnchorRemainingMs);
            world.PutOnRecast(ChainSaw, ChainSawRecastMs - 2_400);
            world.PutOnRecast(Wildfire, BurstRecastMs - 5_100);
            world.PutOnRecast(SplitShot, BaseGcdMs - 150);
        });

        var gcds = trace.Where(x => x.Kind == SimulatedActionKind.Gcd).ToArray();
        Assert.Equal(new[] { firstGcd, secondGcd }, gcds.Take(2).Select(x => x.Id));
        Assert.InRange(gcds[0].Ms, 150, 250);
        Assert.InRange(gcds[1].Ms - gcds[0].Ms, BaseGcdMs, BaseGcdMs + 100);
        var wildfire = Assert.Single(trace, x => x.Id == Wildfire);
        Assert.InRange(wildfire.Ms, 5_100, 6_500);
        Assert.Equal(6, gcds.Count(x => x.Ms > wildfire.Ms && x.Ms < wildfire.Ms + WildfireDurationMs));
    }

    [Fact]
    public void DrillConsumesOneChargeAndSharesOnlyTheGlobalLockoutWithFiller()
    {
        var world = new SimulatedCombatWorld();
        Seed(world);
        world.Advance(BaseGcdMs);
        var target = ResolvedActionTarget.ForObjectId(DummyId);
        Assert.True(world.TryUseAction(Drill, MemActionKind.Action, target).Succeeded);
        Assert.Equal(1u, world.CurrentCharges(Drill));
        Assert.Equal(BaseGcdMs, world.GetRemainingGCDMs());
        Assert.Equal(BaseGcdMs, world.GetCooldownMs(HeatedSplitShot));
        Assert.Equal(BaseGcdMs, world.GetCooldownMs(Drill));
        world.Advance(BaseGcdMs);
        Assert.True(world.TryUseAction(Drill, MemActionKind.Action, target).Succeeded);
        Assert.Equal(0u, world.CurrentCharges(Drill));
        world.Advance(BaseGcdMs);
        Assert.True(world.TryUseAction(HeatedSplitShot, MemActionKind.Action, target).Succeeded);
        Assert.True(world.GetCooldownMs(Drill) > BaseGcdMs);
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.Equal(ComboHeat, gauge.Machinist!.Value.Heat);
    }

    // 每个动作或特性解锁前后都跑生产包，并纳入常见的训练假人挑战等级。
    public static IEnumerable<object[]> SyncLevels()
        => new byte[] { 1, 2, 3, 4, 9, 10, 14, 15, 25, 26, 29, 30, 34, 35, 39, 40, 44, 45, 49, 50,
            53, 54, 57, 58, 59, 60, 63, 64, 65, 66, 67, 68, 70, 73, 74, 75, 76, 79, 80, 83, 84,
            89, 90, 91, 92, 93, 94, 95, 96, 99, 100 }.Select(level => new object[] { level });

    [Theory]
    [MemberData(nameof(SyncLevels))]
    public void UsesTheSkillsAndComboForTheEffectiveLevel(byte level)
    {
        var trace = Run(120_000, enableBurst: true, level, hasGauge: level >= 30);
        var gcds = trace.Where(x => x.Kind == SimulatedActionKind.Gcd).ToArray();
        Assert.True(gcds.Length >= 47, $"Lv.{level}: {gcds.Length} GCDs.");

        var combo = new List<uint> { level >= 54 ? HeatedSplitShot : SplitShot };
        if (level >= 2)
            combo.Add(level >= 60 ? HeatedSlugShot : SlugShot);
        if (level >= 26)
            combo.Add(level >= 64 ? HeatedCleanShot : CleanShot);
        var fillers = gcds.Where(x => ComboActions.Contains(x.Id)).Select(x => x.Id).ToArray();
        Assert.True(fillers.Length >= combo.Count * 2);
        Assert.Equal(Enumerable.Range(0, fillers.Length).Select(i => combo[i % combo.Count]), fillers);

        var expected = new HashSet<uint>(combo);
        if (level >= 4) expected.Add(level >= 76 ? AirAnchor : HotShot);
        if (level >= 10) expected.Add(Reassemble);
        if (level >= 15) expected.Add(level >= 92 ? DoubleCheck : GaussRound);
        if (level >= 30) expected.Add(Hypercharge);
        if (level >= 35) expected.Add(level >= 68 ? BlazingShot : HeatBlast);
        if (level >= 40) expected.Add(level >= 80 ? AutomatonQueen : RookAutoturret);
        if (level >= 45) expected.Add(Wildfire);
        if (level >= 50) expected.Add(level >= 92 ? Checkmate : Ricochet);
        if (level >= 58) expected.Add(Drill);
        if (level >= 66) expected.Add(BarrelStabilizer);
        if (level >= 90) expected.Add(ChainSaw);
        if (level >= 96) expected.Add(Excavator);
        if (level >= 100) expected.Add(FullMetalField);
        Assert.Equal(expected.Order(), trace.Select(x => x.Id).Distinct().Order());

        if (level >= 35)
        {
            var firstHeat = Array.FindIndex(trace, x => x.Id == Hypercharge);
            var nextFive = trace.Skip(firstHeat + 1).Where(x => x.Kind == SimulatedActionKind.Gcd).Take(5);
            Assert.Equal(Enumerable.Repeat(level >= 68 ? BlazingShot : HeatBlast, 5), nextFive.Select(x => x.Id));
        }
        if (level >= 45)
        {
            var wildfire = trace.First(x => x.Id == Wildfire);
            Assert.Equal(6, gcds.Count(x => x.Ms > wildfire.Ms && x.Ms < wildfire.Ms + WildfireDurationMs));
        }
    }

    [Theory]
    [InlineData(58, 1, 2, 1)]
    [InlineData(73, 1, 2, 1)]
    [InlineData(74, 1, 3, 1)]
    [InlineData(83, 1, 3, 1)]
    [InlineData(84, 1, 3, 2)]
    [InlineData(93, 1, 3, 2)]
    [InlineData(94, 2, 3, 2)]
    public void EffectiveLevelSetsTheChargeCaps(byte level, int drill, int chargeShot, int reassemble)
    {
        var world = new SimulatedCombatWorld();
        Seed(world, level);
        Assert.Equal(drill, world.MaxCharges(Drill));
        Assert.Equal(chargeShot, world.MaxCharges(GaussRound));
        Assert.Equal(chargeShot, world.MaxCharges(Ricochet));
        Assert.Equal(reassemble, world.MaxCharges(Reassemble));
    }

    [Fact]
    public void MissingGaugeDoesNotBlockLearnedAttacks()
    {
        var trace = Run(15_000, enableBurst: true, level: 60, hasGauge: false);
        Assert.Contains(trace, x => x.Id == HeatedSplitShot);
        Assert.Contains(trace, x => x.Id == HeatedSlugShot);
        Assert.Contains(trace, x => x.Id == CleanShot);
        Assert.Contains(trace, x => x.Id == GaussRound);
        Assert.DoesNotContain(trace, x => x.Id is Hypercharge or RookAutoturret);
    }

    private static (long Ms, uint Id, SimulatedActionKind Kind)[] Run(
        int durationMs, bool enableBurst, byte level = MaxLevel, bool hasGauge = true,
        Action<SimulatedCombatWorld>? prepare = null)
    {
        var world = new SimulatedCombatWorld();
        Seed(world, level, hasGauge);
        prepare?.Invoke(world);
        var host = new MockDalamudHost(world);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        var manager = App.Resolve<RotationManager>();
        PackageSessionTests.TestPackage.FromMachinist().InstallInto(manager.AcrRootDirectory, PackageFolder);
        manager.ReloadAll();
        Assert.True(manager.SelectRotationByKey(RotationKey));
        var combat = App.Resolve<ICombatRoutineService>();
        combat.IsEnabled = false;
        host.MockFramework.TriggerFrame();
        var ui = Assert.IsAssignableFrom<IRotationUiSession>(App.Resolve<IRotationUiService>().Current);
        Assert.True(ui.SetControl("burst", SettingValue.FromBool(enableBurst)));
        ui.PublishFrame();
        Assert.Equal(enableBurst, ui.ContractSettings["burst"].Bool);
        combat.IsEnabled = true;

        var trace = new List<(long, uint, SimulatedActionKind)>();
        int recorded = 0;
        for (var elapsed = 0; elapsed < durationMs; elapsed += 100)
        {
            world.Advance(100);
            for (var evaluation = 0; evaluation < 2; evaluation++)
            {
                host.MockFramework.TriggerFrame();
                if (world.ActionRequests == recorded)
                    continue;
                Assert.Equal(recorded + 1, world.ActionRequests);
                recorded = world.ActionRequests;
                var actionId = world.LastSuccessfulActionId;
                Assert.True(world.IsDeclared(actionId, out var kind));
                trace.Add((world.MonotonicTimeMs, actionId, kind));
            }
        }

        Assert.Equal(0u, world.LastFailureActionId);
        Assert.DoesNotContain(combat.Snapshot.Attempts, x => x.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
        world.SetCurrentTarget(null);
        world.SetEntities([PlayerEntity()]);
        for (var i = 0; i < 40; i++)
        {
            world.Advance(100);
            host.MockFramework.TriggerFrame();
        }
        Assert.Equal(recorded, world.ActionRequests);
        ui.SetControl("burst", SettingValue.FromBool(true));
        return trace.ToArray();
    }

    private static void Seed(SimulatedCombatWorld world, byte level = MaxLevel, bool hasGauge = true)
    {
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Machinist, Level = MaxLevel });
        if (level != MaxLevel)
            world.SetEncounter(world.Encounter with { IsLevelSynced = true, SyncedLevel = level });
        world.SetCurrentTarget(DummyId);
        world.SetUserTargetObservation(TargetObservationOrigin.User, DummyId, CombatEntityCategory.Hostile);
        world.SetEntities([PlayerEntity(), new(new EntitySnapshot(DummyId, 1, CombatEntityCategory.Hostile, new Vector3(0, 0, 3),
            1, 0, false, false, null, null, true, true, false, null, 100, 100, 0, 0, null, IsDummy: true), "Training Dummy")]);
        if (hasGauge)
            world.SetGauge(new JobGaugePayload(JobGaugeKind.Machinist, 1, null) { Machinist = default(MachinistGauge) });
        world.DeclareRange(MachinistActionSpecs.ForLevel(level));
        world.PutOnRecast(SplitShot, 0);
    }

    private static SimEntity PlayerEntity() => new(new EntitySnapshot(SimulatedPlayer.Default.ObjectId, 0,
        CombatEntityCategory.Friendly, Vector3.Zero, 0.5f, 0, false, false, null, null,
        true, false, false, null, 100, 100, 10_000, 10_000, null), "SimPlayer");

    /// <summary>无头跑道没有 ImGui 焦点或键盘事件。</summary>
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: NoKeys, Control: false, Shift: false, Alt: false);
    }
}
