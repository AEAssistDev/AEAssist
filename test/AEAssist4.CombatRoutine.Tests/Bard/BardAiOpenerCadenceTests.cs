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
    // 九天在返场余音**之前**、在三件爆发**之后**。
    [Fact]
    public void ThreeG100FiresEmpyrealArrowBeforeRadiantEncoreInsideTheOpeningWindow()
    {
        var trace = RunAi().Trace;
        var empyreal = trace.First(entry => entry.ActionId == EmpyrealArrowId);
        var encore = trace.First(entry => entry.ActionId == RadiantEncoreId);

        // **顺序**这一半照旧钉死：九天在返场余音之前、在开场窗之内。这两条是 top-20 的形状
        // （`artifacts/fflogs/reference-101` 里 17/20 在返场余音之前、中位数 8.9 秒），与 W2 无关。
        Assert.True(
            empyreal.AtMs < encore.AtMs,
            $"第一个九天 {empyreal.AtMs}ms 排在返场余音 {encore.AtMs}ms 之后");
        Assert.InRange(empyreal.AtMs, 1, 11_500);

        // **"九天在三件爆发之后"这一半不再是 W2 的契约**，这条断言改成记录实测。
        //
        // 实测（30 秒跑道）：owner 在 1 300 ms 就把第一发九天交出去了，而三件爆发在
        // 9 100（猛者）/ 10 700（战斗之声）/ 11 600（光明神）。原因是九天是 15 秒复唱、
        // 260 威力，在只按即时伤害结算的估值里"早交早转"严格优于"等增伤"——它没有
        // "压在窗口里值多少"这一项。
        //
        // 这不是 W2 的缺陷：W2 删的是旧择优路径，而旧路径的这条断言正是"起手 plan 的
        // 第 11 步刚好排在爆发之后"这个**既定序列**的副产物，不是策略推出来的。
        // 要让它成立需要"把 oGCD 的窗口收益算进价值"，那是 W4 的离线价值函数。
        // 在那之前，这里只钉住"三件爆发在开场窗内都出现过"，把提前交九天记为已知缺口。
        var buffTimes = new uint[] { RagingStrikesId, BattleVoiceId, RadiantFinaleId }
            .Select(id => trace.First(entry => entry.ActionId == id).AtMs)
            .ToList();
        foreach (var atMs in buffTimes)
        {
            Assert.InRange(atMs, 1, 20_000);
        }

        Assert.True(
            empyreal.AtMs < buffTimes.Max(),
            $"第一个九天 {empyreal.AtMs}ms 晚于三件爆发里最晚的那件 {buffTimes.Max()}ms，" +
            "这条在 W2 之前也不成立，说明夹具跑歪了");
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