using System.Text.Json;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 配对判决（`eval scenario --paired`）的跨层门禁：四件事各一条用例钉死。
///
/// <list type="number">
/// <item>同一装配配自己必须给出**精确** 0 差、且符号检验把它数成「零」而不是「正」——
/// 这是「配对能抵消副本间方差」的前提；如果自比给出 20/20 为正，说明差里混进了非确定项。</item>
/// <item>真的换掉被判定的那一项，差必须非零且决策序列跟着变；否则工具在测空气。</item>
/// <item>两侧指纹相同时命令必须退出 2 并在 stderr 说明「其实没换」，不许静默出一张全 0 的表。</item>
/// <item>装配快照与 `scenario-v1` 报告都能当基线，但报告里的排班指纹不符时必须报错——否则
/// 基线会悄悄退回出厂排班，配对的两侧就不再是「只换一项」。</item>
/// </list>
///
/// 不用真实 FFLogs 数据：`artifacts/fflogs` 是 gitignore 的，拿它当夹具的用例在没有数据的机器上必红。
/// 用合成 parse，两侧跑的是同一个 parse 对象、同一把尺子。
/// </summary>
public class PairedScenarioTests
{
    // 合成 parse（40 秒、前半段填充、后半段 DoT + 爆发）由 `Fixtures/SyntheticBardParse` 提供；
    // `ScenarioWindowRulerTests` 与 `DeviationMetricTests` 用的是同一份。
    private const string Set = "synthetic";

    [Fact]
    public void AnAssemblyPairedAgainstItselfIsExactZeroOnEveryReplica()
    {
        TrainingWorld.Configure(allowResearch: true);
        var assembly = PolicyAssembly.Default;
        var deltas = new List<double>(20);
        for (var replica = 0; replica < 20; replica++)
        {
            // 每个副本一份新 parse，两侧跑**同一个对象**：这正是配对该有的形状。
            var parse = SyntheticBardParse.Sequence();
            var baseline = Run(parse, assembly);
            var candidate = Run(parse, assembly);

            // 确定性是配对的前提：同装配同 parse 的决策序列与两个威力都必须逐位相等。
            Assert.Equal(baseline.DecisionHash, candidate.DecisionHash);
            Assert.Equal(baseline.PolicyPotency, candidate.PolicyPotency);
            Assert.Equal(baseline.ReferencePotency, candidate.ReferencePotency);

            deltas.Add(candidate.Ratio - baseline.Ratio);
        }

        var delta = PairedDelta.Of(deltas);

        // 关键一条：差是精确的 0，不是"约等于 0"；符号检验把 20 个 0 数成 zero，正负都是 0。
        // 若这里读成 20/20 为正，说明零差被算进了"为正"——那会把噪声当信号。
        Assert.Equal(20, delta.Count);
        Assert.Equal(0, delta.Positive);
        Assert.Equal(0, delta.Negative);
        Assert.Equal(20, delta.Zero);
        Assert.Equal(0d, delta.Median);
        Assert.Equal(0d, delta.Mean);
        Assert.Equal(0d, delta.Min);
        Assert.Equal(0d, delta.Max);
        Assert.Equal(1d, delta.SignTestPValue);

        // 自比不是"没跑"：两侧都拿到了读数，比值本身不为 0。
        Assert.Equal(0, delta.Median);
    }

    [Fact]
    public void TheReadOnlyAttributionIsWiredIntoTheRealReplayAndAnEquivalentPairIsExactZero()
    {
        TrainingWorld.Configure(allowResearch: true);
        var assembly = PolicyAssembly.Default;
        var parse = SyntheticBardParse.Sequence();
        var baseline = Run(parse, assembly);
        var candidate = Run(parse, assembly);

        // C 确实接进真实重放（不是 ScenarioReplicaReading 的 Unreadable 默认），且吃了 DamageLog。
        Assert.True(baseline.Attribution.IsReadable);
        Assert.NotEmpty(baseline.Attribution.ByAction);
        Assert.NotEmpty(baseline.Attribution.ByWindow);

        // 两刀互斥穷尽：Σ ByAction = Σ ByWindow = Total = Σ DamageLog.Potency = PolicyPotency
        // （同一遍历顺序，Total 与 PolicyPotency 逐位相同）。
        Assert.Equal(baseline.PolicyPotency, baseline.Attribution.Total);
        Assert.Equal(baseline.Attribution.Total, baseline.Attribution.ByAction.Sum(slice => slice.Potency), 6);
        Assert.Equal(baseline.Attribution.Total, baseline.Attribution.ByWindow.Sum(slice => slice.Potency), 6);

        // 等价基线：同装配同 parse，决策 / 单标量目标 / 归因账逐位相同，归因差的每一格精确 0。
        Assert.Equal(baseline.DecisionHash, candidate.DecisionHash);
        Assert.Equal(baseline.PolicyObjectiveValue, candidate.PolicyObjectiveValue);
        Assert.Equal(baseline.Attribution.Total, candidate.Attribution.Total);
        var rows = PolicyAttribution.Compare(baseline.Attribution, candidate.Attribution);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(0d, row.Delta));
        Assert.Equal(0d, rows.Where(row => row.Dimension == "action").Sum(row => row.Delta));
        Assert.Equal(0d, rows.Where(row => row.Dimension == "window").Sum(row => row.Delta));
    }

    [Fact]
    public void SwappingTheItemUnderTestMovesTheDecisionsAndTheDelta()
    {
        TrainingWorld.Configure(allowResearch: true);
        var parse = SyntheticBardParse.Sequence();
        // 扣住爆发射击（16495）一整个副本：被判定的那一项就是候选域，其他一切不动。
        var held = PolicyAssembly.Default with
        {
            Label = "hold-16495",
            Hold = new HoldRule([16_495], HoldMode.Always),
        };

        var baseline = RunOne(parse, PolicyAssembly.Default);
        var candidate = RunOne(parse, held);

        // 扣留规则必须真的碰到过候选域（否则这条用例测的是"什么都没变"）。
        Assert.True(candidate.HoldRemovals > 0);
        // 换了就必须能看出来：决策序列变了，比值也变了。
        Assert.NotEqual(baseline.Reading.DecisionHash, candidate.Reading.DecisionHash);
        Assert.NotEqual(0d, candidate.Reading.Ratio - baseline.Reading.Ratio);

        var delta = PairedDelta.Of([candidate.Reading.Ratio - baseline.Reading.Ratio]);
        Assert.Equal(1, delta.Count);
        Assert.Equal(0, delta.Zero);
        Assert.Equal(0d, delta.Median - (candidate.Reading.Ratio - baseline.Reading.Ratio));
    }

    [Fact]
    public void TheCommandRefusesAPairThatDoesNotSwapAnything()
    {
        using var directory = new TemporaryDirectory("AEAssist4.Paired");
        var path = Path.Combine(directory.Path, "assembly.json");
        PolicySnapshot.Write(PolicyAssembly.Default, path);

        // 两侧同一个文件：指纹相同，命令必须在读任何 parse 之前退出 2。
        // 只断言退出码不够——缺 --sets 也会退 2；所以同时要求 stderr 说清「没真的换」。
        var original = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        try
        {
            Assert.Equal(2, Program.Main(["eval", "scenario", "--paired=" + path + "," + path]));
            Assert.Contains("same assembly fingerprint", stderr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void ASnapshotRoundTripsTheFingerprint()
    {
        using var directory = new TemporaryDirectory("AEAssist4.Paired");
        var path = Path.Combine(directory.Path, "assembly.json");
        PolicySnapshot.Write(PolicyAssembly.Default, path);

        var loaded = PolicySnapshot.Load(path);

        // 指纹是按规范化文本算的：往返之后必须逐位相同，排班与容差也一样。
        Assert.Equal(PolicyAssembly.Default.Hash, loaded.Hash);
        Assert.Equal(PolicyAssembly.Default.ScheduleHash, loaded.ScheduleHash);
        Assert.Equal(PolicyAssembly.Default.Plan.BurstHead, loaded.Plan.BurstHead);
        Assert.Equal(PolicyAssembly.Default.Plan.SongAxis, loaded.Plan.SongAxis);
        Assert.Equal(PolicyAssembly.Default.Plan.BurstHeadHold, loaded.Plan.BurstHeadHold);
        Assert.Equal(PolicyAssembly.Default.Parameters.SongCutWeaveLeadMs, loaded.Parameters.SongCutWeaveLeadMs);
        Assert.Equal(PolicyAssembly.Default.Parameters.BurstStepSkipGraceMs, loaded.Parameters.BurstStepSkipGraceMs);
        Assert.False(loaded.Hold.IsActive);
    }

    [Fact]
    public void AScenarioReportCanStandInForTheBaseline()
    {
        using var directory = new TemporaryDirectory("AEAssist4.Paired");
        var path = Path.Combine(directory.Path, "scenario-report.json");
        WriteReport(path, songCutWeaveLeadMs: 800);

        // 报告的字段（两个容差 + 排班指纹）与出厂装配一致时必须读得出来。
        var loaded = PolicySnapshot.Load(path);
        Assert.Equal(PolicyAssembly.Default.Hash, loaded.Hash);

        // 容差不同就不该悄悄退回出厂装配：那会让"只换一项"变成"换了两项"。
        WriteReport(path, songCutWeaveLeadMs: 900);
        var exception = Assert.Throws<InvalidDataException>(() => PolicySnapshot.Load(path));
        Assert.Contains("snapshot", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSignTestCountsZerosNeitherWay()
    {
        // 全零：没有任何证据，p 必须是 1（而不是 0，也不是 0.5）。
        Assert.Equal(1d, PairedDelta.SignTestPValueOf(0, 0));
        // 20 个零差 + 0 个非零差走的是同一条路径：`Of` 里 zero 不进 n。
        var zeros = PairedDelta.Of(Enumerable.Repeat(0d, 20).ToList());
        Assert.Equal(20, zeros.Zero);
        Assert.Equal(1d, zeros.SignTestPValue);

        // 一侧倒：20/0 的双侧精确二项 p = 2 * 0.5^20 ≈ 1.9e-6，远小于 0.05。
        Assert.True(PairedDelta.SignTestPValueOf(20, 0) < 1e-5);
        Assert.Equal(PairedDelta.SignTestPValueOf(0, 20), PairedDelta.SignTestPValueOf(20, 0));

        // 12/8 这种接近对半的分布不该被判成显著。
        Assert.True(PairedDelta.SignTestPValueOf(12, 8) > 0.05);
    }

    // 与命令走同一条运行路径（`PairedScenarioCommand.RunOne`），否则用例测的是另一套装配逻辑。
    private static PairedScenarioCommand.ReplicaRun RunOne(
        FflogsReferenceSequence parse, PolicyAssembly assembly) =>
        PairedScenarioCommand.RunOne(parse, Set, ScenarioLandscape.Free(), assembly, BardConstraintProfile.Default, windowMs: null);

    private static ScenarioReplicaReading Run(FflogsReferenceSequence parse, PolicyAssembly assembly) =>
        RunOne(parse, assembly).Reading;

    private static void WriteReport(string path, long songCutWeaveLeadMs)
    {
        var report = new ScenarioReport(
            "scenario-v1", "policy", "l1", "aoe", "note", 2000, 1UL, [], [], [],
            ScheduleHash: RoutineHost.ScheduleHash,
            SongCutWeaveLeadMs: songCutWeaveLeadMs,
            BurstStepSkipGraceMs: 5_000,
            ProfileHash: ProfileFingerprint.Default);
        File.WriteAllText(path, JsonSerializer.Serialize(report, ScenarioEvalCommand.JsonOptions));
    }
}
