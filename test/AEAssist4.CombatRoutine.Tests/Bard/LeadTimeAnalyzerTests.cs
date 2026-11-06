using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>B4 的提前量分析器：纯函数，输入逐帧决策 + 成功 GCD 提交。</summary>
public sealed class LeadTimeAnalyzerTests
{
    private static readonly uint BurstShotId = BardActions.Of(BardAction.BurstShot).CanonicalId;
    private static readonly uint CausticBiteId = BardActions.Of(BardAction.CausticBite).CanonicalId;

    [Fact]
    public void StableEarlyChoiceUsesTheFirstFrameOfTheFinalRun()
    {
        var decisions = new List<DecisionTrace>();
        for (var at = 100; at < 5_000; at += 100)
            decisions.Add(Frame(at, BardAction.BurstShot, 5_000));

        var report = LeadTimeAnalyzer.Analyze(
            "s", decisions, Submissions((0, CausticBiteId), (5_000, BurstShotId)));

        var sample = Assert.Single(report.Samples);
        Assert.Equal(5_000, sample.GcdReadyMs);
        Assert.Equal(100, sample.DecisionReadyMs);
        Assert.Equal(4_900, sample.FinalDecisionMs);
        Assert.Equal(4_900, sample.LeadMs);
        Assert.Equal(100, sample.FinalLeadMs);
    }

    [Fact]
    public void OscillationUsesTheLastStableRun()
    {
        var decisions = new List<DecisionTrace>
        {
            Frame(100, BardAction.BurstShot, 5_000),
            Frame(200, BardAction.CausticBite, 5_000),
            Frame(4_000, BardAction.BurstShot, 5_000),
            Frame(4_900, BardAction.BurstShot, 5_000),
        };

        var report = LeadTimeAnalyzer.Analyze(
            "s", decisions, Submissions((0, CausticBiteId), (5_000, BurstShotId)));

        Assert.Equal(4_000, Assert.Single(report.Samples).DecisionReadyMs);
    }

    [Fact]
    public void MissingDecisionsAreCountedAndExcluded()
    {
        var report = LeadTimeAnalyzer.Analyze(
            "s",
            [Frame(0, BardAction.CausticBite, 0)],
            Submissions((0, CausticBiteId), (5_000, BurstShotId)));

        Assert.Empty(report.Samples);
        Assert.Equal(1, report.Exclusions["missing-decisions"]);
    }

    [Fact]
    public void EachGcdCycleIsAnalyzedSeparately()
    {
        var decisions = new List<DecisionTrace>();
        for (var at = 100; at < 2_500; at += 100)
            decisions.Add(Frame(at, BardAction.CausticBite, 2_500));
        for (var at = 2_600; at < 5_000; at += 100)
            decisions.Add(Frame(at, BardAction.BurstShot, 5_000));

        var report = LeadTimeAnalyzer.Analyze(
            "s",
            decisions,
            Submissions((0, CausticBiteId), (2_500, CausticBiteId), (5_000, BurstShotId)));

        Assert.Equal(2, report.Samples.Count);
        Assert.Equal(2_400, report.Samples[0].LeadMs);
        Assert.Equal(2_400, report.Samples[1].LeadMs);
    }

    [Fact]
    public void FinalCandidateMustMatchTheSubmittedAction()
    {
        var decisions = new List<DecisionTrace>
        {
            Frame(100, BardAction.CausticBite, 5_000),
            Frame(4_900, BardAction.BurstShot, 5_000),
        };

        var report = LeadTimeAnalyzer.Analyze(
            "s", decisions, Submissions((0, CausticBiteId), (5_000, CausticBiteId)));

        Assert.Empty(report.Samples);
        Assert.Equal(1, report.Exclusions["final-mismatch"]);
    }

    [Fact]
    public void TruncatedDecisionTraceIsCarriedIntoTheReport()
    {
        var report = LeadTimeAnalyzer.Analyze(
            "s",
            [Frame(0, BardAction.CausticBite, 0)],
            Submissions((0, CausticBiteId)),
            decisionsTruncated: true);

        Assert.True(report.Truncated);
    }

    private static DecisionTrace Frame(long atMs, BardAction candidate, long readyAtMs) =>
        new(atMs, true, candidate, 1f, false, null, 0f, readyAtMs - atMs, -1);

    private static EpisodeTrace[] Submissions(params (long AtMs, uint ActionId)[] entries) =>
        entries.Select(entry => new EpisodeTrace(entry.AtMs, entry.ActionId, true)).ToArray();
}

