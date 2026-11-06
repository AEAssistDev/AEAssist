using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// R1.4 严格外部认证的匹配器：与 B6 的回归棘轮分开，因为它按 (动作, 目标, 类型) 一对一配对、
/// 双向报遗漏，且不允许逐 parse 搜索最有利的时间偏移。
/// </summary>
public sealed class FidelityStrictMatcherTests
{
    private static readonly uint Boulder = JobIds.Current.Actions.Boulder;
    private static readonly uint Burst = JobIds.Current.Actions.Burst;
    private static readonly long Boss = JobIds.Current.Actor("strictMatcher", "boss");
    private static readonly long Self = JobIds.Current.Actor("strictMatcher", "self");
    private static readonly long Add = JobIds.Current.Actor("strictMatcher", "add");

    [Fact]
    public void ASameNameCastOnAnotherTargetDoesNotCountAsReproduced()
    {
        // 棘轮只看 (actionId, lane)：这条日志打在 boss 上、世界打在自己身上，时间差 0 ms，
        // 旧匹配器会判"复现"。严格口径里目标是键的一部分，必须判未匹配。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Self, 1_000) };

        var match = FidelityStrictMatcher.Match(log, world);

        Assert.Equal(0, match.Matched);
        Assert.Equal(0d, match.Recall);
        Assert.Equal(0d, match.Precision);
        Assert.Single(match.UnmatchedLog);
        Assert.Single(match.UnmatchedWorld);
    }

    [Fact]
    public void AZeroDeltaTargetMismatchIsRejectedAndTheCorrectTargetStillMatches()
    {
        // 同一次日志施法有两个候选：一个目标错但差 0 ms，一个目标对但差 80 ms。
        // 目标是键的一部分，所以必须选后者；前者留在 UnmatchedWorld 里。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var world = new[]
        {
            new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Self, 1_000),
            new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_080),
        };

        var match = FidelityStrictMatcher.Match(log, world);

        Assert.Equal(1, match.Matched);
        var leftover = Assert.Single(match.UnmatchedWorld);
        Assert.Equal(Self, leftover.TargetId);
    }

    [Fact]
    public void OneWorldEventCannotAnswerTwoLogEvents()
    {
        // 一对一：世界只打了一发，日志有两发。第二发必须落在 UnmatchedLog 里，
        // 不能靠"复用一个世界事件"把 recall 抬到 100 %。
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_050),
        };
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_020) };

        var match = FidelityStrictMatcher.Match(log, world);

        Assert.Equal(1, match.Matched);
        Assert.Equal(2, match.LogTotal);
        Assert.Equal(1, match.WorldTotal);
        Assert.Single(match.UnmatchedLog);
        Assert.Empty(match.UnmatchedWorld);
    }

    [Fact]
    public void BothSidesOfTheOmmissionAreReportedWithTheirOwnDenominator()
    {
        // 典型失败模式：世界少打很多但都打对了。只看 recall 会显示 100 %，
        // 只看 precision 又会显示很低。两个都必须出现，missRate 才能表达"两边都漏"。
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 4_000),
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 7_000),
        };
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_000) };

        var match = FidelityStrictMatcher.Match(log, world);

        Assert.Equal(1, match.Matched);
        Assert.Equal(1d / 3d, match.Recall, 10);
        Assert.Equal(1d, match.Precision);
        // (3-1) + (1-1) = 2 漏 / (3+1) 总计
        Assert.Equal(0.5d, match.MissRate, 10);
    }

    [Fact]
    public void GcdAndOgcdLanesNeverCrossMatch()
    {
        // 同一个 actionId 出现在两个车道在诗人身上不常见，但判据必须是显式的：
        // 车道不同就是不同的执行约束，混在一起会把 GCD 的漏打算成 oGCD 的命中。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 1_000) };
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Burst, IsGcd: true, Boss, 1_000) };

        var match = FidelityStrictMatcher.Match(log, world);

        Assert.Equal(0, match.Matched);
        Assert.Equal(1, match.OgcdLogTotal);
        Assert.Equal(1, match.GcdWorldTotal);
    }

    [Fact]
    public void TheToleranceWindowIsTheSameHundredMillisecondsAsTheRatchet()
    {
        Assert.Equal(100, FidelityStrictMatcher.CastWindowMs);
    }

    [Fact]
    public void AGlobalOffsetCanBeAppliedButItIsOneNumberForTheWholeSet()
    {
        // 允许的平移是**全局一个数**：整批日志一起挪。这条钉住 MatchWithOffset 的语义，
        // 也间接钉住"不能逐 parse 各挑一个最有利偏移"——API 里根本没有那个形状。
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 5_000),
        };
        var world = new[]
        {
            new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_300),
            new FidelityStrictMatcher.StrictWorldEvent(Burst, IsGcd: false, Boss, 5_300),
        };

        Assert.Equal(0, FidelityStrictMatcher.Match(log, world).Matched);
        var shifted = FidelityStrictMatcher.MatchWithOffset(log, world, 300);
        Assert.Equal(2, shifted.Matched);
        Assert.Equal(1d, shifted.Recall);
        Assert.Equal(1d, shifted.Precision);
    }

    [Fact]
    public void ExclusionsAreCarriedThroughInsteadOfSilentlyDroppingThem()
    {
        // §4.4 最后一条：排除了什么必须显式。匹配器不改分母，只把排除表带出来，
        // 由报告层决定"这条排除是 N/A 还是 UNTESTED"。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var excluded = new[]
        {
            new FidelityStrictMatcher.StrictExclusion(
                new FidelityStrictMatcher.StrictLogEvent(3, IsGcd: false, Self, 273_885),
                "unknown-kind: sprint has no world action"),
        };

        var match = FidelityStrictMatcher.Match(log, world, excluded);

        var exclusion = Assert.Single(match.Excluded);
        Assert.Equal(3u, exclusion.Event.ActionId);
        Assert.Contains("no world action", exclusion.Reason);
        // 被排除的事件不在分母里：LogTotal 仍是 1。
        Assert.Equal(1, match.LogTotal);
    }

    [Fact]
    public void AnEmptyWorldStillHasARealDenominator()
    {
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 4_000),
        };

        var match = FidelityStrictMatcher.Match(log, []);

        Assert.Equal(0, match.Matched);
        Assert.Equal(0d, match.Recall);
        // 世界一侧分母为 0：precision 不能伪装成 1。
        Assert.Equal(0d, match.Precision);
        Assert.Equal(2, match.UnmatchedLog.Count);
    }

    [Fact]
    public void AnAddTargetIsNotTheSameTargetAsTheBoss()
    {
        // m1s/m2s 会把 DoT 与部分动作打在 add 上。严格口径下"打在 add 上"与"打在 boss 上"
        // 是两条不同的事实，不能因为动作相同就算复现。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Add, 2_000) };
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 2_000) };

        Assert.Equal(0, FidelityStrictMatcher.Match(log, world).Matched);
    }
}
