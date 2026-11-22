using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 队伍支援窗的相位只由"起手打几发 GCD"决定：`N × 2500` 进窗、长度仍是 20 秒，
/// 三处读者（观测相位 / 排班锚点 / 估值模板）与世界侧拿到的是**同一个数**。
///
/// <para>
/// 这组测试钉的是换算本身，不是"某一档的读数"：1G 那种档位不存在，档位表之外的值——
/// 包括设置项读出来的浮点——一律夹回 2..4。
/// </para>
/// </summary>
public class BardPartyWindowPhaseTests
{
    // 三档的窗口区间：起点 = N×2500，长度 20 000 不变（设计 §2.1 的规则表）。
    [Theory]
    [InlineData(2L)]
    [InlineData(3L)]
    [InlineData(4L)]
    public void TheWindowOpensAfterNGcdsAndStaysTwentySeconds(long burstStartGcd)
    {
        var start = BardPartyWindow.StartMsFor(burstStartGcd);
        Assert.Equal(burstStartGcd * 2_500, start);

        // 进窗前一毫秒还在窗外的最后一个相位上。
        var (beforeActive, beforeNext) = BardObservation.PartyBuffPhase(start - 1, start);
        Assert.False(beforeActive);
        Assert.Equal(1, beforeNext);

        var (openActive, openNext) = BardObservation.PartyBuffPhase(start, start);
        Assert.True(openActive);
        Assert.Equal(0, openNext);

        // 窗口是左闭右开：最后一毫秒还在窗内，下一毫秒出窗。
        Assert.True(BardObservation.PartyBuffPhase(start + 19_999, start).Item1);
        Assert.False(BardObservation.PartyBuffPhase(start + 20_000, start).Item1);

        // 出窗之后的下一次进窗在下一个周期的同一相位。
        var (_, afterNext) = BardObservation.PartyBuffPhase(start + 20_000, start);
        Assert.Equal(100_000, afterNext);

        // 第二个周期同一相位仍然在窗内（窗口按 120 秒周期复现）。
        Assert.True(BardObservation.PartyBuffPhase(start + 120_000, start).Item1);
    }

    // 档位表：低于 2 或高于 4 的读数夹回去（设置项是浮点，训练器的 0 表示"没给"）。
    [Theory]
    [InlineData(0L, 2L)]
    [InlineData(1L, 2L)]
    [InlineData(2L, 2L)]
    [InlineData(3L, 3L)]
    [InlineData(4L, 4L)]
    [InlineData(9L, 4L)]
    public void TheGcdCountIsClampedToTheSupportedRange(long raw, long expected)
    {
        Assert.Equal(expected, BardPartyWindow.ClampBurstStartGcd(raw));
        Assert.Equal(expected * 2_500, BardPartyWindow.StartMsFor(raw));
    }

    // 观测层的起点是实例值（不是静态可变字段）：默认档位兜底，越界值夹进"窗口不被周期截断"的范围。
    [Fact]
    public void TheObservationCarriesTheStartAsInstanceState()
    {
        var observation = new BardObservation();
        Assert.Equal(BardObservation.DefaultPartyBuffStartMs, observation.PartyWindowStartMs);

        observation.PartyWindowStartMs = 7_500;
        Assert.Equal(7_500, observation.PartyWindowStartMs);

        observation.PartyWindowStartMs = -1;
        Assert.Equal(0, observation.PartyWindowStartMs);

        observation.PartyWindowStartMs = long.MaxValue;
        Assert.Equal(BardObservation.MaxPartyWindowStartMs, observation.PartyWindowStartMs);

        // 另一个实例不被牵连——这正是"不许用静态可变字段"的原因。
        Assert.Equal(BardObservation.DefaultPartyBuffStartMs, new BardObservation().PartyWindowStartMs);
    }

    // 世界侧的支援窗与三处被同一个换算平移：训练器把 `N × 2500 − 5000` 交给 `PartyPhaseShift`，
    // 策略侧拿到的是 `N × 2500`，两边必须落在同一个数上（错开就是"策略看见的窗不是世界开的窗"）。
    [Theory]
    [InlineData(2L)]
    [InlineData(3L)]
    [InlineData(4L)]
    public void TheWorldWindowAndTheStrategyWindowAgree(long burstStartGcd)
    {
        var strategyStartMs = BardPartyWindow.StartMsFor(burstStartGcd);
        var worldSpec = PartyPhaseShift.Apply(
            SimulatedPartySpec.Default,
            strategyStartMs - SimulatedPartySpec.Default.SupportStartMs);

        Assert.Equal(strategyStartMs, worldSpec.SupportStartMs);
        Assert.Equal(BardObservation.PartyBuffDurationMs, worldSpec.SupportDurationMs);

        // 估值模板同样是这一段窗口：起点相等、长度相等，且仍然过内容哈希的校验。
        var profile = BardPartyWindow.ProfileFor(strategyStartMs);
        Assert.Equal(strategyStartMs, profile.SupportStartMs);
        Assert.Equal(strategyStartMs + BardObservation.PartyBuffDurationMs, profile.SupportEndMs);
        profile.ValidateHash();
        Assert.Equal(1.15f, profile.PlayerDamageFactor);
    }

    // 派生出来的模板与契约基线只差窗口那一段：周期、DPS 比、系数都不许跟着动。
    [Fact]
    public void TheDerivedProfileOnlyMovesTheWindow()
    {
        var profile = BardPartyWindow.ProfileFor(7_500);

        Assert.Equal(PlanPartyProfile.BaselineCycleMs, profile.CycleMs);
        Assert.Equal(PlanPartyProfile.Baseline.DpsRatio, profile.DpsRatio);
        Assert.Equal(PlanPartyProfile.Baseline.ReferencePlayerDps, profile.ReferencePlayerDps);
        // 长度仍是契约基线的那一段（20 秒）；改的只是起点。
        Assert.Equal(
            PlanPartyProfile.BaselineSupportEndMs - PlanPartyProfile.BaselineSupportStartMs,
            profile.SupportEndMs - profile.SupportStartMs);
        Assert.False(profile.IsInSupportWindow(7_499));
        Assert.True(profile.IsInSupportWindow(7_500));
        Assert.Equal(1.15f, profile.PlayerDamageFactorAt(7_500));
        Assert.Equal(1f, profile.PlayerDamageFactorAt(27_500));
    }
}
