using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 战斗之声窗口的密度：不定"总威力"，只看每个 BV 窗口里真正落地了什么。
//
// `EpisodeResult` 只有全场口径的 `GcdGaps`/`Min-MaxGcdIntervalMs`，没有分窗口字段；
// 所以窗口内读数全部从 `Trace`（`AtMs` + `ActionId` + `IsGcd`）直接推——这是现有字段能观测到的事实，
// 没有为测试新增 API。BV 的 buff 时长与 `BardEpisodeRunner.BurstWindowMs` 同为 20 秒。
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

    // "要不要在窗口里重拍"由 `BardObservation` 的 DoT 定价回答，口径是倍率快照
    // （三条 DoT 恒按快照定价）：双 DoT 还剩 30 秒、倍率不高于快照时，重拍只剩本体 100，
    // 打不过 220 的填充，策略因此不拍。
    // 这条钉的是退化护栏：至少续一次，且不许退化成连发。
    //
    // "续一次"不一定是伶牙俐齿：安全层只在**两条都快断**时改判伶牙俐齿，
    // 只有一条快断时用那条自己的续期动作（烈毒咬箭 / 狂风蚀箭）——一次 45 秒的 DoT 生命周期里
    // 两条 DoT 的到期时刻通常错开，所以 150 秒免费场可以一次伶牙俐齿都不打。
    // 因此这里按"续期 GCD 总数"与"单个动作不许连发"来钉，而不是钉伶牙俐齿的条数。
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

    // 刷新间隔：当前节奏的钉桩，不是"这个节奏对"。
    //
    // 45 秒的 DoT、刷新窗口是剩余 8 秒，一次刷新之后至少再过 ~35 秒；但两条 DoT 的到期
    // 时刻错开、各自续期，相邻间隔会短到 15 000 ms 量级。
    //
    // 这个节奏是已知的质量缺口，不是已验证的正确行为：DoT 是全局相位、刷新只把到期推后，
    // 只要两条 DoT 全程不掉，整场的跳数就是固定的（150 秒 / 3 秒）；那么每一发 100 威力的
    // 伶牙俐齿都顶掉了一发 220 的填充，只有在它真的避开了断档时才划算。
    // 缺口在搜索（预算/深度）与终局价值，所以这条只钉"不许比当前更糟"。
    //
    // 具体钉两件事：①不许退化成连发 ②相邻间隔的下限按当前读数钉住（15 000 ms），
    // 任何人改动使它更密都会红。下限要抬到"刷新窗口"口径（DoT 时长减刷新提前量）时再改。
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
