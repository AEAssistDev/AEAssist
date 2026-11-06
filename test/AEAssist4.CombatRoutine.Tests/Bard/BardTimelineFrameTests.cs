using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴进内核（W4a 改动 1/2）在**真实帧**上的端到端证据。
//
// 为什么这里不拿 trace 的差异当判据：`BardEpisodeRunner` 会把同一份 `FightSchedule` 同时交给
// 世界（`_world.SetSchedule`）与策略（`_policy.Timeline`）。世界**自己**就会拦住落在窗口里的动作，
// 所以"策略知不知道"在成功提交的 trace 上几乎看不出来——两臂都只能等窗口过去。
//
// 能观察到的差异在**状态**这一侧：同一份 schedule、同一个世界，只有 `FeedTimeline` 不同，
// 规划起点里就多出（或少掉）那几条 `PlanTimelineEvent`。这就是"两侧差异只能来自时间轴"的可测形式。
public sealed class BardTimelineFrameTests
{
    static BardTimelineFrameTests() => TrainingWorld.Configure(allowResearch: true);

    // 窗口留在推演结束之后：跑完时它还"在未来"，于是投影不会被"已经过去"那段过滤掉。
    private static FightSchedule WindowAhead() => new(
        [new FightSegment(20_000, 28_000, FightWindow.Untargetable)],
        lengthMs: 60_000);

    private sealed record ArmRun(PlannerView View, EpisodeResult Result);

    private static ArmRun Run(bool feedTimeline)
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        // 不请求起手 plan：起手那一整套会把前 15 秒的动作钉死，掩盖时间轴的影响面。
        var runner = new BardEpisodeRunner(policy, openerPlanKey: null);
        var schedule = WindowAhead();
        var result = runner.Run(
            new EpisodeOptions(DurationMs: 6_000, Schedule: schedule, FeedTimeline: feedTimeline),
            new EpisodeScenario("timeline-frame", Schedule: schedule, DurationMs: 6_000));

        var state = policy.CurrentPlannerState;
        var events = new List<PlanTimelineEvent>();
        for (var index = 0; index < state.TimelineEventCount; index++)
            events.Add(state.TimelineEvents[index]);

        return new ArmRun(new PlannerView(state.NowMs, events), result);
    }

    private readonly record struct PlannerView(long NowMs, IReadOnlyList<PlanTimelineEvent> Events);

    [Fact]
    public void TheFrameCarriesTheWindowOnlyWhenTheTimelineIsFed()
    {
        var fed = Run(feedTimeline: true);
        var blind = Run(feedTimeline: false);

        // 世界那边两臂完全相同：同一份 schedule、同一段强制空闲。先钉住这一条，
        // 后面状态上的差异才谈得上"只能来自时间轴"。
        Assert.Equal(blind.Result.ForcedIdleMs, fed.Result.ForcedIdleMs);
        Assert.Equal(blind.Result.Trace.Count, fed.Result.Trace.Count);

        // 喂了轴：窗口躺在状态里，时刻是**绝对帧时刻**，不是时间轴的战斗毫秒。
        var window = Assert.Single(fed.View.Events, e => e.Kind == PlanTimelineEventKind.UntargetableWindow);
        Assert.Equal(20_000, window.AtMs);
        Assert.Equal(28_000, window.EndMs);
        Assert.True(window.Stamp.IsReliable, "a declared window must be reliable enough to deny an action");

        // 没喂轴：一格都没有。
        Assert.Empty(blind.View.Events);
    }

    [Fact]
    public void TheProjectionIsRelativeToTheTimelineClockNotToTheFrameClock()
    {
        var fed = Run(feedTimeline: true);

        // 推演结束在 6 秒左右，时间轴的 t=0 就是战斗开始，两者在这条夹具里同相位。
        // 这条断言钉的是"投影用的是哪条时钟"：窗口的 AtMs 必须与运行时长同一量级，
        // 而不是被 `state.NowMs` 又加了一遍偏移（那会让它落到 40 秒开外）。
        Assert.InRange(fed.View.NowMs, 5_000, 7_000);
        var window = fed.View.Events.Single(e => e.Kind == PlanTimelineEventKind.UntargetableWindow);
        Assert.InRange(window.AtMs, 19_000, 21_000);
    }

    [Fact]
    public void TheFightEndIsProjectedAsAnEstimateSoItNeverDeniesAnAction()
    {
        var fed = Run(feedTimeline: true);

        var end = fed.View.Events.Single(e => e.Kind == PlanTimelineEventKind.CombatEnd);
        Assert.Equal(60_000, end.AtMs);
        // 估计，不是事实：`IsReliable` 为假，于是它不参与视界裁剪、也不否决任何动作。
        // 把估计的终点当硬事实会让终点之后每一发都非法。
        Assert.False(end.Stamp.IsReliable, "an estimated fight end must never deny an action");
    }
}

