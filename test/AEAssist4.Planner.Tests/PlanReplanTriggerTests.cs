using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **重规划触发**（计划 §9.1："重规划由重要事件、控制/义务版本变化和必要的周期刷新触发；
/// 不是每帧无条件重算完整树"）。
///
/// <para>
/// 这组测试钉的是两种方向相反的错误，它们的代价完全不同：
/// </para>
/// <list type="bullet">
/// <item><description>**该重算时没重算** ⇒ 拿着过期方案执行，直接打错；</description></item>
/// <item><description>**不该用时复用了** ⇒ 键对不上却当对得上，同样打错，但更难查。</description></item>
/// </list>
/// <para>
/// 而"多算一次"只是慢，不是错。所以判定的偏向应当是"宁可多算"，
/// 但**不能**退化成"每帧都算"——实测一次决策 p50 3.8ms 到 307ms，每帧都算等于永远算不完。
/// </para>
/// </summary>
public sealed class PlanReplanTriggerTests
{
    private static PlanStateVersions Versions(
        long state = 0, long constraints = 0, long environment = 0, long model = 0) =>
        new(state, constraints, environment, model);

    /// <summary>**没有缓存 ⇒ 冷启动**，且理由必须是 `ColdStart` 而不是"版本变了"。</summary>
    [Fact]
    public void WithNoCacheTheDecisionIsColdStart()
    {
        var decision = PlanReplanTrigger.Evaluate(
            previous: null, Versions(), hasUsablePlan: false,
            millisecondsSinceLastPlan: 0, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.ColdStart, decision.Reason);
    }

    /// <summary>
    /// **四个版本分量任一变化都必须触发重算**，且理由报出**具体哪一个**。
    ///
    /// <para>
    /// 逐分量断言是有意的：若实现只写 `previous != current`（record 相等），
    /// "变了就重算"是对的，但**读数里永远只有一个笼统的理由**，
    /// 于是"约束变化导致的抖动"与"状态变化导致的抖动"无法分辨，
    /// 而前者往往是设计问题、后者是正常的。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(nameof(PlanStateVersions.StateVersion), PlanReplanReason.StateChanged)]
    [InlineData(nameof(PlanStateVersions.ConstraintVersion), PlanReplanReason.ConstraintsChanged)]
    [InlineData(nameof(PlanStateVersions.EnvironmentVersion), PlanReplanReason.EnvironmentChanged)]
    [InlineData(nameof(PlanStateVersions.ModelVersion), PlanReplanReason.ModelChanged)]
    public void EachVersionComponentTriggersItsOwnReason(string component, PlanReplanReason expected)
    {
        var previous = Versions(1, 2, 3, 4);
        var current = component switch
        {
            nameof(PlanStateVersions.StateVersion) => previous with { StateVersion = 2 },
            nameof(PlanStateVersions.ConstraintVersion) => previous with { ConstraintVersion = 3 },
            nameof(PlanStateVersions.EnvironmentVersion) => previous with { EnvironmentVersion = 4 },
            _ => previous with { ModelVersion = 5 }
        };

        var decision = PlanReplanTrigger.Evaluate(
            previous, current, hasUsablePlan: true,
            millisecondsSinceLastPlan: 0, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan, $"{component} changed, so a replan is required");
        Assert.Equal(expected, decision.Reason);
    }

    /// <summary>
    /// **版本一致且未陈旧 ⇒ 不重算。** 这是"不每帧重算"这条要求的落点。
    /// </summary>
    [Fact]
    public void IdenticalVersionsKeepTheCachedPlan()
    {
        var versions = Versions(7, 8, 9, 10);
        var decision = PlanReplanTrigger.Evaluate(
            versions, versions, hasUsablePlan: true,
            millisecondsSinceLastPlan: 5, staleAfterMs: 1_000);

        Assert.False(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.VersionsUnchanged, decision.Reason);
    }

    /// <summary>
    /// **版本没变但方案已不适用 ⇒ 必须重算**，且理由必须是 `StalePlan`。
    ///
    /// <para>
    /// 这一档是本类型里最容易漏掉的：只看版本的实现会复用一个"首个动作已经不合法"
    /// 或"起点早于当前时刻"的方案。版本全等在这里**不能**作为复用的充分条件。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnusablePlanIsReplannedEvenWhenVersionsMatch()
    {
        var versions = Versions(7, 8, 9, 10);
        var decision = PlanReplanTrigger.Evaluate(
            versions, versions, hasUsablePlan: false,
            millisecondsSinceLastPlan: 0, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan, "an unusable plan must never be kept just because versions match");
        Assert.Equal(PlanReplanReason.StalePlan, decision.Reason);
    }

    /// <summary>
    /// **陈旧上限到达时周期刷新**，未到达时不刷新。
    ///
    /// <para>
    /// 两侧都断言：只断言"到了会刷"会让"永远刷"也通过；只断言"没到不刷"会让"永不刷"也通过。
    /// </para>
    /// </summary>
    [Fact]
    public void PeriodicRefreshFiresOnlyAtTheStaleLimit()
    {
        var versions = Versions(1, 1, 1, 1);

        var before = PlanReplanTrigger.Evaluate(
            versions, versions, hasUsablePlan: true,
            millisecondsSinceLastPlan: 999, staleAfterMs: 1_000);
        Assert.False(before.ShouldReplan);

        var at = PlanReplanTrigger.Evaluate(
            versions, versions, hasUsablePlan: true,
            millisecondsSinceLastPlan: 1_000, staleAfterMs: 1_000);
        Assert.True(at.ShouldReplan);
        Assert.Equal(PlanReplanReason.PeriodicRefresh, at.Reason);
    }

    /// <summary>
    /// **`staleAfterMs <= 0` 关闭周期刷新**，而不是"立刻刷新"。
    ///
    /// <para>
    /// 这是一个容易反向的默认值：把"没设置"当成"0 就立刻刷"会让一次配置遗漏
    /// 变成每帧重算。关闭必须是**关闭**。
    /// </para>
    /// </summary>
    [Fact]
    public void ANonPositiveStaleLimitDisablesPeriodicRefresh()
    {
        var versions = Versions(2, 2, 2, 2);
        foreach (var staleAfterMs in new long[] { 0, -1, long.MinValue })
        {
            var decision = PlanReplanTrigger.Evaluate(
                versions, versions, hasUsablePlan: true,
                millisecondsSinceLastPlan: long.MaxValue, staleAfterMs: staleAfterMs);

            Assert.False(decision.ShouldReplan, $"staleAfterMs={staleAfterMs} must disable refresh entirely");
        }
    }

    /// <summary>
    /// **理由的分类必须互斥且覆盖全部**：每一档要么是版本驱动，要么是刷新，不能两者都是。
    ///
    /// <para>
    /// 这条挡住"分类写成恒真"或"某一档漏分类"。若两者都为真，
    /// "有多少次重算是真正必要的"这个读数就无法计算。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryReasonBelongsToExactlyOneCategory()
    {
        foreach (var reason in Enum.GetValues<PlanReplanReason>())
        {
            var versionDriven = reason.IsVersionDriven();
            var refresh = reason.IsRefresh();

            // VersionsUnchanged 是"不重算"，它两类的不是——必须单独成立。
            if (reason == PlanReplanReason.VersionsUnchanged)
            {
                Assert.False(versionDriven);
                Assert.False(refresh);
                continue;
            }

            Assert.True(versionDriven ^ refresh, $"{reason} must be exactly one of version-driven or refresh");
        }
    }

    /// <summary>**每一档都有各自可读的名字**，不能两条映射到同一个字符串。</summary>
    [Fact]
    public void EveryReasonHasItsOwnName()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reason in Enum.GetValues<PlanReplanReason>())
        {
            var name = reason.Describe();
            Assert.DoesNotContain(name, "unknown", StringComparison.Ordinal);
            Assert.True(names.Add(name), $"{reason} shares the name '{name}' with another reason");
        }
    }

    /// <summary>
    /// **陈旧方案优先于版本比对**：即使版本全等，只要方案不可用就必须重算。
    ///
    /// <para>
    /// 与 <see cref="AnUnusablePlanIsReplannedEvenWhenVersionsMatch"/> 的区别：
    /// 这条用**正在变化的版本**加不可用方案，断言理由是 `StalePlan` 而不是某个版本理由——
    /// 判定顺序被钉住，否则"哪一档优先"会随实现改动而变。
    /// </para>
    /// </summary>
    [Fact]
    public void StalePlanTakesPrecedenceOverVersionComparison()
    {
        var previous = Versions(1, 1, 1, 1);
        var current = Versions(9, 9, 9, 9);

        var decision = PlanReplanTrigger.Evaluate(
            previous, current, hasUsablePlan: false,
            millisecondsSinceLastPlan: 0, staleAfterMs: 0);

        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.StalePlan, decision.Reason);
    }
}
