using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 窗头条件化：排班项的备用槽位与备用门槛只在"窗头当拍织不进去"时生效。
///
/// <para>
/// 两个方向都要钉住：给了备用值而窗头不可织入时必须用备用值；窗头可织入时**不许**用它，
/// 否则条件化就退化成"换了一套固定参数"。没给备用值（null）时行为与条件化之前逐位相同。
/// </para>
/// </summary>
public class BardSchedulerConditionalTests
{
    private static readonly uint RagingStrikes = BardActions.Of(BardAction.RagingStrikes).CanonicalId;
    private static readonly uint BattleVoice = BardActions.Of(BardAction.BattleVoice).CanonicalId;

    [Fact]
    public void WithoutFallbackSlotsTheDeferStillAddsOneSlot()
    {
        // 条件化之前的排班：战斗之声 1 槽。窗头不可织入时仍然只靠整体退让落到第 2 拍。
        var plan = SchedulePlan.Default with
        {
            BurstHead =
            [
                new BurstHeadStep(101, 0),
                new BurstHeadStep(118, 1),
                new BurstHeadStep(25785, 1),
                new BurstHeadStep(107, 2),
            ],
        };
        var scheduler = OpenWindow(plan, unweavable: true, out var state);
        SubmitRagingStrikes(scheduler, state, 2_500);

        state.NowMs = 4_999;
        Assert.False(scheduler.TryDue(state, out _));

        state.NowMs = 5_000;
        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(BattleVoice, step.ActionId);
    }

    [Fact]
    public void TheFallbackSlotIsUsedWhenTheHeadIsUnweavable()
    {
        var plan = WeavableOffsetFourPlan();
        var scheduler = OpenWindow(plan, unweavable: true, out var state);
        SubmitRagingStrikes(scheduler, state, 2_500);

        // 备用槽位 2 + 退让 1 = 第 3 拍（7 500 ms），不是原槽位的第 5 拍（10 000 ms）。
        state.NowMs = 7_499;
        Assert.False(scheduler.TryDue(state, out _));

        state.NowMs = 7_500;
        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(BattleVoice, step.ActionId);
    }

    [Fact]
    public void TheFallbackSlotIsNotUsedWhenTheHeadIsWeavable()
    {
        var plan = WeavableOffsetFourPlan();
        var scheduler = OpenWindow(plan, unweavable: false, out var state);
        SubmitRagingStrikes(scheduler, state, 0);

        state.NowMs = 7_500;
        Assert.False(scheduler.TryDue(state, out _));

        state.NowMs = 10_000;
        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(BattleVoice, step.ActionId);
    }

    [Fact]
    public void TheFallbackApexThresholdsAreUsedWhenTheHeadIsUnweavable()
    {
        // 出厂默认不启用宽暂缓，所以这里显式装一份"16 s / 20 s + 备用 8 s / 12 s"的排班。
        var plan = SchedulePlan.Default with
        {
            ApexHold = new ApexHoldStep(16_496, 16_000, 20_000, 8_000, 12_000),
        };
        Span<BardAction> buffer = stackalloc BardAction[1];

        // 猛者还剩 12 秒、冷却 30 秒：按 16 s 门槛兑现；窗头不可织入时按备用 8 s 门槛继续等。
        var weavable = OpenWindow(plan, unweavable: false, out _);
        Assert.Equal(0, weavable.CollectHeldApex(12_000, 30_000, buffer));

        var unweavable = OpenWindow(plan, unweavable: true, out _);
        Assert.Equal(1, unweavable.CollectHeldApex(12_000, 30_000, buffer));
        Assert.Equal(BardAction.ApexArrow, buffer[0]);
    }

    [Fact]
    public void WithoutFallbackApexThresholdsTheDeferChangesNothing()
    {
        var plan = SchedulePlan.Default with { ApexHold = new ApexHoldStep(16_496, 16_000, 20_000) };
        Span<BardAction> buffer = stackalloc BardAction[1];
        var weavable = OpenWindow(plan, unweavable: false, out _);
        var unweavable = OpenWindow(plan, unweavable: true, out _);

        // 两个门槛都可能单独触发：各取一组，退让前后结论必须一致。
        Assert.Equal(
            weavable.CollectHeldApex(12_000, 30_000, buffer),
            unweavable.CollectHeldApex(12_000, 30_000, buffer));
        Assert.Equal(
            weavable.CollectHeldApex(18_000, 60_000, buffer),
            unweavable.CollectHeldApex(18_000, 60_000, buffer));
    }

    // 4 槽 + 备用 2 槽：两个落点（5 × 2 500 与 3 × 2 500）都远离窗头当拍，便于分辨。
    // 不带纷乱箭：它在第 2 槽到期，会先于被测的这一件被取出。
    private static SchedulePlan WeavableOffsetFourPlan() => SchedulePlan.Default with
    {
        BurstHead =
        [
            new BurstHeadStep(101, 0),
            new BurstHeadStep(118, 4, 2),
            new BurstHeadStep(25785, 4, 2),
        ],
    };

    private static BardScheduler OpenWindow(SchedulePlan plan, bool unweavable, out PlannerState state)
    {
        var scheduler = new BardScheduler(plan, BardPolicyParameters.Default);
        state = new PlannerState
        {
            NowMs = 0,
            InBurstWindow = true,
            BurstWindowKnown = true,
            WeaveCapacityKnown = true,
            WeaveSlotsAvailable = unweavable ? 0 : 3,
        };
        scheduler.Observe(state);
        return scheduler;
    }

    // 猛者压在窗头当拍（0 槽）：先交掉，后面的检查才只看战斗之声。
    // 窗头不可织入时整组一起退让，猛者也要等到第 2 拍（2 500 ms）才到期。
    private static void SubmitRagingStrikes(BardScheduler scheduler, PlannerState state, long dueAt)
    {
        if (dueAt > 0)
        {
            state.NowMs = dueAt - 1;
            Assert.False(scheduler.TryDue(state, out _));
        }

        state.NowMs = dueAt;
        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(RagingStrikes, step.ActionId);
        scheduler.NoteSubmitted(step);
    }
}
