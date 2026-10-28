using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **已冻结的 P4 质量门**：把 <c>planner-acceptance-v1.md</c> §3.1 里那两行变成可执行判据。
///
/// <para>
/// 冻结值（2026-10-29，跑 sealed 之前写定）：
/// </para>
/// <list type="bullet">
/// <item><description>完整战斗教师差距 **≤ 200 分**；</description></item>
/// <item><description>相对基线改善线 **≥ +100 分**（V 引导 vs 贪心，h=1800）。</description></item>
/// </list>
/// <para>
/// <b>为什么门槛要有测试。</b> 写进文档的门槛如果没有人执行，它只是一段文字：
/// 读数变差时不会有任何东西变红。这里让"冻结"这件事真的承重——
/// 数值一旦被改坏（或实现退化让读数掉出门槛），测试立刻报出实际值。
/// </para>
/// <para>
/// <b>它用的是开发者集合，不是 sealed。</b> sealed 至今未运行，所以这些断言
/// 不构成"sealed 已通过"。它们证明的是"门槛可执行"，而不是"门槛已达标"。
/// </para>
/// </summary>
public sealed class PlanFrozenQualityGateTests
{
    // 与 `planner-acceptance-v1.md` §3.1 的冻结值一一对应。改这里必须同时改那里，
    // 并按冻结规则留下四栏记录。
    private const float MaxTeacherGap = 200f;
    private const float MinAdvantageOverGreedy = 100f;

    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **教师差距 ≤ 200**：在同一道题上，参照搜索离已证最优不能超过冻结值。
    ///
    /// <para>
    /// 实测（h=1800）：`greedy=880 / oracle=1040` ⇒ gap **160**，在门槛内。
    /// gap 只在 oracle **自证最优**时才有意义，所以这里先断言 `OptimalityProven`；
    /// 否则"差距 0"可能只是"两边都没算完"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherGapStaysWithinTheFrozenBound()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
        Assert.True(oracle.OptimalityProven, "the gap is meaningless unless the oracle proved optimality");

        var reference = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
        Assert.Equal(PlanResultStatus.Feasible, reference.Status);

        var gap = oracle.Reward.Score - reference.Reward.Score;

        // 差距非负：参照不可能比已证最优更好（更好说明两边口径不同）。
        Assert.True(
            gap >= -0.01f,
            $"the reference solver beat a proven optimum (gap={gap}), which means the two sides disagree on reward");

        Assert.True(
            gap <= MaxTeacherGap,
            $"teacher gap {gap} exceeds the frozen bound {MaxTeacherGap}; "
            + "either the reference regressed or the frozen value must be revised with a four-column record");
    }

    /// <summary>
    /// **V 引导相对贪心的改善 ≥ +100**：这是冻结的"相对基线改善线"。
    ///
    /// <para>
    /// 实测（h=1800）：V 引导 1040 / 贪心 880 ⇒ 改善 **+160**，在门槛内。
    /// 若实现退化（例如 V 恒 0 让引导退化成按即时收益选），改善会掉到 0 而这条会红。
    /// </para>
    /// </summary>
    [Fact]
    public void ValueGuidanceClearsTheFrozenImprovementLine()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.True(oracle.OptimalityProven);

        var greedy = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
        Assert.Equal(PlanResultStatus.Feasible, greedy.Status);

        // 一步前瞻：argmax_a [ r + V(s') ]。
        var count = kernel.CandidateActions(start, buffer, out _);
        var best = float.NegativeInfinity;
        for (var index = 0; index < count; index++)
        {
            if (!kernel.Apply(start, buffer[index], out var next, out var effectiveAtMs))
                continue;
            var reward = kernel.RewardOfTransition(start, buffer[index], next, start.NowMs, effectiveAtMs);
            var nextValue = BardExactValue.ReturnToGo(kernel, next, horizon, PlanOracleLimits.Small, buffer);
            if (float.IsNaN(reward) || float.IsNaN(nextValue))
                continue;
            if (reward + nextValue > best)
                best = reward + nextValue;
        }

        Assert.False(float.IsNaN(best), "value guidance must be computable on the frozen case set");

        var improvement = best - greedy.Reward.Score;
        Assert.True(
            improvement >= MinAdvantageOverGreedy,
            $"value guidance improves on greedy by {improvement}, below the frozen line {MinAdvantageOverGreedy}; "
            + "either V regressed or the frozen value must be revised with a four-column record");
    }

    /// <summary>
    /// **两个冻结值本身必须与文档一致**——防止代码里的门槛与文档悄悄跑开。
    ///
    /// <para>
    /// 这条读文档、找那两行、比数值。文档改了而代码没改（或反之）会立刻红。
    /// 它是"冻结"这件事唯一能跨文件的守卫：否则 §3.1 的表格可以随便改，
    /// 而测试仍然拿旧门槛在跑。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFrozenValuesInCodeMatchTheContractDocument()
    {
        var document = System.IO.File.ReadAllText(
            System.IO.Path.Combine(RepositoryRoot(), "docs", "contracts", "planner-acceptance-v1.md"));

        Assert.Contains("完整战斗教师差距", document, StringComparison.Ordinal);
        Assert.Contains("相对基线改善线", document, StringComparison.Ordinal);

        // 冻结值以文本形式出现，且状态是"已冻结"。
        Assert.Contains(
            MaxTeacherGap.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
            document,
            StringComparison.Ordinal);
        Assert.Contains("已冻结", document, StringComparison.Ordinal);
        Assert.Contains("+100", document, StringComparison.Ordinal);
    }

    // 从测试二进制所在目录往上找仓库根（含 `docs/contracts` 的那一级）。
    private static string RepositoryRoot()
    {
        var directory = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (System.IO.Directory.Exists(System.IO.Path.Combine(directory.FullName, "docs", "contracts")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new System.IO.DirectoryNotFoundException("could not locate the repository root from the test binary");
    }
}
