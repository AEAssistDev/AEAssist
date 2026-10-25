using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// B1a 的四条**世界行为**断言（不是 profile 文本断言）：全局 DoT 相位、提交时结算、
/// 自身 buff 先于直伤、不做自动攻击。四条都靠世界可观察的读数（伤害账 / 量谱 / 威力分表），
/// 不引入新的生产代码路径。
/// </summary>
public sealed class B1aSemanticsTests
{
    private const uint CausticBite = 7406;
    private const uint IronJaws = 3560;
    private const uint MagesBallad = 114;
    private const uint BurstShot = 16495;
    private const uint HawksEye = 3861;

    /// <summary>2.9 s 挂 DoT → 3.0 s 第一跳；5.4 s 刷新 → 下一跳仍在 6.0 s（不是 8.4 s）。</summary>
    [Fact]
    public void DotTicksFollowTheGlobalClockAndRefreshDoesNotRePhaseIt()
    {
        var world = Build();

        world.Advance(2_900);
        Assert.True(Use(world, CausticBite));
        Assert.Equal(0d, world.DotPotency); // 2.9 s：直伤已结算，DoT 尚未跳

        world.Advance(99); // 2.999 s
        Assert.Equal(0d, world.DotPotency);

        world.Advance(1); // 3.000 s：全局时钟的第一跳
        Assert.Equal(20d, world.DotPotency, 3);

        world.Advance(2_400); // 5.4 s：GCD 已转好
        Assert.True(Use(world, IronJaws)); // 刷新 caustic bite（stormbite 不存在，刷新只续已有）
        var afterRefresh = world.DotPotency;

        world.Advance(599); // 5.999 s：刷新不重相位，下一次仍在 6.0 s
        Assert.Equal(afterRefresh, world.DotPotency, 3);

        world.Advance(1); // 6.000 s
        Assert.Equal(afterRefresh + 20d, world.DotPotency, 3);
    }

    /// <summary>
    /// 成功提交的直伤与量谱在**提交那一刻**就已落账；下一帧不会补结算。
    /// （世界的 `DamageEvents` / `TotalDamageDealt` / `TryReadGauge` 就是它的事件账；
    /// 没有逐伤害事件的 `AtMs` 流，所以断言"提交后立刻可见、Advance 不变"。）
    /// </summary>
    [Fact]
    public void ASubmitSettlesDamageAndGaugeBeforeTheNextFrame()
    {
        var world = Build();
        world.Advance(1_000);

        var eventsBefore = world.DamageEvents;
        Assert.True(Use(world, CausticBite));
        Assert.Equal(eventsBefore + 1, world.DamageEvents); // 直伤在提交处结算

        var settledDamage = world.TotalDamageDealt;
        world.Advance(500);
        Assert.Equal(settledDamage, world.TotalDamageDealt); // 不是下一帧才落账

        world.Advance(500); // 2.0 s：动画锁已过
        Assert.True(Use(world, MagesBallad));
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.Equal(BardSong.MagesBallad, gauge.Bard!.Value.ActiveSong); // 量谱也在提交处生效

        world.Advance(500);
        Assert.True(world.TryReadGauge(out gauge));
        Assert.Equal(BardSong.MagesBallad, gauge.Bard!.Value.ActiveSong);
    }

    /// <summary>
    /// 用 `SimulatedProcScript` 强制第一发武器技能拿到鹰眼，并给鹰眼挂一条测试专用的 2× 增伤：
    /// 如果状态先于同一发的直伤生效，这一发的期望伤害会翻倍；反过来（直伤先结算）两者相等。
    /// </summary>
    [Fact]
    public void ASelfBuffAppliesBeforeTheSameActionsDirectDamage()
    {
        var buffed = Build(withScriptedHawksEye: true);
        Assert.True(Use(buffed, BurstShot));

        var plain = Build(withScriptedHawksEye: false);
        Assert.True(Use(plain, BurstShot));

        Assert.True(plain.TotalExpectedDamage > 0d);
        var ratio = buffed.TotalExpectedDamage / plain.TotalExpectedDamage;
        Assert.InRange(ratio, 1.9, 2.1);
    }

    /// <summary>世界不建模自动攻击：空跑 30 秒没有任何伤害事件；打出的伤害来源全部是已声明的动作。</summary>
    [Fact]
    public void ThereIsNoAutoAttackDamage()
    {
        var world = Build();

        world.Advance(30_000);
        Assert.Equal(0, world.DamageEvents);
        Assert.Empty(world.PotencyByAction);

        Assert.True(Use(world, BurstShot));
        world.Advance(2_500);
        Assert.True(Use(world, CausticBite));

        var declaredActions = SimulatedActionSpecs.BardDefaults.Select(spec => spec.ActionId).ToHashSet();
        Assert.NotEmpty(world.PotencyByAction);
        Assert.All(world.PotencyByAction.Keys, actionId => Assert.Contains(actionId, declaredActions));
    }

    private static bool Use(SimulatedCombatWorld world, uint actionId) =>
        world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded;

    private static SimulatedCombatWorld Build(bool withScriptedHawksEye = false)
    {
        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(100);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        world.DeclareRange([.. SimulatedActionSpecs.BardDefaults]);
        world.DeclareGaugeRules([.. SimulatedActionSpecs.BardGaugeRules]);
        // 测试专用：鹰眼状态给 2× 增伤，让"状态先于直伤"变成可观察的读数。
        world.DeclareDamageModifiers(
        [
            .. SimulatedActionSpecs.BardDamageModifiers,
            new SimulatedDamageModifier(HawksEye, SimulatedDamageSide.Player, 2f),
        ]);
        world.DeclareRateModifiers([.. SimulatedActionSpecs.BardRateModifiers]);
        world.DeclarePotencyScalings([.. SimulatedActionSpecs.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. SimulatedActionSpecs.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. SimulatedActionSpecs.BardHitScalings]);
        world.DeclareProcScript(withScriptedHawksEye
            ? new SimulatedProcScript(hawksEyeAfterWeaponUse: [1])
            : SimulatedProcScript.Empty);
        world.SetEntities([Dummy(7)]);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        return world;
    }

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");
}
