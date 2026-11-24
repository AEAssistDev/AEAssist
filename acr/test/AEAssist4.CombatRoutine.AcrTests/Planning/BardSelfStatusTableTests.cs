using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 自身状态表的槽位回收：<see cref="PlanCapacity.SelfStatuses"/> 是 16 格，到期的那一格必须能再被挂上。
/// 状态 id 是合成的：被测的是「表满了会怎样」这条容量语义，不是任何一条具体增益的数值；
/// 计数只增不减时，累计挂过 16 条之后即使前面全部到期也挂不上，调用方会把它读成动作失败。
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

        // 计数不许越界增长：回收的意义就是让它停在容量以内。
        Assert.True(
            state.SelfStatusCount <= PlanCapacity.SelfStatuses,
            $"the self status table grew past its capacity: {state.SelfStatusCount}");
    }
}
