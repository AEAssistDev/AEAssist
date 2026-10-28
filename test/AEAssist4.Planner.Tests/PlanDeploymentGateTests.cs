using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **模型接受/拒绝与部署产物门**（P4 第 6 条）。
///
/// <para>
/// 契约的两条硬要求在这里被强制：
/// </para>
/// <list type="number">
/// <item><description>"任何哈希或 schema 版本不匹配一律**明确拒绝**，不做兼容猜测"
/// （不依赖阈值的固定要求）；</description></item>
/// <item><description>"未测、未覆盖、样本不足一律显式记为 `Untested`，**不得算过**"
/// （冻结规则第 3 条）。</description></item>
/// </list>
/// <para>
/// 四档而不是两档，因为拒绝的处置不同：哈希不符要**重新拟合**、质量未过要**继续训练**、
/// 未测要**去测**。压成一个 `false` 会让"该重训"与"该补测"同形。
/// </para>
/// </summary>
public sealed class PlanDeploymentGateTests
{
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

    /// <summary>
    /// **只有"测过且通过"才被接受。**
    /// </summary>
    [Fact]
    public void OnlyAnEvaluatedAndPassingArtifactIsAccepted()
    {
        var gate = new PlanDeploymentGate(Header(), QualityEvaluated: true, QualityPassed: true, "gap=0");

        Assert.Equal(PlanDeploymentVerdict.Accepted, gate.Evaluate(Header()));
        Assert.True(gate.CanDeploy(Header()));
        Assert.Null(gate.DescribeRejection(Header()));
    }

    /// <summary>
    /// **未测不许算过**——即使产物头完全正确。
    ///
    /// <para>
    /// 这是本仓最容易被绕过的一条：一个"还没测"的产物在头校验上完全合法，
    /// 于是它会被装载，然后在实机上才发现不行。判据是 `Untested`，且**不接受**。
    /// </para>
    /// <para>
    /// 反向对照同时钉住：同一个头、`QualityEvaluated = true` 且 `QualityPassed = true`
    /// 时必须变成 `Accepted`，否则这条可能是被"任何输入都拒绝"的实现骗过的。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUntestedArtifactIsNeverAccepted()
    {
        var untested = new PlanDeploymentGate(Header(), QualityEvaluated: false, QualityPassed: true, "none");
        Assert.Equal(PlanDeploymentVerdict.Untested, untested.Evaluate(Header()));
        Assert.False(untested.CanDeploy(Header()));

        var reason = untested.DescribeRejection(Header());
        Assert.NotNull(reason);
        // 理由必须指出**该做什么**。
        Assert.Contains("measure", reason!, StringComparison.Ordinal);

        // 反向对照：同样的头，测过且通过 ⇒ 接受。
        var tested = untested with { QualityEvaluated = true, QualityPassed = true };
        Assert.True(tested.CanDeploy(Header()));
    }

    /// <summary>
    /// **质量未过 ⇒ 拒绝，且理由是"继续训练"而不是"重新拟合"。**
    ///
    /// <para>
    /// 两种拒绝的处置不同，而它们的产物头都合法。把理由写成同一句会让运维
    /// 去重训一份其实只是没训够的产物。
    /// </para>
    /// </summary>
    [Fact]
    public void AFailingQualityGateSaysKeepTrainingNotRefit()
    {
        var gate = new PlanDeploymentGate(Header(), QualityEvaluated: true, QualityPassed: false, "gap=500");
        Assert.Equal(PlanDeploymentVerdict.QualityGateFailed, gate.Evaluate(Header()));
        Assert.False(gate.CanDeploy(Header()));

        var reason = gate.DescribeRejection(Header());
        Assert.NotNull(reason);
        Assert.Contains("keep training", reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("refit", reason!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **哈希不匹配 ⇒ 拒绝，且理由是"重新拟合"。**
    ///
    /// <para>
    /// 判定的**顺序**在这里被钉住：一个哈希不匹配的产物，即使质量读数是"通过"，
    /// 也必须报 `ArtifactMismatch` 而不是 `Accepted`——因为那份质量是在**别的环境**里测的。
    /// </para>
    /// </summary>
    [Fact]
    public void AMismatchedArtifactIsRejectedAsRefitEvenIfItsQualityPassed()
    {
        var gate = new PlanDeploymentGate(Header(), QualityEvaluated: true, QualityPassed: true, "gap=0");

        // 四维各改一个，逐维验证都被检查到。
        var variants = new[]
        {
            Header(facts: Hash('1')),
            Header(mechanics: Hash('2')),
            Header(model: Hash('3')),
            Header(policy: Hash('4'))
        };

        foreach (var expected in variants)
        {
            Assert.Equal(PlanDeploymentVerdict.ArtifactMismatch, gate.Evaluate(expected));
            Assert.False(gate.CanDeploy(expected));

            var reason = gate.DescribeRejection(expected);
            Assert.NotNull(reason);
            Assert.Contains("refit", reason!, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// **哈希不匹配优先于"未测"**：顺序错了会给出误导性的处置建议。
    ///
    /// <para>
    /// 一个既哈希不匹配、又没测过的产物，正确理由是"重新拟合"——
    /// 因为补测它也没有意义（它不属于这个环境）。若实现先判"未测"，
    /// 运维会去补测一份注定要被丢弃的产物。
    /// </para>
    /// </summary>
    [Fact]
    public void AnArtifactMismatchOutranksUntested()
    {
        var gate = new PlanDeploymentGate(Header(), QualityEvaluated: false, QualityPassed: false, "none");
        var wrongEnvironment = Header(facts: Hash('9'));

        Assert.Equal(PlanDeploymentVerdict.ArtifactMismatch, gate.Evaluate(wrongEnvironment));
        // 而同一份产物在当前环境下是"未测"。
        Assert.Equal(PlanDeploymentVerdict.Untested, gate.Evaluate(Header()));
    }

    /// <summary>
    /// **产物头自身的 schema 必须合法**：版本不对的头连"比两个头"都不该走到。
    /// </summary>
    [Fact]
    public void AnInvalidHeaderIsRejectedAtValidation()
    {
        var gate = new PlanDeploymentGate(Header(), QualityEvaluated: true, QualityPassed: true, "gap=0");
        var stale = Header() with { Version = PlannerArtifactHeader.CurrentVersion + 99 };

        Assert.Throws<InvalidDataException>(() => gate.Evaluate(stale));
    }
}
