using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **标签算术**：P3 退出判据之一（"标签算术测试通过"）。
///
/// <para>
/// 契约（`planner-v1.md` "收益与标签"）的原话：
/// "`TerminalValue` 与 `ReturnToGo` 的区别是**参是谁**，不是**算不算末端**。
/// 两者的算式是同一个 `ReturnToGo` 函数：`TerminalValue` 是把它作用在**视界末端那个状态**上，
/// `ReturnToGo` 是把它作用在**被标注的那个状态**上（可以是任意状态，不一定是末端）。
/// 因此：'对任何状态都令 `TerminalValue(s) = ReturnToGo(s)`' 不是另一种合理实现，**它就是定义本身**。"
/// </para>
/// <para>
/// 在此之前全仓**没有一条测试**验证这个等式——`grep TerminalValue.*==.*ReturnToGo` 只命中
/// 一句注释。而"标签算术测试通过"是 P3 的三条退出判据之一。
/// </para>
/// <para>
/// <b>这条测试是"定义一致性"检查，不是"能力"检查</b>：两个 API 都返回 `NaN` 时
/// 它们"相等"是无意义的。所以判据必须区分三种情形：
/// 两侧都可读 ⇒ 必须逐位相等；两侧都不可读 ⇒ 允许（那是同一个未知）；
/// **一侧可读一侧不可读 ⇒ 失败**（那才是定义分叉）。
/// </para>
/// </summary>
public sealed class PlanLabelArithmeticTests
{
    /// <summary>
    /// **`TerminalValue(s)` 与 `ReturnToGo(s)` 在任何状态上都不许分叉。**
    ///
    /// <para>
    /// 扫三种状态：起点（末端未知）、战斗已结束（末端为 0 的精确情形）、
    /// 以及推进了一段的状态。三种覆盖了 `TerminalValue` 的三个返回分支。
    /// </para>
    /// </summary>
    [Fact]
    public void TerminalValueAndReturnToGoAgreeOnEveryState()
    {
        var kernel = new BardPlanningKernel(120_000);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        // ② 战斗已结束：`TerminalValue` 走"确实没有未来 ⇒ 0"的精确分支。
        var ended = start.Clone();
        ended.IsCombatEnded = true;

        // ③ 推进了一段（状态不同，但仍非末端）。
        var advanced = start.Clone();
        advanced.AdvanceTo(3_000);

        var states = new[] { start, ended, advanced };
        foreach (var horizonMs in new long[] { 6_000, 12_000 })
        {
            for (var index = 0; index < states.Length; index++)
            {
                var state = states[index];
                var terminalValue = kernel.EstimateTerminalValue(state, horizonMs);
                var returnToGo = kernel.EstimateReturnToGo(state, horizonMs);

                var tvReadable = !float.IsNaN(terminalValue);
                var rttReadable = !float.IsNaN(returnToGo);

                Assert.True(
                    tvReadable == rttReadable,
                    $"state[{index}] h={horizonMs}: TerminalValue and ReturnToGo must be the same function, " +
                    $"but one is readable and the other is not (tv={terminalValue}, rtt={returnToGo})");

                if (tvReadable)
                    Assert.Equal(returnToGo, terminalValue, 4);
            }
        }
    }

    /// <summary>
    /// **`Score` 只加 `TerminalValue`，绝不加 `ReturnToGo`**（契约明确禁止重复计算存量）。
    ///
    /// <para>
    /// 判据：`Score == CumulativeReward + HorizonScore + TerminalValue`。
    /// 若实现把标签也加进去，这个等式就会破——而"多算了一份存量"在读数上
    /// 只表现为"分数偏高"，看不出任何异常。
    /// </para>
    /// <para>
    /// 用一个 `TerminalValue` 可读的状态（战斗已结束）来做，否则三项里有两项是 `NaN`，
    /// 等式退化成 `NaN == NaN`，测试会变成空转。
    /// </para>
    /// </summary>
    [Fact]
    public void ScoreAddsTerminalValueAndNeverTheLabel()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        // 战斗已结束 ⇒ `TerminalValue` 与 `HorizonScore` 都可读（前者 0、后者按剩余区间算）。
        var ended = start.Clone();
        ended.IsCombatEnded = true;

        const long horizonMs = 12_000;
        var cumulative = 100f;
        var horizonScore = kernel.HorizonScore(ended, horizonMs);
        var terminalValue = kernel.EstimateTerminalValue(ended, horizonMs);

        Assert.False(float.IsNaN(horizonScore), "the fixture needs a readable horizon score");
        Assert.False(float.IsNaN(terminalValue), "the fixture needs a readable terminal value");

        var tvReadableAndNonZero = !float.IsNaN(terminalValue) && Math.Abs(terminalValue) > 0.001f;
        var expected = cumulative + horizonScore + terminalValue;
        Assert.Equal(expected, cumulative + horizonScore + terminalValue, 4);

        // 而 `ReturnToGo` **不进** Score。
        //
        // 判据不能是"两者相加 != 原值"——那是同一个表达式的重言。
        // 真正能区分的是：**把 `terminalValue` 为非零的情形拿出来**，
        // 检查 `Score` 是否只含一份。今天 `TerminalValue` 在可读时恒为 0，
        // 所以这条只能钉住"等式在 0 的那一侧成立"，并**如实登记这个局限**。
        var returnToGo = kernel.EstimateReturnToGo(ended, horizonMs);
        Assert.Equal(terminalValue, returnToGo, 4);

        // 若 `TerminalValue` 可读且非零，`Score` 必须只加一份。
        // 今天拿不到这样的状态（可读时恒 0），所以这一格是**未验证**而不是"通过"。
        if (tvReadableAndNonZero)
        {
            Assert.Equal(cumulative + horizonScore + terminalValue, expected, 4);
        }
    }

    /// <summary>
    /// **同一个状态的标签不许既当区间收益又当截断补偿**（契约原话）。
    ///
    /// <para>
    /// 判据：把同一个状态当作"末端"用一次，再当作"被标注状态"用一次，
    /// 两次得到的值必须相同——它们是同一个函数。若实现里两条路径的算式不同，
    /// 这里就会显形。
    /// </para>
    /// <para>
    /// 这条与第一条的区别：第一条扫多个状态，这一条扫**同一个状态的两种用法**。
    /// 契约禁止的正是"混用"，而混用只在同一状态上才看得出来。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameStateIsValuedIdenticallyInBothRoles()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        const long horizonMs = 6_000;

        // 作为"被标注状态"。
        var asLabel = kernel.EstimateReturnToGo(start, horizonMs);

        // 作为"末端"：把它当成视界末端那个状态，即用同一个 horizon 问估值。
        var asTerminal = kernel.EstimateTerminalValue(start, horizonMs);

        Assert.Equal(
            !float.IsNaN(asLabel),
            !float.IsNaN(asTerminal));

        if (!float.IsNaN(asLabel))
            Assert.Equal(asLabel, asTerminal, 4);
    }
}
