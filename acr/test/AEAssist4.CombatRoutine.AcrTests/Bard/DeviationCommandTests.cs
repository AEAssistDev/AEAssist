using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M4 `analyze deviation` 的参数面：只测解析与拒绝面，不建世界、不跑重放。
// 真实分发链的退出码也在这里钉住——研究命令没有 `--allow-research` 必须是 2。
public class DeviationCommandTests
{
    [Fact]
    public void DefaultsMatchTheResearchContract()
    {
        var options = DeviationCommand.Parse(["analyze", "deviation", "--allow-research"]);

        Assert.True(options.AllowResearch);
        Assert.Equal(new[] { "reference", "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("auto", options.Landscape);
        Assert.Equal(40, options.MaxPoints);
        Assert.Equal(6, options.MaxCandidates);
        Assert.Equal(2000, options.MaxReplays);
        Assert.Equal(170_000, options.PrefixMs);
        Assert.EndsWith("m4-deviation.json", options.OutputPath);
        Assert.EndsWith("m4-deviation.md", options.MarkdownPath);
    }

    [Fact]
    public void OverridesAreParsedWithoutTouchingTheRuntime()
    {
        var options = DeviationCommand.Parse(
        [
            "analyze", "deviation", "--allow-research", "--set=reference-101,reference-102",
            "--landscape=free", "--max-points=3", "--max-candidates=2", "--max-replays=11",
            "--prefix-ms=60000", "--threads=4", "--out=artifacts/x.json", "--md=artifacts/x.md",
        ]);

        Assert.Equal(new[] { "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("free", options.Landscape);
        Assert.Equal(3, options.MaxPoints);
        Assert.Equal(2, options.MaxCandidates);
        Assert.Equal(11, options.MaxReplays);
        Assert.Equal(60_000, options.PrefixMs);
        Assert.Equal(4, options.Threads);
        Assert.Equal("artifacts/x.json", options.OutputPath);
        Assert.Equal("artifacts/x.md", options.MarkdownPath);
    }

    [Fact]
    public void UnknownOptionThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            DeviationCommand.Parse(["analyze", "deviation", "--allow-research", "--bogus=1"]));
    }

    [Fact]
    public void ResearchGateIsEnforcedBeforeAnyReplay()
    {
        // 没有 --allow-research：在解析之后、建世界之前就应退出 2。
        Assert.Equal(2, Program.Main(["analyze", "deviation"]));
    }

    [Fact]
    public void BadValuesAreRejectedByTheRealDispatchChain()
    {
        Assert.Equal(2, Program.Main(["analyze", "deviation", "--allow-research", "--max-points=0"]));
        Assert.Equal(2, Program.Main(["analyze", "deviation", "--allow-research", "--set="]));
        Assert.Equal(2, Program.Main(["analyze", "deviation", "--allow-research", "--bogus=1"]));
    }
}
