using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 内核的发动率表（<see cref="BardRateModifiers"/>）必须与世界侧
/// `SimulatedActionSpecs.BardRateModifiers` 逐条一致。
///
/// <para>
/// 这是 <see cref="BardDamageModifierParityTests"/> 的同族第四条：四个表分居两个世界，
/// 各自的注释都写得很清楚，却没有任何机制保证它们一致。改动世界侧的表、内核照旧，
/// 读数上完全看不出来（fidelity 走脚本回放，不经过 MPC）。
/// </para>
/// <para>
/// <b>它与 <see cref="BardRewardTests.TransitionRewardPricesTheDeclaredRateModifiers"/> 成对</b>：
/// 这条验"表对不对"，那条验"有没有人用"。只写这一条时，把 `MultiplierAt` 从奖励路径里摘掉，
/// 这里照样全绿——§32 / §33 / 第六段已经踩过三次。
/// </para>
/// </summary>
public sealed class BardRateModifierParityTests
{
    /// <summary>世界侧声明的每一条发动率增益，内核都要给出同一个增量。</summary>
    [Fact]
    public void TheKernelDeclaresTheSameRateBonusesAsTheWorld()
    {
        var compared = 0;
        foreach (var modifier in SimulatedActionSpecs.BardRateModifiers)
        {
            // 条件必须是"自己身上有某条状态"：内核只有这一种词汇，
            // 世界侧若改成量谱条件，这条会当场报出来。
            Assert.Equal(SimulatedConditionKind.OwnsStatus, modifier.Condition.Kind);
            var statusId = modifier.Condition.StatusId;
            Assert.NotEqual(0u, statusId);

            Assert.Equal(
                (float)modifier.CriticalHitRateBonus,
                BardRateModifiers.CriticalRateBonusOf(statusId),
                6);
            Assert.Equal(
                (float)modifier.DirectHitRateBonus,
                BardRateModifiers.DirectRateBonusOf(statusId),
                6);

            compared++;
        }

        // 三条（2216 暴击 +2%、2218 直击 +3%、141 直击 +20%）。
        // 少一条说明世界侧的表变了而这里没跟上。
        Assert.Equal(3, compared);
    }

    /// <summary>不在表里的状态不加发动率：返回 0 是读数（没加成），不是"读不到"。</summary>
    [Fact]
    public void StatusesOutsideTheTableDoNotChangeTheRates()
    {
        foreach (var statusId in new uint[] { 125u, 128u, 1_200u, 1_201u, 2_964u, 3_861u, 3_863u })
        {
            Assert.Equal(0f, BardRateModifiers.CriticalRateBonusOf(statusId));
            Assert.Equal(0f, BardRateModifiers.DirectRateBonusOf(statusId));
        }
    }

    /// <summary>没有发动率增益时倍数是 1——这条保证"补这一层"不改任何无增益时刻的读数。</summary>
    [Fact]
    public void WithoutAnyRateStatusTheMultiplierIsExactlyOne()
    {
        var bare = StateWithStatuses();
        Assert.Equal(1f, BardRateModifiers.MultiplierAt(in bare, 1_000), 6);

        // 挂着一条**不发动率**的状态（猛者）同样是 1：它归 `BardDamageModifiers` 管。
        var raging = StateWithStatuses((BardDamageModifiers.RagingStrikes, 1, 20_000));
        Assert.Equal(1f, BardRateModifiers.MultiplierAt(in raging, 1_000), 6);
    }

    /// <summary>三条增益各自算出正确的期望增量，叠加时相乘。</summary>
    [Fact]
    public void EachBonusLandsAndTheBonusAreMultiplicative()
    {
        // 暴击：基准 5%/(倍率 1.4) ⇒ 期望系数 1 + 0.05×0.4 = 1.02；+2% ⇒ 1 + 0.07×0.4 = 1.028。
        var minuet = StateWithStatuses((BardRateModifiers.WanderersMinuet, 1, 45_000));
        Assert.Equal(1.028f / 1.02f, BardRateModifiers.MultiplierAt(in minuet, 1_000), 6);

        // 直击：基准 0% ⇒ 1.0；+20% ⇒ 1 + 0.20×0.25 = 1.05。
        var voice = StateWithStatuses((BardRateModifiers.BattleVoice, 1, 20_000));
        Assert.Equal(1.05f, BardRateModifiers.MultiplierAt(in voice, 1_000), 6);

        // 军神 +3% 直击 ⇒ 1 + 0.03×0.25。
        var paeon = StateWithStatuses((BardRateModifiers.ArmysPaeon, 1, 45_000));
        Assert.Equal(1f + (0.03f * 0.25f), BardRateModifiers.MultiplierAt(in paeon, 1_000), 6);

        // 三条一起挂：两个乘子各自叠加率，再相乘（不是把倍数相加）。
        var all = StateWithStatuses(
            (BardRateModifiers.BattleVoice, 1, 20_000),
            (BardRateModifiers.WanderersMinuet, 1, 45_000),
            (BardRateModifiers.ArmysPaeon, 1, 45_000));
        var critical = (1f + (0.05f * 0.4f) + (0.02f * 0.4f)) / (1f + (0.05f * 0.4f));
        var direct = 1f + ((0.20f + 0.03f) * 0.25f);
        Assert.Equal(critical * direct, BardRateModifiers.MultiplierAt(in all, 1_000), 6);
    }

    /// <summary>过期的增益不再计入。</summary>
    [Fact]
    public void ExpiredRateStatusesStopCounting()
    {
        var voice = StateWithStatuses((BardRateModifiers.BattleVoice, 1, 20_000));

        Assert.Equal(1.05f, BardRateModifiers.MultiplierAt(in voice, 19_999), 6);
        Assert.Equal(1f, BardRateModifiers.MultiplierAt(in voice, 20_000), 6);
    }

    private static PlannerState StateWithStatuses(params (uint StatusId, byte Stacks, long ExpiresAtMs)[] statuses)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;

        for (var index = 0; index < statuses.Length; index++)
        {
            var (statusId, stacks, expiresAtMs) = statuses[index];
            var slot = new PlanStatusSlot
            {
                StatusId = statusId,
                Stacks = stacks,
                SourceObjectId = 0,
                Stamp = PlanFactStamp.Applied
            };
            slot.RefreshUntil(expiresAtMs, stacks, PlanFactStamp.Applied);
            state.SelfStatuses[index] = slot;
        }

        state.SelfStatusCount = statuses.Length;
        return state;
    }
}
