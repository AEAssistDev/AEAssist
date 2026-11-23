using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 世界行为断言（不是 profile 文本断言）：全局 DoT 相位、提交时结算、
/// 状态晚于同发直伤 0.3 s 落地、不做自动攻击、Iron Jaws 只续活着的 DoT。
/// 几条都靠世界可观察的读数（伤害账 / 量谱 / 威力分表），不引入新的生产代码路径。
///
/// 状态落地换代（2026-11-23）：动作提交只把状态放进待落地项，`StatusLand` 事件在
/// `use + SimulatedCombatWorld.StatusLandDelayMs` 精确停点才挂状态/拍快照/起算时长；
/// 结算延迟宽限（1.9 s 过渡补丁）随之删除。下面几条时间轴都按「提交 + 落地」重写。
/// </summary>
public sealed class B1aSemanticsTests
{
    private const uint CausticBite = 7406;
    private const uint StormBite = 7407;
    private const uint IronJaws = 3560;
    private const uint MagesBallad = 114;
    private const uint BurstShot = 16495;
    private const uint HawksEye = 3861;

    /// <summary>
    /// 状态晚于提交 0.3 s 落地：2.6 s 提交 DoT、2.9 s 落地 → 第一跳仍踩在 3.0 s 的全局网格上；
    /// 5.4 s 提交 Iron Jaws、5.7 s 落地刷新 → 下一跳仍在 6.0 s（不是落地后 3 秒的 8.7 s）。
    /// 落地/刷新都不重排全局相位，这是「跳伤只认全局事件」那条不变量。
    /// </summary>
    [Fact]
    public void DotTicksFollowTheGlobalClockAndRefreshDoesNotRePhaseIt()
    {
        var world = Build();

        // 提前 0.3 s 提交，给状态落地留位：2.9 s 落地时排的第一跳仍在 3.0 s。
        world.Advance(2_600);
        Assert.True(Use(world, CausticBite));
        Assert.Equal(0d, world.DotPotency); // 2.6 s：DoT 还在待落地项里，没挂也没跳

        world.Advance(399); // 2.999 s：2.9 s 已落地，但第一跳在 3.0 s
        Assert.Equal(0d, world.DotPotency);

        world.Advance(1); // 3.000 s：全局时钟的第一跳
        Assert.Equal(20d, world.DotPotency, 3);

        world.Advance(2_400); // 5.4 s：GCD 已转好
        Assert.True(Use(world, IronJaws)); // 提交刷新（stormbite 不存在，刷新只续已有）
        var afterRefresh = world.DotPotency;

        world.Advance(599); // 5.999 s：5.7 s 刷新已落地，但下一跳仍在 6.0 s（不重相位）
        Assert.Equal(afterRefresh, world.DotPotency, 3);

        world.Advance(1); // 6.000 s
        Assert.Equal(afterRefresh + 20d, world.DotPotency, 3);
    }

    /// <summary>
    /// 成功提交的直伤与量谱在提交那一刻就已落账；下一帧不会补结算。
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
    /// 状态晚于提交 0.3 s 落地：动作自己给的自身 buff 赶不上这一发的直伤结算，
    /// 所以「同发比值」回到 1；等落地项兑现之后，buff 才在状态表里可见。
    /// 用 `SimulatedProcScript` 强制第一发武器技能拿到鹰眼，并给鹰眼挂一条测试专用的 2× 增伤。
    /// </summary>
    [Fact]
    public void ASelfBuffLandsAfterItsOwnActionsDirectDamage()
    {
        var buffed = Build(withScriptedHawksEye: true);
        Assert.True(Use(buffed, BurstShot));

        var plain = Build(withScriptedHawksEye: false);
        Assert.True(Use(plain, BurstShot));

        // 这一发的直伤在提交处结算，鹰眼还在待落地项里：比值 1，不是 2。
        Assert.True(plain.TotalExpectedDamage > 0d);
        var sameActionRatio = buffed.TotalExpectedDamage / plain.TotalExpectedDamage;
        Assert.InRange(sameActionRatio, 0.99, 1.01);
        Assert.False(OwnsStatus(buffed, HawksEye)); // 还没落地
        Assert.False(OwnsStatus(plain, HawksEye));

        // 等 0.3 s 落地项兑现：buff 现在才在状态表里。
        buffed.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        plain.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        Assert.True(OwnsStatus(buffed, HawksEye));
        Assert.False(OwnsStatus(plain, HawksEye));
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

        var declaredActions = BardActionTable.BardDefaults.Select(spec => spec.ActionId).ToHashSet();
        Assert.NotEmpty(world.PotencyByAction);
        Assert.All(world.PotencyByAction.Keys, actionId => Assert.Contains(actionId, declaredActions));
    }

    /// <summary>
    /// 诊断账里直伤与 DoT 都记，靠 `IsDot` 分开。
    ///
    /// 只记 DoT 跳时，"世界打了这一发直伤吗"在报告里无从回答，`critical-mapping` 的分母恒为 0。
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
        // DoT 跳的 `SourceId` 是状态 id 本身（世界的状态机以它为键）；日志侧 `ability.guid`
        // 是 `1_000_000 + statusId`，那笔偏移在训练器的对账器里补，不在世界里伪造。
        Assert.All(dots, entry => Assert.Contains(entry.SourceId, new[] { 1_200u, 1_201u }));
        Assert.All(world.DamageLog, entry => Assert.True(entry.AtMs >= 0));
    }

    private static bool Use(SimulatedCombatWorld world, uint actionId) =>
        world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded;

    // 只按状态 id 问「有没有挂着」（不限定挂载目标）：自身 buff 挂玩家、DoT 挂目标，
    // 这一组只关心在不在场。读数走世界公开的状态表，落地之后才看得到。
    private static bool OwnsStatus(SimulatedCombatWorld world, uint statusId)
    {
        Span<StatusSnapshot> buffer = stackalloc StatusSnapshot[16];
        if (!world.TryCopyStatuses(buffer, out var count)) return false;
        for (var index = 0; index < count; index++)
            if (buffer[index].StatusId == statusId) return true;
        return false;
    }

    /// <summary>
    /// 结算延迟宽限随因果落地一并删除：Iron Jaws 的续期资格只在**提交那一刻**判 —— 目标身上
    /// 还挂着这条 DoT 才捕获进待落地项，0.3 s 后落地刷新；已经到期的不认回，从没挂过的更不会凭空铺。
    ///
    /// <para>
    /// 这条钉三个方向，缺一半都会退化成错的实现：
    /// ① 活着时提交 IJ，落地刷新后继续跳；
    /// ② 到期之后才提交 IJ，不再凭空续回 —— 这是删宽限的预期代价，真机里 IJ 总在 DoT 到期前
    /// 由安全层打出（见 ai-run 六阶段与 `BardDotRefreshGate.RefreshDeadlineMs`）；
    /// ③ 不看 `RefreshOnly` ⇒ 允许"没 DoT 时打 Iron Jaws 白送两条 45 秒 DoT"。
    /// </para>
    /// </summary>
    [Fact]
    public void IronJawsRefreshesALiveDotAtCastAndNeverInventsOne()
    {
        var world = Build();

        // 2.6 s 提交 caustic bite、2.9 s 落地、47.9 s 到期；40 s 时还活着，此刻提交 IJ。
        world.Advance(2_600);
        Assert.True(Use(world, CausticBite));
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        world.Advance(37_000); // 40.0 s：DoT 还在（47.9 s 到期）
        Assert.True(Use(world, IronJaws), "a dot still live at cast is refreshable");
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs); // 40.3 s：刷新落地
        var refreshed = world.DotPotency;
        world.Advance(3_000);
        Assert.True(world.DotPotency > refreshed, "the refreshed dot must keep ticking");

        // 到期之后才提交 IJ：宽限已删，资格在提交处就判掉，落地什么都不铺。
        var expired = Build();
        expired.Advance(2_600);
        Assert.True(Use(expired, CausticBite));
        expired.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        expired.Advance(45_500); // 48.4 s：DoT 已在 47.9 s 到期
        var atCast = expired.DotPotency;
        Assert.True(Use(expired, IronJaws), "the action itself is legal; it just has nothing to refresh");
        expired.Advance(SimulatedCombatWorld.StatusLandDelayMs + 3_000);
        Assert.Equal(atCast, expired.DotPotency, 3); // 删宽限后不再凭空续回

        // 从没挂过 DoT 的世界：IJ 什么都不铺。
        var clean = Build();
        clean.Advance(45_000);
        Assert.True(Use(clean, IronJaws), "the action itself is legal; it just has nothing to refresh");
        clean.Advance(SimulatedCombatWorld.StatusLandDelayMs + 3_000);
        Assert.Equal(0d, clean.DotPotency, 3);
    }

    /// <summary>
    /// 两条 DoT 错开落地、错开到期：Iron Jaws 在提交那一刻逐条判资格，
    /// 凡此刻还挂着的一律捕获进各自的待落地项，0.3 s 后同一落地时刻一起刷新。
    ///
    /// <para>
    /// 旧世界靠「按 (目标, 状态) 记多格过期时刻」的宽限表补结算延迟，那张表已随因果落地删除；
    /// 现在资格就是提交处状态表里的在场面，逐条独立、不互相覆盖。这条钉两个方向：
    /// ① 两条都还活着时提交 IJ，落地后两条都续上、继续跳；
    /// ② 错开到期后，活着那条不因另一条到期就被连坐判成"缺失"。
    /// </para>
    /// </summary>
    [Fact]
    public void IronJawsRefreshesBothLiveDotsInOneLanding()
    {
        var world = Build();

        // 2.6 s 提交 caustic bite（2.9 s 落地 1200），GCD 转好后在 5.1 s 提交 stormbite（5.4 s 落地 1201）。
        world.Advance(2_600);
        Assert.True(Use(world, CausticBite));
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        world.Advance(2_200); // 5.1 s：GCD 转好
        Assert.True(Use(world, StormBite));
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);

        // 两条都还活着时提交 IJ：资格逐条捕获，同一落地时刻一起刷新。
        world.Advance(20_000);
        Assert.True(Use(world, IronJaws), "both live dots are refreshable");
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs); // 刷新落地
        var refreshed = world.DotPotency;
        world.Advance(3_000);
        Assert.True(world.DotPotency > refreshed, "both refreshed dots keep ticking");

        // 错开到期：1200 先到点、1201 还活着时提交 IJ，活着那条照样续得上。
        var staggered = Build();
        staggered.Advance(2_600);
        Assert.True(Use(staggered, CausticBite));
        staggered.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        staggered.Advance(2_200);
        Assert.True(Use(staggered, StormBite));
        staggered.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        staggered.Advance(42_500); // 48.0 s：1200（2.9 s 落地）已到期，1201（5.4 s 落地）还剩 2.4 s
        Assert.True(Use(staggered, IronJaws), "a dot still ticking is not blocked by the one that just expired");
        staggered.Advance(SimulatedCombatWorld.StatusLandDelayMs);
        var staggeredRefreshed = staggered.DotPotency;
        staggered.Advance(3_000);
        Assert.True(staggered.DotPotency > staggeredRefreshed, "the surviving dot keeps ticking after the cast");
    }

    private static SimulatedCombatWorld Build(bool withScriptedHawksEye = false)
    {
        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(100);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        world.DeclareRange([.. BardActionTable.BardDefaults]);
        world.DeclareGaugeRules([.. BardActionTable.BardGaugeRules]);
        // 测试专用：鹰眼状态给 2× 增伤，让"状态先于直伤"变成可观察的读数。
        world.DeclareDamageModifiers(
        [
            .. BardActionTable.BardDamageModifiers,
            new SimulatedDamageModifier(HawksEye, SimulatedDamageSide.Player, 2f),
        ]);
        world.DeclareRateModifiers([.. BardActionTable.BardRateModifiers]);
        world.DeclarePotencyScalings([.. BardActionTable.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. BardActionTable.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. BardActionTable.BardHitScalings]);
        world.DeclareProcScript(withScriptedHawksEye
            ? new SimulatedProcScript(hawksEyeAfterWeaponUse: [1])
            // 对照组也必须声明脚本："空脚本"不等于"第一次不给"，
            // 而是落到 35% 的概率采样上，第一发就有三成概率挂上鹰眼（那会把 2× 的比值搅掉）。
            // 脚本只列第 2 次武器技能 ⇒ 第一发确定不挂。脚本声明的接缝只按脚本判，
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
