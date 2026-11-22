using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// PP（<see cref="BardAction.PitchPerfect"/>）持层 gate 的四种态：关、没得交、已到档、以及在
/// "差一层到档位、且下一次诗心就落在这一发 GCD 之内"时才扣。
///
/// <para>
/// 判据只用三个当帧读数（层数、本首歌曲剩余、GCD 剩余），因为诗心是"按歌的固定间隔、按成功次数"
/// 推进的：等到差一层再交，才能把那一层补满；早了只是把层数留在低档，晚了这一发已经交出去。
/// </para>
/// </summary>
public class BardSchedulerPitchPerfectHoldTests
{
    private const long ProcIntervalMs = 3_000;

    [Fact]
    public void HoldsOnlyWhenOneStackShortAndTheNextProcIsInsideThisGcd()
    {
        var scheduler = Scheduler(target: 3, guardMs: 600);

        // 2 层、下一次诗心 900ms 后（3900 % 3000）、GCD 还剩 500ms、guard 600ms：正好落在窗口里。
        Assert.True(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 3_900, 500)));

        // 门槛取"以内"：下一次诗心恰好落在 GcdRemaining + guard 上也算。
        Assert.True(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 4_100, 500)));
    }

    [Fact]
    public void DoesNotHoldWhenTheNextProcIsBeyondTheGuard()
    {
        var scheduler = Scheduler(target: 3, guardMs: 600);

        // 4500 % 3000 = 1500 > 500 + 600：这一发交出去也补不满，扣它只是空等。
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 4_500, 500)));

        // 没有 guard 时只认"这一发 GCD 之内"：501ms 就不扣了。
        var noGuard = Scheduler(target: 3, guardMs: 0);
        Assert.False(noGuard.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 3_900, 500)));
        Assert.True(noGuard.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 3_900, 900)));
    }

    [Fact]
    public void DoesNotHoldWhenTheGateIsOff()
    {
        // 0/1 层目标 = 关：不做任何扣留。
        Assert.False(Scheduler(target: 0, guardMs: 600).HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 3_900, 500)));
        Assert.False(Scheduler(target: 1, guardMs: 600).HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 3_900, 500)));
    }

    [Fact]
    public void DoesNotHoldWithNothingToSubmitOrAlreadyAtTheTarget()
    {
        var scheduler = Scheduler(target: 3, guardMs: 600);

        // 0 层没得交。
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(0, 3_900, 500)));

        // 已经到档（3 层）或超过档位（4 层）：再等只会溢出。
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(3, 3_900, 500)));
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(4, 3_900, 500)));
    }

    [Fact]
    public void HoldsOnlyAtOneBelowTheTarget()
    {
        var scheduler = Scheduler(target: 3, guardMs: 600);

        // 差两层（1 层）不扣：诗心还会先补到 2 层。
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(1, 3_900, 500)));
    }

    [Fact]
    public void DoesNotHoldWithoutASongRemaining()
    {
        var scheduler = Scheduler(target: 3, guardMs: 600);

        // 读不到歌剩余（0/负数）就不猜：诗心间隔由歌决定，没有歌就没有下一次。
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, 0, 500)));
        Assert.False(scheduler.HoldsPitchPerfect(new PitchPerfectHoldFacts(2, -1, 500)));
    }

    private static BardScheduler Scheduler(int target, long guardMs) =>
        new(
            SchedulePlan.Empty,
            BardPolicyParameters.Default with { PpMinStacksToHold = target, PpProcGuardMs = guardMs });

    // 诗心间隔是职业事实，测试里显式写出来：改事实表而不改这里，下面的余数构造就该跟着失败。
    [Fact]
    public void TheProcIntervalIsTheOneTheFactsDeclare()
    {
        Assert.Equal(ProcIntervalMs, AEAssist4.JobPack.Bard.BardGaugeFacts.SongProcIntervalMs);
    }
}
