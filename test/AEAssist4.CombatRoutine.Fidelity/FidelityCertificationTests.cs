using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// R1.4 认证门自身的判据：四态怎么推、UNTESTED 为什么不是通过、分母为 0 为什么不许补 0。
/// 这一组**不碰世界**，只钉规则——规则错了，后面所有真读数都会错得看不出来。
/// </summary>
public sealed class FidelityCertificationTests
{
    [Fact]
    public void ATargetThatIsMetIsAPassAndOneThatIsMissedIsAFail()
    {
        var pass = FidelityCertification.Judge("cast-recall", 99, 100, FidelityCertification.CastTarget, "n/a");
        var fail = FidelityCertification.Judge("cast-recall", 98, 100, FidelityCertification.CastTarget, "n/a");

        Assert.Equal(FidelityCertification.Status.Pass, pass.Status);
        Assert.Equal(FidelityCertification.Status.Fail, fail.Status);
        Assert.Equal(0.99d, pass.Measured!.Value, 12);
        Assert.True(pass.Passed);
        Assert.False(fail.Passed);
    }

    [Fact]
    public void TheTargetIsInclusiveSoHittingItExactlyIsNotAFailure()
    {
        // 99/100 恰好等于 99 %：判据是"达到"，不是"超过"。浮点比较必须留容差，
        // 否则 0.9899999999999999 < 0.99 会把达标读成不达标。
        var exact = FidelityCertification.Judge("cast-recall", 990, 1000, FidelityCertification.CastTarget, "n/a");
        Assert.Equal(FidelityCertification.Status.Pass, exact.Status);
    }

    [Fact]
    public void AnEmptyDenominatorIsUntestedAndNeverZero()
    {
        var item = FidelityCertification.Judge(
            "buff-battle-voice", 3, 0, FidelityCertification.BuffTarget, "no anchored Battle Voice interval in the log");

        Assert.Equal(FidelityCertification.Status.Untested, item.Status);
        // 关键：Measured 是 null 而不是 0。写 0 会让人读成"一个都没对上"，
        // 而真相是"根本没有可比对象"。
        Assert.Null(item.Measured);
        Assert.Equal(0, item.Denominator);
        Assert.Contains("no anchored Battle Voice", item.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void UntestedIsNotAPassAndNotAFailEither()
    {
        var items = new[]
        {
            FidelityCertification.Judge("cast-recall", 100, 100, FidelityCertification.CastTarget, "n/a"),
            FidelityCertification.Judge("critical-mapping", 0, 0, FidelityCertification.CriticalTarget, "not wired"),
        };

        Assert.False(FidelityCertification.Certifies(items));
        // 有没量出来的项时总结论报 untested 而不是 fail：这区分"没做到"与"还没量"。
        Assert.Equal("untested", FidelityCertification.Verdict(items));
    }

    [Fact]
    public void AFailureOutranksAPassWhenNothingIsUntested()
    {
        var items = new[]
        {
            FidelityCertification.Judge("cast-recall", 100, 100, FidelityCertification.CastTarget, "n/a"),
            FidelityCertification.Judge("buff-battle-voice", 1, 100, FidelityCertification.BuffTarget, "n/a"),
        };

        Assert.False(FidelityCertification.Certifies(items));
        Assert.Equal("fail", FidelityCertification.Verdict(items));
    }

    [Fact]
    public void EveryItemPassingIsTheOnlyWayToCertify()
    {
        var items = new[]
        {
            FidelityCertification.Judge("cast-recall", 100, 100, FidelityCertification.CastTarget, "n/a"),
            FidelityCertification.Judge("dot-windows-main-target", 100, 100, FidelityCertification.DotTarget, "n/a"),
        };

        Assert.True(FidelityCertification.Certifies(items));
        Assert.Equal("pass", FidelityCertification.Verdict(items));
    }

    [Fact]
    public void NotApplicableDoesNotBlockButItIsStillNotAPass()
    {
        var items = new[]
        {
            FidelityCertification.Judge("cast-recall", 100, 100, FidelityCertification.CastTarget, "n/a"),
            FidelityCertification.NotApplicable(
                "dot-all-targets", FidelityCertification.DotTarget, "single-target encounter"),
        };

        // 不拦认证（它有结构理由）……
        Assert.True(FidelityCertification.Certifies(items));
        // ……但它自己不是 PASS，读报告的人不能把它当成"这一项过了"。
        Assert.False(items[1].Passed);
        Assert.Equal(FidelityCertification.Status.NotApplicable, items[1].Status);
        Assert.Null(items[1].Measured);
    }

    [Fact]
    public void AnEmptyListNeverCertifiesAnEmptyClaim()
    {
        // 没有任何必测项的空认证是 0 项通过，不是 0 项失败——两者都不能算成立。
        Assert.False(FidelityCertification.Certifies([]));
        Assert.Equal("pass", FidelityCertification.Verdict([]));
    }

    [Fact]
    public void TheFourTargetsAreTheOnesThePlanNames()
    {
        // 计划 §9 的 R1.4 行写的是"三副本 99/95/95/100"。这四个数改不得：
        // 调低它们等于把认证换成棘轮。
        Assert.Equal(0.99d, FidelityCertification.CastTarget);
        Assert.Equal(0.95d, FidelityCertification.DotTarget);
        Assert.Equal(0.95d, FidelityCertification.BuffTarget);
        Assert.Equal(1.00d, FidelityCertification.CriticalTarget);
    }

    [Fact]
    public void TheFourStatusStringsAreStable()
    {
        // 这四个字符串进 JSON，是外部读者按字面匹配的契约。
        Assert.Equal("PASS", FidelityCertification.Status.Pass);
        Assert.Equal("FAIL", FidelityCertification.Status.Fail);
        Assert.Equal("UNTESTED", FidelityCertification.Status.Untested);
        Assert.Equal("NOT-APPLICABLE", FidelityCertification.Status.NotApplicable);
    }
}
