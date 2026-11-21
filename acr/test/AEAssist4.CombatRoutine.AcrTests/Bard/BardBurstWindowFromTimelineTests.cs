using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 时间轴上的爆发时段真的决定了规划起点里的开关——
/// 策略因此能和声明的时间轴、手动控制爆发来打配合。
///
/// <para>
/// 这一组钉两件事：
/// </para>
/// <list type="number">
/// <item><description>
/// `BardTimeline.BurstAllowanceAt` 的四条判据：没声明 ⇒ `null`、命中 `Allowed` ⇒ `true`、
/// 命中 `Forbidden` ⇒ `false`（且压过 `Allowed`）、声明了但没命中 ⇒ `null`。
/// 最后一条尤其容易写错成 `false`——那会让没写全的轴把策略锁死在"永远不开爆发"。
/// </description></item>
/// <item><description>
/// 这份声明经过适配器与桥之后，真的改写了规划起点里的 `InBurstWindow`。
/// 用"只差这一份爆发时段"的两臂比较，把差异锁在这一次投影上。
/// </description></item>
/// </list>
/// </summary>
public sealed class BardBurstWindowFromTimelineTests
{
    static BardBurstWindowFromTimelineTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void AnEmptyDeclarationSaysNothingRatherThanForbiddingEverything()
    {
        var timeline = new BardTimeline([], fightEndMs: 120_000);

        // 没声明 ⇒ 不知道，而不是"不许"。
        Assert.Null(timeline.BurstAllowanceAt(0));
        Assert.Null(timeline.BurstAllowanceAt(60_000));
    }

    [Fact]
    public void AnAllowedListClosesEverythingOutsideIt()
    {
        // 正列表（点名爆发时段）：窗外不许开，否则"30 秒退"这条执行不了。
        var timeline = TimelineWith(new TimelineBurstWindow(0, 20_000, TimelineBurstMode.Allowed));

        Assert.True(timeline.BurstAllowanceAt(0));
        Assert.True(timeline.BurstAllowanceAt(19_999));

        // 半开区间：右端点是"下一个时刻"，不属于这一段。
        Assert.False(timeline.BurstAllowanceAt(20_000));
        Assert.False(timeline.BurstAllowanceAt(60_000));
    }

    [Fact]
    public void AForbiddenListLeavesTheRestUnknownRatherThanClosed()
    {
        // 负列表（只排除几段）：没写到的时段不知道，退回开关表自己的答案。
        var timeline = TimelineWith(new TimelineBurstWindow(20_000, 24_000, TimelineBurstMode.Forbidden));

        Assert.False(timeline.BurstAllowanceAt(20_000));
        Assert.Null(timeline.BurstAllowanceAt(0));
        Assert.Null(timeline.BurstAllowanceAt(60_000));
    }

    [Fact]
    public void AForbiddenWindowClosesEvenWhereAnAllowedOneOverlaps()
    {
        // 两条重叠：0~30s 允许，20~40s 禁止。20~30s 这段禁止压过允许——
        // 写轴的人用它表达"这里在演出/机制里，别把 20 秒窗押进去"。
        var timeline = TimelineWith(
            new TimelineBurstWindow(0, 30_000, TimelineBurstMode.Allowed),
            new TimelineBurstWindow(20_000, 40_000, TimelineBurstMode.Forbidden));

        Assert.True(timeline.BurstAllowanceAt(10_000));
        Assert.False(timeline.BurstAllowanceAt(20_000));
        Assert.False(timeline.BurstAllowanceAt(29_999));
        Assert.False(timeline.BurstAllowanceAt(35_000));
        // 40 000 之后禁止段已过，但这份声明里有 `Allowed`（0~30s）⇒ 正列表，窗外不许。
        Assert.False(timeline.BurstAllowanceAt(40_000));
    }

    /// <summary>
    /// 桥把声明写进状态；没有声明时不拦，有禁止声明时关窗。
    ///
    /// <para>
    /// 两臂把两件事分开钉住：① 无声明 ⇒ `BurstWindowKnown` 为假、`InBurstWindow` 为真
    /// （没写轴不等于不许开——那会让没写全的轴把策略锁死在"永远不开爆发"）；
    /// ② 声明整段禁止 ⇒ 已知且关窗，声明真的压过了默认。
    /// </para>
    /// <para>
    /// 第三臂（无声明、开场相位走固定 120 秒默认轴判关）已删除：决策层不再猜相位，
    /// 没有声明就是不知道；开窗时机改由时间轴与 V1 的排班数据提供。
    /// </para>
    /// </summary>
    [Fact]
    public void TheDeclaredWindowReachesThePlannerStateInsteadOfBeingGuessed()
    {
        var outside = Run(DurationMs: 3_000, burstWindows: []);
        var forbidden = Run(
            DurationMs: 15_000,
            burstWindows: [new TimelineBurstWindow(0, 600_000, TimelineBurstMode.Forbidden)]);

        Assert.False(outside.View.BurstWindowKnown);
        Assert.True(outside.View.InBurstWindow,
            $"an undeclared burst window must not block the switch (now={outside.View.NowMs})");
        Assert.True(forbidden.View.BurstWindowKnown);
        Assert.False(forbidden.View.InBurstWindow,
            $"a forbidden declaration must close the switch (now={forbidden.View.NowMs})");
    }

    /// <summary>
    /// 窗距离（`NextBurstInMs`）在真实投影里也必须是三档，而不是"填了个 0 就算数"。
    ///
    /// <para>
    /// 三条臂各钉一档：允许窗内 ⇒ `0`；整段禁止（声明了但再没有未来允许窗）⇒ `-1`；
    /// 允许窗在**未来** ⇒ 正值，且等于"起点 − 现在"。最后一条是这一格存在的理由：
    /// 只有电平位时它读成"窗外"，与"离窗还很远"无法区分。
    /// </para>
    /// </summary>
    [Fact]
    public void TheDistanceToTheNextWindowIsProjectedAlongsideTheLevelBit()
    {
        var inside = Run(
            DurationMs: 3_000,
            burstWindows: [new TimelineBurstWindow(0, 600_000, TimelineBurstMode.Allowed)]);
        var undeclared = Run(DurationMs: 3_000, burstWindows: []);
        var forbiddenOnly = Run(
            DurationMs: 15_000,
            burstWindows: [new TimelineBurstWindow(0, 600_000, TimelineBurstMode.Forbidden)]);
        var future = Run(
            DurationMs: 3_000,
            burstWindows: [new TimelineBurstWindow(10_000, 600_000, TimelineBurstMode.Allowed)]);

        Assert.Equal(0L, inside.View.NextBurstInMs);
        Assert.Equal(-1L, undeclared.View.NextBurstInMs);
        // 整段禁止：已知、关窗，但等待目标不存在（没有未来 `Allowed` 窗）。
        Assert.True(forbiddenOnly.View.BurstWindowKnown);
        Assert.Equal(-1L, forbiddenOnly.View.NextBurstInMs);
        // 允许窗在未来：窗外且距离为正，且不超过"起点 − 现在"（`TimelineElapsedMs` 与 `NowMs` 同源时相等）。
        Assert.True(future.View.BurstWindowKnown);
        Assert.False(future.View.InBurstWindow);
        Assert.True(
            future.View.NextBurstInMs > 0 && future.View.NextBurstInMs <= 10_000L - future.View.NowMs,
            $"future window distance must be positive and bounded by start-now (got {future.View.NextBurstInMs}, now={future.View.NowMs})");
    }

    /// <summary>
    /// 时间轴说"这里可以爆发"就必须真的爆发：禁止段内一件开关都不交，允许段开始之后至少交一件。
    ///
    /// <para>
    /// 这一条的性质是"允许窗不空转"——只钉"禁止段不交"的话，策略从此一件开关都不交也能过，
    /// 而那正是最坏的回归（爆发包整段丢失，读数上看不出来）。判据读的是世界真接受的提交，
    /// 不是排班表里写了什么：排班写了却交不出去，这里必须红。
    /// </para>
    /// </summary>
    [Fact]
    public void NoSwitchIsSubmittedWhileForbiddenAndAtLeastOneFollowsOnceAllowed()
    {
        const int ForbiddenUntilMs = 12_000;
        var run = Run(
            DurationMs: 30_000,
            burstWindows:
            [
                new TimelineBurstWindow(0, ForbiddenUntilMs, TimelineBurstMode.Forbidden),
                new TimelineBurstWindow(ForbiddenUntilMs, 600_000, TimelineBurstMode.Allowed),
            ]);

        var switches = run.Result.Trace
            .Where(step => SwitchIds.Contains(step.ActionId))
            .ToList();

        foreach (var step in switches)
        {
            Assert.False(
                step.AtMs < ForbiddenUntilMs,
                $"action {step.ActionId} was submitted at {step.AtMs}ms, inside a forbidden burst window");
        }

        Assert.True(
            switches.Exists(step => step.AtMs >= ForbiddenUntilMs),
            $"no burst switch was submitted after the window opened; trace has {run.Result.Trace.Count} steps");
    }

    private sealed record ArmRun(PlannerView View, EpisodeResult Result);

    // 开关的判据只有一处（事实表里的形状：威力 0 + 能力技 + 状态全指向自己），这里直接复用它。
    private static readonly HashSet<uint> SwitchIds = CollectSwitchIds();

    private static HashSet<uint> CollectSwitchIds()
    {
        var ids = new HashSet<uint>();
        foreach (var spec in BardActionTable.Actions)
        {
            if (BardBurstSwitches.IsSwitch(in spec))
                ids.Add((uint)spec.ActionId);
        }

        return ids;
    }
    private readonly record struct PlannerView(bool BurstWindowKnown, bool InBurstWindow, long NowMs, long NextBurstInMs);

    /// <summary>
    /// 跑一场：`BardTimeline` 走生产同一条适配器（`From`），不带时间轴窗口，
    /// 只带爆发时段——这样差异只可能来自爆发时段。
    /// </summary>
    private static ArmRun Run(int DurationMs, IReadOnlyList<TimelineBurstWindow> burstWindows)
    {
        var schedule = new FightSchedule(new TimelineSchedule(
            DurationMs,
            [],
            [],
            [],
            burstWindows));

        var policy = BardPolicy.Create();
        policy.Timeline = BardTimelineAdapter.From(schedule.Timeline);

        // 不请求起手 plan：起手那一整套会把前 15 秒的动作钉死，把爆发时段的影响面盖掉。
        var runner = new BardEpisodeRunner(policy, openerPlanKey: null);
        var result = runner.Run(
            new EpisodeOptions(DurationMs: DurationMs, Schedule: schedule, FeedTimeline: true),
            new EpisodeScenario("burst-window", Schedule: schedule, DurationMs: DurationMs));

        var state = policy.CurrentPlannerState;
        return new ArmRun(new PlannerView(state.BurstWindowKnown, state.InBurstWindow, state.NowMs, state.NextBurstInMs), result);
    }

    private static BardTimeline TimelineWith(params TimelineBurstWindow[] burstWindows)
        => new([], fightEndMs: 120_000, targets: [], dotBlacklist: [], burstWindows: burstWindows);
}

