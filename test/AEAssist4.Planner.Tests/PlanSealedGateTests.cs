using AEAssist.ACR.Shared.Planning;
using Xunit;
using Decision = AEAssist.ACR.Shared.Planning.PlanSealedGate.Decision;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **sealed 一次性门**（契约：sealed "冻结，只在门槛冻结后跑；不得参与任何候选接受与重复调参"）。
///
/// <para>
/// 这条契约有一个容易漏掉的推论：**sealed 之所以可信，正因为它只跑一次**。
/// 一个可以随便重跑、每次都看结果的 sealed 已经变成 validation——
/// 而 validation 的用途是选模型，于是"泛化读数"就成了在训练集上选出的模型自报的成绩。
/// </para>
/// <para>
/// 所以这组测试钉的不是"sealed 有没有通过"，而是"**这一次 sealed 还算不算 held-out**"。
/// </para>
/// </summary>
public sealed class PlanSealedGateTests
{
    private static PlanSealedRunRecord Complete() => new(
        RanAtUtc: "2026-10-29T04:00:00Z",
        FrozenOn: "2026-10-29",
        ArtifactHash: new string('a', 64),
        Stages: "MinimalVerifiable,BasicMechanics",
        StartsPerStage: 8,
        MeanGap: "0.0",
        WorstGap: "0.0",
        Verdict: "pass");

    /// <summary>**没有记录 ⇒ 可以跑。**</summary>
    [Fact]
    public void WithNoPriorRecordTheGateAllowsTheRun()
    {
        Assert.Equal(Decision.Allowed, PlanSealedGate.Evaluate(null));
        Assert.Null(PlanSealedGate.DescribeRefusal(null));
    }

    /// <summary>
    /// **跑过一次之后必须拒绝**，且理由要能指向那一次的条件。
    ///
    /// <para>
    /// 判据两侧：拒绝本身，以及理由里必须带上次的实际条件——
    /// 一个只说"不行"的门无法被处置，读者需要知道**该引用哪一次**。
    /// </para>
    /// </summary>
    [Fact]
    public void AfterOneRunTheGateRefusesAndCitesThePriorRun()
    {
        var prior = Complete();
        Assert.Equal(Decision.AlreadyRun, PlanSealedGate.Evaluate(prior));

        var reason = PlanSealedGate.DescribeRefusal(prior);
        Assert.NotNull(reason);
        Assert.Contains("already been run", reason!, StringComparison.Ordinal);
        // 理由里必须带上上次的条件，否则"引用那一次"无从下手。
        Assert.Contains(prior.RanAtUtc, reason!, StringComparison.Ordinal);
        Assert.Contains(prior.FrozenOn, reason!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **残缺记录必须自成第三档**，不能算"跑过"也不能算"没跑过"。
    ///
    /// <para>
    /// 两档都会出错：
    /// </para>
    /// <list type="bullet">
    /// <item><description>算"跑过" ⇒ 一份残缺记录**永久封死** sealed；</description></item>
    /// <item><description>算"没跑过" ⇒ 任何人写一行空记录就能换一次重跑机会。</description></item>
    /// </list>
    /// <para>
    /// 所以它必须是可识别的第三种状态，处置是"人工查清"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnIncompleteRecordIsItsOwnStateNotRunAndNotUnrun()
    {
        // 缺 ArtifactHash 和 Verdict。
        var partial = Complete() with { ArtifactHash = string.Empty, Verdict = string.Empty };

        Assert.Equal(Decision.PriorRecordIncomplete, PlanSealedGate.Evaluate(partial));
        Assert.NotEqual(Decision.Allowed, PlanSealedGate.Evaluate(partial));
        Assert.NotEqual(Decision.AlreadyRun, PlanSealedGate.Evaluate(partial));

        var reason = PlanSealedGate.DescribeRefusal(partial);
        Assert.NotNull(reason);
        Assert.Contains("incomplete", reason!, StringComparison.Ordinal);
        // 处置必须写清楚，而不是让调用方猜。
        Assert.Contains("resolve it", reason!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **每一个必填字段缺了都要被判成残缺**——只查一两个字段会让其余字段形同虚设。
    /// </summary>
    [Theory]
    [InlineData(nameof(PlanSealedRunRecord.RanAtUtc))]
    [InlineData(nameof(PlanSealedRunRecord.FrozenOn))]
    [InlineData(nameof(PlanSealedRunRecord.ArtifactHash))]
    [InlineData(nameof(PlanSealedRunRecord.Stages))]
    [InlineData(nameof(PlanSealedRunRecord.Verdict))]
    public void MissingAnySingleFieldMakesTheRecordIncomplete(string field)
    {
        var complete = Complete();
        var broken = field switch
        {
            nameof(PlanSealedRunRecord.RanAtUtc) => complete with { RanAtUtc = string.Empty },
            nameof(PlanSealedRunRecord.FrozenOn) => complete with { FrozenOn = "  " },
            nameof(PlanSealedRunRecord.ArtifactHash) => complete with { ArtifactHash = string.Empty },
            nameof(PlanSealedRunRecord.Stages) => complete with { Stages = string.Empty },
            _ => complete with { Verdict = string.Empty }
        };

        Assert.False(broken.IsComplete);
        Assert.Equal(Decision.PriorRecordIncomplete, PlanSealedGate.Evaluate(broken));
    }

    /// <summary>
    /// **"这里没跑过"与"这里没通过"是两件事。**
    ///
    /// <para>
    /// 本类型只回答"能不能跑"，**不回答**"通过没通过"。一条 `Verdict=fail` 的完整记录
    /// 仍然必须挡住第二次运行——否则"上次没过"就成了重跑的借口，
    /// 而那正是"用 sealed 反复调参"的入口。
    /// </para>
    /// </summary>
    [Fact]
    public void AFailedSealedRunStillBlocksASecondRun()
    {
        var failed = Complete() with { Verdict = "fail" };
        Assert.True(failed.IsComplete);
        Assert.Equal(Decision.AlreadyRun, PlanSealedGate.Evaluate(failed));
    }
}
