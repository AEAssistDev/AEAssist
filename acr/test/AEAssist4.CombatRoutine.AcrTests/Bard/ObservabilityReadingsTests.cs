using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 观测层的回归阀：DoT 快照必须按原始倍率分档（药水 1.10 不能并进 1.15），同输入两场必须逐位一致，
// 晚切歌必须同时报出"断档"与"负余量"。三个读数都是诊断，不进 `ObjectiveValue`，所以这里只断言读数。
public class ObservabilityReadingsTests
{
    // 起手 plan key 的字面量：对应的常量在共享源码 `BardOpeners` 里，测试不引用手写包。
    private const string Opener3G100 = "opener.3g100";

    static ObservabilityReadingsTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void DotSnapshotHistogramKeepsRawMultipliersApart()
    {
        var histogram = new DotSnapshotHistogram();
        histogram.Add(100, 1.00);
        histogram.Add(100, 1.10);
        histogram.Add(100, 1.1049); // ε=0.005 内，归到 1.10 同一档
        histogram.Add(100, 1.15);
        histogram.Add(100, 1.3225); // 1.15×1.15 叠乘，单独成档

        var buckets = histogram.Buckets();

        // 五个样本落成四档：1.00 / 1.10×2 / 1.15 / 1.32。
        Assert.Equal(4, buckets.Count);
        Assert.Equal(1.00, buckets[0].Multiplier);
        Assert.Equal(100L, buckets[0].Ms);
        Assert.Equal(1.10, buckets[1].Multiplier);
        Assert.Equal(200L, buckets[1].Ms);
        Assert.Equal(1.15, buckets[2].Multiplier);
        Assert.Equal(100L, buckets[2].Ms);
        Assert.Equal(1.32, buckets[3].Multiplier);
        Assert.Equal(100L, buckets[3].Ms);
        Assert.Equal(500L, histogram.TotalMs);
    }

    [Fact]
    public void IdenticalRunsProduceIdenticalObservabilitySummaries()
    {
        var first = Run(30_000, schedule: null);
        var second = Run(30_000, schedule: null);

        // 先证明这一场真的有输出：否则"逐位相同"可能只是两场都空跑。
        Assert.True(first.GcdSubmissions > 0, "两场都没有 GCD，逐位一致不成立");
        Assert.Equal(first.Summary(), second.Summary());
        Assert.Equal(first.Observability.DotAliveMs, second.Observability.DotAliveMs);
        Assert.Equal(first.Observability.SongLapseMs, second.Observability.SongLapseMs);
    }

    [Fact]
    public void LateSongCastRecordsBothLapseAndNegativeMargin()
    {
        // 120→133 秒死亡正好盖住 AP→WM 那一刀：切歌请求在 ~120.9 秒被判「WM 复唱没转好」，之后每秒重问，
        // 但整段死亡窗口内都交不出去，WM 落地被推到复活之后，于是既记到断档，又保留负余量。
        //
        // 窗口起点要盖住这一刀：起点晚于它就读不到断档（`songLapse=0`）。
        var schedule = new FightSchedule([new FightSegment(120_000, 133_000, FightWindow.PlayerDead)]);

        // 余量 0 时 AP→WM 的 due 仍在 WM 复唱就绪之前，钉的是「断档与负余量能同时读出来」这个读数能力。
        var zeroSlack = Run(145_000, schedule, songCycleSlackMs: 0);
        Assert.True(zeroSlack.Observability.SongLapseMs > 0, "死亡窗口没有把 WM 推成断档");
        Assert.Contains(
            zeroSlack.Observability.Cuts,
            cut => cut.MarginMs is < 0 && cut.LapseMs > 0);

        // 出厂余量 0（硬 120 秒）：网格把这一刀钉在 120 秒那一刻，死亡窗口跨过去就必然既断档又负余量。
        // 余量再大也挪不动切点（`SongCycleSlackMs` 现在只服务「切歌为诗心让位」的预算），所以两档读数同形。
        var withSlack = Run(145_000, schedule, songCycleSlackMs: 1_500);
        Assert.True(withSlack.Observability.SongLapseMs > 0, "换余量不该消掉这一场的断档");
        Assert.Contains(
            withSlack.Observability.Cuts,
            cut => cut.MarginMs is < 0 && cut.LapseMs > 0);
    }

    private static EpisodeResult Run(int durationMs, FightSchedule? schedule, long songCycleSlackMs = -1)
    {
        // 余量落在排班表里，所以必须装到策略上；`EpisodeOptions.SongCycleSlackMs` 只服务 CLI 那条
        // 装策略的路（`ToPolicyOptions`），直接注入 `BardPolicy` 的这里自己套。
        var policy = songCycleSlackMs < 0
            ? BardPolicy.Create()
            : BardPolicy.Create(new BardPolicyOptions
            {
                Schedule = SchedulePlan.Default.WithSongCycleSlack(songCycleSlackMs)
            });
        var runner = new BardEpisodeRunner(policy, Opener3G100);
        return runner.Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: schedule),
            new EpisodeScenario("observability-regression"));
    }

    // 注入策略与 `--song-cycle-slack` 是两条互斥的路：选项再给一个不同的余量只会在观测层与调度层读出两个值，
    // 不一致必须立刻炸（带两个值），不许一个静默生效、另一个静默忽略。
    [Fact]
    public void SlackOptionMustAgreeWithTheInjectedPolicy()
    {
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Schedule = SchedulePlan.Default.WithSongCycleSlack(0)
        });
        var runner = new BardEpisodeRunner(policy, Opener3G100);

        var thrown = Assert.Throws<ArgumentException>(() => runner.Run(
            new EpisodeOptions(DurationMs: 3_000, SongCycleSlackMs: 1_500),
            new EpisodeScenario("slack-mismatch")));
        Assert.Contains("SongCycleSlackMs=0", thrown.Message, StringComparison.Ordinal);
    }
}
