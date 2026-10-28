using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **重规划缓存**：版本键与方案内容一起判，且"不重算"时真的不重算。
///
/// <para>
/// 这些测试用真实诗人内核，因为"首个动作是否仍合法"必须由一个真实内核回答——
/// 用假内核会让这一整类断言变成在同义反复。
/// </para>
/// </summary>
public sealed class PlanReplanCacheTests
{
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    private static PlanStateVersions V(long state = 0, long constraint = 0, long env = 0, long model = 0) =>
        new(state, constraint, env, model);

    /// <summary>造一条真实的、可执行的第一步，用作缓存内容。</summary>
    private static PlanCacheEntry EntryWithRealFirstAction(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        in PlanStateVersions versions)
    {
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out _);
        for (var index = 0; index < count; index++)
        {
            if (!kernel.IsLegal(state, buffer[index], out _))
                continue;
            if (!kernel.Apply(state, buffer[index], out _, out _))
                continue;

            return new PlanCacheEntry(
                versions, [PlanStep.FromAction(buffer[index])], state.NowMs, horizonMs, 0f);
        }

        throw new InvalidOperationException("the fixture needs at least one legal action");
    }

    /// <summary>**没有条目 ⇒ 冷启动。**</summary>
    [Fact]
    public void AnEmptyCacheReportsColdStart()
    {
        var start = Start(out var kernel);
        var cache = new PlanReplanCache();

        Assert.False(cache.HasEntry);
        var decision = cache.ShouldReplan(kernel, V(), start, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.ColdStart, decision.Reason);
    }

    /// <summary>
    /// **版本一致、方案可用 ⇒ 不重算，且取出的就是原来那条。**
    ///
    /// <para>
    /// 判据要两侧：判定说"不重算"，**并且**能真的取出那条方案。
    /// 只断言前者会让"判定说不用算但取不出来"的实现通过——那等于丢弃了方案还假装缓存命中。
    /// </para>
    /// </summary>
    [Fact]
    public void AMatchingVersionKeepsAndReturnsTheStoredPlan()
    {
        var start = Start(out var kernel);
        var versions = V(1, 2, 3, 4);
        var cache = new PlanReplanCache();
        var entry = EntryWithRealFirstAction(kernel, start, start.NowMs + 1_800, versions);
        cache.Store(entry);

        var decision = cache.ShouldReplan(kernel, versions, start, staleAfterMs: 0);
        Assert.False(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.VersionsUnchanged, decision.Reason);

        Assert.True(cache.TryTakeUsable(kernel, start, out var taken));
        Assert.Equal(entry.Steps.Length, taken.Steps.Length);
        Assert.Equal(entry.BuiltAtMs, taken.BuiltAtMs);
    }

    /// <summary>
    /// **版本变了就必须重算**，即使方案内容看起来还行。
    ///
    /// <para>
    /// 这条与"方案是否可用"是两条独立理由：版本变了说明**依据**变了，
    /// 而依据变了之后即使首个动作还合法，后面的选择也可能不同。
    /// </para>
    /// </summary>
    [Fact]
    public void AChangedVersionForcesAReplan()
    {
        var start = Start(out var kernel);
        var cache = new PlanReplanCache();
        cache.Store(EntryWithRealFirstAction(kernel, start, start.NowMs + 1_800, V(1, 2, 3, 4)));

        var decision = cache.ShouldReplan(kernel, V(1, 2, 3, 5), start, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.ModelChanged, decision.Reason);
    }

    /// <summary>
    /// **越过视界的方案不再可用**——哪怕版本一字未变。
    ///
    /// <para>
    /// 这是"只看版本"最典型的漏洞：状态版本在时间推进时未必变
    /// （时间不是状态内容），而一个视界已经过去的方案已经没有可执行的步骤。
    /// </para>
    /// </summary>
    [Fact]
    public void APlanPastItsHorizonIsNoLongerUsable()
    {
        var start = Start(out var kernel);
        var versions = V(1, 1, 1, 1);
        var cache = new PlanReplanCache();
        cache.Store(EntryWithRealFirstAction(kernel, start, start.NowMs + 100, versions));

        var later = start;
        later.NowMs = start.NowMs + 200;

        var decision = cache.ShouldReplan(kernel, versions, later, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.StalePlan, decision.Reason);
        Assert.False(cache.TryTakeUsable(kernel, later, out _));
    }

    /// <summary>
    /// **首个动作已不合法 ⇒ 方案不可用**，这是"版本没变也不能复用"的第二种情形。
    ///
    /// <para>
    /// 用一个**必然非法**的动作造条目（不存在的动作 id），于是无论状态如何它都不合法。
    /// 这条不依赖诗人具体机制，因此稳定。
    /// </para>
    /// </summary>
    [Fact]
    public void AnIllegalFirstActionMakesTheEntryUnusable()
    {
        var start = Start(out var kernel);
        var versions = V(5, 5, 5, 5);

        // 动作 id 0 = "没有动作"（等待以外的不存在动作），内核必然拒绝。
        var bogus = new PlanCacheEntry(
            versions, [PlanStep.FromAction(default)], start.NowMs, start.NowMs + 1_800, 0f);

        Assert.False(bogus.IsUsableAt(kernel, start));

        var cache = new PlanReplanCache();
        cache.Store(bogus);

        var decision = cache.ShouldReplan(kernel, versions, start, staleAfterMs: 0);
        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.StalePlan, decision.Reason);
    }

    /// <summary>
    /// **空方案（"什么都不做直到视界"）是合法方案，只要还没到视界。**
    ///
    /// <para>
    /// `PlanResult` 的文档明确说"什么都不做"本身是一个合法方案，所以缓存不能把它
    /// 当成"没有方案"。这一条挡住"用 `Steps.Length == 0` 当缓存未命中"的实现。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEmptyPlanIsAValidCacheHit()
    {
        var start = Start(out var kernel);
        var versions = V(3, 3, 3, 3);
        var cache = new PlanReplanCache();
        cache.Store(new PlanCacheEntry(versions, [], start.NowMs, start.NowMs + 1_800, 0f));

        Assert.True(cache.ShouldReplan(kernel, versions, start, staleAfterMs: 0) is { ShouldReplan: false });
        Assert.True(cache.TryTakeUsable(kernel, start, out var taken));
        Assert.Empty(taken.Steps);
    }

    /// <summary>
    /// **周期刷新到达后触发重算**，且理由明确是刷新而不是版本变化。
    /// </summary>
    [Fact]
    public void TheStaleLimitTriggersAPeriodicRefresh()
    {
        var start = Start(out var kernel);
        var versions = V(4, 4, 4, 4);
        var cache = new PlanReplanCache();
        cache.Store(EntryWithRealFirstAction(kernel, start, start.NowMs + 10_000, versions));

        var later = start;
        later.NowMs = start.NowMs + 500;

        var decision = cache.ShouldReplan(kernel, versions, later, staleAfterMs: 400);

        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.PeriodicRefresh, decision.Reason);
    }

    /// <summary>**清空后回到冷启动**，不能让"清空"变成"仍然命中"。</summary>
    [Fact]
    public void ClearingTheCacheReturnsToColdStart()
    {
        var start = Start(out var kernel);
        var versions = V(6, 6, 6, 6);
        var cache = new PlanReplanCache();
        cache.Store(EntryWithRealFirstAction(kernel, start, start.NowMs + 1_800, versions));
        cache.Clear();

        Assert.False(cache.HasEntry);
        Assert.Equal(PlanReplanReason.ColdStart, cache.ShouldReplan(kernel, versions, start, 0).Reason);
        Assert.False(cache.TryTakeUsable(kernel, start, out _));
    }
}
