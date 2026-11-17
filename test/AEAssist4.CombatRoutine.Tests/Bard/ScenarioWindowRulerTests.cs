using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Scenario;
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
    // 合成 parse：40 秒、每 2.5 秒一发 GCD，前半段填充、后半段带 DoT 与爆发，
    // 目的是让两侧的伤害在时间上分布不同——前缀比值才有机会与整场比值分道扬镳。
    private const long DurationMs = 40_000;
    private const long ActiveWindowMs = 12_000;

    [Fact]
    public void TheWindowRulerNeverChangesTheReplay()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticParse();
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
        var parse = SyntheticParse();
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
        var parse = SyntheticParse();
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
            WindowMs: ActiveWindowMs);

        var json = JsonSerializer.Serialize(report, ScenarioEvalCommand.JsonOptions);

        // 整场与前缀是两个字段：`Ratio` 没被 `WindowRatio` 顶掉，反之亦然。
        Assert.Contains("\"Ratio\": 0.9", json, StringComparison.Ordinal);
        Assert.Contains("\"WindowRatio\": 0.85", json, StringComparison.Ordinal);
        Assert.Contains("\"WindowMs\": 12000", json, StringComparison.Ordinal);
        Assert.Contains("\"ReferenceWindowPotency\": 400", json, StringComparison.Ordinal);

        // 没请求前缀时 JSON 里必须是 null，不能悄悄写成整场时长：否则「没请求」与
        // 「请求了一个覆盖整场的窗口」在报告里长得一模一样。
        var withoutWindow = new ScenarioReport(
            "scenario-v1", "policy", "l1", "aoe", "note", 2000, 1UL, [], [], []);
        var nullJson = JsonSerializer.Serialize(withoutWindow, ScenarioEvalCommand.JsonOptions);
        Assert.Contains("\"WindowMs\": null", nullJson, StringComparison.Ordinal);
    }

    // 一条 40 秒的合成 parse：前半段纯填充、后半段 DoT + 爆发，让两侧伤害在时间上分布不同。
    // 只用技能表里真有的 id（表外动作会被重放拒绝，读数就变成"什么都没发生"）。
    private static FflogsReferenceSequence SyntheticParse()
    {
        var actions = new List<FflogsReferenceSequence.ActionRow>();
        void Gcd(long atMs, long id) => actions.Add(Row(atMs, id, "gcd"));
        void Ogcd(long atMs, long id) => actions.Add(Row(atMs, id, "ogcd"));

        // 起手：两发填充 + 双 DoT（与生产起手同形，让两条 DoT 在前缀里就开始跳）。
        Gcd(2_500, 16495);   // burst-shot
        Gcd(5_000, 7406);    // caustic-bite
        Gcd(7_500, 7407);    // stormbite
        Ogcd(8_000, 107);    // barrage
        Gcd(10_000, 7409);   // refulgent-arrow
        Gcd(12_500, 16495);
        Gcd(15_000, 3560);   // iron-jaws（续 DoT）
        Ogcd(15_500, 7404);  // pitch-perfect
        Gcd(17_500, 16495);
        Gcd(20_000, 16496);  // apex-arrow
        Gcd(22_500, 16495);
        Gcd(25_000, 7406);
        Gcd(27_500, 7407);
        Ogcd(28_000, 107);
        Gcd(30_000, 7409);
        Gcd(32_500, 16495);
        Gcd(35_000, 3560);
        Gcd(37_500, 16496);

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "TestServer",
            Patch = 7.5,
            ReportId = "SYNTHWINDOW",
            FightId = 1,
            BardActorId = 1,
            BossActorId = 7,
            ADps = 0d,
            RDps = 0d,
            DurationMs = DurationMs,
            Kill = true,
            Actions = actions,
        };
    }

    private static FflogsReferenceSequence.ActionRow Row(long atMs, long id, string kind) => new()
    {
        T = atMs,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = kind == "gcd" ? "boss" : "self",
    };
}
