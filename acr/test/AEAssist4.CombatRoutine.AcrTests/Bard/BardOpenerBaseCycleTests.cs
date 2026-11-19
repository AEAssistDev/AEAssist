using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 起手基址只认真正打出去的第一个 GCD，不认倒计时里 GcdCycle 恒为 0 的采样帧。
/// </summary>
public class BardOpenerBaseCycleTests
{
    [Fact]
    public void ACountdownFrameDoesNotBecomeTheOpenerBase()
    {
        var memory = new BardSessionMemory();

        // 倒计时期间 GCD 没在转：GcdCycleTracker.Cycle 初值为 0，且只在 GCD 开始转时递增。
        memory.NoteOpenerBaseCycle(0);

        Assert.Equal(-1, memory.OpenerBaseCycle);
    }

    [Fact]
    public void TheFirstRealGcdIsOrdinalOne()
    {
        var memory = new BardSessionMemory();
        memory.NoteOpenerBaseCycle(0);
        memory.NoteOpenerBaseCycle(1);

        Assert.Equal(1, memory.OpenerBaseCycle);
        Assert.Equal(1, BardOpenerExpectation.OrdinalOf(1, memory.OpenerBaseCycle));
        Assert.Equal(2, BardOpenerExpectation.OrdinalOf(2, memory.OpenerBaseCycle));
        Assert.Equal(3, BardOpenerExpectation.OrdinalOf(3, memory.OpenerBaseCycle));
    }
}
