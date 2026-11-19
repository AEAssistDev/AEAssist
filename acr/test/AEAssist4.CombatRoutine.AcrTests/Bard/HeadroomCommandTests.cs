using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `analyze headroom` 的参数面、类别判据与产物形状：不建世界、不跑重放。
// 类别判据必须与 `analyze deviation` 的分类逐条一致——否则「偏离测量说这一类达标」与
// 「可兑现实验说这一类没有余量」就不再是同一个类别，两份读数加起来也不会给出判决。
public class HeadroomCommandTests
{
    [Fact]
    public void DefaultsMatchTheResearchContract()
    {
        var options = HeadroomCommand.Parse(["analyze", "headroom", "--allow-research", "--category=dot-refresh"]);

        Assert.True(options.AllowResearch);
        Assert.Equal("dot-refresh", options.Category);
        Assert.Equal(new[] { "reference", "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("auto", options.Landscape);
        Assert.Equal(2, options.Slots);
        Assert.Equal(0, options.MaxPointsPerSet);
        Assert.Equal(170_000, options.PrefixMs);
        Assert.Equal(5_000, options.AdvanceSlackMs);
        Assert.Equal(40_000, options.MaxReplays);
        Assert.True(options.VerifyFullLength);
        Assert.Equal("", options.TablePath);
        Assert.Equal("", options.OutputPath);
        Assert.Equal("", options.MarkdownPath);
    }

    [Fact]
    public void DefaultPathsAreCategorySpecific()
    {
        Assert.EndsWith(
            "artifacts/reports/analysis/headroom-dot-refresh-table.json",
            HeadroomCommand.DefaultTablePath("dot-refresh").Replace('\\', '/'),
            StringComparison.Ordinal);
        Assert.EndsWith(
            "artifacts/analysis/headroom-burst-gcd.md",
            HeadroomCommand.DefaultMarkdownPath("burst-gcd").Replace('\\', '/'),
            StringComparison.Ordinal);
    }

    [Fact]
    public void CategoryIsRequiredAndMustBeOneThisCommandMeasures()
    {
        Assert.Throws<ArgumentException>(() => HeadroomCommand.Parse(["analyze", "headroom", "--allow-research"]));
        Assert.Throws<ArgumentException>(() =>
            HeadroomCommand.Parse(["analyze", "headroom", "--allow-research", "--category=filler-gcd"]));

        // 绝峰箭/爆裂箭已经由 `analyze apex-shadow` 判过，不在这里再测一遍。
        Assert.Throws<ArgumentException>(() =>
            HeadroomCommand.Parse(["analyze", "headroom", "--allow-research", "--category=apex-blast"]));
    }

    [Fact]
    public void OverridesAreParsedWithoutTouchingTheRuntime()
    {
        var options = HeadroomCommand.Parse(
        [
            "analyze", "headroom", "--allow-research", "--category=burst-gcd",
            "--set=reference-101;reference-102", "--landscape=free", "--slots=3", "--max-points=3",
            "--prefix-ms=60000", "--advance-slack-ms=1000", "--max-replays=11", "--threads=4",
            "--no-verify-full", "--table=artifacts/t.json", "--out=artifacts/x.json", "--md=artifacts/x.md",
        ]);

        Assert.Equal("burst-gcd", options.Category);
        Assert.Equal(new[] { "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("free", options.Landscape);
        Assert.Equal(3, options.Slots);
        Assert.Equal(3, options.MaxPointsPerSet);
        Assert.Equal(60_000, options.PrefixMs);
        Assert.Equal(1_000, options.AdvanceSlackMs);
        Assert.Equal(11, options.MaxReplays);
        Assert.Equal(4, options.Threads);
        Assert.False(options.VerifyFullLength);
    }

    [Fact]
    public void UnknownOptionThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            HeadroomCommand.Parse(["analyze", "headroom", "--allow-research", "--category=dot-refresh", "--bogus=1"]));
    }

    [Fact]
    public void ResearchGateAndBadValuesAreEnforcedBeforeAnyReplay()
    {
        // 没有 --allow-research：在建世界、跑任何重放之前就退出 2。
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--category=dot-refresh"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research", "--category=filler-gcd"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research", "--category=dot-refresh", "--slots=0"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research", "--category=dot-refresh", "--slots=4"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research", "--category=dot-refresh", "--threads=0"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research", "--category=dot-refresh", "--max-points=-1"]));
        Assert.Equal(2, Program.Main(["analyze", "headroom", "--allow-research", "--category=dot-refresh", "--set="]));
    }

    [Fact]
    public void SelectionMirrorsTheDeviationCategory()
    {
        // DoT 刷新：选中 DoT 动作、候选 ≥ 3。
        Assert.True(HeadroomCategory.Matches(HeadroomCategory.DotRefresh, Segment(BardAction.IronJaws)));
        Assert.True(HeadroomCategory.Matches(HeadroomCategory.DotRefresh, Segment(BardAction.Stormbite)));
        Assert.False(HeadroomCategory.Matches(HeadroomCategory.DotRefresh, Segment(BardAction.BurstShot)));
        Assert.False(HeadroomCategory.Matches(HeadroomCategory.DotRefresh, Segment(BardAction.IronJaws, candidates: 2)));

        // 爆发窗内 GCD 槽：不是 DoT、不是绝峰箭/爆裂箭，且投影说在窗内。
        Assert.True(HeadroomCategory.Matches(HeadroomCategory.BurstGcd, Segment(BardAction.BurstShot, inBurst: true)));
        Assert.False(HeadroomCategory.Matches(HeadroomCategory.BurstGcd, Segment(BardAction.BurstShot)));
        Assert.False(HeadroomCategory.Matches(HeadroomCategory.BurstGcd, Segment(BardAction.IronJaws, inBurst: true)));
        Assert.False(HeadroomCategory.Matches(HeadroomCategory.BurstGcd, Segment(BardAction.ApexArrow, inBurst: true)));
    }

    [Fact]
    public void StructureSaysWhatActuallyChanged()
    {
        Assert.Equal("retarget", HeadroomCategory.Structure(
            HeadroomCategory.DotRefresh, Candidate(BardAction.IronJaws), Candidate(BardAction.IronJaws)));
        Assert.Equal("swap-dot", HeadroomCategory.Structure(
            HeadroomCategory.DotRefresh, Candidate(BardAction.IronJaws), Candidate(BardAction.Stormbite)));
        Assert.Equal("delay-with-filler", HeadroomCategory.Structure(
            HeadroomCategory.DotRefresh, Candidate(BardAction.IronJaws), Candidate(BardAction.BurstShot)));
        Assert.Equal("burn-apex", HeadroomCategory.Structure(
            HeadroomCategory.DotRefresh, Candidate(BardAction.IronJaws), Candidate(BardAction.ApexArrow)));
        Assert.Equal("swap-in-window-gcd", HeadroomCategory.Structure(
            HeadroomCategory.BurstGcd, Candidate(BardAction.BurstShot), Candidate(BardAction.ResonantArrow)));
        Assert.Equal("pull-dot-into-window", HeadroomCategory.Structure(
            HeadroomCategory.BurstGcd, Candidate(BardAction.BurstShot), Candidate(BardAction.IronJaws)));
    }

    [Fact]
    public void TwoSlotTableRoundTripsThroughItsFile()
    {
        var table = SampleTable();
        var reloaded = ApexTable.Load(table.Serialize());

        Assert.Equal(table.Hash, reloaded.Hash);
        Assert.Equal(2, reloaded.Entries.Count);
        Assert.Equal(2, reloaded.Entries[0].ToCandidates().Length);
        Assert.Equal("burst-shot@enemy:0x1234:1>iron-jaws@enemy:0x1234:1", reloaded.Entries[0].SequenceToken);
        Assert.True(reloaded.TryLookup("k-dot|0", out var entry));
        Assert.Equal(2, entry.Steps.Length);
    }

    [Fact]
    public void MarkdownRendersTheThreeReadingsAndTheCriterion()
    {
        var markdown = HeadroomMarkdown.Render(SampleReport());

        Assert.Contains("DoT 刷新", markdown, StringComparison.Ordinal);
        Assert.Contains("同时采纳整场", markdown, StringComparison.Ordinal);
        Assert.Contains("逐点上界", markdown, StringComparison.Ordinal);
        Assert.Contains("低优先级", markdown, StringComparison.Ordinal);
        Assert.Contains("headroom-dot-refresh-table.json", markdown, StringComparison.Ordinal);
    }

    // 一条最小可读的 2 槽表：只用于序列化/查表/哈希的门禁，不含真实读数。
    private static ApexTable SampleTable()
    {
        var entries = new[]
        {
            Entry("reference", 3, "k-dot|0", [
                Step(BardAction.BurstShot, 16_497, 10_010),
                Step(BardAction.IronJaws, 16_498, 12_510),
            ]),
            Entry("reference", 8, "k-dot|1", [
                Step(BardAction.Stormbite, 16_499, 30_010),
                Step(BardAction.CausticBite, 16_500, 32_510),
            ]),
        };
        return ApexTable.Build(
            entries,
            ["reference"],
            170_000,
            5_000,
            [new ApexTablePhaseRow { Set = "reference", Windows = "[1000,25200)", Declared = true }]);
    }

    private static HeadroomReport SampleReport()
    {
        var table = SampleTable();
        var baseline = new HeadroomBaselineRow
        {
            Set = "reference",
            Landscape = "auto",
            Prefix = 1_000,
            Whole = 2_000,
            DecisionHash = "0x01",
            Segments = 100,
            CategoryPoints = 2,
        };
        return new HeadroomReport
        {
            Category = HeadroomCategory.DotRefresh,
            CategoryLabel = HeadroomCategory.Label(HeadroomCategory.DotRefresh),
            Sets = ["reference"],
            Landscape = "auto",
            PrefixMs = 170_000,
            AdvanceSlackMs = 5_000,
            Threads = 2,
            MaxReplays = 100,
            Slots = 2,
            BaselinePrefix = 1_000,
            Baselines = [baseline],
            Census = [new HeadroomCensusRow { Set = "reference", Points = 2, Positive = 1, AboveNoise = 1 }],
            CensusPoints = [
                new HeadroomCensusPointRow
                {
                    Set = "reference",
                    Cast = 3,
                    Selected = "iron-jaws",
                    Best = "burst-shot",
                    Delta = 6,
                    DeltaPercent = 0.6,
                    Structure = "delay-with-filler",
                    AboveNoise = true,
                    Domain = 4,
                },
            ],
            Table = new HeadroomTableRow
            {
                Entries = table.Entries.Count,
                DistinctKeys = table.DistinctKeys,
                Hash = table.Hash,
                File = "artifacts/reports/analysis/headroom-dot-refresh-table.json",
                FileSchema = ApexTable.Schema,
            },
            Points = [
                new HeadroomPointRow { Set = "reference", Cast = 3, Delta = 6, Domain = 4, Leaves = 9 },
            ],
            Shadow = [new HeadroomAdoptRow { Set = "reference", Mode = "shadow", Prefix = 1_000 }],
            Adopt = [new HeadroomAdoptRow { Set = "reference", Mode = "adopt", Prefix = 1_006, Delta = 6, DeltaPercent = 0.6 }],
            Oracle = [new HeadroomAdoptRow { Set = "reference", Mode = "oracle", Prefix = 1_008, Delta = 8, DeltaPercent = 0.8 }],
            Early = [new HeadroomEarlyRow { Set = "reference", Cast = 3, RealizedDelta = 6, TableDelta = 6, Applied = true }],
            Verdict = new HeadroomVerdictRow
            {
                OfflineDelta = 6,
                OfflinePercent = 0.6,
                EarlyDelta = 6,
                EarlyPercent = 0.6,
                RealizedDelta = 6,
                RealizedPercent = 0.6,
                OracleDelta = 8,
                OraclePercent = 0.8,
                Verdict = "candidate",
                Rationale = "低优先级。",
            },
            Verification = [new HeadroomVerificationRow { Name = "table:round-trip", Ok = true, Detail = "ok" }],
            Notes = ["口径与限制。"],
        };
    }

    private static ApexTableEntry Entry(string set, int cast, string key, ApexTableStep[] steps) => new(
        set,
        cast,
        10_510 + cast * 1_000,
        key,
        key,
        4,
        1_000,
        1_006,
        9,
        [10_010 + cast * 1_000, 12_510 + cast * 1_000],
        steps);

    private static ApexTableStep Step(BardAction catalog, int actionId, long atMs) => new(
        catalog,
        actionId,
        PlanActionKind.Gcd,
        "enemy:0x1234:1",
        100f,
        1,
        atMs);

    private static GreedyCandidate Candidate(BardAction catalog) => new(
        catalog,
        PlanAction.Of(16_400 + (int)catalog % 97, PlanActionKind.Gcd, PlanTarget.EnemyOf(0x1234, 1)),
        100f,
        1);

    private static ApexCastSegment Segment(BardAction selected, int candidates = 3, bool inBurst = false) => new()
    {
        Index = 0,
        FirstAtMs = 30_000,
        LastAtMs = 30_500,
        Key = "k",
        CoarseKey = "k",
        Candidates = Enumerable.Range(0, candidates).Select(_ => Candidate(selected)).ToArray(),
        SelectedIndex = 0,
        InBurstWindow = inBurst,
    };
}
