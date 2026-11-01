using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 分段段数两侧对账：内核的 <see cref="BardHitScalings"/> 必须与世界侧
/// <c>SimulatedActionSpecs.BardHitScalings</c> 说同一件事。
///
/// <para>
/// 为什么需要这条：分段是**内核侧手写的第二份声明**（见 <see cref="BardHitScalings"/> 的注释，
/// 事实表今天不导这个字段）。两份声明就会漂，而漂了不会抛、只会让搜索把"纷乱箭 + 辉煌箭"
/// 这一对排到 DoT 刷新之后——读数上表现为「纷乱箭加成 0 段」，查起来要一路从 `--combat-run`
/// 的账追到奖励模型。所以把"漂了"变成一次断言。
/// </para>
/// </summary>
public sealed class BardHitScalingParityTests
{
    /// <summary>
    /// 世界侧声明了几条分区，内核就必须认几条，且**动作 id 与段数逐一相同**。
    ///
    /// <para>
    /// 世界侧今天是 `new(98, [(OwnsStatus(128), 3)])` 与 `new(7409, [(OwnsStatus(128), 3)])`
    /// 两条。断言写成"逐条比对"而不是"数一数有几条"：少一条与多一条都会让循环跑不到，
    /// 而漏掉一个 id 恰恰是本缺陷的形状。
    /// </para>
    /// </summary>
    [Fact]
    public void TheKernelDeclaresTheSameHitTiersAsTheWorld()
    {
        var world = SimulatedActionSpecs.BardHitScalings;
        Assert.NotEmpty(world);

        var state = StateWithBarrage();
        var without = StateWithoutBarrage();

        foreach (var scaling in world)
        {
            // 世界侧这一档的前提：纷乱箭（128）挂着。
            foreach (var tier in scaling.Tiers)
            {
                Assert.Equal(SimulatedConditionKind.OwnsStatus, tier.Condition.Kind);
                Assert.Equal(BardHitScalings.BarrageStatus, tier.Condition.StatusId);

                // 有 128 时内核必须给出同一个段数。
                Assert.Equal(tier.Hits, BardHitScalings.HitsOf(in state, (int)scaling.ActionId));
                // 没有 128 时必须退回 1 段——否则"纷乱箭有没有打"在搜索眼里仍然没有区别。
                Assert.Equal(1, BardHitScalings.HitsOf(in without, (int)scaling.ActionId));
            }
        }
    }

    /// <summary>
    /// 没有分段声明的动作一律 1 段。
    ///
    /// <para>
    /// 这一条挡的是"把分段写成 `actionId >= 98` 之类的族判据"：那样 AoE 的影噬箭 / 百首龙牙箭
    /// 也会凭空变 3 段（它们在纷乱箭下是**威力**变 300 / 220，不是段数变多）。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionsWithoutADeclaredTierStayAtOneHit()
    {
        var state = StateWithBarrage();

        // 16494 = 影噬箭、36974 = 百首龙牙箭：世界侧把它们放在 `BardPotencyScalings` 里，不在分段表里。
        foreach (var actionId in new[] { 3_558, 7_404, 16_494, 36_974, 16_495, 100 })
            Assert.Equal(1, BardHitScalings.HitsOf(in state, actionId));
    }

    private static PlannerState StateWithBarrage()
    {
        var state = default(PlannerState);
        state.NowMs = 1_000;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;

        var barrage = new PlanStatusSlot
        {
            StatusId = BardHitScalings.BarrageStatus,
            Stacks = 1,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        barrage.RefreshUntil(11_000, 1, PlanFactStamp.Applied);
        state.SelfStatuses[0] = barrage;
        state.SelfStatusCount = 1;

        return state;
    }

    private static PlannerState StateWithoutBarrage()
    {
        var state = default(PlannerState);
        state.NowMs = 1_000;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;
        return state;
    }
}
