using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// T1/T2 的端到端读数：真跑一场带死亡的 episode，读策略在复活帧算出来的摆位。
//
// 这里只钉**不变量**（网格位置、合法集、空档非负），不钉每一格的具体毫秒——具体值由
// `death-recovery` 矩阵的 `songHole` / `wmAlign` 两列逐格记录，那才是回归面。
public class RecoverySongPlanScenarioTests
{
    private const string Opener3G100 = "opener.3g100";

    static RecoverySongPlanScenarioTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    [Fact]
    public void DeathSongAxisRecordsAGridPlanAtResurrection()
    {
        // `death-song`：47 秒死、55 秒复（design §8 那一格）。
        var scenario = EpisodeScenarios.Death()[1];
        Assert.Equal("death-song", scenario.Name);

        var policy = BardPolicy.Create();
        var result = new BardEpisodeRunner(policy, Opener3G100)
            .Run(new EpisodeOptions(DurationMs: 150_000), scenario);

        Assert.Equal(55_000L, result.ResurrectedAtMs);

        var plan = policy.RecoverySongPlan;
        Assert.True(plan.HasPlan, "resurrection must produce a song plan");
        Assert.False(plan.NoLegalSong);
        Assert.InRange(plan.LegalCount, 1, 3);
        Assert.NotEqual(BardSong.None, plan.FirstSong);

        // 网格不变量：目标点落在团辅窗头那一族上，且不早于复活时刻。
        Assert.NotNull(plan.WmTargetMs);
        Assert.Equal(0L, plan.WmTargetMs!.Value % BardSongCycle.CycleMs - 5_000);
        Assert.True(plan.WmTargetMs >= result.ResurrectedAtMs);

        // 空档是被迫的无歌毫秒，只能是自然数。
        Assert.True(plan.SongHoleMs >= 0);
    }

    [Fact]
    public void RepeatedDeathsStillReportOneGridPlan()
    {
        // 同一场跑两次：摆位必须逐位相同（判据里没有任何随机/时钟抖动）。
        var first = RunDeathSong();
        var second = RunDeathSong();

        Assert.Equal(first.FirstSong, second.FirstSong);
        Assert.Equal(first.WmTargetMs, second.WmTargetMs);
        Assert.Equal(first.SongHoleMs, second.SongHoleMs);
        Assert.Equal(first.LegalCount, second.LegalCount);
    }

    private static BardRecoverySongPlan RunDeathSong() =>
        Run(policy => policy.RecoverySongPlan);

    private static T Run<T>(Func<BardPolicy, T> read)
    {
        var policy = BardPolicy.Create();
        new BardEpisodeRunner(policy, Opener3G100)
            .Run(new EpisodeOptions(DurationMs: 150_000), EpisodeScenarios.Death()[1]);
        return read(policy);
    }
}
