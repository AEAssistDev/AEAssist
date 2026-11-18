using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M4 `analyze apex` 的参数面：只测解析与拒绝面，不建世界、不跑重放。
// 真实分发链的退出码也在这里钉住——研究命令没有 `--allow-research` 必须是 2，
// 参数越界也没有第二次机会（它一跑就是几千次整场重放）。
public class ApexCommandTests
{
    [Fact]
    public void DefaultsMatchTheResearchContract()
    {
        var options = ApexSpikeCommand.Parse(["analyze", "apex", "--allow-research"]);

        Assert.True(options.AllowResearch);
        Assert.Equal(new[] { "reference", "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("auto", options.Landscape);
        Assert.Equal(8, options.MaxChosenPointsPerSet);
        Assert.Equal(2, options.MaxMissedPointsPerSet);
        Assert.Equal(3, options.Horizon);
        Assert.Equal(170_000, options.PrefixMs);
        Assert.Equal(5_000, options.AdvanceSlackMs);
        Assert.Equal(40_000, options.MaxReplays);
        Assert.True(options.VerifyFullLength);
        Assert.EndsWith("apex-spike.json", options.OutputPath);
        Assert.EndsWith("apex-spike.md", options.MarkdownPath);
    }

    [Fact]
    public void OverridesAreParsedWithoutTouchingTheRuntime()
    {
        var options = ApexSpikeCommand.Parse(
        [
            "analyze", "apex", "--allow-research", "--set=reference-101,reference-102",
            "--landscape=free", "--max-points=3", "--max-missed=0", "--horizon=4",
            "--prefix-ms=60000", "--advance-slack-ms=1000", "--max-replays=11",
            "--threads=4", "--no-verify-full", "--out=artifacts/x.json", "--md=artifacts/x.md",
        ]);

        Assert.Equal(new[] { "reference-101", "reference-102" }, options.Sets);
        Assert.Equal("free", options.Landscape);
        Assert.Equal(3, options.MaxChosenPointsPerSet);
        Assert.Equal(0, options.MaxMissedPointsPerSet);
        Assert.Equal(4, options.Horizon);
        Assert.Equal(60_000, options.PrefixMs);
        Assert.Equal(1_000, options.AdvanceSlackMs);
        Assert.Equal(11, options.MaxReplays);
        Assert.Equal(4, options.Threads);
        Assert.False(options.VerifyFullLength);
        Assert.Equal("artifacts/x.json", options.OutputPath);
        Assert.Equal("artifacts/x.md", options.MarkdownPath);
    }

    [Fact]
    public void UnknownOptionThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            ApexSpikeCommand.Parse(["analyze", "apex", "--allow-research", "--bogus=1"]));
    }

    [Fact]
    public void ResearchGateIsEnforcedBeforeAnyReplay()
    {
        // 没有 --allow-research：在解析之后、建世界之前就应退出 2。
        Assert.Equal(2, Program.Main(["analyze", "apex"]));
    }

    [Fact]
    public void BadValuesAreRejectedByTheRealDispatchChain()
    {
        Assert.Equal(2, Program.Main(["analyze", "apex", "--allow-research", "--max-points=0"]));
        Assert.Equal(2, Program.Main(["analyze", "apex", "--allow-research", "--horizon=1"]));
        Assert.Equal(2, Program.Main(["analyze", "apex", "--allow-research", "--set="]));
        Assert.Equal(2, Program.Main(["analyze", "apex", "--allow-research", "--bogus=1"]));
    }
}
