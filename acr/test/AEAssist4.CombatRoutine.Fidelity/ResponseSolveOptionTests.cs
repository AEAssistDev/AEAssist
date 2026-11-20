using AEAssist4.BardAI.Trainer.Solver;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// `solve response` 的命令行面：这些闸都在读世界之前就拦住，所以不碰缓存、不跑模拟。
//
// 钉三件事：拼错的开关不许被当成默认值静默忽略（`eval scenario` 的老毛病）、
// 缺 `--generated-on` 不许拿墙钟凑数、封存集不许进求解器。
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
        // 开关本身要被认下来：带 `--no-solve-assembly` 时进入的是"读轴"那条路径，
        // 报错不能是"未知开关"那一句（`--axis` 指向一份不存在的轴，读轴必失败）。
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
        // 副本切分式第二道闸（R3.4）：同一份轴上 fit 与 select 各看几份**不重叠**的副本。
        // 重叠就等于同一批读数当两道闸用，裁判与运动员是同一人。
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
