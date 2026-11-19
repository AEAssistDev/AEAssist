using System;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// S2-A 换门后的判据（用户 2026-11-11 定案）：F3 只需要「两条轨迹的同一个截断点」，
/// <c>state(T) ≡ state(0)</c> 是充分条件而不是必要条件。这里直接验证「截断偏差相消」：
/// 投资类与兑现类两条对照轨迹从同一 <c>state(0)</c> 出发，在 T 与 2T 处各自截断，
/// <c>Score</c> 之差逐位相同。
///
/// <para>
/// 不要求资源回到起点、不依赖 S3 的配额层；负对照（在 T 之前截断）必须给出不同的差值，
/// 否则门是平凡的假绿。推进用 <c>PlanAction.Wait</c> 动作步走完整 slice，
/// 绕开推进步落点匹配的脆弱性（<c>PlanIndependentReplay</c> :84-94）。
/// </para>
/// </summary>
public sealed class SameCaliberCutoffTests(ITestOutputHelper output)
{
    private const long ClosedPeriodMs = 360_000;
    private const long DoubleClosedPeriodMs = 720_000;
    private const long KernelHorizonMs = 800_000;
    private const long EarlyCutoffMs = 12_000;
    private const long AfterDotExpiryMs = 60_000;
    private const int HeavyShot = 97;
    private const int CausticBite = 7406;
    private static readonly PlanTargetId EnemyId = PlanTargetId.For(400u, 1);

    /// <summary>
    /// 门本身：两条对照轨迹在 T 与 2T 处各自截断，Score 之差逐位相同（截断偏差相消）。
    /// 另断言两侧「同样裁 / 不裁」（F3），否则差值相同也可能来自同一个口径错误。
    /// </summary>
    [Fact]
    public void TheSameCaliberCutoffKeepsTheTrajectoryGapAtTAndTwoT()
    {
        var atT = GapAt(ClosedPeriodMs, out var equallyTruncatedAtT);
        var atTwoT = GapAt(DoubleClosedPeriodMs, out var equallyTruncatedAtTwoT);

        Assert.True(equallyTruncatedAtT);
        Assert.True(equallyTruncatedAtTwoT);
        Assert.Equal(Bits(atT), Bits(atTwoT));
        output.WriteLine($"gap(T={ClosedPeriodMs})={atT:R} gap(2T={DoubleClosedPeriodMs})={atTwoT:R}");
    }

    /// <summary>把四个截断点的读数一并打出来，供施工文档记录（不额外断言）。</summary>
    [Fact]
    public void ReportTheCutoffReadings()
    {
        var early = GapAt(EarlyCutoffMs, out var earlyTruncated);
        var afterExpiry = GapAt(AfterDotExpiryMs, out var expiryTruncated);
        var atT = GapAt(ClosedPeriodMs, out var tTruncated);
        var atTwoT = GapAt(DoubleClosedPeriodMs, out var twoTTruncated);
        output.WriteLine(
            $"early={early:R} (equalTrunc={earlyTruncated}); afterExpiry={afterExpiry:R} (equalTrunc={expiryTruncated}); " +
            $"T={atT:R} (equalTrunc={tTruncated}); 2T={atTwoT:R} (equalTrunc={twoTTruncated})");

        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, EnemyId);
        var investment = ReplayAt(kernel, in start, Investment(), ClosedPeriodMs);
        var redemption = ReplayAt(kernel, in start, Redemption(), ClosedPeriodMs);
        output.WriteLine(
            $"at T: investment.IsTruncated={investment.IsTruncated}, redemption.IsTruncated={redemption.IsTruncated}, " +
            $"investment.Score={investment.Score:R}, redemption.Score={redemption.Score:R}");
    }

    /// <summary>负对照：T 之前截断时投资类轨迹的远期价值被切掉，差值必须不同。</summary>
    [Fact]
    public void AnEarlyCutoffDoesNotCancelTheTruncationBias()
    {
        var early = GapAt(EarlyCutoffMs, out _);
        var atT = GapAt(ClosedPeriodMs, out _);

        Assert.NotEqual(Bits(early), Bits(atT));
    }

    /// <summary>差值收敛的机制解释：DoT 到期之后两条轨迹都不再产生新的相对价值。</summary>
    [Fact]
    public void TheGapStopsGrowingOnceTheDotHasSettled()
    {
        var afterExpiry = GapAt(AfterDotExpiryMs, out _);
        var atT = GapAt(ClosedPeriodMs, out _);

        Assert.Equal(Bits(afterExpiry), Bits(atT));
    }

    /// <summary>F6：同一口径下的差值可复现，三次逐位相同。</summary>
    [Fact]
    public void TheSameCaliberGapIsDeterministicAcrossThreeRuns()
    {
        var first = GapAt(ClosedPeriodMs, out _);

        for (var run = 0; run < 2; run++)
            Assert.Equal(Bits(first), Bits(GapAt(ClosedPeriodMs, out _)));
    }

    /// <summary>防假绿：两条轨迹确实不同（不是同一个 Score 相减恒为 0）。</summary>
    [Fact]
    public void TheTwoOpeningsAreNotTheSameTrajectory()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, EnemyId);

        var investment = ReplayAt(kernel, in start, Investment(), ClosedPeriodMs);
        var redemption = ReplayAt(kernel, in start, Redemption(), ClosedPeriodMs);

        Assert.NotEqual(Bits(investment.Score), Bits(redemption.Score));
        Assert.Equal(investment.IsTruncated, redemption.IsTruncated);
    }

    private static float GapAt(long horizonMs, out bool equallyTruncated)
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, EnemyId);

        var investment = ReplayAt(kernel, in start, Investment(), horizonMs);
        var redemption = ReplayAt(kernel, in start, Redemption(), horizonMs);

        equallyTruncated = investment.IsTruncated == redemption.IsTruncated;
        return investment.Score - redemption.Score;
    }

    /// <summary>投资类：烈毒咬箭，把价值摊到之后 45 秒的 DoT 跳数里。</summary>
    private static PlanAction Investment() =>
        PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyId));

    /// <summary>兑现类：强射，价值在生效瞬间结清。</summary>
    private static PlanAction Redemption() =>
        PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self);

    private static PlanIndependentReplayResult ReplayAt(
        BardPlanningKernel kernel, in PlannerState start, PlanAction opening, long horizonMs)
    {
        PlanStep[] steps =
        {
            PlanStep.FromAction(opening),
            PlanStep.FromAction(PlanAction.Wait(horizonMs)),
        };

        Assert.True(
            PlanIndependentReplay.TryReplay(kernel, start, steps, horizonMs, out var replay),
            $"the {opening.ActionId} trajectory cut at {horizonMs} must be independently replayable");
        Assert.True(replay.IsUsable);
        Assert.False(float.IsNaN(replay.Score));
        return replay;
    }

    /// <summary>逐位比较：不用带精度的浮点断言，避免把「差一点点」读成收敛。</summary>
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
}
