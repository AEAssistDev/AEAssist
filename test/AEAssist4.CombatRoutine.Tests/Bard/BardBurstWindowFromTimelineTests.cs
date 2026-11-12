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
/// 时间轴上的爆发时段真的决定了开关层——
/// 策略因此能和声明的时间轴、手动控制爆发来打配合。
///
/// <para>
/// 这一组钉三件事：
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
/// <item><description>
/// 端到端：整场里禁止时段内一发开关都没有、允许时段内至少有一发。
/// 前半条是判据，后半条是反向对照——只钉前半条的话，"策略从此不再开爆发"也能过。
/// </description></item>
/// </list>
/// </summary>
public sealed class BardBurstWindowFromTimelineTests
{
    static BardBurstWindowFromTimelineTests() => TrainingWorld.Configure(allowResearch: true);

    // 猛者/战斗之声/光辉终曲/纷乱箭——与 `BardBurstSwitchesTests` 断言的名单同源，
    // 这里按 id 列出来是因为 trace 里只有 id。名单本身由那一组用例钉。
    private static readonly uint[] SwitchIds = SwitchIdsOfTheFactsTable();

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
    /// 桥把声明写进状态；没有声明时，状态走固定 120 秒默认轴，而不是恒开。
    ///
    /// <para>
    /// 三臂把三件事分开钉住：① 无声明、开场相位（[0,5s) 窗外）⇒ 默认轴判关；
    /// ② 无声明、窗内相位（[5s,25s)）⇒ 默认轴判开；③ 同一窗内相位但声明整段禁止 ⇒ 声明压过默认轴判关。
    /// 少了 ① 或 ②，"恒开 / 恒关"这两种退化都能混过去；少了 ③，声明就压不住默认轴。
    /// `BurstWindowKnown` 三臂都必须为 true，投影层始终给出答案。
    /// </para>
    /// </summary>
    [Fact]
    public void TheDeclaredWindowReachesThePlannerStateInsteadOfBeingGuessed()
    {
        var outside = Run(DurationMs: 3_000, burstWindows: []);
        var inside = Run(DurationMs: 15_000, burstWindows: []);
        var forbidden = Run(
            DurationMs: 15_000,
            burstWindows: [new TimelineBurstWindow(0, 600_000, TimelineBurstMode.Forbidden)]);

        Assert.True(outside.View.BurstWindowKnown);
        Assert.False(outside.View.InBurstWindow,
            $"outside the [5s,25s) default axis window the switch must be closed (phaseNow={outside.View.PhaseNowMs})");
        Assert.True(inside.View.BurstWindowKnown);
        Assert.True(inside.View.InBurstWindow,
            $"inside the [5s,25s) default axis window the switch must be open (phaseNow={inside.View.PhaseNowMs})");
        Assert.True(forbidden.View.BurstWindowKnown);
        Assert.False(forbidden.View.InBurstWindow,
            $"a forbidden declaration must override the default axis (phaseNow={forbidden.View.PhaseNowMs})");
    }

    /// <summary>
    /// 端到端：禁止时段内一发开关都没有，允许时段内至少有一发。
    ///
    /// <para>
    /// 30 秒的战斗、前 12 秒禁止开爆发、12 秒之后允许。之后那一段必须真的打出开关——
    /// 否则"窗外的开关进不了候选域"这条判据可以靠"永远不开爆发"通过。
    /// </para>
    /// </summary>
    [Fact]
    public void NoSwitchIsSubmittedWhileForbiddenAndAtLeastOneFollowsOnceAllowed()
    {
        const long ForbiddenUntilMs = 12_000;
        var run = Run(
            DurationMs: 30_000,
            burstWindows:
            [
                new TimelineBurstWindow(0, ForbiddenUntilMs, TimelineBurstMode.Forbidden),
                new TimelineBurstWindow(ForbiddenUntilMs, 600_000, TimelineBurstMode.Allowed),
            ]);

        var switches = new List<EpisodeTrace>();
        foreach (var step in run.Result.Trace)
        {
            if (Array.IndexOf(SwitchIds, step.ActionId) >= 0)
                switches.Add(step);
        }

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

    private readonly record struct PlannerView(bool BurstWindowKnown, bool InBurstWindow, long PhaseNowMs);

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
        return new ArmRun(new PlannerView(state.BurstWindowKnown, state.InBurstWindow, state.PhaseNowMs), result);
    }

    private static BardTimeline TimelineWith(params TimelineBurstWindow[] burstWindows)
        => new([], fightEndMs: 120_000, targets: [], dotBlacklist: [], burstWindows: burstWindows);

    private static uint[] SwitchIdsOfTheFactsTable()
    {
        var ids = new List<uint>();
        foreach (var spec in BardActionTable.Actions)
        {
            if (BardBurstSwitches.IsSwitch(in spec))
                ids.Add((uint)spec.ActionId);
        }

        return [.. ids];
    }
}

