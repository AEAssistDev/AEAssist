using AEAssist4.Framework.Log;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `LogKeyPeriodicGate`：**同一个 key** 距上次放行 < periodMs 时压掉，不同 key 之间互不影响。
//
// 它存在的原因是 `LogChangeGate` / `LogKeyChangeGate` 都只有**一格**状态：两个不同的 key 逐帧交替时
// "变了"每一帧都成立，于是每帧都放行——等于没限流（`LogGates.cs` 文件头最后一条警告）。
// `ACR diag:` 的 Debug 镜像面对的正是这种流量：真机实测没目标时同一个诊断约 104 行/秒。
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

    // 键空间没有上界（调用方拿整行哈希当 key），所以表格必须是**固定容量**、满了挤掉最久没放行的那一格。
    // 代价写在这条断言里：被挤掉的 key 会多放行一条——那是对的取舍（不设上限的字典会无界增长），
    // 而"新 key 一律放行"保证挤掉的时候不会连真正的新事件一起吞掉。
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
