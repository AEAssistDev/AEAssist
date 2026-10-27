using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests.Oracle;

/// <summary>
/// 按方案逐步**回放**：把 oracle 返回的步骤真的跑一遍机制，并当场检查每一步的形状是否成立。
///
/// <para>
/// <b>它证明什么</b>：结构 + 合法性。每个动作步骤必须在该状态的
/// <see cref="IPlanningKernel.IsLegal"/> 下为真，然后用 <see cref="IPlanningKernel.Apply"/> 推进；
/// 每个推进步骤必须能由 <see cref="IPlanningKernel.AdvanceToNextEvent"/> 走到，
/// 且落点与步骤里记的那一刻**一致**。这三条一起挡住的是"方案里夹着一条内核自己判非法的步骤"
/// 这类错——它不能靠读代码看出来，只能靠回放。
/// </para>
/// <para>
/// <b>它不证明什么</b>：<b>最优性</b>。回放通过只说明"这条方案能走、且每一步都合法"，
/// 完全不说明"没有更好的方案"。最优性由 oracle 的剪枝读数（<see cref="PlanOracleStatistics"/>）
/// 单独负责，两者不能互相顶替：一个合法方案可以是极差的方案。
/// </para>
/// <para>
/// 回放只读机制、不写任何东西，也不做收益累计——收益的正确性由奖励算式的测试负责，
/// 混进来只会让"回放失败"这个信号变糊。
/// </para>
/// </summary>
internal static class PlanReplay
{
    /// <summary>
    /// 从 <paramref name="start"/> 起走完 <paramref name="steps"/>，返回末端状态。
    /// 任何一步不成立都会立刻断言失败，失败信息带步号与步骤形状（<see cref="PlanStep.ToString"/>），
    /// 免得只印一句"expected true"。
    /// </summary>
    internal static PlannerState Run(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        ReadOnlySpan<PlanStep> steps)
    {
        var state = start;
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];

            if (step.IsAdvance)
            {
                // 推进步骤不是动作：它不该被送进 IsLegal，只该问"下一个事件在哪"。
                Assert.True(
                    kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out var atMs),
                    $"step {index} ({step}) is an advance step but the kernel reported no next event at {state.NowMs} ms");
                Assert.Equal(step.AdvancedToMs, advanced.NowMs);
                Assert.True(atMs.DueAtMs <= step.AdvancedToMs);
                Assert.True(advanced.NowMs > state.NowMs);
                state = advanced;
                continue;
            }

            Assert.True(
                kernel.IsLegal(state, step.Action, out var reason),
                $"step {index} ({step}) is not legal at {state.NowMs} ms: {reason}");
            Assert.True(
                kernel.Apply(state, step.Action, out var next, out _),
                $"step {index} ({step}) could not be applied at {state.NowMs} ms");
            state = next;
        }

        return state;
    }
}
