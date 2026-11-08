using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

using AEAssist4.CombatRoutine.Ai.Planning;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// `BardWindowHold`（增伤窗前的短蓄）的判据：只压载荷、只压窗前的最后一小段。
///
/// <para>
/// 这条规则的价值全在"界限"上：压得早（离窗还远）等于白丢一发，压得晚（窗已经开了）等于不压。
/// 所以测试钉的是**边界两侧**，不是某个中间值：支援窗每 120 秒在 [5s, 25s) 开，
/// 于是 "13 秒后开窗" 要压、"20 秒后开窗" 不压、"窗内" 不压、填充动作任何时候都不压。
/// </para>
/// </summary>
public sealed class BardWindowHoldTests
{
    [Theory]
    [InlineData(BardAction.ApexArrow, 112_000L, true)]    // 距下次开窗 13 秒：压
    [InlineData(BardAction.ApexArrow, 105_000L, false)]   // 距下次开窗 20 秒：不压
    [InlineData(BardAction.ApexArrow, 10_000L, false)]    // 支援窗内：不压
    [InlineData(BardAction.BlastArrow, 112_000L, true)]
    [InlineData(BardAction.Sidewinder, 112_000L, true)]
    [InlineData(BardAction.HeartbreakShot, 112_000L, true)]
    [InlineData(BardAction.RainOfDeath, 112_000L, true)]
    [InlineData(BardAction.BurstShot, 112_000L, false)]   // 填充不等窗
    [InlineData(BardAction.CausticBite, 112_000L, false)] // DoT 维持不等窗（等它就白丢跳数）
    public void HoldsOnlyTheLoadAndOnlyInTheLastStretch(BardAction action, long nowMs, bool expected)
    {
        var state = new PlannerState { NowMs = nowMs };
        var spec = BardActionTable.Find((int)BardActions.Of(action).CanonicalId);
        Assert.NotNull(spec);

        Assert.Equal(expected, BardWindowHold.ShouldHold(in state, spec!));
    }
}
