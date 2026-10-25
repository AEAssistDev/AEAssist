using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 战斗之声窗口的密度（D3）：不定"总威力"，只看每个 BV 窗口里真正落地了什么。
//
// `EpisodeResult` 只有全场口径的 `GcdGaps`/`Min-MaxGcdIntervalMs`，没有分窗口字段；
// 所以窗口内读数全部从 `Trace`（`AtMs` + `ActionId` + `IsGcd`）直接推——这是现有字段能观测到的事实，
// 没有为测试新增 API。BV 的 buff 时长与 `BardEpisodeRunner.BurstWindowMs` 同为 20 秒。
public class BurstWindowUtilizationTests
{
    // 起手 plan key 的字面量：手写包删掉之后不能再引用 `BardPlans.ThreeG100`（共享源码 `BardOpeners` 里那个常量就是它）。
    private const string Opener3G100 = "opener.3g100";

    static BurstWindowUtilizationTests() => TrainingWorld.Configure(allowResearch: true);

    // 150 秒 free：跑完第 2 个 2 分钟爆发窗口，BV 至少落地两轮。整族测试共用一次推演。
    private static readonly Lazy<EpisodeResult> AiFree150 = new(RunAiFree150);

    private const int BurstWindowMs = 20_000;
    private const int VoluntaryGapMs = 2_700;

    [Fact]
    public void EveryBattleVoiceWindowContainsEnoughGcds()
    {
        var result = AiFree150.Value;
        var windows = BattleVoiceWindows(result);
        Assert.NotEmpty(windows);

        foreach (var start in windows)
        {
            var gcds = GcdsInWindow(result, start);
            Assert.True(gcds.Count >= 5, $"BV window at {start}ms has only {gcds.Count} GCDs");
        }
    }

    // v2 删掉战术 mask 之后，"要不要在窗口里重拍"由 `BardObservation` 的 DoT 定价回答，
    // 口径是倍率快照（三条 DoT 恒按快照定价）：双 DoT 还剩 30 秒、倍率不高于快照时，重拍只剩本体 100，
    // 打不过 220 的填充，策略因此不拍。
    // 这条钉的是退化护栏：至少续一次，且不许退化成连发（v1 有 mask 时出现过 46 连发）。
    [Fact]
    public void IronJawsIsARefreshNotASpam()
    {
        var result = AiFree150.Value;
        var ironJawsId = BardActions.Of(BardAction.IronJaws).CanonicalId;
        var total = result.Trace.Count(entry => entry.ActionId == ironJawsId && entry.IsGcd);
        Assert.InRange(total, 1, 10);
    }

    [Fact]
    public void NoVoluntaryGapInsideAnyBattleVoiceWindow()
    {
        var result = AiFree150.Value;
        var windows = BattleVoiceWindows(result);
        Assert.NotEmpty(windows);

        foreach (var start in windows)
        {
            var gcds = GcdsInWindow(result, start);
            for (var index = 1; index < gcds.Count; index++)
            {
                var interval = gcds[index] - gcds[index - 1];
                Assert.InRange(interval, 1, VoluntaryGapMs);
            }
        }
    }

    private static EpisodeResult RunAiFree150()
    {
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), Opener3G100);
        return runner.Run(new EpisodeOptions(DurationMs: 150_000), EpisodeScenario.Free);
    }

    // 刷新不许连发：两次伶牙俐齿之间至少隔一个 DoT 周期的一大半（45 秒的 DoT，刷新窗口是剩余 8 秒
    // ⇒ 一次刷新之后至少再过 ~35 秒才该刷第二次）。真机 2026-10-25 出现过"buff 里刷一次、buff 掉了
    // 16.9 秒后又刷一次，两条 DoT 还剩 28 秒"——第二次纯亏，`IronJawsDue` 就是挡它的。
    // 20 秒是保守下限（真机那次是 16.9 秒，这样能抓住）；爆发窗里按倍率比重拍那条例外也够用。
    [Fact]
    public void IronJawsRefreshesArePacedByTheDotWindow()
    {
        var result = AiFree150.Value;
        var ironJawsId = BardActions.Of(BardAction.IronJaws).CanonicalId;
        var casts = result.Trace
            .Where(entry => entry.ActionId == ironJawsId && entry.IsGcd)
            .Select(entry => entry.AtMs)
            .ToList();
        Assert.NotEmpty(casts);
        for (var index = 1; index < casts.Count; index++)
        {
            var gap = casts[index] - casts[index - 1];
            Assert.True(gap >= 20_000, $"Iron Jaws at {casts[index]}ms is only {gap}ms after the previous one");
        }
    }

    // BV 每次落地的时刻；每个时刻开一段 [t, t+20s) 的窗口。
    private static List<long> BattleVoiceWindows(EpisodeResult result)
    {
        var battleVoice = BardActions.Of(BardAction.BattleVoice).CanonicalId;
        return result.Trace.Where(entry => entry.ActionId == battleVoice).Select(entry => entry.AtMs).ToList();
    }

    private static List<long> GcdsInWindow(EpisodeResult result, long windowStart)
    {
        var end = windowStart + BurstWindowMs;
        return result.Trace
            .Where(entry => entry.IsGcd && entry.AtMs >= windowStart && entry.AtMs < end)
            .Select(entry => entry.AtMs)
            .ToList();
    }
}