using AEAssist4.BardAI.Trainer.Solver;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// `solve response` 的命令行面：这些闸都在读世界之前就拦住，所以不碰缓存、不跑模拟。
// 钉住：拼错的开关不许被当成默认值静默忽略、缺 `--generated-on` 不许拿墙钟凑数、封存集不许进求解器。
[Collection(ConsoleCaptureCollection.Name)]
public sealed class ResponseSolveOptionTests
{
    [Fact]
    public void AMisspelledOptionIsRejectedInsteadOfIgnored()
    {
        var code = ResponseSolveCommand.Run(
            ["solve", "response", "--axis=x", "--generated-on=2026-11-20", "--jsno=1"]);

        Assert.Equal(2, code);
    }

    [Fact]
    public void WithoutAGeneratedOnDateTheCommandRefusesToRun()
    {
        var code = ResponseSolveCommand.Run(["solve", "response", "--axis=x"]);

        Assert.Equal(2, code);
    }

    [Fact]
    public void AHeldOutSetIsRefusedAsTheFitSide()
    {
        var code = ResponseSolveCommand.Run(
            ["solve", "response", "--axis=x", "--generated-on=2026-11-20", "--fit=heldout-101"]);

        Assert.Equal(2, code);
    }

    [Fact]
    public void TheAssemblyStageIsOnByDefaultAndCanBeTurnedOff()
    {
        // 带 `--no-solve-assembly` 时进入「读轴」路径，报错不能是「未知开关」（`--axis` 指向不存在的轴，读轴必失败）。
        var original = Console.Error;
        using var capture = new StringWriter();
        try
        {
            Console.SetError(capture);
            var code = ResponseSolveCommand.Run(
                ["solve", "response", "--axis=no-such-schedule", "--generated-on=2026-11-20", "--no-solve-assembly"]);

            Assert.Equal(2, code);
            Assert.DoesNotContain("unknown option", capture.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void TwoGatesOnTheSameSetMustReadDifferentReplicas()
    {
        // fit 与 select 必须各看几份不重叠的副本：重叠等于同一批读数当两道闸用。
        var original = Console.Error;
        using var capture = new StringWriter();
        try
        {
            Console.SetError(capture);
            var code = ResponseSolveCommand.Run(
            [
                "solve", "response", "--axis=x", "--generated-on=2026-11-20",
                "--fit=reference", "--select=reference", "--copies=8",
                "--fit-offset=0", "--select-offset=4",
            ]);

            Assert.Equal(2, code);
            Assert.Contains("overlap", capture.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void ANegativeOffsetIsRejected()
    {
        var code = ResponseSolveCommand.Run(
            ["solve", "response", "--axis=x", "--generated-on=2026-11-20", "--fit-offset=-1"]);

        Assert.Equal(2, code);
    }
}
