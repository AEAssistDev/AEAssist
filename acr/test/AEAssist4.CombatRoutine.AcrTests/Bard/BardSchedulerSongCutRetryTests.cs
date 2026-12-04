using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 切歌被复唱按住时按 <see cref="BardPolicyParameters.SongCutRetryMs"/> 重问，而不是按爆发项的
/// <see cref="BardPolicyParameters.BurstStepSkipGraceMs"/> 停 5 秒。
/// 两条语义：歌轴被按住的时长由重试间隔决定——按 5 秒停止宽限重问会把不到两秒的错过放大成整段错位；
/// 计数按段记——一段从第一次被判非法到真的切出去，窗口里重问多少次都只算一次，
/// 否则 `noteSkipped=song` 会变成重试次数。
/// </summary>
public class BardSchedulerSongCutRetryTests
{
    private static readonly uint MagesBalladStep = 114;
    private static readonly uint ArmysPaeonStep = 116;

    [Fact]
    public void SongAxisStopsForTheRetryInterval()
    {
        var scheduler = Open(1_000, out var state);

        Assert.True(scheduler.TryDue(in state, out var step));
        Assert.Equal(ArmysPaeonStep, step.ActionId);
        scheduler.NoteSkipped(in step, in state);

        // 重试间隔 1000 毫秒内不再问。
        state.NowMs = 10_999;
        Assert.False(scheduler.TryDue(in state, out _));

        // 到点就问：这一刀仍由仲裁层判合法性，被判非法就再等一个间隔。
        state.NowMs = 11_000;
        Assert.True(scheduler.TryDue(in state, out step));
        Assert.Equal(ArmysPaeonStep, step.ActionId);
    }

    [Fact]
    public void OldGraceWouldStillHoldTheAxis()
    {
        // 同一个状态、只改重试间隔：5 秒档在 1 秒后仍是按住的，1000 毫秒档已经放开。
        var old = Open(5_000, out var oldState);
        Assert.True(old.TryDue(in oldState, out var oldStep));
        old.NoteSkipped(in oldStep, in oldState);

        oldState.NowMs = 11_000;
        Assert.False(old.TryDue(in oldState, out _));

        var current = Open(1_000, out var currentState);
        Assert.True(current.TryDue(in currentState, out var currentStep));
        current.NoteSkipped(in currentStep, in currentState);

        currentState.NowMs = 11_000;
        Assert.True(current.TryDue(in currentState, out _));
    }

    [Fact]
    public void SongBlockCountsOneSegmentNotEveryRetry()
    {
        var scheduler = Open(1_000, out var state);

        Assert.True(scheduler.TryDue(in state, out var step));

        // 一段：第一次被判非法 + 到点后仍然非法，计数都是 1。
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(1, scheduler.SongBlockCount);

        state.NowMs = 11_000;
        Assert.True(scheduler.TryDue(in state, out step));
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(1, scheduler.SongBlockCount);

        // 真正切出去 = 这一段结束。
        scheduler.NoteSubmitted(in step);
        state.NowMs = 12_000;
        Assert.True(scheduler.TryDue(in state, out step));
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(2, scheduler.SongBlockCount);
    }

    [Fact]
    public void SongChangeOpensANewSegment()
    {
        var scheduler = Open(1_000, out var state);

        Assert.True(scheduler.TryDue(in state, out var step));
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(1, scheduler.SongBlockCount);

        // 歌换了（哪怕不是由这一刀换的）：上一段搁置结束，下一次被判非法是新的一段。
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)BardSong.WanderersMinuet, 0, PlanFactStamp.Observed));
        state.NowMs = 11_000;
        scheduler.Observe(in state);

        Assert.True(scheduler.TryDue(in state, out step));
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(2, scheduler.SongBlockCount);
    }

    [Fact]
    public void ResetClearsTheSegmentCounter()
    {
        var scheduler = Open(1_000, out var state);

        Assert.True(scheduler.TryDue(in state, out var step));
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(1, scheduler.SongBlockCount);

        // 换场/重开：计数归零，且下一段从 1 重新记（不是累加）。歌轴网格也从下一帧的观测重新对时。
        scheduler.Reset();
        Assert.Equal(0, scheduler.SongBlockCount);
        scheduler.Observe(in state);

        Assert.True(scheduler.TryDue(in state, out step));
        scheduler.NoteSkipped(in step, in state);
        Assert.Equal(1, scheduler.SongBlockCount);
    }

    // 歌轴钉在"贤者 → 军神"这一刀上：只问"歌轴被按住多久"，不问爆发窗怎么排。
    private static readonly SchedulePlan SongOnlyPlan = new()
    {
        SongAxis =
        [
            new SongAxisStep(3_559, 2_000),
            new SongAxisStep(MagesBalladStep, 2_000),
            new SongAxisStep(ArmysPaeonStep, 11_000),
        ],
        BurstHead = [],
    };

    private static BardScheduler Open(long retryMs, out PlannerState state)
    {
        var parameters = BardPolicyParameters.Default with { SongCutRetryMs = retryMs };

        state = default;
        state.NowMs = 10_000;
        state.GcdDurationMs = 2_500;
        state.CombatEndMs = 120_000;
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)BardSong.MagesBallad, 0, PlanFactStamp.Observed));

        // 只剩 1 秒：已经进入"提前量 + 织入余量"，这一拍就该切军神。
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, 1_000, 0, PlanFactStamp.Observed));

        var scheduler = new BardScheduler(SongOnlyPlan, parameters);
        scheduler.Observe(in state);
        return scheduler;
    }
}
