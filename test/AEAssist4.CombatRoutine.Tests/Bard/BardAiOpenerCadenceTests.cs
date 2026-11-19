using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 起手执行器的 30 秒节奏：AI 3G100 与手写 3G100 必须落在同一条 GCD 节拍上。
//
// 钉的缺陷：AI 的 09.radiant-finale / 10.radiant-encore 在等待与 Skip 期间仍占着 GCD
// 周期，策略到 8.2 秒才补 burst-shot，于是 5.2→8.2、8.2→11.2 各丢 500ms；`VoluntaryGapMs`
// 是 2700，这两拍被记成 2 个 gap（`EpisodeResult.GcdGaps` 计数；v1 每拍扣 900，objective v2 起
// 只作诊断）。手写包同序但 GCD 不空，
// 说明问题在 AI 的 plan/策略/调度交互，不在 3G100 数据本身。
//
// 两个测试都跑训练器同款跑道（`TrainingWorld` + 生产 `CombatScheduler`），不经过 Simulator 的窗口。
public class BardAiOpenerCadenceTests
{
    static BardAiOpenerCadenceTests() => TrainingWorld.Configure(allowResearch: true);

    // 30 秒足够覆盖 3G100 的前 12 拍（含出问题的两拍），比 120 秒验收便宜。
    private const int DurationMs = 30_000;

    // 动作 id 在这里只能写字面量：训练器/测试不引用 ACR 包的 catalog（id 漂了这几条会红）。
    private const uint RagingStrikesId = 101;
    private const uint BattleVoiceId = 118;
    private const uint RadiantFinaleId = 25785;
    private const uint EmpyrealArrowId = 3558;
    private const uint RadiantEncoreId = 36977;

    [Fact]
    public void AiThreeG100KeepsEveryGcdInsideTheVoluntaryGap()
    {
        var result = RunAi();

        Assert.Equal(0, result.GcdGaps);
        Assert.InRange(result.MaxGcdIntervalMs, 1, 2_700);
        Assert.InRange(result.MinGcdIntervalMs, 2_100, 2_700);
        Assert.All(Intervals(GcdTimes(result)), interval => Assert.InRange(interval, 2_100, 2_700));
    }

    [Fact]
    public void AiThreeG100MatchesTheHandwrittenFirstSixGcds()
    {
        var ai = GcdTimes(RunAi());
        var handwritten = GcdTimes(RunHandwritten());

        Assert.True(ai.Count >= 6, $"AI produced only {ai.Count} GCDs");
        Assert.True(handwritten.Count >= 6, $"handwritten produced only {handwritten.Count} GCDs");
        for (var index = 0; index < 6; index++)
        {
            var delta = ai[index] - handwritten[index];
            Assert.InRange(delta, -100, 100);
        }
    }

    // 同一份权重、同一份 3G100 plan、同一条 pull 跑道：与生产包读到的就是这一个权重数组。
    private static EpisodeResult RunAi()
    {
        // AI 与手写包共用 `src/AEAssist.ACR.BardAI/Bard/BardOpeners.cs` 的同一份 plan key；训练器不引用
        // 包，所以这里只能写字面量（`BardOpeners.ThreeG100` 的值，键漂了这条测试当场红）。
        var runner = new BardEpisodeRunner(BardPolicy.Create(), "opener.3g100");
        return runner.Run(Options(), FreeThirtySeconds());
    }

    private static EpisodeResult RunHandwritten()
    {
        var runner = new BardEpisodeRunner(new HandwrittenBardRotation(new BardControl()));
        return runner.Run(Options(), FreeThirtySeconds());
    }

    // 场景自带 DurationMs，压过 EpisodeOptions 的默认 150 秒。
    private static EpisodeScenario FreeThirtySeconds() => new("free-30s", DurationMs: DurationMs);

    private static EpisodeOptions Options() => new(DurationMs: DurationMs);

    private static List<long> GcdTimes(EpisodeResult result) =>
        result.Trace.Where(entry => entry.IsGcd).Select(entry => entry.AtMs).ToList();

    private static List<long> Intervals(List<long> times)
    {
        var intervals = new List<long>(Math.Max(0, times.Count - 1));
        for (var index = 1; index < times.Count; index++)
            intervals.Add(times[index] - times[index - 1]);
        return intervals;
    }
}
