using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **新状态探索**：计划 §P3 第 4 条的最后一块（"冷启动课程、合法状态生成与**新状态探索**"）。
///
/// <para>
/// <see cref="PlanStateSampler"/> 已经能做"合法状态生成"，但它是**无记忆**的：
/// 每次 `Sample` 都从同一起点重新走，且完全不看"这个局面以前见过没有"。
/// </para>
/// <para>
/// 实测：从 `CreateStart` 随机游走 16 次，**全部 `ObligationCount = 0`**——
/// 它只在"无约束"那个子空间里打转。而教师的训练数据如果只覆盖那个子空间，
/// 学生在"有约束"的局面下就没有依据。
/// </para>
/// </summary>
public sealed class PlanStateExplorerTests
{
    /// <summary>
    /// **探索能覆盖到带义务的子空间**——那正是随机游走产物里永远为 0 的维度。
    ///
    /// <para>
    /// 判据两侧：① 产出里**有**带义务的状态（否则"覆盖"是假的）；
    /// ② 且全部与已知集合不重复（否则只是在重复采样）。
    /// </para>
    /// </summary>
    [Fact]
    public void ExplorationReachesTheConstrainedSubspace()
    {
        var kernel = new BardPlanningKernel(120_000);
        var plain = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref plain, PlanTargetId.For(7UL, 1));

        // 前置：**裸采样器**产不出带义务的状态（这是探索要解决的那个缺口）。
        var samplerOutput = new PlannerState[8];
        var sampled = new PlanStateSampler(kernel, seed: 7).Sample(plain, 120_000, 8, 6, samplerOutput);
        Assert.True(sampled > 0);
        for (var index = 0; index < sampled; index++)
        {
            Assert.Equal(0, samplerOutput[index].ObligationCount);
        }

        // 探索：起点里带上义务，覆盖那个子空间。
        var seeds = new PlannerState[4];
        seeds[0] = plain;
        seeds[1] = plain;
        Assert.True(seeds[1].TryAddObligation(
            PlanConstraintKind.ActionObligation, 100,
            plain.NowMs + 2_000, plain.NowMs + 4_000, PlanFactStamp.Observed));
        seeds[2] = plain;
        Assert.True(seeds[2].TryAddObligation(
            PlanConstraintKind.ActionObligation, 7406,
            plain.NowMs + 3_000, plain.NowMs + 6_000, PlanFactStamp.Observed));
        seeds[3] = plain;

        var destination = new PlannerState[8];
        var fresh = PlanStateExplorer.Explore(
            kernel, seeds, ReadOnlySpan<long>.Empty, 120_000, maxStepsPerWalk: 6, randomSeed: 11, destination);

        Assert.True(fresh > 0, "exploration must produce at least one state");

        var coverage = PlanStateExplorer.Measure(seeds.Length, destination.AsSpan(0, fresh));
        Assert.True(
            coverage.WithObligations > 0,
            "exploration must reach states that carry obligations, otherwise it only covers the unconstrained subspace");
        Assert.True(coverage.WithTargets > 0, "exploration must keep targets in view");
        Assert.True(coverage.CoversAllSurfaces);
    }

    /// <summary>
    /// **已知集合里的状态不会被当成新状态**——去重口径。
    ///
    /// <para>
    /// 判据：把上一次探索的产物全部当作 `known`，再探索一次，产出必须**显著少于**
    /// 第一次（理想是 0，但随机游走可能走出别的落点，所以只要求变少）。
    /// 一个忽略 `known` 的实现会让两次产出一样多，而读数上看不出来。
    /// </para>
    /// </summary>
    [Fact]
    public void AlreadyKnownStatesAreNotReportedAsFresh()
    {
        var kernel = new BardPlanningKernel(120_000);
        var plain = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref plain, PlanTargetId.For(7UL, 1));
        var seeds = new[] { plain, plain, plain, plain };

        var first = new PlannerState[8];
        var firstCount = PlanStateExplorer.Explore(
            kernel, seeds, ReadOnlySpan<long>.Empty, 120_000, 6, randomSeed: 11, first);
        Assert.True(firstCount > 0);

        // 把第一次的产物全部当已知。
        var known = new long[firstCount];
        for (var index = 0; index < firstCount; index++)
            known[index] = first[index].ComputeCheapKey();

        var second = new PlannerState[8];
        var secondCount = PlanStateExplorer.Explore(
            kernel, seeds, known, 120_000, 6, randomSeed: 11, second);

        Assert.True(
            secondCount < firstCount,
            $"states already in the known set must not count as fresh, got {secondCount} then {firstCount}");
    }

    /// <summary>
    /// **没探索过不冒充覆盖了**——反例护栏。
    ///
    /// <para>
    /// 一个"从不冒烟"的实现（`Attempted = 0` 时 `CoversAllSurfaces` 仍为真）
    /// 会让"没探索"看起来像"覆盖完整"。这条钉住两条边界：
    /// 空输入 ⇒ `Freshness` 为 `NaN`（不是 0）、`CoversAllSurfaces` 为假。
    /// </para>
    /// </summary>
    [Fact]
    public void DoingNothingDoesNotClaimCoverage()
    {
        var empty = PlanStateExplorer.Measure(0, ReadOnlySpan<PlannerState>.Empty);
        Assert.True(float.IsNaN(empty.Freshness), "no exploration is not the same as zero freshness");
        Assert.False(empty.CoversAllSurfaces);

        // 有尝试但没有产出 ⇒ 也不覆盖。
        var producedNothing = PlanStateExplorer.Measure(4, ReadOnlySpan<PlannerState>.Empty);
        Assert.Equal(0f, producedNothing.Freshness);
        Assert.False(producedNothing.CoversAllSurfaces);
    }
    /// <summary>
    /// **探索要能超过种子数**——否则它只是"给输入改个名字"。
    ///
    /// <para>
    /// P3 第六次评审的决定性证据：原实现"只做去重"，变异（完全不游走、
    /// 直接把 seed 当产物）→ **424 全绿**。因为产物上限就是 `seeds.Length`。
    /// </para>
    /// <para>
    /// 修法两条：① **前沿扩展**（新状态进前沿，下一轮从它继续走）；
    /// ② **必须前进**（`NowMs` 不增加的候选不算新状态）。
    /// </para>
    /// <para>
    /// 判据：**只给 2 个种子、要 12 个产物**，产出必须**多于种子数**，
    /// 且每一条产物的时刻都严格晚于起点。两条一起才能排除"重命名输入"。
    /// </para>
    /// </summary>
    [Fact]
    public void ExplorationGoesDeeperThanTheSeedSet()
    {
        var kernel = new BardPlanningKernel(120_000);
        var plain = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref plain, PlanTargetId.For(7UL, 1));

        var seeds = new[] { plain, plain };
        var destination = new PlannerState[12];

        var produced = PlanStateExplorer.Explore(
            kernel, seeds, ReadOnlySpan<long>.Empty, 120_000, maxStepsPerWalk: 6, randomSeed: 11, destination);

        Assert.True(
            produced > seeds.Length,
            $"exploration must go deeper than the seed set, got {produced} from {seeds.Length} seeds");

        for (var index = 0; index < produced; index++)
        {
            Assert.True(
                destination[index].NowMs > plain.NowMs,
                $"a discovered state must have advanced past the starting instant, got {destination[index].NowMs}");
        }
    }}
