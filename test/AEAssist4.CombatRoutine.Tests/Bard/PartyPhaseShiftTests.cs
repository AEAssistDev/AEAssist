using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 队伍相位平移（用户 2026-11-10：不同起手是为不同队伍准备的——有的队伍第 2 拍就吃到增益，
/// 有的第 3 / 4 拍）。这里钉两件事：偏移 0 逐位不变；两段窗口一起挪且被钳在周期内。
/// </summary>
public sealed class PartyPhaseShiftTests
{
    /// <summary>偏移 0 返回同一个值：默认路径不许因为这条接缝出现任何差异。</summary>
    [Fact]
    public void AZeroShiftLeavesThePartyUntouched()
    {
        var shifted = PartyPhaseShift.Apply(SimulatedPartySpec.Default, 0);
        Assert.Equal(SimulatedPartySpec.Default, shifted);
    }

    /// <summary>正偏移把队友爆发窗与支援窗一起往后挪，长度、倍数与周期都不动。</summary>
    [Fact]
    public void APositiveShiftMovesBothWindowsLater()
    {
        var shifted = PartyPhaseShift.Apply(SimulatedPartySpec.Default, 2_500);

        Assert.Equal(SimulatedPartySpec.Default.BurstStartMs + 2_500, shifted.BurstStartMs);
        Assert.Equal(SimulatedPartySpec.Default.SupportStartMs + 2_500, shifted.SupportStartMs);
        Assert.Equal(SimulatedPartySpec.Default.BurstDurationMs, shifted.BurstDurationMs);
        Assert.Equal(SimulatedPartySpec.Default.SupportDurationMs, shifted.SupportDurationMs);
        Assert.Equal(SimulatedPartySpec.Default.BurstFactor, shifted.BurstFactor);
        Assert.Equal(SimulatedPartySpec.Default.SupportFactor, shifted.SupportFactor);
        Assert.Equal(SimulatedPartySpec.Default.CycleMs, shifted.CycleMs);
    }

    /// <summary>起点钳在 `[0, 周期 − 长度]`：负偏移不许把窗口推到周期之外，正偏移不许溢出一圈。</summary>
    [Fact]
    public void TheWindowsStayInsideTheirCycle()
    {
        var veryEarly = PartyPhaseShift.Apply(SimulatedPartySpec.Default, -60_000);
        Assert.Equal(0, veryEarly.BurstStartMs);
        Assert.Equal(0, veryEarly.SupportStartMs);

        var veryLate = PartyPhaseShift.Apply(SimulatedPartySpec.Default, 200_000);
        Assert.Equal(
            SimulatedPartySpec.Default.CycleMs - SimulatedPartySpec.Default.BurstDurationMs,
            veryLate.BurstStartMs);
        Assert.Equal(
            SimulatedPartySpec.Default.CycleMs - SimulatedPartySpec.Default.SupportDurationMs,
            veryLate.SupportStartMs);
    }
}
