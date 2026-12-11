using AEAssist4.Framework.Log;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `LogKeyPeriodicGate`：同 key 周期内抑制，不同 key 互不干扰。
// 解决 `LogChangeGate` / `LogKeyChangeGate` 单槽在两键交替时每帧都放行的问题（参见 `LogGates`）。
public sealed class LogKeyPeriodicGateTests
{
    [Fact]
    public void TheSameKeyIsSuppressedWithinThePeriod()
    {
        var gate = new LogKeyPeriodicGate();

        // 首次立刻放行。
        Assert.True(gate.ShouldLog(7, 1_000, 250));
        // 窗口内同一个 key 一律压掉（249 也算窗口内）。
        Assert.False(gate.ShouldLog(7, 1_016, 250));
        Assert.False(gate.ShouldLog(7, 1_249, 250));
        // 满 250ms 再放行一次，然后重新起算。
        Assert.True(gate.ShouldLog(7, 1_250, 250));
        Assert.False(gate.ShouldLog(7, 1_251, 250));
    }

    // 这一条是 `LogChangeGate` 做不到的那一格：两个键逐帧交替。
    // 用单格门控时 30 帧会放行 30 条（每个 key 每帧都被判成"变了"），而这里每个键只各放行一次。
    [Fact]
    public void AlternatingKeysDoNotShareOneSlot()
    {
        var gate = new LogKeyPeriodicGate();

        Assert.True(gate.ShouldLog(1, 1_000, 250));
        Assert.True(gate.ShouldLog(2, 1_000, 250));
        for (var nowMs = 1_016L; nowMs < 1_240; nowMs += 16)
        {
            Assert.False(gate.ShouldLog(1, nowMs, 250), $"key 1 leaked at {nowMs}");
            Assert.False(gate.ShouldLog(2, nowMs, 250), $"key 2 leaked at {nowMs}");
        }

        Assert.True(gate.ShouldLog(1, 1_250, 250));
        Assert.True(gate.ShouldLog(2, 1_250, 250));
    }

    // 固定容量表格满时淘汰最久未放行项（新 key 一律放行以防止漏掉新事件）。
    [Fact]
    public void TheTableIsBoundedAndEvictsTheLeastRecentlyEmittedKey()
    {
        var gate = new LogKeyPeriodicGate();
        // 九个不同的键挤八个格子：全都会放行（新键不许被压），而第一个进来的已经被挤掉了。
        for (var key = 0; key < 9; key++)
            Assert.True(gate.ShouldLog(key, 1_000, 250), $"a brand new key must never be suppressed: {key}");

        // key 0 的格子被第 9 个键占掉了，所以它在同一个窗口里又放行了一次。
        Assert.True(gate.ShouldLog(0, 1_016, 250));
        // 而还留着格子的那些键照常被压（key 7 是最后一批里没被挤掉的那个）。
        Assert.False(gate.ShouldLog(7, 1_016, 250));
    }

    [Fact]
    public void ResetForgetsEveryKey()
    {
        var gate = new LogKeyPeriodicGate();
        Assert.True(gate.ShouldLog(3, 1_000, 250));
        Assert.False(gate.ShouldLog(3, 1_016, 250));

        gate.Reset();

        Assert.True(gate.ShouldLog(3, 1_016, 250));
    }
}
