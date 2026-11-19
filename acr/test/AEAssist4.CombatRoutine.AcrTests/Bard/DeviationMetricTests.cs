using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// `analyze deviation` 的前缀威力与 `eval scenario --window` 的 <c>PolicyWindowPotency</c>
/// 必须是同一把尺子（schema `m4-deviation-v3` 的验收）。
///
/// <list type="number">
/// <item>两个工具的调用形态在同一场、同一副本上给出逐位相同的数——偏离测量的前缀就是
/// 场景报告里印出来的那个字段，不是另一套求和。</item>
/// <item>那个数就是 <c>DamageLog</c> 里 <c>AtMs &lt; prefixMs</c> 的威力之和：把事件自己加一遍必须逐位相等。
/// 这条钉的是口径本身（只许量法变），不是某个字段的形状。</item>
/// <item>`--prefix-ms=0` 仍表示整场：不传窗口，读整场威力（旧实现的退化分支，语义不许悄悄变）。</item>
/// </list>
///
/// 跑在 <see cref="SyntheticBardParse"/> 上：`artifacts/fflogs` 是 gitignore 的，拿真数据当夹具必红。
/// </summary>
public class DeviationMetricTests
{
    [Fact]
    public void TheDeviationPrefixIsTheScenarioWindowPotency()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();

        // eval scenario 的调用形态：只给窗口。
        var scenario = ScenarioRunner.Run(parse, "synthetic", windowMs: SyntheticBardParse.ActiveWindowMs);

        // 偏离测量的调用形态：`--prefix-ms` 原样当窗口传下去，前缀读 PolicyWindowPotency。
        double? recounted = null;
        var deviation = ScenarioRunner.Run(
            parse,
            "synthetic",
            landscape: null,
            windowMs: DeviationPrefix.Window(SyntheticBardParse.ActiveWindowMs),
            inspect: host => recounted = PrefixSum(host.World.DamageLog, SyntheticBardParse.ActiveWindowMs));

        // ① 同一个字段：两个工具的前缀威力逐位相同。
        Assert.Equal(SyntheticBardParse.ActiveWindowMs, scenario.WindowMs);
        Assert.Equal(scenario.WindowMs, deviation.WindowMs);
        Assert.Equal(scenario.PolicyWindowPotency, deviation.PolicyWindowPotency);
        Assert.Equal(scenario.PolicyWindowPotency!.Value, DeviationPrefix.Of(deviation));

        // ② 口径就是 DamageLog 的前缀和：独立加一遍必须逐位相等（浮点也必须相等，不是"近似"）。
        Assert.NotNull(recounted);
        Assert.Equal(scenario.PolicyWindowPotency!.Value, recounted!.Value);
        Assert.True(recounted!.Value > 0d, "the synthetic parse must produce damage inside the prefix window");

        // ③ 前缀只作用在统计侧：决策序列与重放长度逐位不变。
        Assert.Equal(scenario.DecisionHash, deviation.DecisionHash);
        Assert.Equal(scenario.DurationMs, deviation.DurationMs);
        Assert.Equal(scenario.PolicyPotency, deviation.PolicyPotency);
        Assert.Equal(scenario.ReferenceWindowPotency, deviation.ReferenceWindowPotency);
    }

    [Fact]
    public void APrefixOfZeroReadsTheWholeFight()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();

        var whole = ScenarioRunner.Run(parse, "synthetic");
        var deviation = ScenarioRunner.Run(parse, "synthetic", windowMs: DeviationPrefix.Window(0));

        // 0 不是"窗口长度为零"，是"不请求前缀口径"：WindowMs 为 null，前缀退化整场（逐位相等）。
        Assert.Null(deviation.WindowMs);
        Assert.Equal(whole.PolicyPotency, DeviationPrefix.Of(deviation));
        Assert.Equal(whole.DecisionHash, deviation.DecisionHash);
    }

    // 独立复核用的求和：与报告口径同一组事件（AtMs < prefixMs），但由测试自己累加。
    private static double PrefixSum(IReadOnlyList<DiagnosticDamageEvent> log, long prefixMs)
    {
        var sum = 0d;
        foreach (var damage in log)
        {
            if (damage.AtMs < prefixMs)
                sum += damage.Potency;
        }

        return sum;
    }
}
