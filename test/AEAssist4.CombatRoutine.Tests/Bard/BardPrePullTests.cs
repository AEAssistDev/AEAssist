using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 倒计时期间的出手：**判据归规划器，不归宿主**。
///
/// <para>
/// 这些用例钉的是四条：
/// </para>
/// <list type="number">
/// <item><description>倒计时进了状态，规划器才知道"现在还没开怪"；</description></item>
/// <item><description>会造成伤害的动作，落地时刻不许早到"开怪前还剩 300 ms"之前
/// （否则 Boss 被提前拉起来）；</description></item>
/// <item><description>不造成伤害的动作（自身 buff、爆发药）不受那条线约束——
/// 提前多久由复唱/量谱/冷却决定；</description></item>
/// <item><description>抢开（<c>InCombat</c> 先翻真、倒计时读数还残留一帧）时预拉门整段不参与。</description></item>
/// </list>
/// </summary>
public sealed class BardPrePullTests
{
    private const int CausticBite = 7406;
    private const int Stormbite = 7407;
    private const int RagingStrikes = 101;
    private const int Potion = 0;

    [Fact]
    public void TheCountdownIsProjectedIntoTheStateSoTheKernelCanSeeIt()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(kernel, nowMs: 0);
        state.InCountdown = true;
        state.CountdownRemainingMs = 15_000;

        Assert.True(state.InCountdown);
        Assert.Equal(15_000, state.PullAtMs);

        // 推进之后读数跟着走、而**开怪时刻不动**：那是同一个绝对时刻，只是离它更近了。
        // （这里钉的是"倒计时是会走的事实，不是一次性快照"；读数写成绝对值会让
        //  每推进一次就把开怪时刻往后推一次，预拉门于是永远算不出正确的落地余量。）
        state.AdvanceTo(4_000);
        Assert.Equal(11_000, state.CountdownRemainingMs);
        Assert.Equal(15_000, state.PullAtMs);

        // 走零之后位还在、读数到 0：动作集自然变宽（落地时刻不再早于开怪）。
        state.AdvanceTo(15_000);
        Assert.Equal(0, state.CountdownRemainingMs);
        Assert.Equal(15_000, state.PullAtMs);
    }

    [Fact]
    public void ACountdownThatEndedDoesNotNarrowTheActionSet()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(kernel, nowMs: 0);
        state.InCountdown = true;
        state.CountdownRemainingMs = 3_000;

        // 还剩 3 秒时那一发 DoT 的落地是 0 + 1 200 = 1 200 ms，早于"开怪前 300 ms"（2 700）
        // ⇒ 会被拒。这就是"不能提前 3 秒就把 Boss 拉起来"。
        Assert.False(Legal(kernel, state, PlanAction.Of(Stormbite, PlanActionKind.Gcd, Target()), out var reason));
        Assert.Contains("pre-pull line", reason);

        // 推进到倒计时归零之后（推进不清位）：同样的动作在开怪之后当然合法。
        state.AdvanceTo(3_000);
        Assert.True(Legal(kernel, state, PlanAction.Of(Stormbite, PlanActionKind.Gcd, Target()), out _));
    }

    [Theory]
    // 剩 1 600 ms 按下：落地 1 200，开怪前 400 ms > 300 ⇒ 拒。
    [InlineData(1_600, false)]
    // 剩 1 500 ms 按下：落地 1 200，开怪前 300 ms ⇒ 恰好踩线，允许。
    [InlineData(1_500, true)]
    // 剩 800 ms 按下：落地 1 200 已经在开怪之后 ⇒ 允许。
    [InlineData(800, true)]
    public void AHitThatWouldLandTooEarlyIsRejectedAndOneAtTheLineIsFine(long countdownMs, bool expected)
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(kernel, nowMs: 0);
        state.InCountdown = true;
        state.CountdownRemainingMs = countdownMs;

        Assert.Equal(expected, Legal(kernel, state, PlanAction.Of(Stormbite, PlanActionKind.Gcd, Target()), out _));
    }

    [Fact]
    public void ABuffThatNeverTouchesTheTargetIsNotBoundByTheLandingLine()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(kernel, nowMs: 0);
        state.InCountdown = true;
        // 还有 10 秒 —— 任何会造成伤害的动作都远在线上之前，必被拒。
        state.CountdownRemainingMs = 10_000;
        Assert.False(Legal(kernel, state, PlanAction.Of(Stormbite, PlanActionKind.Gcd, Target()), out _));

        // 自身 buff：提前挂上没有副作用，可以照常出手。
        //
        // 这条是"判据按**时刻与目标**，不按动作 id"的直接证据：同一个倒计时里，
        // 会命中目标的动作被拒，不会命中目标的动作放行。
        Assert.True(Legal(kernel, state, PlanAction.Of(RagingStrikes, PlanActionKind.Ogcd, PlanTarget.Self), out _));
    }

    [Fact]
    public void AnActionThatLandsAfterThePullIsAlwaysFine()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(kernel, nowMs: 0);
        state.InCountdown = true;
        state.CountdownRemainingMs = 200;

        // 只剩 200 ms：落地 1 200 早已在开怪之后，任何动作都合法。
        Assert.True(Legal(kernel, state, PlanAction.Of(CausticBite, PlanActionKind.Gcd, Target()), out _));
    }

    [Fact]
    public void FightingHasStartedSoThePrePullGateDoesNotParticipate()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(kernel, nowMs: 0);

        // 抢开之后投影的形态：`InCountdown` 为假、读数是未知哨兵。
        // 同一个"会造成伤害、落地很早"的动作在这里必须合法——否则抢开之后 ACR 会以为
        // 自己还在倒计时里，整段输出都不敢打。
        state.InCountdown = false;
        state.CountdownRemainingMs = PlannerClock.UnknownMs;

        Assert.True(Legal(kernel, state, PlanAction.Of(Stormbite, PlanActionKind.Gcd, Target()), out _));
    }

    [Fact]
    public void TheCountdownTakesPartInStateEqualityAndTheCheapKey()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var left = ReadyToAct(kernel, nowMs: 0);
        var right = left;

        // 同一起点：相等。
        Assert.True(left.ValueEquals(in right));

        left.InCountdown = true;
        left.CountdownRemainingMs = 1_500;
        Assert.False(left.ValueEquals(in right));

        right.InCountdown = true;
        right.CountdownRemainingMs = 1_500;
        Assert.True(left.ValueEquals(in right));

        // 剩 1 500 与剩 1 400 是**不同的状态**：合法动作集不同。
        right.CountdownRemainingMs = 1_400;
        Assert.False(left.ValueEquals(in right));
        Assert.NotEqual(left.ComputeCheapKey(), right.ComputeCheapKey());
    }

    private static bool Legal(
        BardPlanningKernel kernel,
        in PlannerState state,
        in PlanAction action,
        out string? reason)
        => kernel.IsLegal(in state, in action, out reason);

    private static PlanTarget Target() => PlanTarget.EnemyOf(7UL, 1);

    private static PlannerState ReadyToAct(in BardPlanningKernel kernel, long nowMs)
    {
        var state = kernel.CreateStart();
        state.NowMs = nowMs;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = 2_500;
        state.AnimationLockRemainingMs = 0;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(7UL, 1),
            Hp = 1_000_000,
            MaxHp = 1_000_000,
            HasKnownHp = true,
            IsTargetable = true,
            HitboxRadiusMilliYalms = 0,
            DistanceMilliYalms = 0,
            EstimatedRemainingLifeMs = PlanEnemySlot.UnknownRemainingLifeMs,
            Stamp = PlanFactStamp.Applied,
        };
        state.EnemyCount = 1;
        return state;
    }
}

