using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// S7：**复活后的恢复**必须能测。`EpisodeResult` 原先只有整场口径，答不了"死一次之后多快回到正轨"；
// 死亡窗口本来就存在（`mix1/mix3` 训练、`mix5/mix7` 留出各一次 6~10 秒），所以这里用一条合成的
// `[5s, 11s)` `PlayerDead` 窗口把复活边钉在 11_000ms，再核 30 秒恢复窗里的两本账。
//
// 关键语义：策略是**无状态**的，"恢复"只能从**世界的复活边**量起（`SimulatedCombatWorld.LastResurrectionAtMs`），
// 不是从包里的任何状态。读数本身是诊断，**不进 `ObjectiveValue`**。
public class ResurrectionRecoveryTests
{
    // 起手 plan key 的字面量：手写包删掉之后不能再引用 `BardPlans.ThreeG100`（共享源码 `BardOpeners` 里那个常量就是它）。
    private const string Opener3G100 = "opener.3g100";

    static ResurrectionRecoveryTests() => TrainingWorld.Configure(allowResearch: true);

    private const long DeathStartMs = 5_000;
    private const long ResurrectionMs = 11_000;
    private const long RecoveryWindowMs = 30_000;

    // 死亡场跑两次：恢复窗刚关 1 秒（11_000 + 30_000 + 1_000）与窗后又打了十几秒。恢复账必须逐位相同。
    private static readonly Lazy<EpisodeResult> Death42 =
        new(() => RunWithDeath((int)(ResurrectionMs + RecoveryWindowMs + 1_000)));

    private static readonly Lazy<EpisodeResult> Death55 = new(() => RunWithDeath(55_000));

    [Fact]
    public void NoDeathEpisodeReportsZeroRecovery()
    {
        var result = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), Opener3G100)
            .Run(new EpisodeOptions(DurationMs: 20_000), new EpisodeScenario("recovery-free"));

        // 先证明这一场真的有输出：否则三个 0 可能只是"什么都没发生"。
        Assert.True(result.GcdSubmissions > 0);
        Assert.Equal(0L, result.ResurrectedAtMs);
        Assert.Equal(0, result.PostResurrectionGcds);
        Assert.Equal(0d, result.PostResurrectionPotency);
    }

    [Fact]
    public void DeathWindowRecordsTheResurrectionEdgeAndTheRecoveryLedgers()
    {
        var result = Death55.Value;
        Assert.Equal(ResurrectionMs, result.ResurrectedAtMs);
        Assert.True(result.PostResurrectionGcds > 0, "复活后 30 秒里一发 GCD 都没记到");
        Assert.True(result.PostResurrectionPotency > 0d, "复活后 30 秒里一点威力都没记到");
    }

    [Fact]
    public void RecoveryLedgersStopGrowingWhenTheWindowCloses()
    {
        var shortRun = Death42.Value;
        var longRun = Death55.Value;

        // 恢复窗在 11_000 + 30_000 = 41_000ms 关闭：42 秒与 55 秒两场的恢复账必须逐位相同。
        Assert.Equal(RecoveryWindowMs, SimulatedCombatWorld.RecoveryWindowMs);
        Assert.Equal(ResurrectionMs, shortRun.ResurrectedAtMs);
        Assert.Equal(shortRun.ResurrectedAtMs, longRun.ResurrectedAtMs);
        Assert.Equal(shortRun.PostResurrectionGcds, longRun.PostResurrectionGcds);
        Assert.Equal(shortRun.PostResurrectionPotency, longRun.PostResurrectionPotency);
        // 55 秒那场在窗后确实还在打（总威力涨了），所以上面三行的"没涨"不是因为世界停了。
        Assert.True(
            longRun.TotalPotency > shortRun.TotalPotency,
            "55 秒场次的总威力没有超过 42 秒场次：窗口关闭后的对比不成立");
    }

    [Fact]
    public void TwoIdenticalRunsAreBitIdentical()
    {
        var first = RunWithDeath(55_000);
        var second = RunWithDeath(55_000);

        Assert.Equal(first.ResurrectedAtMs, second.ResurrectedAtMs);
        Assert.Equal(first.PostResurrectionGcds, second.PostResurrectionGcds);
        Assert.Equal(first.PostResurrectionPotency, second.PostResurrectionPotency);
        // 恢复账与整场账一起对齐，排除"两场都跑空"这种假绿。
        Assert.Equal(first.GcdSubmissions, second.GcdSubmissions);
        Assert.Equal(first.TotalPotency, second.TotalPotency);
    }

    private static EpisodeResult RunWithDeath(int durationMs)
    {
        var schedule = new FightSchedule([new FightSegment(DeathStartMs, ResurrectionMs, FightWindow.PlayerDead)]);
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), Opener3G100);
        return runner.Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: schedule),
            new EpisodeScenario("recovery-death"));
    }
}

