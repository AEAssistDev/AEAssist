using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// `eval scenario --window` 的前缀口径：三件事各一条用例钉死。
///
/// <list type="number">
/// <item>前缀只作用在统计侧——重放长度、决策序列、整场两侧威力都必须逐位不变（截断重放会让
/// 「战斗快结束」的判据提前成立，那会把差值变成截断的产物）。</item>
/// <item>窗口 ≥ 副本时长时 <c>WindowRatio</c> 与整场 <c>Ratio</c> 逐位相等（两侧走同一条整场求和路径）。</item>
/// <item>窗口生效时两个字段必须不同，且整场 <c>Ratio</c> 不会被前缀值覆盖。</item>
/// </list>
///
/// 不用真实 FFLogs 数据：三条用例都跑在合成 parse 上，`artifacts/fflogs` 是 gitignore 的，
/// 拿它当夹具的测试在没有数据的机器上必红。
/// </summary>
public class ScenarioWindowRulerTests
{
    // 合成 parse（40 秒、前半段填充、后半段 DoT + 爆发）由 `Fixtures/SyntheticBardParse` 提供：
    // `DeviationMetricTests` 用的是同一份，两处的「前缀」因此跑在同一个世界上。
    private const long DurationMs = SyntheticBardParse.DurationMs;
    private const long ActiveWindowMs = SyntheticBardParse.ActiveWindowMs;

    [Fact]
    public void TheWindowRulerNeverChangesTheReplay()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();
        var whole = ScenarioRunner.Run(parse, "synthetic");
        var prefix = ScenarioRunner.Run(parse, "synthetic", windowMs: ActiveWindowMs);

        // 重放长度与决策序列不变：前缀是统计侧过滤器，不是"跑到 N 秒就停"。
        Assert.Equal(whole.DurationMs, prefix.DurationMs);
        Assert.Equal(parse.DurationMs, prefix.DurationMs);
        Assert.Equal(whole.DecisionHash, prefix.DecisionHash);
        Assert.Equal(whole.GcdSubmissions, prefix.GcdSubmissions);
        Assert.Equal(whole.OgcdSubmissions, prefix.OgcdSubmissions);

        // 整场两侧威力也不变：前缀不许改写整场字段。
        Assert.Equal(whole.PolicyPotency, prefix.PolicyPotency);
        Assert.Equal(whole.ReferencePotency, prefix.ReferencePotency);
        Assert.Equal(whole.Ratio, prefix.Ratio);

        // 「没请求前缀」与「请求了前缀」在读数上是两件事，靠 WindowMs 区分。
        Assert.Null(whole.WindowMs);
        Assert.Null(whole.ReferenceWindowPotency);
        Assert.Null(whole.PolicyWindowPotency);
        Assert.Null(whole.WindowRatio);
        Assert.Equal(ActiveWindowMs, prefix.WindowMs);
        Assert.NotNull(prefix.ReferenceWindowPotency);
        Assert.NotNull(prefix.PolicyWindowPotency);
        Assert.NotNull(prefix.WindowRatio);

        // 前缀威力是整场的子集（这条如果破了，说明过滤方向写反了）。
        Assert.True(prefix.ReferenceWindowPotency!.Value <= prefix.ReferencePotency);
        Assert.True(prefix.PolicyWindowPotency!.Value <= prefix.PolicyPotency);
        Assert.True(prefix.ReferenceWindowPotency!.Value > 0d);
    }

    [Theory]
    [InlineData(DurationMs)]        // 正好等于副本时长：边界上必须退化成整场
    [InlineData(DurationMs + 1)]    // 差一毫秒：同样退化
    [InlineData(600_000)]           // 远大于副本时长
    public void AWindowAtLeastTheCopyLengthEqualsTheWholeFight(long windowMs)
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();
        var reading = ScenarioRunner.Run(parse, "synthetic", windowMs: windowMs);

        // 逐位相等，不是"近似相等"：两侧前缀求和与整场求和是同一条路径。
        Assert.Equal(reading.Ratio, reading.WindowRatio!.Value);
        Assert.Equal(reading.ReferencePotency, reading.ReferenceWindowPotency!.Value);
        Assert.Equal(reading.PolicyPotency, reading.PolicyWindowPotency!.Value);
        Assert.Equal(windowMs, reading.WindowMs);
    }

    [Fact]
    public void AnActiveWindowKeepsWholeAndPrefixRatiosApart()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();
        var reading = ScenarioRunner.Run(parse, "synthetic", windowMs: ActiveWindowMs);

        // 前缀真的切掉了东西：前缀威力严格小于整场（否则这条用例什么也没测）。
        Assert.True(reading.ReferenceWindowPotency!.Value < reading.ReferencePotency);
        // 两个字段互不覆盖：整场 R 仍是整场 R，前缀 R 是另一个数。
        Assert.NotEqual(reading.Ratio, reading.WindowRatio!.Value);
    }

    [Fact]
    public void TheCommandRejectsAWindowThatIsNotAPositiveNumber()
    {
        // 参数错误必须在读数据之前就退出 2：静默退化成整场会让读数看着完全正常。
        // 但只断言退出码不够——「参数被静默忽略 + 因缺 --sets 退出 2」也会通过；
        // 所以同时要求 stderr 说清 --window 期望什么。
        var original = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        try
        {
            foreach (var args in new[]
                     {
                         new[] { "eval", "scenario", "--allow-research", "--window=0" },
                         new[] { "eval", "scenario", "--allow-research", "--window=-1" },
                         new[] { "eval", "scenario", "--allow-research", "--window=abc" },
                         new[] { "eval", "scenario", "--allow-research", "--window" },
                     })
            {
                stderr.GetStringBuilder().Clear();
                Assert.Equal(2, Program.Main(args));
                Assert.Contains("--window expects", stderr.ToString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void TheReportWritesTheWindowNextToTheWholeFightRatio()
    {
        var replica = new ScenarioReplicaReading(
            "synthetic", 1, DurationMs, 1_000d, 900d, 0.9d, 0, 0, 0, 0, 0, true, null, [], [],
            WindowMs: ActiveWindowMs,
            ReferenceWindowPotency: 400d,
            PolicyWindowPotency: 340d,
            WindowRatio: 0.85d);
        var summary = new ScenarioSetSummary(
            "synthetic", 1, 0.9d, 0.9d, 0.9d, 0, 1, 0, 0, [replica],
            Ratio: 0.9d,
            WindowMs: ActiveWindowMs,
            WindowMedian: 0.85d,
            WindowLowerOneSided95: 0.85d,
            WindowUpperOneSided95: 0.85d,
            ReferenceWindowPotency: 400d,
            PolicyWindowPotency: 340d,
            WindowRatio: 0.85d);
        var report = new ScenarioReport(
            "scenario-v1", "policy", "l1", "aoe", "note", 2000, 1UL, [summary], [], [],
            WindowMs: ActiveWindowMs,
            ProfileHash: ProfileFingerprint.Default);

        var json = JsonSerializer.Serialize(report, ScenarioEvalCommand.JsonOptions);

        // 整场与前缀是两个字段：`Ratio` 没被 `WindowRatio` 顶掉，反之亦然。
        Assert.Contains("\"Ratio\": 0.9", json, StringComparison.Ordinal);
        Assert.Contains("\"WindowRatio\": 0.85", json, StringComparison.Ordinal);
        Assert.Contains("\"WindowMs\": 12000", json, StringComparison.Ordinal);
        Assert.Contains("\"ReferenceWindowPotency\": 400", json, StringComparison.Ordinal);
        // 剖面指纹与排班指纹并列落盘：读数要能自证用的是哪把尺子。
        Assert.Contains($"\"ProfileHash\": \"{ProfileFingerprint.Default}\"", json, StringComparison.Ordinal);

        // 没请求前缀时 JSON 里必须是 null，不能悄悄写成整场时长：否则「没请求」与
        // 「请求了一个覆盖整场的窗口」在报告里长得一模一样。
        var withoutWindow = new ScenarioReport(
            "scenario-v1", "policy", "l1", "aoe", "note", 2000, 1UL, [], [], []);
        var nullJson = JsonSerializer.Serialize(withoutWindow, ScenarioEvalCommand.JsonOptions);
        Assert.Contains("\"WindowMs\": null", nullJson, StringComparison.Ordinal);
    }
}
