using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 「最近一次裁决」寄存器相关测试。
//
// 这一层的存在理由只有一条：**日志门控会把这些裁决压掉**。`EmitSubmitFailure` 在门控不放行时
// 直接 return，而门控正是把重复事件压掉的那个东西——于是"同一个动作反复栽在同一个码上"这件事，
// 恰好在最需要它的时候从日志里消失。寄存器必须在门控**之前**写。
public sealed class DebugVerdictRegisterTests
{
    [Fact]
    public void TheRegisterIsWrittenEvenWhenTheLogGateSuppressesTheLine()
    {
        var harness = new HeadlessCombatHarness();
        var scheduler = new CombatScheduler();
        var host = new HarnessExecutionHost { ValidationError = ErrorCode.OutOfRange };
        var intent = new ActionIntent(new("action-1"), ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "test");

        for (var round = 0; round < 2; round++)
        {
            scheduler.RequestUtility(intent);
            // 两发只隔 100ms：同一个 (动作, 错误码) 落在 `LogChangeGate` 的 2 秒重发窗口里，第二条日志必被压掉。
            harness.NowMs += 100;
            harness.Execute(scheduler, host);
        }

        var failure = Assert.NotNull(scheduler.Verdicts.LastSubmitFailure);
        Assert.Equal(ErrorCode.OutOfRange, failure.Code);
        Assert.Equal("action-1", failure.ActionKey);
        // 日志只出得来一条，寄存器两条都记。
        Assert.Equal(2, scheduler.Verdicts.SubmitFailureCount);
    }

    [Fact]
    public void TheSequenceAdvancesOnEveryWrite()
    {
        var scheduler = new CombatScheduler();
        Assert.Equal(0, scheduler.Verdicts.Sequence);

        var harness = new HeadlessCombatHarness();
        var host = new HarnessExecutionHost { ValidationError = ErrorCode.OutOfRange };
        scheduler.RequestUtility(new ActionIntent(new("action-1"), ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "test"));
        harness.Execute(scheduler, host);

        Assert.True(scheduler.Verdicts.Sequence > 0);
    }

    [Fact]
    public void EveryRegisterIsEmptyOnAFreshScheduler()
    {
        var verdicts = new CombatScheduler().Verdicts;

        Assert.Equal(0, verdicts.Sequence);
        Assert.Null(verdicts.LastSubmitOk);
        Assert.Null(verdicts.LastSubmitFailure);
        Assert.Null(verdicts.LastPlanTransition);
        Assert.Null(verdicts.LastPlanWait);
        Assert.Null(verdicts.LastPlanWindowBlock);
        Assert.Null(verdicts.LastNoDecision);
        Assert.Null(verdicts.LastRequestRejected);
        Assert.Null(verdicts.LastFault);
        Assert.Equal(0, verdicts.SubmitOkCount);
        Assert.Equal(0, verdicts.SubmitFailureCount);
        Assert.Equal(0, verdicts.PlanAbortCount);
    }

    [Fact]
    public void AVerdictsSnapshotSaysWhetherDiagnosticsWereOnAtAll()
    {
        // verdicts 在门控关着时**永久为空**，而"空"必须能自解释成"门控关着"而不是"什么都没发生"。
        // 这个布尔来自调度器自己，不让投影层去猜。
        Assert.False(new CombatScheduler(false).Verdicts.DiagnosticsEnabled);
        Assert.True(new CombatScheduler().Verdicts.DiagnosticsEnabled);
    }
}
