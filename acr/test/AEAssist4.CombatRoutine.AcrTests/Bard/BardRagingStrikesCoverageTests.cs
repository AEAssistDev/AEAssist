using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 起手那一发猛者必须落在所在 GCD 窗口的后半段，并把随后的 GCD 尽量都罩进 20 秒里。
// 依据 `artifacts/fflogs/reference-101` 的 20 份 top-aDPS 序列：偏移 711–1 739 毫秒，中位数 ≈ 1 4xx，
// 3/4 落在 GCD 后半段；20/20 份的猛者窗口都覆盖 8 个 GCD。覆盖 9 个的落在 GCD ≈ 2.2 秒（军神 4 层急速）的段。
// 这里钉两件事：①起手猛者在后半段开；②20 秒里至少罩住 8 个 GCD（模拟器 GCD = 2.5 秒）。
public class BardRagingStrikesCoverageTests
{
    static BardRagingStrikesCoverageTests() => TrainingWorld.Configure(allowResearch: true);

    private const uint RagingStrikesId = 101;
    private const int DurationMs = 30_000;

    [Fact]
    public void TheOpenerRagingStrikesSitsInTheSecondHalfOfItsGcd()
    {
        var trace = RunAi().Trace;
        var gcds = trace.Where(entry => entry.IsGcd).Select(entry => entry.AtMs).OrderBy(t => t).ToList();
        var raging = trace.First(entry => entry.ActionId == RagingStrikesId).AtMs;

        var previous = gcds.Last(t => t <= raging);
        var next = gcds.First(t => t > previous);
        var window = next - previous;

        Assert.InRange(window, 2_100, 2_700);
        // 排在第一个插槽（约 600–800 毫秒）之后即可：调度器按"这一格还剩几个插槽"取整到 1 200，落在 top-20 带里。
        Assert.InRange(raging - previous, 1_100, window);
    }

    [Fact]
    public void TheOpenerRagingStrikesCoversAtLeastEightGcds()
    {
        var trace = RunAi().Trace;
        var gcds = trace.Where(entry => entry.IsGcd).Select(entry => entry.AtMs).OrderBy(t => t).ToList();
        var raging = trace.First(entry => entry.ActionId == RagingStrikesId).AtMs;

        // 只数猛者之后、窗口之内落地的 GCD（猛者本身是 oGCD，落在两个 GCD 之间）。
        var covered = gcds.Count(t => t > raging && t < raging + 20_000);
        Assert.True(
            covered >= 8,
            $"Raging Strikes 只罩住 {covered} 个 GCD（2.5 秒 GCD 下应为 8）");
    }

    private static EpisodeResult RunAi()
    {
        // 与 `BardAiOpenerCadenceTests` 同一条跑道：训练器世界 + 生产调度器 + 3G100。
        var runner = new BardEpisodeRunner(BardPolicy.Create(), "opener.3g100");
        return runner.Run(
            new EpisodeOptions(DurationMs: DurationMs),
            new EpisodeScenario("free-30s", DurationMs: DurationMs));
    }
}
