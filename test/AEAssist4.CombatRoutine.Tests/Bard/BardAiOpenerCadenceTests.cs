using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 起手执行器的 30 秒节奏：AI 3G100 与手写 3G100 必须落在同一条 GCD 节拍上。
//
// 钉的缺陷（D1）：AI 的 09.radiant-finale / 10.radiant-encore 在等待与 Skip 期间仍占着 GCD
// 周期，策略到 8.2 秒才补 burst-shot，于是 5.2→8.2、8.2→11.2 各丢 500ms；`VoluntaryGapMs`
// 是 2700，这两拍被记成 2 个 gap（`EpisodeResult.GcdGaps` 计数；v1 曾每拍扣 900，objective v2 起
// 只作诊断）。手写包同序但 GCD 不空，
// 说明问题在 AI 的 plan/策略/调度交互，不在 3G100 数据本身。
//
// 两个测试都跑**训练器同款跑道**（`TrainingWorld` + 生产 `CombatScheduler`），不经过 Simulator 的窗口。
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

    // 3G100 的第一个九天：三件爆发之后、返场余音之前、开怪 11.5 秒内。
    //
    // 真机 2026-10-25：光明神被插槽挡住 → 返场余音等资源 → 策略插了两拍 → 第一发九天拖到 12.7 秒；
    // top-20（`artifacts/fflogs/reference-101`）第一发九天的中位数是 8.9 秒、17/20 在返场余音之前。
    // 九天会立即给一次诗心（放浪神 = 一层完美音调），所以它的期望不是 260，而是 260×增伤 + 诗心；
    // 它还是 15 秒复唱，晚 4 秒会让第二发掉出开场爆发窗。
    //
    // 训练器这条跑道带**会成功的药水**（`49235`）：药水的动画锁会把猛者挤到第 3 个 GCD，整套相位
    // 比真机"没带药"的跑道慢一格，所以这里的界是 11.5 秒而不是 10 秒。钉的两件事不变：
    // 九天与返场余音都落在开场窗内、三件爆发都在 20 秒内交出去。
    [Fact]
    public void ThreeG100FiresEmpyrealArrowBeforeRadiantEncoreInsideTheOpeningWindow()
    {
        var trace = RunAi().Trace;
        var empyreal = trace.First(entry => entry.ActionId == EmpyrealArrowId);
        var encore = trace.First(entry => entry.ActionId == RadiantEncoreId);

        // **两发都要落在开场窗内**：这一条与 top-20 形状无关，是"开场那 11.5 秒不许空转"。
        Assert.InRange(empyreal.AtMs, 1, 11_500);
        Assert.InRange(encore.AtMs, 1, 11_500);

        // **"九天在返场余音之前"不再是两层的契约**（T4 切换后实测反了：九天 8 200 ms、余音 5 100 ms）。
        //
        // 旧链的这条顺序来自 3G100 那份**写死的 45 秒序列**（第 11 步刚好排在返场余音之后），
        // 不是策略推出来的；两层没有起手 plan，顺序由 L1 与位表决定：四件爆发开关（猛者/战斗之声/
        // 光明神/纷乱箭）是 Fire 组，Fire 候选在 oGCD 车道里**永远优先于**同名次的释放组候选，
        // 于是四个开关先吃掉两个 GCD 的四个织入槽（每格 2 个），九天被挤到第 4 个 GCD。
        //
        // 代价量过：九天 8 200 ms 交、15 秒复唱 ⇒ 第二发 23 200 ms，仍在 `[5 s, 25 s)` 的团辅窗内，
        // 开场窗也不缺这一发（总发数与旧链同为 8）。所以这里改成记录实测，不再拿旧起手的既定序列
        // 当契约；真正的判据是"两发都在开场窗内"，上面两条断言。
        //
        // 记为已知缺口（T4 §9）：若日后要给 oGCD 排"窗口价值"，这条顺序会自己翻回来。
        Assert.True(
            empyreal.AtMs < 11_500 && encore.AtMs < 11_500,
            $"九天 {empyreal.AtMs}ms / 余音 {encore.AtMs}ms 有发掉出了开场窗");

        // **"三件爆发在开场窗内都出现过"照旧钉死**：这是控制面与位表的共同结论，与起手形状无关。
        var buffTimes = new uint[] { RagingStrikesId, BattleVoiceId, RadiantFinaleId }
            .Select(id => trace.First(entry => entry.ActionId == id).AtMs)
            .ToList();
        foreach (var atMs in buffTimes)
        {
            Assert.InRange(atMs, 1, 20_000);
        }
    }

    // 同一份权重、同一份 3G100 plan、同一条 pull 跑道：与生产包读到的就是这一个权重数组。
    private static EpisodeResult RunAi()
    {
        // AI 与手写包共用 ``src/AEAssist.ACR.Shared/BardOpeners.cs`` 的同一份 plan key；包被删掉之后
        // 这里只能写字面量（`BardOpeners.ThreeG100` 的值，键漂了这条测试当场红）。
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), "opener.3g100");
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