using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 后悔值账本的语义门。
//
// 为什么值得单独一组断言：`analyze priority-model --rollout-lanes=Gcd+Ogcd` 的「后悔值账本」一节
// 现在只是读数，但它的核心是一条**门**——`best ≥ greedy − ε`。这条门在报告里以 `NEGATIVE-REGRET`
// 出现并让命令以 3 退出；如果账本自己把负值吞掉（或者容差写反），那条门就永远是绿的，
// 而"重解没赢过贪心"这种真 bug 会静静躺在 top-20 里。所以负值必须在账本这一层就被抓住。
//
// 另外两条与确定性有关：排序带显式 tie-breaker（不依赖 List.Sort 的稳定性），桶键只用整数槽号。
public class PriorityRegretLedgerTests
{
    // 负 regret 必须被抓出来：这是"命令非 0 退出"的唯一依据。
    [Fact]
    public void NegativeRegretFailsTheGate()
    {
        var ledger = new PriorityRegretLedger();
        ledger.Add(Entry(1000, regret: -0.5d, lane: "gcd", family: "damage"));
        ledger.Add(Entry(2000, regret: 3d, lane: "gcd", family: "damage"));

        Assert.Equal(2, ledger.Count);
        Assert.Equal(1, ledger.Negatives);
        Assert.False(ledger.Passed);
        Assert.Equal(2.5d, ledger.TotalRegret, 9);
    }

    // 容差以内（-ε 到 0）是浮点噪声，不算 bug；超过 ε 才抓。
    [Fact]
    public void ToleranceDecidesWhichSideOfTheGateANearZeroRegretFallsOn()
    {
        var inside = new PriorityRegretLedger();
        inside.Add(Entry(1000, regret: -4e-7d, lane: "ogcd", family: "buff"));
        Assert.Equal(0, inside.Negatives);
        Assert.True(inside.Passed);

        var outside = new PriorityRegretLedger();
        outside.Add(Entry(1000, regret: -2e-6d, lane: "ogcd", family: "buff"));
        Assert.Equal(1, outside.Negatives);
        Assert.False(outside.Passed);
    }

    // top-N：regret 降序，同值按时刻升序——同一份输入两次跑出来必须一样的顺序。
    [Fact]
    public void TopOrdersByRegretThenTime()
    {
        var ledger = new PriorityRegretLedger();
        ledger.Add(Entry(200, regret: 5d, lane: "gcd", family: "dot"));
        ledger.Add(Entry(300, regret: 9d, lane: "ogcd", family: "buff"));
        ledger.Add(Entry(100, regret: 9d, lane: "gcd", family: "damage"));

        var top = ledger.Top(2);
        Assert.Equal(2, top.Count);
        Assert.Equal(100, top[0].AtMs);
        Assert.Equal(300, top[1].AtMs);
        Assert.Equal(3, ledger.Top(20).Count);
    }

    // 按桶聚合：一个桶两行 → 条数 2、平均、最大、总；桶按总 regret 降序。
    [Fact]
    public void BucketsAggregatePerTypeAndPhase()
    {
        var ledger = new PriorityRegretLedger();
        ledger.Add(Entry(1000, regret: 2d, lane: "gcd", family: "damage", phase: "song=WM slot=0", greedyActionId: 3, bestActionId: 7404));
        ledger.Add(Entry(2000, regret: 4d, lane: "gcd", family: "damage", phase: "song=WM slot=0", greedyActionId: 3558, bestActionId: 7404));
        ledger.Add(Entry(3000, regret: 3d, lane: "ogcd", family: "buff", phase: "song=none outside", greedyActionId: 3558, bestActionId: 7409));

        var buckets = ledger.Buckets();
        Assert.Equal(2, buckets.Count);

        Assert.Equal("gcd/damage song=WM slot=0", buckets[0].Key);
        Assert.Equal(2, buckets[0].Count);
        Assert.Equal(3d, buckets[0].MeanRegret, 9);
        Assert.Equal(4d, buckets[0].MaxRegret, 9);
        Assert.Equal(6d, buckets[0].TotalRegret, 9);
        Assert.Equal(0, buckets[0].IdleCount);

        Assert.Equal("ogcd/buff song=none outside", buckets[1].Key);
        Assert.Equal(1, buckets[1].Count);
    }

    // 桶里的「贪心未出手」只数贪心这一帧真的没出手（GreedyActionId == 0），不数"重解选了不动"。
    [Fact]
    public void BucketsCountIdleOnlyWhenGreedyTookNoAction()
    {
        var ledger = new PriorityRegretLedger();
        ledger.Add(Entry(1000, regret: 5d, lane: "gcd", family: "damage", greedyActionId: 0, bestActionId: 7404));
        ledger.Add(Entry(2340, regret: 0d, lane: "gcd", family: "damage", greedyActionId: 3, bestActionId: 3));

        var bucket = Assert.Single(ledger.Buckets());
        Assert.Equal(2, bucket.Count);
        Assert.Equal(1, bucket.IdleCount);
        Assert.Equal(1, bucket.Idle);
    }

    // 不可评（贪心出手、模型给不出分）的条目：条数照数，但不进平均/最大/总，也不当成 regret=0。
    [Fact]
    public void UnscoredEntriesCountButStayOutOfTheRegretStatistics()
    {
        var ledger = new PriorityRegretLedger();
        ledger.Add(Entry(1000, regret: 4d, lane: "ogcd", family: "buff", greedyActionId: 100, bestActionId: 7404));
        ledger.Add(Unscored(2340, "ogcd", "buff", greedyActionId: 100));
        ledger.Add(Unscored(4680, "ogcd", "buff", greedyActionId: 3558));

        Assert.Equal(3, ledger.Count);
        Assert.Equal(1, ledger.ScoredCount);
        Assert.Equal(2, ledger.UnscoredCount);
        Assert.Equal(4d, ledger.TotalRegret, 9);

        var bucket = Assert.Single(ledger.Buckets());
        Assert.Equal(3, bucket.Count);
        Assert.Equal(1, bucket.ScoredCount);
        Assert.Equal(2, bucket.UnscoredCount);
        Assert.Equal(0, bucket.IdleCount);
        Assert.Equal(4d, bucket.MeanRegret, 9);
        Assert.Equal(4d, bucket.MaxRegret, 9);
        Assert.Equal(4d, bucket.TotalRegret, 9);

        // 排名只看可评条目：不可评的不会因为 NaN 排到前面或后面。
        var top = Assert.Single(ledger.Top(20));
        Assert.Equal(1000, top.AtMs);
    }

    // 不可评的条目既不能被当成负 regret，也不能让门误判。
    [Fact]
    public void UnscoredEntriesDoNotTripTheNegativeRegretGate()
    {
        var ledger = new PriorityRegretLedger();
        ledger.Add(Unscored(1000, "gcd", "damage", greedyActionId: 0));

        Assert.Equal(0, ledger.Negatives);
        Assert.True(ledger.Passed);
        Assert.Equal("n/a", double.IsNaN(ledger.Entries[0].Regret) ? "n/a" : "number");
    }

    // 相位桶键：歌标签 × 相对窗头的整数槽号；窗外是固定字符串，不用浮点秒。
    [Fact]
    public void PhaseBucketUsesIntegerSlotsFromTheSupportWindowHead()
    {
        var spec = SimulatedPartySpec.Default;

        Assert.Equal("song=WM slot=0", PriorityRegretPhase.Of(in spec, spec.SupportStartMs, 3));
        Assert.Equal("song=WM slot=0", PriorityRegretPhase.Of(in spec, spec.SupportStartMs + PriorityRegretPhase.SlotMs - 1, 3));
        Assert.Equal("song=MB slot=1", PriorityRegretPhase.Of(in spec, spec.SupportStartMs + PriorityRegretPhase.SlotMs, 1));
        Assert.Equal("song=AP outside", PriorityRegretPhase.Of(in spec, spec.SupportStartMs - 1, 2));
        Assert.Equal("song=none outside", PriorityRegretPhase.Of(in spec, spec.SupportStartMs - 1, 0));

        // 默认窗只有 20 秒，窗尾之后就是窗外：20 秒正好 8 个整槽，所以 slot=8 只在更长的窗里出现。
        Assert.Equal("song=WM outside", PriorityRegretPhase.Of(
            in spec, spec.SupportStartMs + spec.SupportDurationMs, 3));
        Assert.Equal("song=WM slot=7", PriorityRegretPhase.Of(
            in spec, spec.SupportStartMs + PriorityRegretPhase.SlotMs * (PriorityRegretPhase.MaxSlot - 1), 3));
    }

    // 绝对时刻表（party-follow）优先于周期相位：表里的窗口才是"团辅窗头"。
    [Fact]
    public void PhaseBucketPrefersTheAbsoluteSupportWindowTable()
    {
        var spec = SimulatedPartySpec.Default with
        {
            SupportWindows = [new SimulatedSupportWindow(10_000, 50_000)],
        };

        Assert.Equal("song=WM slot=0", PriorityRegretPhase.Of(in spec, 10_000, 3));
        Assert.Equal("song=WM slot=2", PriorityRegretPhase.Of(in spec, 15_000, 3));
        Assert.Equal("song=WM outside", PriorityRegretPhase.Of(in spec, 9_999, 3));
        Assert.Equal("song=WM outside", PriorityRegretPhase.Of(in spec, 50_000, 3));

        // 表里的窗可以比 20 秒长（party-follow 按解出来的爆发时段走）：槽号夹到第 8 槽，不会溢出成新桶。
        Assert.Equal("song=WM slot=8", PriorityRegretPhase.Of(in spec, 40_000, 3));
    }

    // 车道开关：默认是 Gcd（今天的行为），只有显式 Gcd+Ogcd 才走新路径；写错的值必须报错而不是静默退回。
    [Fact]
    public void RolloutLaneOptionDefaultsToGcdAndRejectsUnknownValues()
    {
        var byDefault = PriorityModelOptions.Parse(["analyze", "priority-model", "--allow-research"]);
        Assert.Equal(PriorityRolloutLanes.Gcd, byDefault.RolloutLanes);

        var both = PriorityModelOptions.Parse(["analyze", "priority-model", "--allow-research", "--rollout-lanes=Gcd+Ogcd"]);
        Assert.Equal(PriorityRolloutLanes.GcdAndOgcd, both.RolloutLanes);

        var spaced = PriorityModelOptions.Parse(["analyze", "priority-model", "--allow-research", "--rollout-lanes", "Gcd"]);
        Assert.Equal(PriorityRolloutLanes.Gcd, spaced.RolloutLanes);

        Assert.Throws<ArgumentException>(() =>
            PriorityModelOptions.Parse(["analyze", "priority-model", "--allow-research", "--rollout-lanes=Gcd+Ogcd+Item"]));
    }

    // 两把尺子必须是同一把：策略的两次打分都不许读生产给的 `GreedyCandidate.ExpectedGain`（那是另一把尺子）。
    // 这条门抓的是"有人顺手把生产收益塞进模型分"——一旦发生，`regret` 会在报告里看起来漂亮，但毫无意义。
    [Fact]
    public void RolloutPolicyNeverMixesTheProductionGainIntoTheModelScore()
    {
        var path = Path.Combine(
            RepositoryRoots.Find(),
            "tools",
            "AEAssist4.BardAI.Trainer",
            "Analysis",
            "PriorityRolloutPolicy.cs");
        Assert.True(File.Exists(path), path);

        var source = File.ReadAllText(path);
        foreach (var line in source.Split('\n'))
        {
            var code = line.TrimStart();
            if (code.StartsWith("//", StringComparison.Ordinal))
                continue;

            Assert.DoesNotContain("ExpectedGain", line, StringComparison.Ordinal);
        }
    }

    // 一条"不可评"的决策点：贪心出手了，但模型给不出分（期望记 NaN，不是 0）。
    private static PriorityRegretEntry Unscored(long atMs, string lane, string family, uint greedyActionId)
    {
        return new PriorityRegretEntry(
            atMs,
            lane,
            family,
            "song=WM slot=0",
            greedyActionId,
            "greedy",
            7404,
            "best",
            double.NaN,
            5_000d);
    }

    // 一条决策点：两把尺子都来自模型（这里只关心差值），动作 id 用 0 / 非 0 区分"不动"与"真动作"。
    private static PriorityRegretEntry Entry(
        long atMs,
        double regret,
        string lane,
        string family,
        string phase = "song=WM slot=0",
        uint greedyActionId = 0,
        uint bestActionId = 7404)
    {
        return new PriorityRegretEntry(
            atMs,
            lane,
            family,
            phase,
            greedyActionId,
            greedyActionId == 0 ? "idle" : "greedy",
            bestActionId,
            "best",
            1_000d,
            1_000d + regret);
    }
}
