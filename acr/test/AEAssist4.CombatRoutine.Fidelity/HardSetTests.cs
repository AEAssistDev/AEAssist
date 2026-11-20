using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.BardAI.Trainer.Search;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// critic hard set（自对弈 R5）的挑选、落盘与判决纪律。
//
// 钉四件事：只挑超噪声且真正命中身份的偏离；同一份报告挑出的集合与顺序稳定；
// 快照往返不改字段；G4 逐点硬门，任何一点掉威力都拒。
public sealed class HardSetTests
{
    private const string GeneratedAt = "2026-11-20";

    [Fact]
    public void BuilderKeepsOnlyExpensiveAppliedPointsAboveTheNoiseLine()
    {
        var report = Report(
            Point("reference", 0, "gcd-choice", "gcd", 3, 1_000,
                Deviation("refulgent-arrow", 1.5),
                Deviation("burst-shot", 0.4)),
            Point("reference", 1, "gcd-choice", "gcd", 5, 2_000, Deviation("refulgent-arrow", 0.2)),
            Point("reference", 2, "dot-refresh", "gcd", 7, 3_000, Deviation("caustic-bite", 0.9, approximated: true)),
            Point("reference", 3, "ogcd-choice", "ogcd", 1, 4_000, Deviation("sidewinder", 2.0, error: "boom")));

        var hardSet = HardSetBuilder.Build(report, "artifacts/analysis/deviation.json", "test", GeneratedAt);

        var entry = Assert.Single(hardSet.Entries);
        Assert.Equal("reference", entry.Set);
        Assert.Equal(0, entry.Rank);
        Assert.Equal("refulgent-arrow", entry.Action);
        Assert.Equal(1.5, entry.DeltaPercent, 12);
        Assert.Single(HardSetStore.Parse(HardSetStore.Serialize(hardSet), "memory").Entries);
    }

    [Fact]
    public void BuilderIsStableAndCapped()
    {
        var report = Report(
            Point("reference", 2, "gcd-choice", "gcd", 1, 1_000, Deviation("a", 1.0)),
            Point("reference", 1, "gcd-choice", "gcd", 1, 1_000, Deviation("b", 1.0)),
            Point("reference-101", 0, "gcd-choice", "gcd", 1, 1_000, Deviation("c", 2.0)));

        var first = HardSetBuilder.Build(report, "src.json", "test", GeneratedAt, maxPoints: 2);
        var second = HardSetBuilder.Build(report, "src.json", "test", GeneratedAt, maxPoints: 2);

        Assert.Equal(["reference-101#0", "reference#1"], first.Entries.Select(entry => $"{entry.Set}#{entry.Rank}"));
        Assert.Equal(
            first.Entries.Select(entry => HardSet.EntryKey(entry)),
            second.Entries.Select(entry => HardSet.EntryKey(entry)));
    }

    [Fact]
    public void HardSetRoundTripsThroughJson()
    {
        var directory = Directory.CreateTempSubdirectory("bard-hard-set-");
        try
        {
            var path = Path.Combine(directory.FullName, "hard-set.json");
            var report = Report(Point("reference", 4, "gcd-choice", "gcd", 9, 12_345, Deviation("caustic-bite", 3.25)));
            var hardSet = HardSetBuilder.Build(report, "artifacts/analysis/deviation.json", "demo", GeneratedAt);

            HardSetStore.Write(path, hardSet);
            var parsed = HardSetStore.Load(path);

            Assert.Equal(hardSet.SourceReport, parsed.SourceReport);
            Assert.Equal(hardSet.SourceCommand, parsed.SourceCommand);
            Assert.Equal(hardSet.PrefixMs, parsed.PrefixMs);
            var entry = Assert.Single(parsed.Entries);
            Assert.Equal("reference", entry.Set);
            Assert.Equal(4, entry.Rank);
            Assert.Equal("gcd-choice", entry.Category);
            Assert.Equal("gcd", entry.Lane);
            Assert.Equal(9, entry.LaneIndex);
            Assert.Equal(12_345, entry.AtMs);
            Assert.Equal(3.25, entry.DeltaPercent, 12);
            Assert.Equal("caustic-bite", entry.Action);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ParseRejectsAForeignSchema()
    {
        var exception = Assert.Throws<InvalidDataException>(() => HardSetStore.Parse(
            """{"schema":"something-else","generatedAt":"x","source":{"report":"r","prefixMs":0},"entries":[]}""",
            "memory"));

        Assert.Contains("expected 'self-play-hard-set-v1'", exception.Message);
    }

    [Fact]
    public void OneWorseHardPointRejectsTheCandidate()
    {
        var rows = new List<HardSetObservation>
        {
            new(Entry("reference", 0), 0d),
            new(Entry("reference", 5), -36d),
        };

        var verdict = SelfPlayJudge.JudgeHardSet(rows);

        Assert.False(verdict.Passed);
        Assert.Contains("reference#5", verdict.Detail);
        Assert.Contains("d=-36", verdict.Detail);
    }

    [Fact]
    public void EqualOrBetterHardPointsPass()
    {
        var rows = new List<HardSetObservation>
        {
            new(Entry("reference", 0), 0d),
            new(Entry("reference-101", 3), 12d),
        };

        var verdict = SelfPlayJudge.JudgeHardSet(rows);

        Assert.True(verdict.Passed);
        Assert.Contains("worst=0", verdict.Detail);
    }

    private static HardSetEntry Entry(string set, int rank) =>
        new(set, rank, "gcd-choice", "gcd", rank, 1_000 + rank, 1.0, "refulgent-arrow");

    private static DeviationReport Report(params PointRow[] points) => new()
    {
        Schema = "m4-deviation-v3",
        Command = "analyze deviation --set=reference",
        NoiseLinePercent = 0.3,
        Points = points,
    };

    private static PointRow Point(
        string set,
        int rank,
        string category,
        string lane,
        int laneIndex,
        long atMs,
        params DeviationRow[] deviations) => new()
    {
        Set = set,
        Rank = rank,
        Category = category,
        Lane = lane,
        LaneIndex = laneIndex,
        AtMs = atMs,
        Deviations = deviations,
    };

    private static DeviationRow Deviation(
        string action,
        double deltaPercent,
        bool approximated = false,
        string? error = null) => new()
    {
        Action = action,
        ActionId = 1,
        DeltaPercent = deltaPercent,
        ForceApplied = !approximated,
        ForceApproximated = approximated,
        Error = error,
    };
}
