using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>先锋营二王实战回归，覆盖跨电网位移、反向双炮与本地炸弹静止窗。</summary>
public sealed class VanguardProtectorRegressionTests
{
    private static EncounterScriptLoadResult LoadProtector(out EncounterModule module)
    {
        var path = Path.Combine(RepoPaths.FindRepoRoot(), "data", "duties", "scripts", "d04vanguard", "D04vanguardEncounterScript.cs");
        var cache = Path.Combine(AppContext.BaseDirectory, "script-cache", nameof(VanguardProtectorRegressionTests));
        var loaded = new EncounterScriptCompiler().CompileFromFile(path, cache);
        Assert.True(loaded.Succeeded, loaded.ErrorSummary);
        var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
        var boss = new EncounterActor { EntityId = 1, DataId = 0x4237, IsHostile = true };
        var world = new EncounterWorldView { TerritoryId = 1198, Actors = new[] { boss } };
        module = Assert.IsAssignableFrom<EncounterModule>(script.SyncActiveBoss(in world));
        return loaded;
    }

    private static void Render(EncounterModule module, EncounterMechanicSink sink, float nowSec, params EncounterStatus[] statuses)
    {
        var world = new EncounterWorldView
        {
            TerritoryId = 1198,
            NowSec = nowSec,
            Player = new EncounterActor { EntityId = 10, IsPlayer = true },
            PlayerSlot = 3,
            Statuses = statuses
        };
        sink.BeginFrame(nowSec);
        module.Update(in world);
        module.Emit(in world, sink);
    }

    [Theory]
    // 实机三次自动缩地的起点及落点都在网外，但连线穿网。
    [InlineData(0x01000080u, -9.102f, -105.465f, -4.709f, -107.863f)]
    [InlineData(0x01000080u, -8.213f, -104.87f, -3.40f, -107.74f)]
    [InlineData(0x00200010u, 6.057f, -92.536f, -8.895f, -100.024f)]
    [InlineData(0x08000400u, -2f, -106f, 2f, -106f)]
    [InlineData(0x00020001u, 2f, -107f, 6f, -107f)]
    // 擦过圆柱端点，不穿线段中心。
    [InlineData(0x01000080u, -3.7f, -106f, -3.7f, -102f)]
    public void BlinkCannotCrossLiveFenceEvenWhenDestinationIsSafe(
        uint state, float x, float z, float targetX, float targetZ)
    {
        using var loaded = LoadProtector(out var module);
        var sink = new EncounterMechanicSink();
        var from = new Vector2(x, z);
        var to = new Vector2(targetX, targetZ);
        module.DispatchMapEffect(new MapEffectEvent { Index = 13, State = state, ObservedAtSec = 41.9f });
        RenderFences(module, sink, from, 45.5f);
        Assert.NotEmpty(sink.Hazards.ToArray());
        Assert.All(sink.HazardMeta.ToArray(), meta => Assert.Equal(37158u, meta.ActionId));
        Assert.All(sink.Hazards.ToArray(), h => Assert.True(h.SignedDistance(to) > 0.25f));
        Assert.False(CanBlink(sink, from, to, 45.5f));
    }

    [Fact]
    public void FenceAllowsSameSideAndRecomputesAfterMovementOrRemoval()
    {
        using var loaded = LoadProtector(out var module);
        var sink = new EncounterMechanicSink();
        var from = new Vector2(-9f, -105f);
        var to = new Vector2(-4.709f, -107.863f);
        module.DispatchMapEffect(new MapEffectEvent { Index = 13, State = 0x01000080u, ObservedAtSec = 41.9f });
        RenderFences(module, sink, from, 44.5f);
        Assert.False(CanBlink(sink, from, to, 44.5f));
        Assert.True(CanBlink(sink, from, new Vector2(-8f, -102f), 44.5f));

        var around = new Vector2(-4f, -111f);
        RenderFences(module, sink, around, 47f);
        Assert.True(CanBlink(sink, around, to, 47f));
        module.DispatchMapEffect(new MapEffectEvent { Index = 13, State = 0x02000004u, ObservedAtSec = 67f });
        RenderFences(module, sink, from, 67.1f);
        Assert.Empty(sink.FutureHazards.ToArray());
        Assert.True(CanBlink(sink, from, to, 67.1f));
    }

    private static void RenderFences(EncounterModule module, EncounterMechanicSink sink, Vector2 from, float now)
    {
        var world = new EncounterWorldView
        {
            NowSec = now, TerritoryId = 1198,
            Player = new EncounterActor { EntityId = 10, IsPlayer = true, PositionYalms = new Vector3(from.X, 7f, from.Y) }
        };
        sink.BeginFrame(now);
        module.Update(in world);
        module.Emit(in world, sink);
    }

    private static bool CanBlink(EncounterMechanicSink sink, Vector2 from, Vector2 to, float now)
    {
        var domain = new WalkableDomain(ArenaBounds.CreateRect(new Vector2(0f, -100f), 12f, 20f, 0f));
        var future = new HazardPrimitive[SolverWorkspace.MaxFutureHazards];
        var count = TacticalPlannerRuntime.CollectFutureHazards(sink.FutureHazards, sink.Hazards, now, future);
        return MobilityFsmSystem.IsMobilityExecutionSafeNow(
            domain, default, sink.Hazards, future.AsSpan(0, count), from, to,
            isBlink: true, isAnchorReturn: false, isSurvivalMandatory: true, nowSec: now, safetyMargin: 0.25f);
    }

    [Fact]
    public void SimultaneousBatteryCastsKeepBothArcsAndCrossFenceLandingCheck()
    {
        using var loaded = LoadProtector(out var module);
        var sink = new EncounterMechanicSink();
        var from = new Vector2(-9.102f, -105.465f);
        var to = new Vector2(-4.709f, -107.863f);
        module.DispatchMapEffect(new MapEffectEvent { Index = 13, State = 0x01000080u, ObservedAtSec = 41.935f });
        var cast = new ActorCastInfo
        {
            ActionId = 37351, HasLocation = true, LocationXZ = new Vector2(-0.015f, -100.023f),
            StartSec = 45.160f, EndSec = 49.860f
        };
        module.DispatchCastStarted(new EncounterActor { EntityId = 11 }, cast, cast.StartSec);
        module.DispatchCastStarted(new EncounterActor { EntityId = 12 }, cast with { RotationRad = -MathF.PI }, cast.StartSec);
        RenderFences(module, sink, from, 45.531f);
        Assert.False(CanBlink(sink, from, to, 45.531f));
        Assert.True(CanBlink(sink, from, new Vector2(-8f, -102f), 45.531f));
        var hazards = sink.Hazards.ToArray().Concat(sink.FutureHazards.ToArray()).ToArray();
        Assert.Equal(hazards.Length, hazards.Select(h => h.Id).Distinct().Count());
        var cones = sink.Hazards.ToArray().Where(h => h.Kind == HazardKind.Cone).GroupBy(h => h.EndSec);
        Assert.NotEmpty(cones);
        Assert.All(cones, pair =>
        {
            var shots = pair.ToArray();
            Assert.Equal(2, shots.Length);
            Assert.True(MathF.Cos(shots[0].FacingRadians - shots[1].FacingRadians) < -0.999f);
        });
    }

    [Fact]
    public void BatteryCircuitTracksBothCastersThroughAll34Shots()
    {
        using var loaded = LoadProtector(out var module);
        var sink = new EncounterMechanicSink();
        var south = new EncounterActor { EntityId = 11 };
        var north = new EncounterActor { EntityId = 12 };
        var initial = new ActorCastInfo
        {
            ActionId = 37351, HasLocation = true, LocationXZ = new Vector2(0f, -100f),
            StartSec = 45.16f, EndSec = 49.86f
        };
        module.DispatchCastStarted(north, initial with { RotationRad = -MathF.PI }, initial.StartSec);
        module.DispatchCastStarted(south, initial, initial.StartSec);

        // 读条先结束，实际首发稍后才到。每一拍分别按施法者推进一次，首发顺序与读条相反。
        for (var shot = 0; shot < 34; shot++)
        {
            var t = 50.127f + shot * 0.5f;
            var hit = new ActorCastInfo { ActionId = shot == 0 ? 37351u : 37344u };
            Render(module, sink, t - 0.02f);
            var current = sink.Hazards.ToArray().Where(h => h.EndSec < t + 0.1f).ToArray();
            var angle = -shot * 11f * MathF.PI / 180f;
            var offset = new Vector2(MathF.Sin(angle), MathF.Cos(angle)) * 10f;
            var front = Assert.Single(current, h => h.SignedDistance(initial.LocationXZ + offset) < 0f);
            var back = Assert.Single(current, h => h.SignedDistance(initial.LocationXZ - offset) < 0f);
            Assert.NotEqual(front.Id, back.Id);
            if (shot == 19)
            {
                // 59.538s 记录的受击点，此时旧脚本已经清空了双炮。
                Assert.True(back.SignedDistance(new Vector2(-4.34f, -94.70f)) < 0f);
                Assert.All(sink.HazardMeta.ToArray(), meta => Assert.Equal(37344u, meta.ActionId));
            }

            module.DispatchEventCast(south, hit, t);
            if (shot == 33)
            {
                Render(module, sink, t);
                Assert.Equal(back.Id, Assert.Single(sink.Hazards.ToArray()).Id);
            }
            module.DispatchEventCast(north, hit, t);
        }

        Render(module, sink, 66.7f);
        Assert.Empty(sink.Hazards.ToArray());
        Assert.Empty(sink.FutureHazards.ToArray());
    }

    [Theory]
    [InlineData(3802u)]
    [InlineData(4144u)]
    public void BombOnlyStopsLocalPlayerInFinalWindow(uint statusId)
    {
        using var loaded = LoadProtector(out var module);
        var sink = new EncounterMechanicSink();
        var local = new EncounterStatus { TargetEntityId = 10, StatusId = statusId, RemainingSec = 15.972f };
        var other = new EncounterStatus { TargetEntityId = 20, StatusId = 4144u, RemainingSec = 0.2f };
        module.DispatchStatusGain(new EncounterActor { EntityId = 10, IsPlayer = true },
            new ActorStatusEvent { StatusId = statusId, RemainingSec = local.RemainingSec }, 81.047f);

        // 保留冲击炮两轮规避机会，队友倒计时也不能提前触发本地静止。
        foreach (var t in new[] { 81.047f, 88.192f, 93.656f, 96f })
        {
            Render(module, sink, t, local with { RemainingSec = 97.019f - t }, other);
            Assert.Equal(WorldSpecialMode.None, sink.ImminentSpecialMode);
            Assert.False(sink.StillnessWindow.IsActive);
        }

        Render(module, sink, 96.419f, local with { RemainingSec = 0.6f });
        Assert.Equal(WorldSpecialMode.NoMovement, sink.ImminentSpecialMode);
        Assert.Equal(PartyBitMask.FromSlot(3), sink.StillnessTargetPartyMask);
        Assert.True(sink.StillnessWindow.IsEnforcedAt(96.419f, LatencyBudgetModel.Default));
        Assert.Equal(97.019f, sink.StillnessWindow.ScheduledEndSec, 3);

        Render(module, sink, 97.032f, other);
        Assert.Equal(WorldSpecialMode.None, sink.ImminentSpecialMode);
        Assert.False(sink.StillnessWindow.IsActive);
    }
}
