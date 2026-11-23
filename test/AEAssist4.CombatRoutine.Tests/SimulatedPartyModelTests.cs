using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 队伍抽象（`SimulatedPartySpec`）的账：队友按曲线累计、玩家的团辅乘上去、玩家自己的增伤乘不上去。
// 外加队友给玩家的支援窗口（每 120 秒的 5~25 秒 +15%）：锚战斗开始、只乘玩家自己的伤害
// （直伤 + DoT 快照）、不进威力账、不碰队友账。
//
// 这一组钉的是口径而不是数字：曲线口径错（比如爆发窗口按"每 100ms 推一次"算）不会抛，只会让
// 训练分数的梯度偏一点点，而检测器就是这几条断言。
public class SimulatedPartyModelTests
{
    // 默认口径：队友 3 × 210 = 630 DPS；每 120 秒的第 5~30 秒翻倍。
    // 前 10 秒 = 5 秒 × 630 + 5 秒 × 1260。
    private const double TenSecondExpected = 5 * 630d + 5 * 1260d;

    [Fact]
    public void WithoutADeclaredPartyNothingAccrues()
    {
        var world = new SimulatedCombatWorld();
        world.Advance(120_000);
        Assert.Equal(0d, world.PartyDamage);
        Assert.Equal(0d, world.PartyDps);
        Assert.False(world.PartyBurstActive);
        // 没声明队伍时倍率仍然是 1（它不是 0）：读它的地方不该因为"没有队友"而把团辅算成减免。
        Assert.Equal(1d, world.PartyDamageMultiplier);
    }

    [Fact]
    public void TheBurstWindowDoublesTheAlliesForTheSecondHalfOfTheRunway()
    {
        var world = Build();
        world.Advance(10_000);
        Assert.InRange(world.PartyDamage, TenSecondExpected - 0.01, TenSecondExpected + 0.01);
    }

    // 窗口边界（5 秒 / 30 秒）与"推进被切碎"都不该改变累计值：它是绝对时间的函数，
    // 不是"推了多少次"的函数。旧写法若按每次 Advance 的整段乘一个标志，切碎与不切碎会差出一大截。
    [Fact]
    public void TheAccrualIsIndependentOfHowTheAdvanceIsSplit()
    {
        var one = Build();
        one.Advance(120_000);

        var many = Build();
        for (var step = 0; step < 1_200; step++)
            many.Advance(100);

        Assert.Equal(one.PartyDamage, many.PartyDamage, 6);
        Assert.True(one.PartyDamage > 0);
    }

    [Fact]
    public void TheBurstWindowFollowsTheCycleNotTheFirstTwentyFiveSeconds()
    {
        var world = Build();
        world.Advance(5_000);
        Assert.True(world.PartyBurstActive);
        world.Advance(25_000);              // t = 30 秒：窗口结束
        Assert.False(world.PartyBurstActive);
        world.Advance(95_000);              // t = 125 秒：第二个周期的第 5 秒
        Assert.True(world.PartyBurstActive);
    }

    // 战斗之声（141，+20% 直击率）是团辅 → 队友 ×1.05（直击倍率 1.25）。
    // 猛者强击（125，+15%）是自身技 → 队友一点不涨。这一条把两类修正分得开：
    // 只按"有没有声明过伤害修正"来算的话，两个世界会得到同一个数。
    [Fact]
    public void PartyWideBuffsMultiplyTheAlliesWhileSelfBuffsDoNot()
    {
        var plain = Build();
        plain.Advance(10_000);

        var partyBuff = Build();
        Use(partyBuff, PartyBuffId);
        partyBuff.Advance(10_000);

        var selfBuff = Build();
        Use(selfBuff, SelfBuffId);
        selfBuff.Advance(10_000);

        var expected = TenSecondExpected;
        Assert.InRange(plain.PartyDamage, expected - 0.01, expected + 0.01);

        // 团辅在 `use + StatusLandDelayMs` 才落地（状态落地换代），所以头 300 ms 的队友伤害不吃 ×1.05。
        // 前 0.3 秒 630 DPS、之后 4.7 秒 630 DPS、再 5 秒 1260 DPS（第 5 秒起是队友爆发窗）：
        // 630×0.3 + (630×4.7 + 1260×5)×1.05 = 9913.05。改成"整段 ×1.05"就退回落地延迟之前的口径了。
        var buffed = 630d * 0.3 + (630d * 4.7 + 1260d * 5) * 1.05;
        Assert.InRange(partyBuff.PartyDamage, buffed - 0.01, buffed + 0.01);
        Assert.InRange(selfBuff.PartyDamage, expected - 0.01, expected + 0.01);
    }

    // 声明是"这一场"的：Reset 之后队友不存在、账归零。漏掉这一条的症状是"换个场景，队友还在打"。
    [Fact]
    public void ResetDropsThePartyAndTheLedger()
    {
        var world = Build();
        world.Advance(10_000);
        Assert.True(world.PartyDamage > 0);

        world.Reset();
        Assert.Equal(0d, world.PartyDamage);
        Assert.Equal(0d, world.PartyDps);
    }

    // ── 支援窗口（队友给玩家的 +15%）──────────────────────────────
    //
    // 窗口是 [5s, 25s)，每 120 秒一轮；右端开区间（25.0 秒整已经不在窗口里），与爆发窗口同一套边界口径。

    [Fact]
    public void TheSupportWindowFollowsTheCombatCycle()
    {
        var world = Build();

        world.Advance(4_900);                            // t = 4.9 秒：还没开
        Assert.False(world.PartySupportActive);
        Assert.Equal(1f, world.PartySupportMultiplier);

        world.Advance(100);                              // t = 5.0 秒：开
        Assert.True(world.PartySupportActive);
        Assert.Equal(1.15f, world.PartySupportMultiplier);

        world.Advance(19_900);                           // t = 24.9 秒：还在窗口里
        Assert.True(world.PartySupportActive);

        world.Advance(100);                              // t = 25.0 秒：右端开区间，关了
        Assert.False(world.PartySupportActive);
        Assert.Equal(1f, world.PartySupportMultiplier);

        world.Advance(99_900);                           // t = 124.9 秒：第二个周期还没到 5 秒
        Assert.False(world.PartySupportActive);

        world.Advance(100);                              // t = 125.0 秒：第二个周期的第 5 秒
        Assert.True(world.PartySupportActive);
        Assert.Equal(125_000L, world.CombatElapsedMs);
    }

    // 直伤走 `DamageMultiplierFor`：窗口内 ×1.15，窗口外原样。原始威力账两边逐位相同
    //（`TotalPotency` 是 ACT/FFLogs 对照口径），加权威力账才把 +15% 记进去——判据读的是后者。
    [Fact]
    public void TheSupportWindowMultipliesDirectDamageButNotThePotencyLedger()
    {
        var outside = BuildWith(SimulatedPartySpec.Default, FixedDamageAction);
        outside.Advance(25_000);                         // 第一段窗口 [5s, 25s) 刚结束
        Use(outside, FixedDamageId);

        var inside = BuildWith(SimulatedPartySpec.Default, FixedDamageAction);
        inside.Advance(5_000);                           // 窗口里
        Use(inside, FixedDamageId);

        // 默认面板暴击 5%、直击 0%：单个伤害事件不会触发暴击，所以 100 与 115 是逐位可期的。
        Assert.Equal(100L, outside.LastDamageAmount);
        Assert.Equal(115L, inside.LastDamageAmount);
        Assert.Equal(1.15, (double)inside.TotalDamageDealt / outside.TotalDamageDealt, 6);

        Assert.Equal(100d, outside.TotalPotency);
        Assert.Equal(100d, inside.TotalPotency);
        Assert.Equal(100d, outside.TotalWeightedPotency);
        Assert.Equal(115d, inside.TotalWeightedPotency, 4);
        Assert.Equal(1.15, inside.TotalWeightedPotency / outside.TotalWeightedPotency, 6);
    }

    // DoT 的倍率在施加那一刻锁进快照（`StatusRuntime.SnapshotMultiplier`），所以窗口里铺的
    // DoT 每一跳都吃 1.15，窗口外铺的一跳都不吃。两边都跳 3 跳，威力账相同、伤害账差 1.15 倍。
    [Fact]
    public void TheSupportWindowIsLockedIntoTheDotSnapshot()
    {
        var inside = BuildWith(SimulatedPartySpec.Default, DotAction);
        inside.Advance(5_000);
        Use(inside, DotActionId);
        inside.Advance(9_000);                           // 3 跳

        var outside = BuildWith(SimulatedPartySpec.Default, DotAction);
        outside.Advance(25_000);
        Use(outside, DotActionId);
        outside.Advance(9_000);                          // 同样 3 跳（全局 3 秒节拍的相位差一跳）

        Assert.Equal(60d, inside.PotencyByStatus[DotStatusId]);
        Assert.Equal(60d, outside.PotencyByStatus[DotStatusId]);
        Assert.Equal(69L, inside.TotalDamageDealt);      // 3 × round(20 × 1.15) = 3 × 23
        Assert.Equal(60L, outside.TotalDamageDealt);     // 3 × 20
        Assert.Equal(1.15, (double)inside.TotalDamageDealt / outside.TotalDamageDealt, 6);

        // 窗口内的原始威力只进诊断账，不进原始威力账；加权威力账才是 1.15 倍。
        Assert.Equal(60d, inside.PotencyInSupportWindow);
        Assert.Equal(0d, outside.PotencyInSupportWindow);
        Assert.Equal(69d, inside.WeightedDotPotency, 4);
        Assert.Equal(60d, outside.WeightedDotPotency, 4);
        Assert.Equal(1.15, inside.WeightedDotPotency / outside.WeightedDotPotency, 6);
    }

    // 锚点是战斗开始，不是世界时间：15 秒倒计时里 `InCombat` 为 false，那段时间一点都不该算。
    // 锚错了的症状是"开场 5 秒后只剩 10 秒增伤"，而且不会有任何断言红——除非钉住这一条。
    [Fact]
    public void TheSupportWindowIsAnchoredToTheCombatStartNotToTheCountdown()
    {
        var world = Build();
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with
        {
            InCombat = false,
            CountdownRemainingMs = 15_000
        });

        world.Advance(15_000);                           // 倒计时走完，还没开打
        Assert.Equal(0L, world.CombatElapsedMs);
        Assert.Equal(0L, world.Encounter.CountdownRemainingMs ?? -1);   // 走完停在 0，不是 "null"

        world.SetEncounter(world.Encounter with { InCombat = true });   // pull
        Assert.Equal(0L, world.CombatElapsedMs);

        world.Advance(4_900);                            // pull + 4.9 秒
        Assert.False(world.PartySupportActive);

        world.Advance(100);                              // pull + 5.0 秒：第一个窗口从开打起算
        Assert.True(world.PartySupportActive);

        world.Advance(19_900);                           // pull + 24.9 秒
        Assert.True(world.PartySupportActive);

        world.Advance(100);                              // pull + 25.0 秒
        Assert.False(world.PartySupportActive);
    }

    // `Reset` = 同一个起点：战斗时钟与窗口诊断账都归零，声明被清掉之后窗口也不再成立。
    [Fact]
    public void ResetZeroesTheCombatClockAndTheSupportLedger()
    {
        var world = BuildWith(SimulatedPartySpec.Default, FixedDamageAction);
        world.Advance(5_000);
        Use(world, FixedDamageId);
        Assert.True(world.PartySupportActive);
        Assert.Equal(5_000L, world.CombatElapsedMs);
        Assert.Equal(100d, world.PotencyInSupportWindow);

        world.Reset();

        Assert.Equal(0L, world.CombatElapsedMs);
        Assert.Equal(0d, world.PotencyInSupportWindow);
        Assert.Equal(0d, world.TotalWeightedPotency);
        Assert.False(world.PartySupportActive);
    }

    // 支援窗口是给玩家的：同一段推演里队友的三份账必须与 `SupportFactor = 1` 逐位相同。
    // 两边都乘的话，同一份 15% 会被算两遍（玩家伤害一次、`PartyBuffDamage` 一次）。
    [Fact]
    public void TheSupportWindowDoesNotTouchThePartyLedger()
    {
        var withSupport = Build();
        var withoutSupport = BuildWith(SimulatedPartySpec.Default with { SupportFactor = 1f });
        Use(withSupport, PartyBuffId);
        Use(withoutSupport, PartyBuffId);
        withSupport.Advance(10_000);
        withoutSupport.Advance(10_000);

        // 团辅确实在打（否则这一条只是在比较两个 0）。
        Assert.True(withSupport.PartyBuffDamage > 0);
        Assert.Equal(withoutSupport.PartyDamage, withSupport.PartyDamage);
        Assert.Equal(withoutSupport.PartyBaseDamage, withSupport.PartyBaseDamage);
        Assert.Equal(withoutSupport.PartyBuffDamage, withSupport.PartyBuffDamage);
    }

    // 世界不掷骰子：同一段推进跑两遍，四个读数逐位相同。
    [Fact]
    public void TwoIdenticalRunsProduceBitIdenticalSupportNumbers()
    {
        var first = RunOnce();
        var second = RunOnce();

        Assert.True(first.PotencyInSupportWindow > 0);
        Assert.Equal(first.TotalDamageDealt, second.TotalDamageDealt);
        Assert.Equal(first.TotalPotency, second.TotalPotency);
        Assert.Equal(first.TotalWeightedPotency, second.TotalWeightedPotency);
        Assert.Equal(first.CombatElapsedMs, second.CombatElapsedMs);
        Assert.Equal(first.PotencyInSupportWindow, second.PotencyInSupportWindow);
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    private const uint PartyBuffId = 999;
    private const uint SelfBuffId = 998;
    private const uint FixedDamageId = 9_001;
    private const uint DotActionId = 9_002;
    private const uint DotStatusId = 9_003;

    // 固定威力的直伤（100）：支援窗口的 1.15 与它相乘正好是 115，便于逐位断言。
    private static readonly SimulatedActionSpec FixedDamageAction =
        SimulatedActionSpec.Gcd(FixedDamageId, animationLockMs: 0) with { Potency = 100 };

    // 只铺 DoT、自身没有直伤：这样两次跑里的伤害事件只剩 DoT 跳伤，暴击/直击节拍逐位可比。
    private static readonly SimulatedActionSpec DotAction =
        SimulatedActionSpec.Gcd(DotActionId, animationLockMs: 0) with
        {
            AppliedStatuses = [new SimulatedAppliedStatus(DotStatusId, 45_000, Potency: 20f)]
        };

    // 非周期支援窗（`party-follow`）：窗位由一张绝对时刻表给，周期字段整个不参与。
    // 这张表就是"队友跟着我们解出来的爆发时段一起开爆发"那条世界事实。
    [Fact]
    public void AnAbsoluteSupportWindowTableReplacesTheCycle()
    {
        var party = SimulatedPartySpec.Default with
        {
            SupportWindows =
            [
                new SimulatedSupportWindow(40_000, 55_000),
                new SimulatedSupportWindow(180_000, 195_000),
            ]
        };
        var world = BuildWith(party);

        world.Advance(39_900);                            // 表里第一段之前
        Assert.False(world.PartySupportActive);

        world.Advance(100);                               // t = 40.0 秒：表里第一段开
        Assert.True(world.PartySupportActive);
        Assert.Equal(1.15f, world.PartySupportMultiplier);

        world.Advance(15_000);                            // t = 55.0 秒：右端开区间，关了
        Assert.False(world.PartySupportActive);

        // 周期口径下 125 秒本来有窗（每 120 秒的第 5 秒），表里没有 ⇒ 不该开。
        world.Advance(70_000);                            // t = 125.0 秒
        Assert.False(world.PartySupportActive);

        world.Advance(55_000);                            // t = 180.0 秒：表里第二段
        Assert.True(world.PartySupportActive);

        world.Advance(15_000);                            // t = 195.0 秒
        Assert.False(world.PartySupportActive);
    }

    private static SimulatedCombatWorld Build() => BuildWith(SimulatedPartySpec.Default);

    private static SimulatedCombatWorld BuildWith(SimulatedPartySpec party, params SimulatedActionSpec[] specs)
    {
        var world = new SimulatedCombatWorld();
        world.DeclareParty(party);
        // 团辅：战斗之声那种发动率增益（+20% 直击率），标 `PartyWide`。
        world.DeclareRateModifiers(new SimulatedRateModifier(
            SimulatedActionCondition.OwnsStatus(141), DirectHitRateBonus: 0.20, PartyWide: true));
        // 自身增伤：猛者强击那种（不标 `PartyWide`）。
        world.DeclareDamageModifiers(new SimulatedDamageModifier(125, SimulatedDamageSide.Player, 1.15f));
        world.Declare(SimulatedActionSpec.Ogcd(PartyBuffId) with
        {
            AppliedStatuses = [new SimulatedAppliedStatus(141, 20_000, Side: SimulatedStatusSide.Self)]
        });
        world.Declare(SimulatedActionSpec.Ogcd(SelfBuffId) with
        {
            AppliedStatuses = [new SimulatedAppliedStatus(125, 20_000, Side: SimulatedStatusSide.Self)]
        });
        if (specs.Length > 0)
            world.DeclareRange(specs);
        world.SetEntities([Dummy(7)]);
        return world;
    }

    // 一次"两发 GCD + 一段 DoT 尾巴"的推演：支援窗口在 5~25 秒，所以伤害事件跨在窗口内外两侧。
    private static SimulatedCombatWorld RunOnce()
    {
        var world = BuildWith(SimulatedPartySpec.Default, FixedDamageAction, DotAction);
        world.Advance(5_000);
        Use(world, FixedDamageId);
        world.Advance(3_000);                            // GCD 转好
        Use(world, DotActionId);
        world.Advance(30_000);
        return world;
    }

    private static void Use(SimulatedCombatWorld world, uint actionId) =>
        Assert.True(world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");
}
