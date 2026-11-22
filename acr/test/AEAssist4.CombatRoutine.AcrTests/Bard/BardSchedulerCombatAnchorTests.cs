using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 爆发窗头的锚点 = **开打第一拍**，整场只锚一次：之后每帧再问都是空操作（同一次战斗里
/// 第二次锚点会把四件团辅整段后移一个窗口），只有 `Reset`（换场）才重新武装。
///
/// <para>
/// 第二层钉的是"锚点 → 落地拍"的换算：落点 = 锚点 + 排班表的 offset 个 GCD 槽。出厂排班现在是
/// 猛者 0 / 战斗之声 1 / 光明神 1 / 纷乱箭 3（P5.2 采纳的搜索冠军），N 只由
/// <see cref="BardScheduler.PartyWindowStartMs"/> 决定，排班表本身不随 N 变
/// （这样一档排班就能服务 2G/3G/4G，不必生成三份表）。
/// </para>
/// </summary>
public class BardSchedulerCombatAnchorTests
{
    private static readonly uint RagingStrikes = BardActions.Of(BardAction.RagingStrikes).CanonicalId;

    // 连续两帧都报"开打"（真实宿主每帧都会问一次）：第二帧不许重锚。
    [Fact]
    public void TheCombatFirstBeatIsAnchoredOnlyOnce()
    {
        var scheduler = Schedule(3);
        var state = Steady(0);

        scheduler.AnchorAtCombatFirstBeat(state, firstBeatMs: 0);
        Assert.Equal(0, scheduler.CombatFirstBeatMs);

        // 第二帧（同一场战斗）再问：锚点不动，到期时刻因此也不动。
        state.NowMs = 2_500;
        scheduler.AnchorAtCombatFirstBeat(state, firstBeatMs: 2_500);
        Assert.Equal(0, scheduler.CombatFirstBeatMs);

        // 锚点没被改成 2 500 的证据：第 N-1 拍的猛者仍在 5 000 到期，2 500 时什么都不到期。
        state.NowMs = 2_499;
        Assert.False(scheduler.TryDue(state, out _));

        state.NowMs = 5_000;
        Assert.True(scheduler.TryDue(state, out var step));
        Assert.Equal(RagingStrikes, step.ActionId);
    }

    // 换场（Reset）之后重新武装：下一场的第一拍是新的锚点。
    [Fact]
    public void ResetRearmsTheFirstBeat()
    {
        var scheduler = Schedule(3);
        var state = Steady(0);

        scheduler.AnchorAtCombatFirstBeat(state, firstBeatMs: 0);
        scheduler.Reset();
        Assert.Equal(long.MinValue, scheduler.CombatFirstBeatMs);

        scheduler.AnchorAtCombatFirstBeat(state, firstBeatMs: 900);
        Assert.Equal(900, scheduler.CombatFirstBeatMs);
    }

    // 四件团辅的到期时刻：按出厂排班的 offset 逐拍交齐，N 由窗口起点推出（2G/3G/4G 各一遍）。
    //
    // 落点不在这里手抄：期望值从 `SchedulePlan.Default.BurstHead` 读出来算，排班重钉一次（P5.2 把
    // 0/0/1/1 改成 0/1/1/3）就自动跟着走，这条测试钉的是"offset × GCD 槽 + 锚点"这条换算本身。
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheFourBurstSwitchesAreDueOnGcdsNAndNMinusOne(int burstStartGcd)
    {
        var scheduler = Schedule(burstStartGcd);
        var state = Steady(0);
        scheduler.AnchorAtCombatFirstBeat(state, firstBeatMs: 0);

        var previousBeat = (burstStartGcd - 1) * 2_500L;
        var head = SchedulePlan.Default.BurstHead;
        var lastOffset = head.Max(step => step.GcdOffset);

        for (var offset = 0; offset <= lastOffset; offset++)
        {
            var due = previousBeat + (offset * 2_500L);

            // 这一拍之前：本拍与后面几拍都还没到期。
            state.NowMs = due - 1;
            Assert.False(scheduler.TryDue(state, out _));

            // 这一拍：按表序交出压在这条 offset 上的所有件（同槽时表序说话）。
            state.NowMs = due;
            foreach (var step in head.Where(step => step.GcdOffset == offset))
            {
                Assert.True(scheduler.TryDue(state, out var dueStep));
                Assert.Equal(step.ActionId, dueStep.ActionId);
                scheduler.NoteSubmitted(dueStep);
            }
        }

        // 本圈交完：同一圈里不再有到期项。
        Assert.False(scheduler.TryDue(state, out _));
    }

    // 没有时间轴、也没见过第一拍时，锚点退回"当帧"（旧行为），不因为多了这条路径就锁死。
    [Fact]
    public void WithoutAFirstBeatTheAnchorFallsBackToNow()
    {
        var scheduler = Schedule(3);
        var state = Steady(0);

        scheduler.Observe(state);
        Assert.Equal(long.MinValue, scheduler.CombatFirstBeatMs);

        // 没有第一拍就没有到期项（锚点还没建立）。
        state.NowMs = 5_000;
        Assert.False(scheduler.TryDue(state, out _));
    }

    private static BardScheduler Schedule(int burstStartGcd) =>
        // 出厂排班表（四件按 offset 0/1/1/3 落拍）+ 真实的 `BardScheduler` / `PlannerState`：
        // 这组测试不替被测对象算落点，也没有任何替身（锚点、偏移、保序全部走生产代码）。
        new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default)
        {
            PartyWindowStartMs = BardPartyWindow.StartMsFor(burstStartGcd),
        };

    // 木桩场（没有时间轴）的一帧：`BurstWindowKnown = false` 走"开打第一拍 + (N-1) 槽"这条锚点。
    private static PlannerState Steady(long nowMs) => new()
    {
        NowMs = nowMs,
        InBurstWindow = false,
        BurstWindowKnown = false,
    };
}
