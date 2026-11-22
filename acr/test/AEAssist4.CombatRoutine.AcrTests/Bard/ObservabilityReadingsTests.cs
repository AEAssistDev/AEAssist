using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M0 观测层的回归阀（review 返工项）：DoT 快照必须按**原始倍率**分档（药水 1.10 不能并进 1.15），
// 同输入两场必须逐位一致，晚切歌必须同时报出"断档"与"负余量"。
//
// 这三个读数都是诊断，不进 `ObjectiveValue`；它们能拿到数的前提是"世界与策略一行都没改"，
// 所以这里只断言读数，不重建世界。
public class ObservabilityReadingsTests
{
    // 起手 plan key 的字面量：手写包删掉之后不能再引用 `BardPlans.ThreeG100`。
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
        // 120→133 秒死亡正好盖住 AP→WM 的那一刀：切歌请求在 ~120.9 秒被判「WM 复唱没转好」后按
        // `SongCutRetryMs` 每秒重问一次，但整段死亡窗口内都交不出去，WM 落地被推到复活之后，
        // AP 在 120.9 秒到期而 WM 迟到，于是既记到断档（lapse > 0），又保留"AP>WM 这一刀 due=119.0
        // 早于 WM 复唱就绪 120.6"的负余量。
        //
        // 窗口起点原先写 123 秒。那时歌分支的搁置是两个 GCD 格（5 秒），切歌被推到 124.7 秒，
        // 123 秒起死就足以盖住它；搁置改成 `SongCutRetryMs = 1000` 之后这一刀回到 120.9 秒，
        // 于是窗口必须跟着往前挪，否则整场根本没有断档可读（`songLapse=0`），而这条测试要钉的是
        // 「断档与负余量能同时读出来」，不是那个搁置时长。
        var schedule = new FightSchedule([new FightSegment(120_000, 133_000, FightWindow.PlayerDead)]);

        // 余量 0（`--song-cycle-slack=0`）时 AP→WM 的 due 仍在 WM 复唱就绪之前，这一档钉的是
        // 「断档与负余量能同时读出来」这个读数能力，与出厂排班把 armys 的 lead 写成多少无关。
        var zeroSlack = Run(145_000, schedule, songCycleSlackMs: 0);
        Assert.True(zeroSlack.Observability.SongLapseMs > 0, "死亡窗口没有把 WM 推成断档");
        Assert.Contains(
            zeroSlack.Observability.Cuts,
            cut => cut.MarginMs is < 0 && cut.LapseMs > 0);

        // 出厂余量 1 500 把同一刀推到复唱就绪之后：断档照旧，余量不再为负——这正是 P2b.1 要的形状。
        var withSlack = Run(145_000, schedule);
        Assert.True(withSlack.Observability.SongLapseMs > 0, "出厂余量下这一场仍然要有断档");
        Assert.DoesNotContain(
            withSlack.Observability.Cuts,
            cut => cut.MarginMs is < 0);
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

    // 注入策略与 `--song-cycle-slack` 是两条互斥的路：策略里已经定好切点提前量，
    // 选项再给一个不同的余量只会在观测层与调度层读出两个值。不一致必须立刻炸（带两个值），
    // 不许"一个静默生效、另一个静默忽略"。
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

