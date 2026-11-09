using AEAssist.ACR.BardAI.Bard;

using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 爆发推迟的判据：离"整段打不到"不足一个爆发窗时压住团辅键。
/// </summary>
public sealed class BardBurstDeferralTests
{
    [Fact]
    public void NoTimelineKeepsTheBurstFree()
    {
        var state = new PlannerState { NowMs = 100_000 };

        Assert.False(BardBurstDeferral.ShouldDefer(in state));
    }

    [Fact]
    public void AnUntargetableWindowInsideTheBurstLengthDefers()
    {
        var state = WithWindow(nowMs: 100_000, windowAtMs: 111_000);

        Assert.True(BardBurstDeferral.ShouldDefer(in state));
    }

    [Fact]
    public void AnUntargetableWindowBeyondTheBurstLengthDoesNot()
    {
        var state = WithWindow(nowMs: 100_000, windowAtMs: 125_000);

        Assert.False(BardBurstDeferral.ShouldDefer(in state));
    }

    [Fact]
    public void AnEstimatedWindowIsNotAReasonToDefer()
    {
        var state = WithWindow(nowMs: 100_000, windowAtMs: 111_000, stamp: PlanFactStamp.Estimated);

        Assert.False(BardBurstDeferral.ShouldDefer(in state));
    }

    [Fact]
    public void AnAlreadyRunningWindowIsHandledByTheTargetChecks()
    {
        var state = WithWindow(nowMs: 100_000, windowAtMs: 99_000);

        Assert.False(BardBurstDeferral.ShouldDefer(in state));
    }

    [Fact]
    public void AnOpenBurstWindowIsNotDeferred()
    {
        var state = WithWindow(nowMs: 100_000, windowAtMs: 111_000);
        state.InBurstWindow = true;

        Assert.False(BardBurstDeferral.ShouldDefer(in state));
    }

    [Fact]
    public void ADeclaredBurstWindowIsAuthoritative()
    {
        var state = WithWindow(nowMs: 100_000, windowAtMs: 111_000);
        state.BurstWindowKnown = true;
        state.InBurstWindow = false;

        Assert.False(BardBurstDeferral.ShouldDefer(in state));
    }

    private static PlannerState WithWindow(long nowMs, long windowAtMs, PlanFactStamp? stamp = null)
    {
        var state = new PlannerState { NowMs = nowMs };
        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.UntargetableWindow,
            AtMs = windowAtMs,
            EndMs = windowAtMs + 10_000,
            Subject = PlanTargetId.None,
            Stamp = stamp ?? PlanFactStamp.Observed,
        };
        state.TimelineEventCount = 1;
        return state;
    }
}
