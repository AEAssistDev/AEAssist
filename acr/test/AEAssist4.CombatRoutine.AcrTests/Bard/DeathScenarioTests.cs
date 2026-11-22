using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 死亡场景要有自己的轴。`mix*` 里死亡的位置由生成器摇出来（6~10 秒，位置不定），
// 这里把三个"死在哪一拍"钉成显式预设——第一套爆发刚开完、第一次换歌前后、第二个 120 秒爆发
// 窗口之前——`eval --suite=death` 的读数才可能跨权重比较。三条都是 150 秒并各带一段免疫/上天。
//
// 这一族不进 `Training` / `Selection` / `HeldOut`：它是独立评测面，不是训练集的替代；
// `TrainingWithDeaths` 只服务 `train --death-family` 的候选 fitness，shipped 训练族一个字不改。
public class DeathScenarioTests
{
    // 起手 plan key 的字面量：对应的常量在共享源码 `BardOpeners` 里，测试不引用手写包。
    private const string Opener3G100 = "opener.3g100";

    static DeathScenarioTests()
    {
        // `TrainingWithDeaths` 里含 `Training(0, 0)`，它会取 `lindwurm` 这个 boss 轴数据文件；
        // 与 `ObjectiveV3Tests` 同一条注册链（`CliOptions.Parse` 先 `LoadDirectory` 再 `Resolve`）。
        TrainingWorld.Configure(allowResearch: true);
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    public static TheoryData<string, long, long> DeathAxes => new()
    {
        { "death-burst", 30_000, 38_000 },
        { "death-song", 47_000, 55_000 },
        { "death-empty", 115_000, 123_000 },
    };

    [Fact]
    public void DeathBurstActuallyKillsThePlayerAndTheRecoveryLedgersFill()
    {
        var scenario = EpisodeScenarios.Death()[0];
        Assert.Equal("death-burst", scenario.Name);

        var result = new BardEpisodeRunner(BardPolicy.Create(), Opener3G100)
            .Run(new EpisodeOptions(DurationMs: 150_000), scenario);

        // 先证明这一场真的在打，再证明死亡边与恢复读数是世界的读数，不是默认值。
        Assert.True(result.GcdSubmissions > 0);
        Assert.Equal(38_000L, result.ResurrectedAtMs);
        Assert.True(result.PostResurrectionGcds > 0, "no GCD was recorded in the 30 s recovery window");
        Assert.True(result.PostResurrectionPotency > 0d, "no potency was recorded in the 30 s recovery window");
    }
}

