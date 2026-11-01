using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **轨迹改进**：计划给离线教师的职责之一是"高预算联合搜索、**轨迹改进**与标签生成"。
///
/// <para>
/// 在此之前"轨迹改进"在 `src/`+`tools/` 里**零代码**——教师要么从头搜一条新的，
/// 要么用现有那条，没有"在已有解上继续赚"的路径。
/// </para>
/// </summary>
public sealed class PlanTrajectoryImproverTests
{
    /// <summary>
    /// **弱解能被改进，且改进后的分数经独立重放确认。**
    ///
    /// <para>
    /// 判据：① `Improved == true`；② `After > Before`；③ 改进后的轨迹
    /// 经**独立重放**（逐区间计费）得到的分数与 `After` 一致。
    /// 第三条是关键——只看"变大了"会被"算错了"骗过。
    /// </para>
    /// </summary>
    [Fact]
    public void AWeakTrajectoryGetsImprovedAndTheNewScoreReplays()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanStep[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;

        // 故意造一条弱基线：动作上限 3。
        var weak = PlanOracle.Solve(
            kernel, start, horizonMs, PlanOracleLimits.Small with { MaxActions = 3 }, buffer);
        Assert.Equal(PlanResultStatus.Feasible, weak.Status);

        var improved = PlanTrajectoryImprover.Improve(
            kernel, start, weak.Steps.Span, checkpointIndex: 0, weak.Reward.Score,
            horizonMs, PlanOracleLimits.Small, buffer, destination);

        Assert.True(improved.Improved, "a 3-action baseline must be improvable");
        Assert.True(improved.After > improved.Before);

        // ③ 独立重放确认那个分数是真的。
        Assert.True(PlanCheckpoint.TryScoreForImprovement(
            kernel, start, improved.ImprovedTrajectory.Span, horizonMs, out var replayed));
        Assert.Equal(improved.After, replayed, 2);
    }

    /// <summary>
    /// **不许凭空变好**：不可能更优时返回 `None`，而不是给出一个更大的数。
    ///
    /// <para>
    /// 这条钉的是"改进"的门槛。若实现直接用 `suffix.Reward.Score` 当新分数
    /// （我第一版就是），它会报一个 `delta=667` 的假改进——因为 suffix 分
    /// 不含前缀收益，两者不可比。实测那个错法在 `cut=3` 上立刻显现。
    /// </para>
    /// <para>
    /// 判据：把 `baselineScore` 抬到一个**高于任何可达分数**的值，
    /// 改进必须返回 `None`（不许"越过"一个不可能的目标）。
    /// </para>
    /// </summary>
    [Fact]
    public void AnImpossibleBaselineYieldsNoImprovement()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanStep[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;

        var baseline = PlanOracle.Solve(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, baseline.Status);

        var impossible = PlanTrajectoryImprover.Improve(
            kernel, start, baseline.Steps.Span, checkpointIndex: 3,
            baselineScore: 1_000_000f,
            horizonMs, PlanOracleLimits.Small, buffer, destination);

        Assert.False(impossible.Improved, "nothing can beat an unreachable baseline");
        Assert.Equal(0, impossible.Delta);
    }

    /// <summary>
    /// **空轨迹 / 越界切点 ⇒ `None`**，不是异常也不是"零改进"。
    /// </summary>
    [Fact]
    public void DegenerateInputsYieldNone()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanStep[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 6_000;

        var baseline = PlanOracle.Solve(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, baseline.Status);

        Assert.False(PlanTrajectoryImprover.Improve(
            kernel, start, ReadOnlySpan<PlanStep>.Empty, 0, baseline.Reward.Score,
            horizonMs, PlanOracleLimits.Small, buffer, destination).Improved);

        Assert.False(PlanTrajectoryImprover.Improve(
            kernel, start, baseline.Steps.Span, baseline.Steps.Length + 5, baseline.Reward.Score,
            horizonMs, PlanOracleLimits.Small, buffer, destination).Improved);
    }
    /// <summary>
    /// **改进后的分数必须从起点重算，不能用 suffix 自己的分数**（反例护栏）。
    ///
    /// <para>
    /// 我第一版这里直接用 `suffix.Reward.Score` 当新分数。在前缀收益为 0 的起点上
    /// 它**恰好**等于拼接后的分数，所以三个测试全绿——变异存活。
    /// </para>
    /// <para>
    /// 要让它显形，必须让**前缀有真实收益**。挂一条 DoT 之后再切：
    /// `suffixOnly = 1630.8` 而 `after = 1790.8`，**差 160**。
    /// 若实现用了 suffix 分，"改进了多少"就会少算那 160。
    /// </para>
    /// <para>
    /// 判据：① `After` 必须能被独立重放确认；② `After` **不等于** suffix 单独的分数
    /// ——后者证明这条测试真的走到了"前缀非零"的分支。
    /// </para>
    /// </summary>
    [Fact]
    public void TheImprovedScoreIsRecomputedFromTheStartNotTakenFromTheSuffix()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanStep[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;

        // **前缀必须有真实收益**：先挂一条 DoT。
        var seeded = start;
        var count = kernel.CandidateActions(seeded, buffer, out _);
        var dotApplied = false;
        for (var index = 0; index < count; index++)
        {
            if (buffer[index].ActionId != 7_406 || buffer[index].Target.Enemy.IsNone)
                continue;

            kernel.Apply(seeded, buffer[index], out var afterDot, out _);
            seeded = afterDot;
            dotApplied = true;
            break;
        }

        Assert.True(dotApplied, "the fixture needs a DoT so the prefix carries real reward");

        // **基线必须是"弱"的**（限额小于可用），否则它已经用满额度、
        // 在同一预算下无法再改进——P3 第六次评审的额度修复之后，那是正确行为。
        var loose = PlanOracleLimits.Small with { MaxActions = 3 };
        var baseline = PlanOracle.Solve(kernel, seeded, horizonMs, loose, buffer);
        Assert.Equal(PlanResultStatus.Feasible, baseline.Status);

        const int cut = 2;
        var improved = PlanTrajectoryImprover.Improve(
            kernel, seeded, baseline.Steps.Span, cut, baseline.Reward.Score,
            horizonMs, PlanOracleLimits.Small, buffer, destination);

        Assert.True(improved.Improved, "a 3-action baseline must be improvable within a larger budget");

        // ① 独立重放确认。
        Assert.True(PlanCheckpoint.TryScoreForImprovement(
            kernel, seeded, improved.ImprovedTrajectory.Span, horizonMs, out var replayed));
        Assert.Equal(improved.After, replayed, 2);

        // ② 与"只看 suffix"的分数不同——证明前缀收益非零，这条测试真的能抓住那个错法。
        Assert.True(
            PlanCheckpoint.TryReplayForImprovement(
                kernel, seeded, baseline.Steps.Span[..cut], horizonMs, out var checkpoint));
        var suffixOnly = PlanOracle.Solve(kernel, checkpoint, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(suffixOnly.Reward.HasScore);
        Assert.True(
            Math.Abs(suffixOnly.Reward.Score - improved.After) > 0.01f,
            "the fixture must have a non-zero prefix reward, otherwise this test cannot catch the suffix-score mistake");
    }
    /// <summary>
    /// **改进后的计划不得超出原预算的动作额度**（P3 第六次评审的核心 blocker）。
    ///
    /// <para>
    /// 原实现把**完整**的 `limits` 传给后缀的 `Solve`，于是总动作数是
    /// `前缀已用 + MaxActions`。评审的决定性对照：报出的增量与
    /// "把 cap 抬高到 9 再从头搜"逐位相同（`cut=3→1884==Solve(cap=9)`），
    /// 而拼接后 `actions=7 > MaxActions=6`。
    /// 也就是说那些"改进"**全部来自重新获得一份完整额度**，不是"在更好起点上继续"。
    /// </para>
    /// <para>
    /// 判据两条，缺一不可：
    /// ① 改进后的真实动作数（非等待、非推进）**不得超过 `limits.MaxActions`**；
    /// ② 已经用满额度的基线**不得**被"改进"——因为同一预算下改不动，那是正确结果。
    /// </para>
    /// </summary>
    [Fact]
    public void ImprovementsNeverExceedTheOriginalActionBudget()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanStep[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;
        var limits = PlanOracleLimits.Small;

        static int CountActions(ReadOnlySpan<PlanStep> steps)
        {
            var count = 0;
            for (var index = 0; index < steps.Length; index++)
            {
                if (steps[index].IsAdvance || steps[index].Action.IsWait)
                    continue;

                count++;
            }

            return count;
        }

        // ② 用满额度的基线：任何切点都不许"改进"。
        var saturated = PlanOracle.Solve(kernel, start, horizonMs, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, saturated.Status);

        for (var cut = 0; cut <= saturated.Steps.Length; cut += 2)
        {
            var attempt = PlanTrajectoryImprover.Improve(
                kernel, start, saturated.Steps.Span, cut, saturated.Reward.Score,
                horizonMs, limits, buffer, destination);

            Assert.False(
                attempt.Improved,
                $"cut={cut}: a budget-saturated baseline must not be improvable within the same budget");
        }

        // ① 弱基线允许改进，但结果必须在额度内。
        var loose = limits with { MaxActions = 3 };
        var weak = PlanOracle.Solve(kernel, start, horizonMs, loose, buffer);
        Assert.Equal(PlanResultStatus.Feasible, weak.Status);

        var improved = PlanTrajectoryImprover.Improve(
            kernel, start, weak.Steps.Span, 0, weak.Reward.Score, horizonMs, limits, buffer, destination);

        if (improved.Improved)
        {
            Assert.True(
                CountActions(improved.ImprovedTrajectory.Span) <= limits.MaxActions,
                $"the improved plan must stay within the original action budget " +
                $"({CountActions(improved.ImprovedTrajectory.Span)} > {limits.MaxActions})");
        }
    }}
