using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **保存版本门**（P4 第 2 条"保存版本测试"）：优势数据集装载时必须校验产物头。
///
/// <para>
/// 要防的失败模式很具体：标签由某一版教师/内核产出，训练读到另一版。两者不一致时
/// **训练不会报错**——它只会学到一套过时口径，而损失与 R² 看起来完全正常。
/// 所以装载只能是"全对才装载"，不能"尽量装载"。
/// </para>
/// </summary>
public sealed class PlanAdvantageDatasetTests
{
    // 哈希必须是 64 位小写十六进制（`RequireHash` 的硬要求），所以用可读的重复字符构造，
    // 而不是 "facts-a" 这种看着像哈希的字符串——那样构造会抛，测不到版本门本身。
    private static string Hash(char c) => new(c, 64);

    private static PlannerArtifactHeader Header(
        string? facts = null,
        string? mechanics = null,
        string? model = null,
        string? policy = null) =>
        PlannerArtifactHeader.Create(
            facts ?? Hash('a'),
            mechanics ?? Hash('b'),
            model ?? Hash('c'),
            policy ?? Hash('d'));

    private static PlanAdvantageLabel Sample() => new(
        StateKey: 1, AtMs: 0, ActionId: 100, ActionKind: PlanActionKind.Gcd,
        Target: PlanTarget.Self, Reward: 10f, NextValue: 90f, Value: 100f);

    /// <summary>**头完全一致才装载**。</summary>
    [Fact]
    public void AMatchingHeaderLoads()
    {
        var dataset = PlanAdvantageDataset.Load(Header(), Header(), new[] { Sample() });
        Assert.Equal(1, dataset.Count);
        Assert.True(dataset.HasTrainableLabels);
    }

    /// <summary>
    /// **任一哈希不同都必须拒载**，且四个哈希各自都要被检查到。
    ///
    /// <para>
    /// 只测一个哈希不够：`MatchesExactly` 是逐字段 `&&`，漏掉一个字段的实现会在
    /// "只改了没被检查的那个哈希"时静默放行。所以四维各测一次。
    /// </para>
    /// </summary>
    [Fact]
    public void AnyMismatchedHashIsRejected()
    {
        var expected = Header();

        // 四维各改一个字符，逐维验证都被检查到。
        var variants = new[]
        {
            Header(facts: Hash('1')),
            Header(mechanics: Hash('2')),
            Header(model: Hash('3')),
            Header(policy: Hash('4'))
        };

        foreach (var artifact in variants)
        {
            var error = Assert.Throws<InvalidDataException>(
                () => PlanAdvantageDataset.Load(artifact, expected, new[] { Sample() }));
            // 拒载理由必须指明是两个头不一致，而不是别的什么。
            Assert.Contains("does not match", error.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// **schema 版本不一致也必须拒载**（改 schema 等于改语义，旧数据集不能默默继续用）。
    ///
    /// <para>
    /// 用 <c>with</c> 造一个版本错的头：这是唯一能绕过 <c>Create</c> 的方式，
    /// 也正是真实场景——旧磁盘文件里躺着旧版本号。
    /// </para>
    /// </summary>
    [Fact]
    public void AnOldSchemaVersionIsRejected()
    {
        var artifacts = Header() with { Version = PlannerArtifactHeader.CurrentVersion + 1 };
        var error = Assert.Throws<InvalidDataException>(
            () => PlanAdvantageDataset.Load(artifacts, Header(), new[] { Sample() }));
        // 自检先失败：版本不合法，连"比两个头"都不该走到。
        // **必须断言"为什么被拒"，不是"被拒了"。**
        //
        // 评审指出上一版只断言消息非空——任何 `InvalidDataException` 都能过，
        // 于是它分不清"版本被拒"与"哈希被拒"。那样这条测试就不能证明 `Validate()`
        // 真的在检查版本。
        Assert.Contains("schema version", error.Message, StringComparison.Ordinal);
        Assert.Contains("expected", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// **装载成功 ≠ 能训练**：一份头全对、但每条优势都是 `NaN` 的数据集是合法产物且完全无用。
    ///
    /// <para>
    /// 压成一个布尔会让"训练集为空"看起来像"训练通过了"——这正是本仓反复禁止的
    /// "未测 / 未覆盖不得算过"。
    /// </para>
    /// </summary>
    [Fact]
    public void AHeaderValidButUntrainableDatasetIsDistinguishable()
    {
        var unusable = new PlanAdvantageLabel(
            StateKey: 1, AtMs: 0, ActionId: 100, ActionKind: PlanActionKind.Gcd,
            Target: PlanTarget.Self, Reward: float.NaN, NextValue: float.NaN, Value: float.NaN);

        var dataset = PlanAdvantageDataset.Load(Header(), Header(), new[] { unusable, unusable });
        Assert.Equal(2, dataset.Count);
        Assert.False(dataset.HasTrainableLabels, "loaded but untrainable must be visible, not silently 'passing'");

        // 混入一条可用样本后就可训练。
        var mixed = PlanAdvantageDataset.Load(Header(), Header(), new[] { unusable, Sample() });
        Assert.True(mixed.HasTrainableLabels);
    }

    /// <summary>
    /// **真实域产出的优势标签能被装进数据集并通过版本门**——
    /// 上面几条用的是构造样本，这条证明生产路径产出的东西真的能用。
    /// </summary>
    [Fact]
    public void RealAdvantageLabelsRoundTripThroughTheVersionGate()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_200;
        var value = BardExactValue.ReturnToGo(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.False(float.IsNaN(value), "the fixture needs a computable V");

        var candidateCount = kernel.CandidateActions(start, buffer, out _);
        var labels = new List<PlanAdvantageLabel>();
        for (var index = 0; index < candidateCount; index++)
        {
            if (!kernel.Apply(start, buffer[index], out var next, out var effectiveAtMs))
                continue;
            labels.Add(new PlanAdvantageLabel(
                StateKey: start.ComputeCheapKey(),
                AtMs: start.NowMs,
                ActionId: buffer[index].ActionId,
                ActionKind: buffer[index].Kind,
                Target: buffer[index].Target,
                Reward: kernel.RewardOfTransition(start, buffer[index], next, start.NowMs, effectiveAtMs),
                NextValue: BardExactValue.ReturnToGo(kernel, next, horizon, PlanOracleLimits.Small, buffer),
                Value: value));
        }

        Assert.True(labels.Count > 10, $"the fixture needs a real candidate set, got {labels.Count}");

        var dataset = PlanAdvantageDataset.Load(Header(), Header(), labels.ToArray());
        Assert.Equal(labels.Count, dataset.Count);
        Assert.True(dataset.HasTrainableLabels);

        // 并且这份真实数据满足优势自洽：最大值必须在 0 附近。
        var max = PlanAdvantageLabel.MaxAdvantage(labels.ToArray());
        Assert.False(float.IsNaN(max));
        Assert.InRange(max, -0.01f, 0.01f);
    }
}
