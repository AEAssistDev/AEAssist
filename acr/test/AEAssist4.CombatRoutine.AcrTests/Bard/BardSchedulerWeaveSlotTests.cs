using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 窗头开关的**织入格**（<see cref="BurstHeadStep.WeaveSlot"/>）：同一 GCD 里第 0 格还是第 1 格。
///
/// <para>
/// 它把"这一刻能交"拆成两个时刻：槽位 0 = GCD 起点，槽位 1 = 起点 + 一个动画锁预算
/// （<see cref="BardScheduler.WeaveLockBudgetMs"/> = 600 ms）。判据只有这两条：
/// **槽位没到不交**（提前交等于把两件团辅挤进同一格，第二件必然掉出窗口），
/// **同一 GCD 内按槽位先后交**（表序只在同槽时说话）。
/// </para>
/// </summary>
public class BardSchedulerWeaveSlotTests
{
    // 锚点在窗头上升沿（`BurstAnchorFor` 的时间轴分支），所以这里用一个"几点开窗"的夹具把锚点钉死。
    private const long WindowOpenMs = 2_000;

    private static readonly uint RagingStrikes = BardActions.Of(BardAction.RagingStrikes).CanonicalId;
    private static readonly uint BattleVoice = BardActions.Of(BardAction.BattleVoice).CanonicalId;
    private static readonly uint RadiantFinale = BardActions.Of(BardAction.RadiantFinale).CanonicalId;

    [Fact]
    public void TheSecondSlotIsNotDueAtTheGcdStart()
    {
        var scheduler = OpenWindow(
            new BurstHeadStep(RagingStrikes, 0),
            new BurstHeadStep(BattleVoice, 0, WeaveSlot: 1));

        Assert.True(scheduler.TryDue(State(WindowOpenMs), out var first));
        Assert.Equal(RagingStrikes, first.ActionId);
        scheduler.NoteSubmitted(first);

        // 同一 GCD 的第二格还没到：这时候交出战斗之声就是两件挤一格。
        Assert.False(scheduler.TryDue(State(WindowOpenMs), out _));

        var due = WindowOpenMs + BardScheduler.WeaveLockBudgetMs;
        Assert.True(scheduler.TryDue(State(due), out var second));
        Assert.Equal(BattleVoice, second.ActionId);
    }

    [Fact]
    public void SameGcdOrdersBySlotEvenWhenTheTablePutsSlotOneFirst()
    {
        // 表序把"第二格"的战斗之声写在最前面，另外两件都在第一格。
        var scheduler = OpenWindow(
            new BurstHeadStep(BattleVoice, 0, WeaveSlot: 1),
            new BurstHeadStep(RadiantFinale, 0),
            new BurstHeadStep(RagingStrikes, 0));

        // 窗头当拍：只有第一格的猛者到期（光辉要等猛者先落地，保序 gate 仍在）。
        Assert.True(scheduler.TryDue(State(WindowOpenMs), out var raging));
        Assert.Equal(RagingStrikes, raging.ActionId);
        scheduler.NoteSubmitted(raging);

        // 第二格到了：两件都到期，但第一格的光辉先交——槽位压过表序。
        var due = WindowOpenMs + BardScheduler.WeaveLockBudgetMs;
        Assert.True(scheduler.TryDue(State(due), out var next));
        Assert.Equal(RadiantFinale, next.ActionId);
    }

    [Fact]
    public void SameSlotKeepsTheTableOrder()
    {
        // 全在第一格：今天的行为就是表序，织入格维度不许把它改掉。
        var scheduler = OpenWindow(
            new BurstHeadStep(BattleVoice, 0),
            new BurstHeadStep(RagingStrikes, 0));

        Assert.True(scheduler.TryDue(State(WindowOpenMs), out var first));
        Assert.Equal(BattleVoice, first.ActionId);
    }

    [Fact]
    public void TheProductionDefaultSitsInTheFirstSlot()
    {
        // 默认 0 = 今天的行为：出厂排班的四件都在第一格，开工前不需要额外等 600 ms。
        Assert.All(SchedulePlan.Default.BurstHead, step => Assert.Equal(0, step.WeaveSlot));
        Assert.Equal(600, BardScheduler.WeaveLockBudgetMs);

        // 出厂排班的规范文本里不出现织入槽续行 ⇒ 加这一维之前之后的指纹逐字节相同。
        var text = ScheduleFingerprint.CanonicalText(SchedulePlan.Default, BardPolicyParameters.Default);
        Assert.DoesNotContain(" weave ", text, StringComparison.Ordinal);
    }

    private static BardScheduler OpenWindow(params BurstHeadStep[] head)
    {
        var plan = SchedulePlan.Default with { SongAxis = [], BurstHead = head, BurstHeadHold = [] };
        var scheduler = new BardScheduler(plan, BardPolicyParameters.Default);
        scheduler.Observe(new PlannerState { NowMs = 1_000, BurstWindowKnown = true, InBurstWindow = false });
        scheduler.Observe(State(WindowOpenMs));
        return scheduler;
    }

    private static PlannerState State(long nowMs) => new() { NowMs = nowMs, BurstWindowKnown = true, InBurstWindow = true };
}
