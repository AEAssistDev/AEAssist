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
    private const uint StormBite = 7407;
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

    /// <summary>
    /// 诊断账里**直伤与 DoT 都记**，靠 `IsDot` 分开（§4.4 ⑤）。
    ///
    /// 原先只记 DoT 跳，于是"世界打了这一发直伤吗"在报告里无从回答，`critical-mapping` 的分母恒为 0。
    /// 这条测试钉住补上的那一半：直伤进账、`IsDot` 是假、`SourceId` 是动作 id 原样（不是状态 id）。
    /// </summary>
    [Fact]
    public void TheDiagnosticLedgerRecordsDirectHitsNotJustDotTicks()
    {
        var world = Build();

        world.Advance(1_000);
        Assert.True(Use(world, BurstShot));
        world.Advance(2_500); // BurstShot 的 GCD 转好
        Assert.True(Use(world, CausticBite)); // 这一发同时挂 DoT
        world.Advance(4_000);                 // 跨过两次全局 1 秒时钟，让 DoT 跳出至少一跳

        var direct = world.DamageLog.Where(entry => !entry.IsDot).ToArray();
        var dots = world.DamageLog.Where(entry => entry.IsDot).ToArray();

        // 两种都必须在账里：只记其中一种，`critical-mapping` 就会拿"世界没打伤害"当结论。
        Assert.NotEmpty(direct);
        Assert.NotEmpty(dots);
        // 直伤的 `SourceId` 与日志 `ability.guid` 同一个空间：就是动作 id 本身。
        Assert.Contains(direct, entry => entry.SourceId == BurstShot);
        Assert.All(direct, entry => Assert.Contains(entry.SourceId, new[] { BurstShot, CausticBite }));
        // DoT 跳的 `SourceId` 是**状态 id 本身**（世界的状态机以它为键）；日志侧 `ability.guid`
        // 是 `1_000_000 + statusId`，那笔偏移在训练器的对账器里补，不在世界里伪造。
        Assert.All(dots, entry => Assert.Contains(entry.SourceId, new[] { 1_200u, 1_201u }));
        Assert.All(world.DamageLog, entry => Assert.True(entry.AtMs >= 0));
    }

    private static bool Use(SimulatedCombatWorld world, uint actionId) =>
        world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded;

    /// <summary>
    /// DoT 刚到期的那一小段里，Iron Jaws 仍然续得上（结算延迟宽限），
    /// 而"从来没挂过"的 DoT 仍然铺不出来。
    ///
    /// <para>
    /// 这一条钉的是两个方向，缺一半都会退化成错的实现：
    /// ① 只认"此刻挂着" ⇒ 世界比日志早 1.2 s 到期（日志的 `applydebuff` 比 `cast` 晚
    /// 1 241–1 332 ms），那一发 Iron Jaws 落进缝里就既不铺也不续，此后整场再无 DoT
    /// —— 实测 `fQrtxmF2LpcKJYPj-f4` 因此丢掉 138 秒的 DoT。
    /// ② 干脆不看 `RefreshOnly` ⇒ 重开 `docs/ai-acr/negative-results.md` §29.5 的
    /// "没 DoT 时打 Iron Jaws 白送两条 45 秒 DoT"。
    /// </para>
    /// </summary>
    [Fact]
    public void IronJawsStillRefreshesADotThatOnlyJustExpiredButNeverInventsOne()
    {
        var world = Build();

        // 2.9 s 上烈毒咬箭，45 s 后（47.9 s）到期。
        world.Advance(2_900);
        Assert.True(Use(world, CausticBite));

        // 到期后 500 ms（48.4 s）—— 落在 1 900 ms 的宽限窗口里，续得上。
        world.Advance(45_000 + 500);
        Assert.True(Use(world, IronJaws), "a dot that only just expired is still refreshable");
        var refreshed = world.DotPotency;
        world.Advance(3_000);
        Assert.True(world.DotPotency > refreshed, "the refreshed dot must keep ticking");

        // 换成一份从没挂过 DoT 的世界：同样的 45 s 之后，Iron Jaws 什么都不铺。
        var clean = Build();
        clean.Advance(45_000);
        Assert.True(Use(clean, IronJaws), "the action itself is legal; it just has nothing to refresh");
        clean.Advance(3_000);
        Assert.Equal(0d, clean.DotPotency, 3);
    }

    /// <summary>
    /// 两条 DoT 由**同一个技能**在同一刻施加（`CausticBite` 一次铺 1200，`StormBite` 一次铺 1201），
    /// 于是它们的 45 秒也在同一刻到点、在同一趟 `AdvanceStatuses` 里先后被移除。
    /// 宽限必须**两条都认**，而不是只认最后移除的那一条。
    ///
    /// <para>
    /// 只留一格时的症状很偏：两条 DoT 的窗口数一模一样（实测 lindwurm 各 205），
    /// 但世界侧跳数差 20 %——1200 是 2384、1201 是 1955，失败分布也全偏在 1201
    /// （`coverageShortfall` 9 vs 45）。这条测试按"两条都要续得上"钉这个形状：
    /// 只留一格时后处理的那条能续、先处理的那条续不上，于是下一跳只回来一条。
    /// </para>
    /// </summary>
    [Fact]
    public void BothDotsThatExpiredInTheSameStepAreStillRefreshable()
    {
        var world = Build();

        // 同一发里两条 DoT 一起上（自然连击 7406 → 7407，各自挂一条）。
        world.Advance(2_900);
        Assert.True(Use(world, CausticBite));
        world.Advance(2_500);
        Assert.True(Use(world, StormBite));

        // 第一条到期后 500 ms：此时 1200 已经到期，1201 还差 2 秒——两条都不该被 Iron Jaws 判成"缺失"。
        world.Advance(45_000 + 500);
        Assert.True(Use(world, IronJaws), "both dots must still be refreshable when they expire in the same step");

        // 续上之后两条都还在跳：总威力必须比只续一条时更大。
        var refreshed = world.DotPotency;
        world.Advance(3_000);
        Assert.True(world.DotPotency > refreshed, "the refreshed dots must keep ticking");

        // 1201 单独到期的那一格也认（宽限按 (目标, 状态) 记，不是按"最近一次到期"覆盖）。
        var staggered = Build();
        staggered.Advance(2_900);
        Assert.True(Use(staggered, CausticBite));
        staggered.Advance(2_500);
        Assert.True(Use(staggered, StormBite));
        // 1200 到期（47.9 s），1201 还剩 2.5 s；此刻打 Iron Jaws，两条都该判"有"。
        staggered.Advance(45_000);
        Assert.True(Use(staggered, IronJaws), "a dot that is still ticking must not block the refresh of the one that just expired");
    }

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
            // 对照组**也必须声明脚本**：R1.2 之后"空脚本"不再等于"第一次不给"，
            // 而是落到 35% 的概率采样上，第一发就有三成概率挂上鹰眼（那会把 2× 的比值搅掉）。
            // 脚本只列第 2 次武器技能 ⇒ 第一发确定不挂。脚本声明的接缝**只**按脚本判，
            // 概率采样那条路根本不进入，于是两组的第一发都是"没有鹰眼"。
            : new SimulatedProcScript(hawksEyeAfterWeaponUse: [2]));
        world.SetEntities([Dummy(7)]);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        return world;
    }

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");
}
