using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `analyze apex-shadow` 的参数面 + 表文件的逐位确定性：不建世界、不跑重放。
// 研究命令没有 `--allow-research` 必须在建世界之前退出 2；表重读时哈希对不上必须拒绝，
// 否则"表能版本化"就只是报告里的一句话。
public class ApexShadowCommandTests
{
    [Fact]
    public void DefaultsMatchTheResearchContract()
    {
        var options = ApexShadowCommand.Parse(["analyze", "apex-shadow", "--allow-research"]);

        Assert.True(options.AllowResearch);
        Assert.Equal(new[] { "reference", "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("auto", options.Landscape);
        Assert.Equal(0, options.MaxPointsPerSet);
        Assert.Equal(170_000, options.PrefixMs);
        Assert.Equal(5_000, options.AdvanceSlackMs);
        Assert.Equal(40_000, options.MaxReplays);
        Assert.True(options.VerifyFullLength);
        Assert.EndsWith("apex-table.json", options.TablePath);
        Assert.EndsWith("apex-shadow.json", options.OutputPath);
        Assert.EndsWith("apex-shadow.md", options.MarkdownPath);
    }

    [Fact]
    public void OverridesAreParsedWithoutTouchingTheRuntime()
    {
        var options = ApexShadowCommand.Parse(
        [
            "analyze", "apex-shadow", "--allow-research", "--set=reference-101;reference-102",
            "--landscape=free", "--max-points=3", "--prefix-ms=60000", "--advance-slack-ms=1000",
            "--max-replays=11", "--threads=4", "--no-verify-full", "--table=artifacts/t.json",
            "--out=artifacts/x.json", "--md=artifacts/x.md",
        ]);

        Assert.Equal(new[] { "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("free", options.Landscape);
        Assert.Equal(3, options.MaxPointsPerSet);
        Assert.Equal(60_000, options.PrefixMs);
        Assert.Equal(1_000, options.AdvanceSlackMs);
        Assert.Equal(11, options.MaxReplays);
        Assert.Equal(4, options.Threads);
        Assert.False(options.VerifyFullLength);
        Assert.Equal("artifacts/t.json", options.TablePath);
        Assert.Equal("artifacts/x.json", options.OutputPath);
        Assert.Equal("artifacts/x.md", options.MarkdownPath);
    }

    [Fact]
    public void UnknownOptionThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            ApexShadowCommand.Parse(["analyze", "apex-shadow", "--allow-research", "--bogus=1"]));
    }

    [Fact]
    public void ResearchGateIsEnforcedBeforeAnyReplay()
    {
        Assert.Equal(2, Program.Main(["analyze", "apex-shadow"]));
    }

    [Fact]
    public void BadValuesAreRejectedByTheRealDispatchChain()
    {
        Assert.Equal(2, Program.Main(["analyze", "apex-shadow", "--allow-research", "--max-points=-1"]));
        Assert.Equal(2, Program.Main(["analyze", "apex-shadow", "--allow-research", "--threads=0"]));
        Assert.Equal(2, Program.Main(["analyze", "apex-shadow", "--allow-research", "--set="]));
        Assert.Equal(2, Program.Main(["analyze", "apex-shadow", "--allow-research", "--bogus=1"]));
    }

    [Fact]
    public void TableRoundTripKeepsTheHashAndTheSequence()
    {
        var table = SampleTable();
        var reloaded = ApexTable.Load(table.Serialize());

        Assert.Equal(table.Hash, reloaded.Hash);
        Assert.Equal(2, reloaded.Entries.Count);
        Assert.Equal(2, reloaded.DistinctKeys);
        Assert.Empty(reloaded.ConflictKeys);
        Assert.True(reloaded.TryLookup("sv05|bl1|rf0|rp2|ph03|sg1|mu0|et0|pc2|dt04|wv2", out var entry));
        Assert.Equal("apex-arrow@enemy:0x1234:1>burst-shot@enemy:0x1234:1>iron-jaws@enemy:0x1234:1", entry.SequenceToken);
        Assert.Equal(3, entry.ToCandidates().Length);
        Assert.True(reloaded.TryLookupCoarse(entry.CoarseKey, out _));
    }

    [Fact]
    public void TamperedTableIsRefused()
    {
        var json = SampleTable().Serialize();
        var tampered = json.Replace("17510", "17511", StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => ApexTable.Load(tampered));
        Assert.Contains("hash", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    // 两条最小可读的表条目：只用于序列化/查表/哈希的门禁，不含真实读数。
    private static ApexTable SampleTable()
    {
        var steps = new[]
        {
            Step(BardAction.ApexArrow, 16496, 140f, 17_510),
            Step(BardAction.BurstShot, 16497, 260f, 20_010),
            Step(BardAction.IronJaws, 16498, 320f, 22_510),
        };
        var entries = new[]
        {
            Entry("reference", 3, 17_510, "sv05|bl1|rf0|rp2|ph03|sg1|mu0|et0|pc2|dt04|wv2", steps),
            Entry("reference", 4, 27_510, "sv06|bl1|rf1|rp2|ph05|sg1|mu0|et0|pc3|dt01|wv2", steps),
        };
        return ApexTable.Build(
            entries,
            ["reference"],
            170_000,
            5_000,
            [new ApexTablePhaseRow { Set = "reference", Windows = "[1000,25200)", Declared = true }]);
    }

    private static ApexTableEntry Entry(string set, int cast, long atMs, string key, ApexTableStep[] steps) => new(
        set,
        cast,
        atMs,
        key,
        string.Join('|', key.Split('|').Take(5)),
        4,
        1000.5,
        1240.5,
        12,
        [0, 2500, 5000],
        steps);

    private static ApexTableStep Step(BardAction catalog, int actionId, float gain, long atMs) => new(
        catalog,
        actionId,
        PlanActionKind.Gcd,
        "enemy:0x1234:1",
        gain,
        1,
        atMs);
}
