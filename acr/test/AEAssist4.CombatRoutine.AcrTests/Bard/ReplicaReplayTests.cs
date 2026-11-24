using AEAssist4.BardAI.Trainer.Scenario;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 副本级并行（`ReplicaReplay`）的门禁：并行只许改"谁先跑"，不许改"跑出什么、按什么顺序回来"。
/// 结果按副本下标落位，并行与串行必须逐个相同（`--threads=N` 与 `--threads=1` 报告逐位相同的前提）；
/// 副本体抛的异常必须原样冒出来（不是 <see cref="AggregateException"/>，否则 `eval scenario` 的退出码 2 变成 1）；
/// 并行度 0 / 负数 / 非数字一律报错，不静默退回默认值。
/// </summary>
public class ReplicaReplayTests
{
    [Fact]
    public void ResultsLandOnTheirReplicaIndexUnderParallelism()
    {
        const int count = 64;
        var serial = ReplicaReplay.Run(count, 1, Body);
        var parallel = ReplicaReplay.Run(count, 8, Body);

        Assert.Equal(count, parallel.Length);
        for (var index = 0; index < count; index++)
        {
            // 串行与并行逐位相同，且真的落在自己的下标上（不是"跑完了随便排"）。
            Assert.Equal(index, parallel[index]);
            Assert.Equal(serial[index], parallel[index]);
        }
    }

    [Fact]
    public void ParallelRunUsesTheWholeReplicaRange()
    {
        // 副本体的顺序本身不保证；被保证的是"每个下标恰好跑一次、结果落回自己的格子"。
        var visits = new int[32];
        var results = ReplicaReplay.Run(32, 4, index =>
        {
            Interlocked.Increment(ref visits[index]);
            return index * 3;
        });

        Assert.All(visits, visit => Assert.Equal(1, visit));
        for (var index = 0; index < results.Length; index++)
            Assert.Equal(index * 3, results[index]);
    }

    [Fact]
    public void EmptyRangeIsNotAnError()
    {
        Assert.Empty(ReplicaReplay.Run(0, 8, _ => 1));
    }

    [Fact]
    public void BodyExceptionKeepsItsOwnType()
    {
        var thrown = Assert.Throws<ArgumentException>(
            () => ReplicaReplay.Run(16, 4, index => index == 5 ? throw new ArgumentException("bad replica") : index));

        Assert.Equal("bad replica", thrown.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("")]
    [InlineData("many")]
    public void ThreadCountMustBeAPositiveInteger(string text)
    {
        Assert.Throws<ArgumentException>(() => ReplicaReplay.Parse(text));
    }

    [Fact]
    public void ThreadCountParsesAndDefaultsToOnePerLogicalProcessor()
    {
        Assert.Equal(3, ReplicaReplay.Parse("3"));
        Assert.Equal(Environment.ProcessorCount, ReplicaReplay.DefaultThreads);
    }

    // 副本体：只依赖下标，所以串行与并行的结果序列必须完全一致。
    private static int Body(int index) => index;
}
