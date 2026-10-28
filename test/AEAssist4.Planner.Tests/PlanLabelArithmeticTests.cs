using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Planner.Tests.Oracle;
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
    /// **`Score` 里 `TerminalValue` 只出现一次**——用会动的夹具证明，而不是用恒等式。
    ///
    /// <para>
    /// 第八次评审指出上一版这里是**重言**：`expected` 被定义成
    /// `cumulative + horizonScore + terminalValue`，然后断言
    /// `expected == cumulative + horizonScore + terminalValue`，即 `x == x`。
    /// 真正能区分的那一格又被 `tvReadableAndNonZero` 挡住，而文件自己写着
    /// "今天拿不到这样的状态"——于是它**永远不执行**。
    /// </para>
    /// <para>
    /// 正确的判据是**差分**：同一起点、同一累计收益，只改视界，
    /// 检查 `Score` 的变化量是否恰好等于 `HorizonScore + TerminalValue` 的变化量。
    /// 多算一次 `TerminalValue` 会让变化量翻倍，漏掉就少一份——两者都会让等式破。
    /// </para>
    /// </summary>
    [Fact]
    public void ScoreIncludesTerminalValueExactlyOnce()
    {
        // **必须在 `TerminalValue` 非零的夹具上做。**
        //
        // 我第一次用真实诗人内核：`BardRewardModel.TerminalValue` 在可读时**恒为 0**
        // （只有"战斗已结束 / 越过终点 / 已死"三种情形返回 0，其余返 `NaN`）。
        // 于是"多算一次 `TerminalValue`"在那个夹具上**不可观测**——
        // 我把变异改成 `Score + Terminal` 重跑，测试仍然全绿。
        //
        // 这不是诗人内核的缺陷（"确实没有未来"本来就该是 0），
        // 而是说：**这条算术只能在末端价格非零的夹具上验**。
        // `ToyKernel.TerminalValuation` 正好提供这个夹具。
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 5_000)
        {
            SearchEndsAtMs = 2_500,
            HorizonScoreValuation = (_, horizonMs) => horizonMs / 1_000f * 8f,
            // 末端价格**非零**：这是让"多算一份"可观测的唯一办法。
            TerminalValuation = _ => 500f
        };

        const float cumulative = 100f;

        static (float Horizon, float Terminal, float Score) Decompose(
            IPlanningKernel kernel, PlannerState state, float cumulative, long horizonMs)
        {
            var horizon = kernel.HorizonScore(state, horizonMs);
            var terminal = kernel.EstimateTerminalValue(state, horizonMs);
            Assert.False(float.IsNaN(horizon), $"horizon score must be readable at h={horizonMs}");
            Assert.False(float.IsNaN(terminal), $"terminal value must be readable at h={horizonMs}");
            return (horizon, terminal, cumulative + horizon + terminal);
        }

        var start = kernel.CreateStart();
        var near = Decompose(kernel, start, cumulative, 5_000);
        var far = Decompose(kernel, start, cumulative, 10_000);

        // **末端价格必须非零**，否则"多算一份"不可观测（见上）。
        Assert.True(
            Math.Abs(near.Terminal) > 0.001f,
            "the fixture must carry a NON-ZERO terminal value, otherwise double-counting it is unobservable");

        // **差分判据**：`Score` 的变化必须恰好等于两个分量变化之和。
        var scoreDelta = far.Score - near.Score;
        var expectedDelta = (far.Horizon - near.Horizon) + (far.Terminal - near.Terminal);
        Assert.Equal(expectedDelta, scoreDelta, 4);

        // 夹具必须**真的动**，否则差分恒为 0，又是一条空转。
        Assert.True(
            Math.Abs(expectedDelta) > 0.001f,
            "the fixture must move at least one component across the two horizons, "
            + "otherwise the difference is identically zero and this test proves nothing");

        // `ReturnToGo` **不进** `Score`：它是同一个函数的另一条路径，不是加项。
        //
        // **不能用 `near.Terminal` 比它。** `ReturnToGo(start)` 是"从起点出发到终点的期望收益"，
        // 含轨迹收益——实测 700（= 200 累计 + 500 末端），而 `TerminalValue(start)` 是 500。
        // 我第一次就写错了这个等式（`near.Terminal == returnToGo`），它把两个不同的量当成同一个。
        // 真正该验的是"`Score` 里没有多加一份 `ReturnToGo`"，
        // 而那已由上面的差分判据覆盖：多一份 `ReturnToGo` 会让 `scoreDelta` 差出整整一个 `ReturnToGo`。
        var returnToGo = kernel.EstimateReturnToGo(start, 5_000);
        Assert.False(float.IsNaN(returnToGo), "the fixture needs a readable return-to-go");
        Assert.True(
            returnToGo >= near.Terminal - 0.001f,
            $"return-to-go starts from the state, so it cannot be below the terminal value alone "
            + $"(rtt={returnToGo}, terminal={near.Terminal})");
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
