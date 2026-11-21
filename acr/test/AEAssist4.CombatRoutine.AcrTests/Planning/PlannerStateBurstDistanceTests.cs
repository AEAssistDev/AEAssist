using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 「距下一个爆发窗还有多久」这一格的三条口径：投影怎么算、什么时候不可知、它进不进相等判定与便宜键。
///
/// <para>
/// 这条读数是给研究侧用的（`PriorityBucket` 的窗距离档），所以它的**默认值**必须是"在窗里"：
/// 教师、离线标签、内核测试都不投影时间轴，它们读到的状态要与加这个字段之前逐位一致。
/// 而一旦投影层报了"知道"，它就必须真的参与状态比较——否则"窗前 2 秒"与"窗前 1 秒"
/// 会被折成同一个节点，桶也分不出来。
/// </para>
/// </summary>
public sealed class PlannerStateBurstDistanceTests
{
    [Fact]
    public void TheUnprojectedDefaultKeepsTheDistanceNeutral()
    {
        var state = default(PlannerState);

        // 没投影过的状态是"不知道"（`BurstWindowKnown=false`），距离因此不可采信；默认 0 只是让
        // 忘记查 `BurstWindowKnown` 的读者偏向"在窗里"（与投影层的 `?? true` 同一极性），
        // 而不是偏向"离窗很远"。struct 的 `InBurstWindow` 自身默认是 false——极性由投影层给。
        Assert.False(state.BurstWindowKnown);
        Assert.Equal(0L, state.NextBurstInMs);
        Assert.False(state.InBurstWindow);
    }

    [Fact]
    public void TheDistanceJoinsEqualityOnlyWhenTheWindowIsKnown()
    {
        var left = default(PlannerState);
        var right = left.Clone();
        right.NextBurstInMs = 2_400;

        // 不知道窗口时它不可采信：两项都不该把它当成"不同的状态"。
        Assert.True(left.ValueEquals(right));
        Assert.Equal(left.ComputeCheapKey(), right.ComputeCheapKey());

        // 一旦知道，它就是状态的一部分：相等判定与便宜键必须同时变。
        left.BurstWindowKnown = true;
        left.InBurstWindow = false;
        right.BurstWindowKnown = true;
        right.InBurstWindow = false;
        Assert.False(left.ValueEquals(right));
        Assert.NotEqual(left.ComputeCheapKey(), right.ComputeCheapKey());
    }

    [Fact]
    public void TheScanWaitsForTheNextAllowedStartAndIgnoresForbiddenWindows()
    {
        TimelineBurstWindow[] windows =
        [
            new(0, 20_000, TimelineBurstMode.Allowed),
            new(20_000, 24_000, TimelineBurstMode.Forbidden),
            new(30_000, 50_000, TimelineBurstMode.Allowed),
        ];

        // 窗内不归这一支（窗内是 0，由投影层按 `BurstAllowanceAt` 判），所以已开的窗不算"等待目标"。
        Assert.Equal(10_000L, BardStateProjector.NextAllowedBurstStartInMs(windows, 20_000));
        // 19 999 仍在第一个允许窗内：等待目标跳过它，落在这之后的 30 000，距离 10 001。
        Assert.Equal(10_001L, BardStateProjector.NextAllowedBurstStartInMs(windows, 19_999));
        // `Forbidden` 不是爆发窗起点：24 000 那一刻等的仍是 30 000。
        Assert.Equal(6_000L, BardStateProjector.NextAllowedBurstStartInMs(windows, 24_000));
        // 最后一个允许窗开过之后就没有可等的了。
        Assert.Equal(-1L, BardStateProjector.NextAllowedBurstStartInMs(windows, 30_000));
        Assert.Equal(-1L, BardStateProjector.NextAllowedBurstStartInMs(windows, 60_000));
        // 空表（时间轴没声明）同样 -1：不可知与"再没有未来窗"共用同一个哨兵。
        Assert.Equal(-1L, BardStateProjector.NextAllowedBurstStartInMs([], 0));
    }
}
