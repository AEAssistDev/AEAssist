using System.Globalization;
using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **诊断串与产物串必须跨区域设置逐字节一致**（<c>docs/contracts/planner-acceptance-v1.md</c>
/// "冻结要求"：产物在不同区域设置下逐字节一致，唯一例外是墙钟读数本身）。
///
/// <para>
/// 这一条最容易被违反的地方不是哈希（那里已经显式用了不变文化），而是**人类可读的诊断串**：
/// <c>$"...{value:F4}"</c> 会按当前区域选小数点（<c>de-DE</c> 用逗号），于是同一份产物在德语机器上
/// 产生不同字节，"逐字节一致"当场失效——而且只在别人的机器上出现。
/// </para>
/// <para>
/// 测试做法：同一个输入在 <c>de-DE</c>（小数点是逗号）与 <c>en-US</c>（小数点是句点）下各生成一次，
/// 要求两次**完全相同**。若某处漏了不变文化，这两次必然不同。
/// </para>
/// </summary>
public sealed class PlanCultureInvarianceTests
{
    // 在指定区域下跑一段代码，返回它的字符串结果。
    private static string Under(string cultureName, Func<string> action)
    {
        var previous = CultureInfo.CurrentCulture;
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            CultureInfo.CurrentUICulture = previousUi;
        }
    }

    // 两个区域下各生成一次，要求逐字节相同。
    private static void AssertInvariant(Func<string> action)
    {
        var german = Under("de-DE", action);
        var english = Under("en-US", action);
        Assert.Equal(english, german);
    }

    /// <summary><see cref="PlanRewardBreakdown.Describe"/> 的浮点分量必须不随区域变（逗号 vs 句点）。</summary>
    [Fact]
    public void RewardDescribeIsCultureInvariant()
    {
        // 用可精确表示的浮点（0.25/9.75 都在二进制里有限），这样断言的是"格式"而不是"精度"。
        var reward = new PlanRewardBreakdown(1234.5f, 0.25f, 9.75f, 42.125f);

        AssertInvariant(reward.Describe);
        // 句点作为小数点：德语机器上也必须是句点（德语区域默认用逗号）。
        Assert.Contains("1234.5", Under("de-DE", reward.Describe), StringComparison.Ordinal);
        Assert.DoesNotContain(';', Under("de-DE", reward.Describe));
        Assert.DoesNotContain(',', Under("de-DE", reward.Describe));
    }

    /// <summary><see cref="PlanEvidenceParty.Describe"/> 跨区域一致。</summary>
    [Fact]
    public void EvidencePartyDescribeIsCultureInvariant()
    {
        var party = new PlanEvidenceParty(PlanConstraintOwnership.ExternalHeld, 42, "timeline-lock", IsNone: false);

        AssertInvariant(party.Describe);
        Assert.Equal("ExternalHeld[42] timeline-lock", Under("de-DE", party.Describe));
    }

    /// <summary><see cref="PlanConstraintConflict.Describe"/> 跨区域一致。</summary>
    [Fact]
    public void ConstraintConflictDescribeIsCultureInvariant()
    {
        var conflict = new PlanConstraintConflict(
            PlanConstraint.Create(
                PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
                subject: 42, startMs: 1_000, endMs: 3_000, source: "timeline-forbids"),
            PlanConstraint.Create(
                PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
                subject: 42, startMs: 2_000, endMs: 4_000, source: "player-demands"));

        AssertInvariant(conflict.Describe);
        Assert.Contains("timeline-forbids", Under("de-DE", conflict.Describe), StringComparison.Ordinal);
    }

    /// <summary>
    /// <see cref="PlanOracleReport.Describe"/> 是最关键的一处：它印的是浮点收益与 gap。
    /// 可比与不可比两条分支都必须跨区域一致。
    /// </summary>
    [Fact]
    public void OracleReportDescribeIsCultureInvariant()
    {
        var feasible = PlanResult.Feasible(
            ReadOnlyMemory<PlanStep>.Empty,
            new PlanRewardBreakdown(400.75f, 0f, 0f, float.NaN),
            new PlanSearchStatistics(10, 100, false, 2, 2),
            emergencyPolicySource: null,
            optimalityProven: true);
        var reference = PlanResult.Feasible(
            ReadOnlyMemory<PlanStep>.Empty,
            new PlanRewardBreakdown(100.5f, 0f, 0f, float.NaN),
            new PlanSearchStatistics(3, 100, false, 1, 1));

        var comparable = new PlanOracleReport(feasible, reference, Gap: 300.25f);
        Assert.True(comparable.IsComparable);
        AssertInvariant(comparable.Describe);
        Assert.Contains("400.75", Under("de-DE", comparable.Describe), StringComparison.Ordinal);
        Assert.Contains("gap=300.25", Under("de-DE", comparable.Describe), StringComparison.Ordinal);

        // 不可比分支（NaN 不参与格式化，但仍要验一次）。
        var incomparable = new PlanOracleReport(feasible, reference, Gap: float.NaN);
        AssertInvariant(incomparable.Describe);
        Assert.Contains("gap=not-comparable", Under("de-DE", incomparable.Describe), StringComparison.Ordinal);
    }

    /// <summary>
    /// **产物头部的规范串**跨区域一致：它是哈希的输入，任何区域差异都会变成哈希差异，
    /// 于是"同一份产物在不同机器上哈希不同"——整个装载契约就失效了。
    /// </summary>
    [Fact]
    public void ArtifactHeaderCanonicalStringIsCultureInvariant()
    {
        var header = PlannerArtifactHeader.Create(
            factsHash: new string('a', 64),
            mechanicsHash: new string('b', 64),
            modelHash: new string('c', 64),
            policyHash: new string('d', 64));

        AssertInvariant(header.ToCanonicalString);
        AssertInvariant(header.ComputeSelfHash);

        // 浮点哈希用 IEEE 位模式，跨区域逐字节一致。
        var floats = new[] { 1.5f, -0.25f, float.NaN, float.PositiveInfinity };
        AssertInvariant(() => PlannerArtifactHeader.HashOfFloats(floats));
    }

    /// <summary>样本摘要串（含浮点标签）跨区域一致。</summary>
    [Fact]
    public void SampleDescribeIsCultureInvariant()
    {
        var sample = new PlanSample(
            default,
            ReadOnlyMemory<PlanAction>.Empty,
            ReadOnlyMemory<long>.Empty,
            returnToGo: 1234.5f,
            terminalValue: 0.75f,
            isFeasible: true,
            teacherNodeBudget: 9,
            horizonMs: 1_000,
            stochasticScenario: new PlanStochasticScenario(5, "pair-x"),
            evidenceLevel: PlanEvidenceLevel.Model);

        AssertInvariant(sample.Describe);
        Assert.Contains("1234.5", Under("de-DE", sample.Describe), StringComparison.Ordinal);
    }
}
