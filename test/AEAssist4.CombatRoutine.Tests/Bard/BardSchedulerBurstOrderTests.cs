using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 时间轴窗里光辉不能抢在猛者之前：它的后续 GCD（返场余音）要落进猛者窗口，
/// 先落地就把整发 700 顶出窗外（lindwurm 第 3/4 圈实测早 0.6/2.7 秒）。
///
/// <para>
/// 两条臂：猛者交出后光辉照常放行；猛者还在搁置时，光辉继续压着，
/// 连同一圈里更晚档位的纷乱箭都排在它前面。
/// </para>
/// </summary>
public class BardSchedulerBurstOrderTests
{
    private static readonly uint RagingStrikes = BardActions.Of(BardAction.RagingStrikes).CanonicalId;
    private static readonly uint RadiantFinale = BardActions.Of(BardAction.RadiantFinale).CanonicalId;
    private static readonly uint BattleVoice = BardActions.Of(BardAction.BattleVoice).CanonicalId;
    private static readonly uint Barrage = BardActions.Of(BardAction.Barrage).CanonicalId;

    [Fact]
    public void RadiantFinaleIsReleasedOnceRagingStrikesIsSubmitted()
    {
        var scheduler = OpenWindow(out var state);
        state.NowMs = 5_000;

        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(RagingStrikes, step.ActionId);
        scheduler.NoteSubmitted(step);

        // 同档位的战斗之声按目录顺序先出。
        Assert.True(scheduler.TryDue(state, out step));
        Assert.Equal(BattleVoice, step.ActionId);
        scheduler.NoteSubmitted(step);

        // 猛者已交出：光辉不再等，照常到期就放。
        Assert.True(scheduler.TryDue(state, out step));
        Assert.Equal(RadiantFinale, step.ActionId);
    }

    [Fact]
    public void RadiantFinaleWaitsWhileRagingStrikesIsStillPending()
    {
        var scheduler = OpenWindow(out var state);
        state.NowMs = 5_000;

        // 猛者到期但不合法（复唱没转好）：搁置，本圈算还没交出。
        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(RagingStrikes, step.ActionId);
        scheduler.NoteSkipped(step, state);

        Assert.True(scheduler.TryDue(state, out step));
        Assert.Equal(BattleVoice, step.ActionId);
        scheduler.NoteSubmitted(step);

        // 光辉到期但猛者还没落地：不放——先排出去的是同圈更晚档位的纷乱箭，
        // 说明"压着"的是光辉这一件，不是整圈。
        Assert.True(scheduler.TryDue(state, out step));
        Assert.Equal(Barrage, step.ActionId);
        scheduler.NoteSubmitted(step);

        // 猛者的搁置到期、真正落地之后，光辉才跟着放行。
        state.NowMs = 10_000;
        Assert.True(scheduler.TryDue(state, out step));
        Assert.Equal(RagingStrikes, step.ActionId);
        scheduler.NoteSubmitted(step);

        Assert.True(scheduler.TryDue(state, out step));
        Assert.Equal(RadiantFinale, step.ActionId);
    }

    private static BardScheduler OpenWindow(out PlannerState state)
    {
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        state = new PlannerState { NowMs = 0, InBurstWindow = true, BurstWindowKnown = true };
        scheduler.Observe(state);
        return scheduler;
    }
}
