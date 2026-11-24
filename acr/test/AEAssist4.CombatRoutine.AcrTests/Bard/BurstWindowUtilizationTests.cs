using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 战斗之声窗口的密度：不定"总威力"，只看每个 BV 窗口里真正落地了什么。
// `EpisodeResult` 没有分窗口字段，窗口内读数全从 `Trace`（`AtMs` + `ActionId` + `IsGcd`）推；
// BV 时长与 `BardEpisodeRunner.BurstWindowMs` 同为 20 秒。
public class BurstWindowUtilizationTests
{
    // 起手 plan key 的字面量：对应的常量在共享源码 `BardOpeners` 里，测试不引用手写包。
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

    // 口径是倍率快照：双 DoT 还剩 30 秒、倍率不高于快照时，重拍只剩本体 100，打不过 220 的填充，策略因此不拍。
    // 安全层只在两条 DoT 都快断时打伶牙俐齿，一条快断时用那条自己的续期动作；两条 DoT 到期时刻通常错开，
    // 所以按"续期 GCD 总数"与"单个动作不许连发"钉，而不是钉伶牙俐齿的条数。
    [Fact]
    public void DotRefreshIsARefreshNotASpam()
    {
        var result = AiFree150.Value;
        var total = RefreshCasts(result).Count;
        Assert.InRange(total, 1, 12);

        foreach (var action in RefreshActions)
        {
            var count = RefreshCasts(result, action).Count;
            Assert.True(count <= 10, $"{action} refreshed {count} times in 150 s; that is spam");
        }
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
        var runner = new BardEpisodeRunner(BardPolicy.Create(), Opener3G100);
        return runner.Run(new EpisodeOptions(DurationMs: 150_000), EpisodeScenario.Free);
    }

    // 刷新间隔是当前节奏的钉桩：45 秒的 DoT、刷新窗口是剩余 8 秒，一次刷新后正常情况下至少再过 ~35 秒；
    // 两条 DoT 到期错开、各自续期，同一动作的相邻间隔会到 15 000 ms 量级。低于它就是退化成连发。
    [Fact]
    public void DotRefreshCadenceMatchesTheMeasuredBaseline()
    {
        var result = AiFree150.Value;
        var casts = RefreshCasts(result).Select(entry => entry.AtMs).ToList();
        Assert.NotEmpty(casts);

        // 下界：15 000 ms。低于它就是退化成连发。
        // 按**单个动作**分：烈毒咬箭与狂风蚀箭各自独立续期，两条 DoT 的到期时刻本来就错开，
        // 合起来看会出现"两发间隔只有十几秒"的正常形状。
        const long MeasuredMinGapMs = 15_000;
        foreach (var action in RefreshActions)
        {
            var times = RefreshCasts(result, action).Select(entry => entry.AtMs).ToList();
            for (var index = 1; index < times.Count; index++)
            {
                var gap = times[index] - times[index - 1];
                Assert.True(
                    gap >= MeasuredMinGapMs,
                    $"{action} at {times[index]}ms is only {gap}ms after the previous one; "
                    + "the measured baseline never goes below 15 s, so this is a regression into spam");
            }
        }
    }

    // 三个续期动作（伶牙俐齿一次补两条，两条单发各补一条）。
    private static readonly BardAction[] RefreshActions =
    [
        BardAction.IronJaws,
        BardAction.CausticBite,
        BardAction.Stormbite,
    ];

    private static List<EpisodeTrace> RefreshCasts(EpisodeResult result) =>
        result.Trace
            .Where(entry => entry.IsGcd && RefreshActions.Any(action =>
                entry.ActionId == BardActions.Of(action).CanonicalId))
            .ToList();

    private static List<EpisodeTrace> RefreshCasts(EpisodeResult result, BardAction action)
    {
        var id = BardActions.Of(action).CanonicalId;
        return result.Trace.Where(entry => entry.IsGcd && entry.ActionId == id).ToList();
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
