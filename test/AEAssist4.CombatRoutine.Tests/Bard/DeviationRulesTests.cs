using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M4 单步后悔值的判定规则：三条同时满足才算「需要精确解」。
// 这里用文档里的真实读数做边界，防止判定又退回「只看最大值」。
public class DeviationRulesTests
{
    [Fact]
    public void RuleOneIsTheAboveNoiseShareNotTheMaximum()
    {
        // 30/515 = 5.83%：过线。
        Assert.True(DeviationRules.PassesAboveNoiseShare(30, 515));
        // 40/323 = 12.4%：过线。
        Assert.True(DeviationRules.PassesAboveNoiseShare(40, 323));
        // 2/459 = 0.44%：不过线，但最大 delta 可以是全场最高。
        Assert.False(DeviationRules.PassesAboveNoiseShare(2, 459));
        // 恰好 5% 是包含边界。
        Assert.True(DeviationRules.PassesAboveNoiseShare(1, 20));
        // 没有偏离时不做除法，也不判过线。
        Assert.False(DeviationRules.PassesAboveNoiseShare(0, 0));
    }

    [Fact]
    public void RuleTwoNeedsTwoSignificantSetsWithTheSameSign()
    {
        Assert.True(DeviationRules.SameSignAcrossSets(
        [
            Max("reference", 300d, 0.85d),
            Max("reference-101", 245d, 0.66d),
            Max("reference-102", 60d, 0.17d),
        ]));

        // 只有一集超噪声：不能证明跨集同向。
        Assert.False(DeviationRules.SameSignAcrossSets(
        [
            Max("reference", 300d, 0.85d),
            Max("reference-101", 40d, 0.10d),
        ]));

        // 两集都超噪声但方向相反：不算同向。
        Assert.False(DeviationRules.SameSignAcrossSets(
        [
            Max("reference", 300d, 0.85d),
            Max("reference-101", -245d, 0.66d),
        ]));
    }

    [Fact]
    public void RuleThreeRequiresAtLeastThreeDecisionPoints()
    {
        // song-switch：18 次偏离全部超噪声，但只有 1 个决策点。
        Assert.False(DeviationRules.NeedsSearch(1, 18, 18, crossSetSameSign: true));
        Assert.True(DeviationRules.NeedsSearch(3, 1, 20, crossSetSameSign: true));
    }

    [Fact]
    public void AllThreeRulesAreRequired()
    {
        // apex-blast 改后：8 点、4/97 = 4.12%，跨集同向 ⇒ 规则①不过。
        Assert.False(DeviationRules.NeedsSearch(8, 4, 97, crossSetSameSign: true));
        // dot-refresh：34 点、18/293 = 6.14%，跨集同向 ⇒ 三条全过。
        Assert.True(DeviationRules.NeedsSearch(34, 18, 293, crossSetSameSign: true));
        // 同样的占比但跨集不同向 ⇒ 不过。
        Assert.False(DeviationRules.NeedsSearch(34, 18, 293, crossSetSameSign: false));
    }

    [Fact]
    public void VerdictNamesTheFailedRule()
    {
        Assert.Equal("需要精确解", DeviationRules.Verdict(true, true, true));
        Assert.Contains("①", DeviationRules.Verdict(false, true, true), StringComparison.Ordinal);
        Assert.Contains("②", DeviationRules.Verdict(true, false, true), StringComparison.Ordinal);
        Assert.Contains("③", DeviationRules.Verdict(true, true, false), StringComparison.Ordinal);
        Assert.Contains("①②③", DeviationRules.Verdict(false, false, false), StringComparison.Ordinal);
    }

    private static CategorySetMaxRow Max(string set, double delta, double percent) => new()
    {
        Set = set,
        MaxDelta = delta,
        MaxDeltaPercent = percent,
        AboveNoise = percent > DeviationRules.NoiseLinePercent,
    };
}
