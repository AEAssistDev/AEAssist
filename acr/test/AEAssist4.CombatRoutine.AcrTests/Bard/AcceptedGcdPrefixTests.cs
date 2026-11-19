using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// benchmark 对齐的接受前缀：被拒的 GCD 不能让它之后的序号整体前移。
public class AcceptedGcdPrefixTests
{
    [Fact]
    public void AllAcceptedGivesTheIdentityPrefix()
    {
        var result = AcceptedGcdPrefix.Build([1L, 2L, 3L], [1u, 2u, 3u]);

        // 口径同 AlignProcScript：prefix[k] = 第 k 个（1-based）记录 GCD 之前接受的数量，prefix[0] = 0。
        Assert.Equal([0, 0, 1, 2], result.Prefix);
        Assert.Equal(new HashSet<int> { 1, 2, 3 }, result.AcceptedIndices);
    }

    [Fact]
    public void ARejectedMiddleGcdDoesNotShiftLaterOrdinals()
    {
        // 记录 1,2,3,4；世界拒了第 2 发（id 2），接受 1,3,4。
        var result = AcceptedGcdPrefix.Build([1L, 2L, 3L, 4L], [1u, 3u, 4u]);

        // 第 3 发（1-based）之前世界只接受了 1 次（第 2 发被拒，不计入）——拒绝之后序号不前移。
        Assert.Equal([0, 0, 1, 1, 2], result.Prefix);
        Assert.Equal(new HashSet<int> { 1, 3, 4 }, result.AcceptedIndices);
    }

    [Fact]
    public void AMismatchedSequenceIsReportedNotSilentlyShifted()
    {
        // 接受的 id 在记录里找不到对位：必须报错，不能悄悄错位。
        Assert.Throws<InvalidOperationException>(() =>
            AcceptedGcdPrefix.Build([1L, 2L], [9u, 2u]));
    }
}
