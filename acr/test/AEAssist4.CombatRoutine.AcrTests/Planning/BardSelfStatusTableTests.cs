using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 自身状态表的槽位回收：<see cref="PlanCapacity.SelfStatuses"/> 是 16 格，**到期的那一格必须能再被挂上**。
///
/// <para>
/// 这里的状态 id 是合成的：被测的是"表满了会怎样"这条容量语义，不是任何一条具体增益的数值。
/// 断言只认"第 N 条还能不能挂上"——旧实现按 <c>SelfStatusCount++</c> 只增不减，
/// 累计挂过 16 条不同状态之后，即使前面全部到期，再挂任何一条都会失败，
/// 而调用方把它读成"这一发动作失败了"。
/// </para>
/// </summary>
public sealed class BardSelfStatusTableTests
{
    /// <summary>到期回收：连续挂 20 条互不相同的短状态，全部都必须成功。</summary>
    [Fact]
    public void ExpiredSlotsAreReusable()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        var lastStatusId = 0u;

        for (var index = 0; index < 20; index++)
        {
            // 间隔 3 秒、时长 1.5 秒：每一条都在下一条之前到期，槽位因此必然可回收。
            var at = 1_000 + index * 3_000;
            BardMechanics.AdvanceTo(ref state, at);

            lastStatusId = 3_100u + (uint)index;
            var status = new GeneratedFactAppliedStatus(
                StatusId: lastStatusId,
                DurationMs: 1_500,
                Stacks: 1,
                CanDispel: false,
                PotencyPerTick: 0f,
                TickIntervalMs: 3_000,
                ProcPermille: 0,
                Side: "self",
                StacksFromGauge: "none",
                RefreshOnly: false,
                Proc: "none",
                Condition: null);

            Assert.True(
                BardMechanics.TryApplyStatus(ref state, status, at, PlanTargetId.None, default),
                $"the self status table must recycle the slot that expired before status #{index}");
        }

        Assert.True(
            BardMechanics.IndexOfSelfStatus(in state, lastStatusId) >= 0,
            "the last applied status must still be in the table");

        // 表本身不许越界增长：回收的意义就是让计数停在容量以内。
        Assert.True(
            state.SelfStatusCount <= PlanCapacity.SelfStatuses,
            $"the self status table grew past its capacity: {state.SelfStatusCount}");
    }
}
