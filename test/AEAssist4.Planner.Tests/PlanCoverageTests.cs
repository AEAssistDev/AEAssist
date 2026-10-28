using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **状态分布覆盖**（P4 第 4 条的可测基础）。
///
/// <para>
/// 计划 §10.4 要求"状态分布必须包含模型自身访问的新状态与有针对性的反例，
/// **不只沿某个固定策略采样**"。这组测试把那句话变成可测的数字。
/// </para>
/// <para>
/// 实测锚点（真实诗人内核，视界 1200，深度 ≤2）：
/// </para>
/// <code>
/// oracle steps=4   oracle-visited states=5
/// all reachable (depth&lt;=2) = 97   unvisited = 94
/// </code>
/// <para>
/// 沿最优轨迹采样只看到 **5/97**，另有 94 个状态永远看不到——而全部读数看起来正常。
/// </para>
/// </summary>
public sealed class PlanCoverageTests
{
    // 深度按"层"数且根算第 0 层（见 `EnumerateReachable` 的说明）。
    //
    // **取 5 是实测出来的**：oracle 的最优轨迹在这道题上走 4 个动作，而
    // `depth=3` 只覆盖前 2 个落点（`missing=2`）、`depth=4` 覆盖 3 个（`missing=1`）、
    // `depth=5` 才 0 缺失。深度太小会让轨迹落点落在枚举之外，
    // 于是 `IsMeaningful` 为假——那不是枚举器坏了，是**夹具深度不够**。
    private const int EnumerateDepth = 5;

    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>枚举可达状态，返回条数。</summary>
    private static int Reachable(
        IPlanningKernel kernel,
        in PlannerState start,
        Span<PlannerState> destination,
        Span<PlanAction> buffer)
    {
        Span<PlannerState> scratch = stackalloc PlannerState[0];
        var count = PlanCoverage.EnumerateReachable(
            kernel, [start], EnumerateDepth, destination, scratch, buffer, out var truncated);
        Assert.False(truncated, "the fixture buffer must hold the whole enumeration");
        return count;
    }

    /// <summary>
    /// **沿最优轨迹采样只覆盖可达状态空间的一小部分**——这就是第 4 条要解决的问题。
    ///
    /// <para>
    /// 判据是"覆盖显著小于 1"。这不是在断言系统有 bug，而是在**钉住一个事实**：
    /// 固定策略采样会漏掉绝大多数可达状态。若将来有人把采样改成全覆盖，
    /// 这条会红，那时应当更新它并说明原因，而不是删掉它。
    /// </para>
    /// </summary>
    [Fact]
    public void OptimalTrajectorySamplingCoversOnlyASmallPartOfTheReachableSpace()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var reachableBuffer = new PlannerState[4096];
        var reachableCount = Reachable(kernel, start, reachableBuffer, buffer);
        Assert.True(reachableCount > 50, $"the fixture needs a broad reachable set, got {reachableCount}");

        // 沿 oracle 的最优方案走一遍，收集它访问过的状态。
        var result = PlanOracle.Solve(kernel, start, start.NowMs + 1_200, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, result.Status);

        var visited = new List<PlannerState> { start };
        var state = start;
        foreach (var step in result.Steps.ToArray())
        {
            if (step.IsAdvance)
            {
                BardMechanics.AdvanceTo(ref state, step.AdvancedToMs);
                continue;
            }

            if (kernel.Apply(state, step.Action, out var next, out _))
            {
                state = next;
                visited.Add(next);
            }
        }

        // **推进经过的中间状态不参与比较。**
        //
        // 首次实测 `meaningful=False`：oracle 的推进步骤会把时钟推到事件边界，
        // 那些中间状态不在"动作可达"枚举里（枚举只走动作），于是
        // `UnreachableVisited > 0` 而覆盖率失去意义。
        // 这不是枚举器的缺陷——两个集合定义不同，比较时不该混用；
        // 所以这里只比较"动作落点"状态（`visited` 已经是这个口径）。
        var report = PlanCoverage.Measure(visited.ToArray(), reachableBuffer.AsSpan(0, reachableCount), EnumerateDepth);

        Assert.True(report.IsMeaningful, $"the report must be meaningful, got {report.Describe()}");
        Assert.True(report.VisitedStates > 0);
        // 覆盖显著不足：实测 5/97 ≈ 0.05。
        Assert.True(
            report.Coverage < 0.5f,
            $"following one optimal trajectory must not look like broad coverage, got {report.Describe()}");
    }

    /// <summary>
    /// **枚举出的可达集合包含轨迹永远到不了的状态**——"有针对性的反例"必须有东西可挑。
    ///
    /// <para>
    /// 若可达集合就是最优轨迹那 5 个，那"反例回灌"无事可做。实测有 94 个未被访问的
    /// 状态，所以这条要求 `reachable > visited`，且差值是显著的。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReachableSetContainsStatesThePolicyNeverVisits()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var reachableBuffer = new PlannerState[4096];
        var reachableCount = Reachable(kernel, start, reachableBuffer, buffer);

        // 只访问起点本身（最极端的"固定策略"）。
        var report = PlanCoverage.Measure([start], reachableBuffer.AsSpan(0, reachableCount), EnumerateDepth);
        Assert.True(report.VisitedStates >= 1);
        Assert.True(
            report.ReachableStates - report.VisitedStates > 50,
            $"the reachable set must contain many states a fixed policy never visits, got {report.Describe()}");
    }

    /// <summary>
    /// **"没枚举"不等于"覆盖率 0"或"全覆盖"**。
    ///
    /// <para>
    /// 分母为 0 时覆盖率必须是 `NaN`。返回 0 会把"没枚举"说成"一个都没覆盖"，
    /// 返回 1 会说成"全覆盖"——两种都是把一个未知量当成已知值，而本仓反复禁止这件事。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEmptyReachableSetYieldsUnknownCoverageNotZeroOrOne()
    {
        var start = Start(out _);
        var report = PlanCoverage.Measure([start], [], depth: 2);

        Assert.True(float.IsNaN(report.Coverage), "no enumeration means unknown coverage, not 0 and not 1");
        Assert.False(report.IsMeaningful);
        // 但"访问了几条"仍然是一个可报的事实。
        Assert.Equal(1, report.VisitedStates);
        Assert.Equal(0, report.ReachableStates);
    }

    /// <summary>
    /// **访问到集合外的状态时，覆盖率失去意义**（而不是被算成超过 1）。
    ///
    /// <para>
    /// 那种情形意味着枚举不完整或两边用了不同的域定义。把它算成"覆盖很好"是最坏的读数，
    /// 所以 `IsMeaningful` 必须为假，且覆盖率被夹在 1 以内。
    /// </para>
    /// </summary>
    [Fact]
    public void VisitingStatesOutsideTheEnumerationMakesTheReportMeaningless()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 枚举里只放起点。
        Span<PlannerState> tiny = [start];

        // 访问一个**不在**枚举里的状态（走一发）。
        var count = kernel.CandidateActions(start, buffer, out _);
        PlannerState elsewhere = start;
        for (var index = 0; index < count; index++)
        {
            if (kernel.Apply(start, buffer[index], out var next, out _))
            {
                elsewhere = next;
                break;
            }
        }

        var report = PlanCoverage.Measure([start, elsewhere], tiny, depth: 1);
        Assert.False(report.IsMeaningful, "a visited state outside the enumeration means the coverage number is void");
        Assert.True(report.UnreachableVisited > 0);
        Assert.InRange(report.Coverage, 0f, 1f);
    }

    /// <summary>
    /// **枚举本身覆盖了真实域**：可达集合规模显著大于 1，且不含截断。
    ///
    /// <para>
    /// 这条防的是"枚举器只走一条路"——那样覆盖率分母极小，任何采样都显得"覆盖良好"。
    /// </para>
    /// <para>
    /// **不钉精确数字。** 我一度想钉 97，但同一个域上：按"每层都展开全部父节点"数得 97，
    /// 按"前沿去重后展开"数得 65——两个都对，只是深度语义不同。钉死任一个都会让
    /// 测试在**实现没变坏**的情况下变红，那属于假警报。这里只钉"够宽"这个性质。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEnumerationItselfIsBroad()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var reachableBuffer = new PlannerState[4096];
        var reachableCount = Reachable(kernel, start, reachableBuffer, buffer);

        Assert.True(
            reachableCount >= 50,
            $"the reachable set must be broad enough for coverage to mean something, got {reachableCount}");
        // 上界只是"夹具缓冲够用"的检查（未截断已在 `Reachable` 里断言）。
        Assert.InRange(reachableCount, 50, 4096);
    }
}
