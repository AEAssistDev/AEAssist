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

    /// <summary>
    /// **重跑通道必须存在，否则"拒绝"只剩删文件一条路。**
    ///
    /// <para>
    /// 原来的拒绝话术写着"或记录一次刻意的新评估"，而代码里没有任何这样的机制——
    /// 于是唯一出路是删掉凭据，而本类型的类注释刚刚说过那是伪造。
    /// 话术承诺一个不存在的机制，与"用同名对象填空列"是同一个毛病：
    /// 描述里有了，机器上查不到。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeliberateRerunNamingThePriorArtifactIsAllowed()
    {
        var prior = Complete();
        var request = new PlanSealedGate.RerunRequest("facts table corrected in 6.x", prior.ArtifactHash);

        Assert.Equal(Decision.DeliberateRerunAllowed, PlanSealedGate.Evaluate(prior, request));
        Assert.True(PlanSealedGate.IsAllowed(Decision.DeliberateRerunAllowed));
        Assert.Null(PlanSealedGate.DescribeRefusal(prior, request));
    }

    /// <summary>
    /// **说不清理由的重跑就是重跑本身**，必须与"有理由的重跑"分开。
    /// </summary>
    [Fact]
    public void ARerunWithoutAReasonIsRefused()
    {
        var prior = Complete();
        var request = new PlanSealedGate.RerunRequest("   ", prior.ArtifactHash);

        Assert.Equal(Decision.RerunReasonMissing, PlanSealedGate.Evaluate(prior, request));
        Assert.False(PlanSealedGate.IsAllowed(Decision.RerunReasonMissing));
        var reason = PlanSealedGate.DescribeRefusal(prior, request);
        Assert.NotNull(reason);
        Assert.Contains("without a reason", reason!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **指名取代谁不能靠猜。** 哈希对不上就拒绝。
    ///
    /// <para>
    /// 这一条是重跑通道的机械条件：它让"删掉记录再重跑"做不到——
    /// 记录删了就没有哈希可填，而这个字段是必填且要逐字相等的。
    /// 于是重跑必然留下一条链（旧哈希 → 新记录），审计才追得下去。
    /// </para>
    /// </summary>
    [Fact]
    public void ARerunNamingTheWrongArtifactIsRefused()
    {
        var prior = Complete();
        var request = new PlanSealedGate.RerunRequest("made up", new string('b', 64));

        Assert.Equal(Decision.RerunSupersedesMismatch, PlanSealedGate.Evaluate(prior, request));
        var reason = PlanSealedGate.DescribeRefusal(prior, request);
        Assert.NotNull(reason);
        Assert.Contains(request.SupersedesArtifactHash, reason!, StringComparison.Ordinal);
        Assert.Contains(prior.ArtifactHash, reason!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **申请重跑却不承认有前一次** = 调用方对状态的认知与事实不符，必须拒绝。
    /// </summary>
    [Fact]
    public void ARerunRequestWithNoPriorRecordIsRefusedRatherThanTreatedAsFirstRun()
    {
        var request = new PlanSealedGate.RerunRequest("whatever", new string('a', 64));

        Assert.Equal(Decision.RerunRequestWithoutPrior, PlanSealedGate.Evaluate(null, request));
        // 同一个 null 在前一次运行的语义下是**允许**的——两档不能糊成一档。
        Assert.Equal(Decision.Allowed, PlanSealedGate.Evaluate(null, null));
    }

    /// <summary>
    /// **残缺记录不能被重跑请求绕过。**
    ///
    /// <para>
    /// 这是判定顺序的钉子：残缺记录的整个问题是"没人知道那次跑的到底是什么"，
    /// 所以任何放行都必须排在它之后。顺序一换，一条空记录 + 一个重跑请求
    /// 就能洗掉一次真实的 sealed 运行。
    /// </para>
    /// </summary>
    [Fact]
    public void AnIncompleteRecordBeatsARerunRequest()
    {
        var partial = Complete() with { Verdict = string.Empty };
        // 即便哈希与理由都对得上，也必须先被"残缺"挡下。
        var request = new PlanSealedGate.RerunRequest("corrected facts", partial.ArtifactHash);

        Assert.Equal(Decision.PriorRecordIncomplete, PlanSealedGate.Evaluate(partial, request));
    }

    /// <summary>
    /// **记录自洽性**：自称有理由的重跑必须指得出被取代的那一条。
    ///
    /// <para>
    /// `IsComplete` 只管字段非空，管不到"理由与取代对象是否配对"。
    /// 一条 `Reason` 有值而 `Supersedes` 为空的记录，是最容易写出来的
    /// "脱掉历史重跑"的形状，所以它必须能被单独识别出来。
    /// </para>
    /// </summary>
    [Fact]
    public void ARecordClaimingARerunMustNameWhatItSupersedes()
    {
        var firstRun = Complete();
        Assert.True(firstRun.IsSelfConsistent);
        Assert.False(firstRun.IsDeliberateRerun);

        var honest = Complete() with { Reason = "facts corrected", Supersedes = new string('b', 64) };
        Assert.True(honest.IsSelfConsistent);
        Assert.True(honest.IsDeliberateRerun);

        var hollow = Complete() with { Reason = "facts corrected" };
        Assert.True(hollow.IsComplete);
        Assert.False(hollow.IsSelfConsistent);
        Assert.True(hollow.IsDeliberateRerun);

        // 属性本身为假还不够——门必须**据此拒绝**。若 `Evaluate` 只查 `IsComplete`，
        // 这条记录会被判成 `AlreadyRun`（"去引用那一次"），而它恰恰是引用不了的
        // （它自称是重跑，却没说取代了什么）。所以它必须落到"先查清"这一档。
        // 注意这里给的哈希是**对的**：拒绝的理由必须是记录自身自相矛盾，而不是哈希填错。
        var requestNamingIt = new PlanSealedGate.RerunRequest("corrected facts", hollow.ArtifactHash);
        Assert.Equal(Decision.PriorRecordIncomplete, PlanSealedGate.Evaluate(hollow));
        Assert.Equal(Decision.PriorRecordIncomplete, PlanSealedGate.Evaluate(hollow, requestNamingIt));
    }

    /// <summary>
    /// **重跑理由与取代对象必须出现在可读描述里**，否则审计只能看到最后一行的结论。
    /// </summary>
    [Fact]
    public void DescribeCarriesTheRerunChainWhenThereIsOne()
    {
        var firstRun = Complete();
        Assert.DoesNotContain("supersedes=", firstRun.Describe(), StringComparison.Ordinal);

        var rerun = Complete() with { Reason = "facts corrected", Supersedes = new string('b', 64) };
        var text = rerun.Describe();
        Assert.Contains("supersedes=", text, StringComparison.Ordinal);
        Assert.Contains(rerun.Reason, text, StringComparison.Ordinal);
    }
}
