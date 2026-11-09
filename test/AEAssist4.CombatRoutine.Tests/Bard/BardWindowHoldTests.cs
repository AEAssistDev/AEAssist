using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

using AEAssist4.CombatRoutine.Ai.Planning;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// `BardWindowHold`（增伤窗前的短蓄）的判据：只压载荷、只压窗前的最后一小段。
///
/// <para>
/// 这条规则的价值全在"界限"上：压得早（离窗还远）等于白丢一发，压得晚（窗已经开了）等于不压。
/// 所以测试钉的是**边界两侧**，不是某个中间值：支援窗每 120 秒在 [5s, 25s) 开，
/// 于是 "13 秒后开窗" 要压、"20 秒后开窗" 只有灵魂之声没满的绝峰/爆裂还等、"窗内" 不压、
/// 填充动作任何时候都不压。
/// </para>
/// <para>
/// 灵魂之声那一条是 §4.3 的一半：绝峰箭的伤害随灵魂之声线性走，攒满 100 点才封顶，
/// 所以"窗前的半分钟"里它比其他载荷更能等；但等过 45 秒就会把"这一发本来能打"拖没，
/// 30 秒与整周期的两个版本都实测过（整周期让聚合 −1.29%）。
/// </para>
/// </summary>
public sealed class BardWindowHoldTests
{
    private const int FullSoulVoice = 100;

    [Theory]
    [InlineData(BardAction.ApexArrow, 112_000L, 0, true)]      // 距开窗 13 秒：压
    [InlineData(BardAction.ApexArrow, 105_000L, 0, true)]      // 距开窗 20 秒：灵魂之声没满也压
    [InlineData(BardAction.ApexArrow, 105_000L, FullSoulVoice, false)] // 封顶了就不等
    [InlineData(BardAction.ApexArrow, 70_000L, 0, false)]      // 距开窗 55 秒：超过灵魂之声那道上限
    [InlineData(BardAction.ApexArrow, 10_000L, 0, true)]       // 支援窗内但三条增伤还没全落地：仍压（见下面那条）
    [InlineData(BardAction.BlastArrow, 112_000L, 0, true)]
    [InlineData(BardAction.BlastArrow, 105_000L, 0, true)]
    [InlineData(BardAction.Sidewinder, 112_000L, 0, true)]
    [InlineData(BardAction.Sidewinder, 105_000L, 0, false)]    // 普通载荷只等 15 秒
    [InlineData(BardAction.HeartbreakShot, 112_000L, 0, true)]
    [InlineData(BardAction.RainOfDeath, 112_000L, 0, true)]
    [InlineData(BardAction.BurstShot, 112_000L, 0, false)]     // 填充不等窗
    [InlineData(BardAction.CausticBite, 112_000L, 0, false)]   // DoT 维持不等窗（等它就白丢跳数）
    [InlineData(BardAction.RadiantEncore, 112_000L, 0, true)]  // 返场余音是重 GCD：等窗
    [InlineData(BardAction.RadiantFinale, 112_000L, 0, true)]  // 光明神复唱 110 秒，到点就交会一路往前漂
    [InlineData(BardAction.Barrage, 112_000L, 0, true)]        // 纷乱箭同列：攒到窗里跟返场余音一起交
    public void HoldsOnlyTheLoadAndOnlyInTheLastStretch(
        BardAction action, long nowMs, int soulVoice, bool expected)
    {
        var state = new PlannerState { NowMs = nowMs };
        Assert.True(state.SetGauge(
            PlanGaugeField.SoulVoice, soulVoice, 0, PlanFactStamp.Observed));

        var spec = BardActionTable.Find((int)BardActions.Of(action).CanonicalId);
        Assert.NotNull(spec);

        Assert.Equal(expected, BardWindowHold.ShouldHold(in state, spec!));
    }

    // 判窗用的是固定相位（每 120 秒 [5 s, 25 s)），而我们自己的光明神 / 战斗之声常晚一到两个 GCD
    // 才落到身上；那一段里交出去的绝峰会被 KPI 算在窗外。所以窗内还要再按"实测的增伤"确认一次：
    // 三条都挂着 = 窗真的开了，这时候不再压。
    [Fact]
    public void DoesNotHoldSoulVoiceLoadOnceTheWindowBuffsAreUp()
    {
        var spec = BardActionTable.Find((int)BardActions.Of(BardAction.ApexArrow).CanonicalId)!;
        var state = new PlannerState { NowMs = 10_000 };
        Assert.True(state.SetGauge(
            PlanGaugeField.SoulVoice, FullSoulVoice, 0, PlanFactStamp.Observed));
        state.SelfStatuses[0] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.RagingStrikes,
            ExpiresAtMs = 20_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatuses[1] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.BattleVoice,
            ExpiresAtMs = 20_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatuses[2] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.RadiantFinale,
            ExpiresAtMs = 20_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatusCount = 3;

        Assert.False(BardWindowHold.ShouldHold(in state, spec));
    }

    // 返场余音同理：3863 由光明神给、持续 30 秒，等"三条增伤都挂上"不花资源。
    // 实测它原本常在 KPI 窗开之前 0.4–1.4 秒就打出去（m1s 487.4 秒 vs 窗 487.8 秒）。
    [Fact]
    public void HoldsTheEncoreUntilTheWindowBuffsAreActuallyUp()
    {
        var spec = BardActionTable.Find((int)BardActions.Of(BardAction.RadiantEncore).CanonicalId)!;

        var state = new PlannerState { NowMs = 10_000 };
        Assert.True(BardWindowHold.ShouldHold(in state, spec));

        state.SelfStatuses[0] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.RagingStrikes,
            ExpiresAtMs = 20_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatuses[1] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.BattleVoice,
            ExpiresAtMs = 20_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatuses[2] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.RadiantFinale,
            ExpiresAtMs = 20_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatusCount = 3;

        Assert.False(BardWindowHold.ShouldHold(in state, spec));
    }

    // 这条管的是"标称窗还没到、但光明神已经落地"的那一段：3863 一有就合法，不压的话它会
    // 抢在猛者 / 战斗之声前面打出去（m2s 实测 finale 511.9 → encore 512.8 → raging 513.5）。
    [Fact]
    public void HoldsTheEncoreFromTheMomentTheFinaleLands()
    {
        var spec = BardActionTable.Find((int)BardActions.Of(BardAction.RadiantEncore).CanonicalId)!;
        var state = new PlannerState { NowMs = 100_000 };
        state.SelfStatuses[0] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.RadiantFinale,
            ExpiresAtMs = 130_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatusCount = 1;

        Assert.True(BardWindowHold.ShouldHold(in state, spec));

        state.SelfStatuses[1] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.RagingStrikes,
            ExpiresAtMs = 130_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatuses[2] = new PlanStatusSlot
        {
            StatusId = BardStatusIds.BattleVoice,
            ExpiresAtMs = 130_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied,
        };
        state.SelfStatusCount = 3;

        Assert.False(BardWindowHold.ShouldHold(in state, spec));
    }

    // 攒充能那一档：充能没满时"攒"的同时复唱照走，所以窗前 20 秒就不交；
    // 满层之后复唱停了，再攒是白丢，所以落回普通载荷的 15 秒视界。
    [Theory]
    [InlineData(107_000L, 1, true)]    // 距窗 18 秒、1/3 层：攒
    [InlineData(107_000L, 3, false)]   // 距窗 18 秒但满层：不攒（视界外）
    [InlineData(100_000L, 1, false)]   // 距窗 25 秒：超出 20 秒视界
    [InlineData(112_000L, 2, true)]    // 距窗 13 秒、2/3 层：仍在攒
    [InlineData(112_000L, 3, false)]   // 距窗 13 秒但满层：复唱已停，压着只是白丢一发
    public void BanksChargesOnlyWhileTheyCanStillRecharge(long nowMs, int charges, bool expected)
    {
        var spec = BardActionTable.Find((int)BardActions.Of(BardAction.HeartbreakShot).CanonicalId)!;
        var state = StateWithCharges(in spec, nowMs, charges);

        Assert.Equal(expected, BardWindowHold.ShouldHold(in state, spec));
    }

    [Fact]
    public void FillerDoesNotBankCharges()
    {
        var spec = BardActionTable.Find((int)BardActions.Of(BardAction.BurstShot).CanonicalId)!;
        var state = StateWithCharges(in spec, 107_000L, 2);

        Assert.False(BardWindowHold.ShouldHold(in state, spec));
    }

    private static PlannerState StateWithCharges(in BardActionSpec spec, long nowMs, int charges)
    {
        var state = new PlannerState { NowMs = nowMs, RecastGroupCount = 1 };
        state.RecastGroups[0] = new PlanRecastSlot
        {
            GroupKey = BardActionTable.GroupKeyOf(in spec),
            Charges = (byte)charges,
            MaxCharges = 3,
            PerChargeMs = 15_000,
            NextChargeAtMs = nowMs + 5_000,
            Stamp = PlanFactStamp.Observed
        };
        return state;
    }
}
