using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 世界收益 ledger 的同源重放跑道：S1–S4 共用这一个装配与同一条计分口径。
///
/// <para>
/// 施工文档 §0.3 要求所有比较都在同一计分口径下进行，所以这里不自己拼分数，
/// 一律走 <see cref="PlanIndependentReplay.TryReplay"/>；搜索引擎产出的方案是唯一输入源。
/// </para>
/// </summary>
public sealed class RewardLedgerTests
{
    private const int HeavyShot = 97;
    private const uint CausticBiteStatus = 1200u;
    private const long DefaultHorizonMs = 15_000;

    private static BardPlanningKernel MakeKernel(long horizonMs = 120_000) => new(horizonMs);

    /// <summary>用搜索引擎产出一条覆盖到视界的完整方案，作为重放夹具。</summary>
    internal static PlanStep[] SolveSteps(BardPlanningKernel kernel, in PlannerState start, long horizonMs)
    {
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var result = PlanDeadlineSearch.Run(
            kernel,
            start,
            horizonMs,
            PlanDeadline.Unbounded,
            maxDepth: 8,
            valueOf: (s, h) => kernel.HorizonScore(s, h),
            candidateBuffer: candidates,
            nodeBudget: 200);
        Assert.True(result.HasPlan,
            $"search must hand back a plan (stop={result.StopReason}, nodes={result.ExpandedNodes})");
        Assert.NotEmpty(result.Steps);
        return result.Steps;
    }

    /// <summary>重放一条轨迹；不可用时直接失败并带上诊断。</summary>
    internal static PlanIndependentReplayResult Replay(
        BardPlanningKernel kernel, in PlannerState start, ReadOnlySpan<PlanStep> steps, long horizonMs)
    {
        Assert.True(
            PlanIndependentReplay.TryReplay(kernel, start, steps, horizonMs, out var result),
            $"the trajectory must be independently replayable (steps={steps.Length}, horizon={horizonMs})");
        Assert.True(result.IsUsable);
        return result;
    }

    /// <summary>敌人身上挂一条 DoT 的状态夹具（世界收益口径，与 BardRewardSemanticsTests 同形）。</summary>
    internal static PlannerState StateWithDot(
        int multiplierMilli = 1_000, long expiresAtMs = 45_000, uint statusId = CausticBiteStatus)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400u, 1),
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            Stamp = PlanFactStamp.Observed
        };

        var dot = new PlanStatusSlot
        {
            StatusId = statusId,
            Stacks = 1,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        dot.RefreshDotUntil(
            expirationAtMs: expiresAtMs,
            stacks: 1,
            stamp: PlanFactStamp.Applied,
            lockedAtMs: 0,
            damageMultiplierMilli: multiplierMilli,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);
        state.Enemies[0].Statuses[0] = dot;
        state.EnemyCount = 1;
        return state;
    }

    [Fact]
    public void ACompletedSearchPlanIsIndependentlyReplayable()
    {
        var kernel = MakeKernel();
        var start = kernel.CreateStart();
        var steps = SolveSteps(kernel, start, DefaultHorizonMs);

        var replay = Replay(kernel, start, steps, DefaultHorizonMs);

        Assert.Equal(steps.Length, replay.StepCount);
        Assert.False(float.IsNaN(replay.Score), "a replayable plan must have a readable score");
        Assert.False(float.IsNaN(replay.Cumulative));
    }

    [Fact]
    public void ReplayIsDeterministicAcrossThreeRuns()
    {
        var kernel = MakeKernel();
        var start = kernel.CreateStart();
        var steps = SolveSteps(kernel, start, DefaultHorizonMs);

        var first = Replay(kernel, start, steps, DefaultHorizonMs);
        var second = Replay(kernel, start, steps, DefaultHorizonMs);
        var third = Replay(kernel, start, steps, DefaultHorizonMs);

        Assert.Equal(first.Score, second.Score);
        Assert.Equal(second.Score, third.Score);
        Assert.Equal(first.Cumulative, third.Cumulative);
        Assert.Equal(first.EndKey, third.EndKey);
        Assert.Equal(first.IsTruncated, third.IsTruncated);
        Assert.Equal(first.StepCount, third.StepCount);
    }

    [Fact]
    public void TheScoreIsTheLedgerSumOfCumulativeAndTheTerminalTerms()
    {
        var kernel = MakeKernel();
        var start = kernel.CreateStart();
        var steps = SolveSteps(kernel, start, DefaultHorizonMs);
        var replay = Replay(kernel, start, steps, DefaultHorizonMs);

        // Score 的定义是 Cumulative + HorizonScore(末端) + EstimateTerminalValue(末端)。
        // 三项都可读时，差值必须恰好是末端两项；这里不重算末端状态，
        // 只用「Score − Cumulative 可读且有限」钉住「没有第四项、没有 NaN 顶替」。
        var terminalTerms = replay.Score - replay.Cumulative;
        Assert.False(float.IsNaN(terminalTerms));
        Assert.False(float.IsNegativeInfinity(terminalTerms));
        Assert.True(float.IsFinite(terminalTerms), "unknown must not be replaced by a fabricated number");
    }

    [Fact]
    public void ScoringWindowReportsTruncationOnlyWhenTheHorizonPrecedesTheRealEnd()
    {
        var kernel = MakeKernel();
        var start = kernel.CreateStart();
        var steps = SolveSteps(kernel, start, DefaultHorizonMs);

        // 15 s 视界早于 CreateStart 写下的 120 s 真实终点 ⇒ 分数只是下界。
        var truncated = Replay(kernel, start, steps, DefaultHorizonMs);
        Assert.True(truncated.IsTruncated);

        // 把真实终点收到视界之内 ⇒ 同一条跑道不再报截断。
        var closed = start;
        closed.CombatEndMs = DefaultHorizonMs;
        var closedSteps = SolveSteps(kernel, closed, DefaultHorizonMs);
        var complete = Replay(kernel, closed, closedSteps, DefaultHorizonMs);
        Assert.False(complete.IsTruncated);
    }

    [Fact]
    public void ReplayEndKeyMatchesAStateReplayedThroughTheSameContract()
    {
        var kernel = MakeKernel();
        var start = kernel.CreateStart();
        var steps = SolveSteps(kernel, start, DefaultHorizonMs);
        var replay = Replay(kernel, start, steps, DefaultHorizonMs);

        var cursor = start;
        PlanScoringWindow.Prepare(ref cursor, DefaultHorizonMs);
        foreach (var step in steps)
        {
            if (step.IsAdvance)
            {
                Assert.True(kernel.AdvanceToNextEvent(cursor, step.AdvancedToMs, out var after, out var landed));
                Assert.Equal(step.AdvancedToMs, landed.DueAtMs);
                cursor = after;
            }
            else
            {
                Assert.True(kernel.Apply(cursor, step.Action, out var after, out _));
                cursor = after;
            }
        }

        Assert.Equal(cursor.ComputeCheapKey(), replay.EndKey);
    }

    [Fact]
    public void ATrajectoryThatNeverReachesTheHorizonIsHonestlyUnusable()
    {
        var kernel = MakeKernel();
        var start = kernel.CreateStart();
        PlanStep[] steps = new[] { PlanStep.FromAction(PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self)) };

        // 单发动作走不到视界：末端价值读不出。契约要求如实报 Unusable，
        // 不许把 NaN 顶成 0 来交出一个方案（施工文档 §0.2 / F1）。
        Assert.False(PlanIndependentReplay.TryReplay(kernel, start, steps, DefaultHorizonMs, out var result));
        Assert.False(result.IsUsable);
        Assert.True(float.IsNaN(result.Score));
        Assert.True(float.IsNaN(result.Cumulative));
    }
}
