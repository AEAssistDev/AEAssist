using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 绝峰箭的暂缓只认两条时间事实：猛者还剩多少、猛者冷却还剩多少。
///
/// <para>
/// 两条都不成立时必须立刻兑现（返回 0）——这条规则只描述"什么时候值得等"，
/// 所以判据里没有力量、没有优先级，只有时间；会变的只有排班数据。
/// </para>
/// </summary>
public class BardSchedulerApexHoldTests
{
    [Fact]
    public void HoldsWhileTheRagingWindowIsStillOpen()
    {
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        Span<BardAction> buffer = stackalloc BardAction[1];

        // 猛者剩余 12 秒（≥ 8 秒）：窗还没关，等一下更划算。
        Assert.Equal(1, scheduler.CollectHeldApex(12_000, 108_000, buffer));
        Assert.Equal(BardAction.ApexArrow, buffer[0]);
    }

    [Fact]
    public void HoldsWhenRagingStrikesIsAboutToComeBack()
    {
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        Span<BardAction> buffer = stackalloc BardAction[1];

        // 猛者剩余 0、冷却 5 秒（< 12 秒）：下一发的爆裂箭正好压进新窗。
        Assert.Equal(1, scheduler.CollectHeldApex(0, 5_000, buffer));
        Assert.Equal(BardAction.ApexArrow, buffer[0]);
    }

    [Fact]
    public void CashesWhenNeitherConditionHolds()
    {
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        Span<BardAction> buffer = stackalloc BardAction[1];

        // 窗已关（剩余 3 秒）且冷却还长（60 秒）：立刻兑现，别压着。
        Assert.Equal(0, scheduler.CollectHeldApex(3_000, 60_000, buffer));

        // 完全不暂缓的排班（Empty）不产出任何条目。
        var empty = new BardScheduler(SchedulePlan.Empty, BardPolicyParameters.Default);
        Assert.Equal(0, empty.CollectHeldApex(12_000, 0, buffer));
    }
}
