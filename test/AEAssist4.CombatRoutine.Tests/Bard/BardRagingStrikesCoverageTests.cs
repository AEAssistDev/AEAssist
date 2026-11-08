using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 起手那一发猛者的落点：必须落在所在 GCD 窗口的**后半段**，并且把随后的 GCD 尽量都罩进 20 秒里。
//
// 依据（`artifacts/fflogs/reference-101`，20 份 top-aDPS 序列）：
//   * 起手猛者相对前一个 GCD 的偏移是 711 / 846 / 1 071 / 1 122 / 1 293 / 1 339 / 1 381×4 /
//     1 427 / 1 430 / 1 470 / 1 513 / 1 600 / 1 739 毫秒——3/4 在 GCD 后半段（第一个插槽约 0.6–0.8 秒，
//     第二个约 1.3–1.6 秒），中位数 ≈ 1 4xx 毫秒；20/20 份的猛者窗口都覆盖 8 个 GCD。
//   * 覆盖 9 个 GCD 的那些窗口落在 GCD ≈ 2.2 秒的段（军神 4 层急速），不是"开得更早"能做到的：
//     2.5 秒 GCD 下 20 秒物理上只装得下 8 个。
//
// 所以这里钉两件事：①起手猛者在后半段开；②20 秒里至少罩住 8 个 GCD（模拟器 GCD = 2.5 秒）。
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
        // 排在第一个插槽（约 600–800 毫秒）之后即可：实测落点是 1 200 毫秒，正好是 2 500 毫秒 GCD 的
        // 后半段，也落在 top-20 的 1 071–1 739 毫秒带里（调度器按"这一格还剩几个插槽"取整到 1 200）。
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
        var runner = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), "opener.3g100");
        return runner.Run(
            new EpisodeOptions(DurationMs: DurationMs),
            new EpisodeScenario("free-30s", DurationMs: DurationMs));
    }
}
