using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

using AEAssist4.CombatRoutine.Ai.Planning;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// `BardDotRefreshGate.DotRemaining` 的读数口径：单条 DoT 在目标身上还剩多少。
///
/// <para>
/// 这个读数服务于"单条 DoT 不许提前重铺"（`GreedyCandidates` 的 `singleDotRefresh` 判据）：
/// 三种返回值各有含义，混掉任意两种都会剪错候选——没挂着要当"到期"（补缺口），
/// 读不到目标要当"不知道"（不剪），还挂着的才是真的剩余。
/// </para>
/// </summary>
public sealed class BardDotRefreshGateTests
{
    private const uint CausticStatus = 1200;
    private const uint StormStatus = 1201;
    private const long NowMs = 1_000;

    [Fact]
    public void DotRemainingReadsTheSlotOfThatOneDot()
    {
        var target = PlanTargetId.For(400UL, 1);
        var state = StateWithDots(target, causticMs: 9_000, stormMs: 0);

        Assert.Equal(9_000, BardDotRefreshGate.DotRemaining(in state, Spec(BardAction.CausticBite), target));
        // 另一条没挂着：0 表示"这一发是在补缺口"，不是"还剩 0 毫秒"。
        Assert.Equal(0, BardDotRefreshGate.DotRemaining(in state, Spec(BardAction.Stormbite), target));
    }

    [Fact]
    public void DotRemainingTreatsATargetThatIsNotInTheFrameAsUnreadable()
    {
        var target = PlanTargetId.For(400UL, 1);
        var state = StateWithDots(target, causticMs: 9_000, stormMs: 0);

        var stranger = PlanTargetId.For(400UL, 2);
        Assert.Equal(-1, BardDotRefreshGate.DotRemaining(in state, Spec(BardAction.CausticBite), stranger));
    }

    [Fact]
    public void DotRemainingTreatsAnExpiredSlotAsGone()
    {
        var target = PlanTargetId.For(400UL, 1);
        var state = StateWithDots(target, causticMs: 9_000, stormMs: 0);

        // 时间推过到期点：槽还在，但已不再生效——读数必须是 0（补缺口），不能是负数或旧值。
        state.NowMs = NowMs + 9_000;
        Assert.Equal(0, BardDotRefreshGate.DotRemaining(in state, Spec(BardAction.CausticBite), target));
    }

    private static BardActionSpec Spec(BardAction action)
    {
        var spec = BardActionTable.Find((int)BardActions.Of(action).CanonicalId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState StateWithDots(PlanTargetId target, long causticMs, long stormMs)
    {
        var state = new PlannerState { NowMs = NowMs, EnemyCount = 1 };
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = target,
            IsTargetable = true,
            HasKnownHp = true,
            MaxHp = 1_000_000,
            Hp = 1_000_000
        };

        if (causticMs > 0)
        {
            state.Enemies[0].Statuses[0] = new PlanStatusSlot
            {
                StatusId = CausticStatus,
                ExpiresAtMs = NowMs + causticMs,
                Stamp = PlanFactStamp.Observed
            };
        }

        if (stormMs > 0)
        {
            state.Enemies[0].Statuses[1] = new PlanStatusSlot
            {
                StatusId = StormStatus,
                ExpiresAtMs = NowMs + stormMs,
                Stamp = PlanFactStamp.Observed
            };
        }

        return state;
    }
}
