using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Xunit;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 回合提交窗口的裁决只能有一个家：`ExecutionWindowGates.Allows`。
//
// 这一族的出发点是一次"两道门"的偏离：`CombatScheduler.Submit` 先用
// `Allows(intent, window, planStep)` 判一次，`CombatRoutineService.ValidateLive` 又用一道更窄的判据
// （`window.CanSubmitOgcd`，按宿主策略上限 2 算）再判一次。于是计划的第三插在同一次提交里
// 先被放行、再被拒——而拒绝走 `Fail(WindowUnavailable)` → `PlanCoordinator.MapAbort` → `LiveValidation`，
// 被记成步骤失败（oGCD 步默认 Retry，三次之后整段 plan Abort）。
//
// 也就是说"一个 GCD 步后跟三个 O 步就是这一拍占三插"这条作者侧声明会间歇地不成立，
// 放不放行取决于当时的动画锁（动画锁清零后 `WeavesThatFit` 才是 3）。
public sealed class CombatRoutineServiceWindowTests
{
    [Fact]
    public void TheHostAllowsNativeQueueReadinessOnlyForObjectTargetedGcds()
    {
        var queueChecks = new List<(uint ActionId, float RemainingMs, ulong TargetId)>();
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) =>
        {
            switch (method.Name)
            {
                case nameof(IMemApiAction.IsUnlocked):
                case nameof(IMemApiAction.IsLevelEnough):
                    return true;
                case nameof(IMemApiAction.GetCooldownMs):
                    return 430f;
                case nameof(IMemApiAction.CanQueueGcd):
                    queueChecks.Add(((uint)args![0]!, (float)args[1]!, (ulong)args[2]!));
                    return true;
                default:
                    return DispatchProxyStub.Default(method.ReturnType);
            }
        });
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA, action: actions);
        IActionExecutionHost host = fixture.Service;
        var ogcd = CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot);
        var gcd = ogcd with { Kind = ContractActionKind.Gcd, Lane = ActionLane.Gcd };
        var target = ResolvedActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot);
        const uint actionId = CombatRoutineServiceFixture.ActualActionId;

        Assert.Equal(ContractErrorCode.None, host.ValidateLive(gcd, actionId, target));
        Assert.Equal(ContractErrorCode.ActionUnavailable, host.ValidateLive(ogcd, actionId, target));
        Assert.Equal(ContractErrorCode.ActionUnavailable, host.ValidateLive(gcd, actionId, ResolvedActionTarget.ForLocation(default)));
        Assert.Equal((actionId, 430f, CombatRoutineServiceFixture.Slot), Assert.Single(queueChecks));
    }

    [Fact]
    public void TheHostDoesNotSecondGuessTheGateOnAPlanStepsThirdWeave()
    {
        var intent = CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot);

        // 真实形状：本周期已经确认两插、没有在途，物理上还剩第三插的余量，策略上限是 2。
        // 字段顺序与 `ExecutionWindow` 的主构造器一致，逐项注明，改契约时这里会编译不过。
        var window = new ExecutionWindow(
            GcdCycle: 0,
            GcdDurationMs: 2_500,
            GcdRemainingMs: 2_000,
            GcdQueueOpenMs: 0,
            AnimationLockRemainingMs: 0,
            EstimatedLatencyMs: 80,
            SafetyMarginMs: 100,
            WeaveLockBudgetMs: 600,
            WeavesThatFit: 3,
            AllowedWeaves: 2,
            ConfirmedWeaveCount: 2,
            SubmittedWeaveReservations: 0,
            SubmittedReservations: 0,
            RemainingWeaveCapacity: 0,
            CanSubmitGcd: true,
            OgcdQueueOpen: true,
            CanSubmitOgcd: false,
            SecondHalfOpen: false,
            ClosedForCycle: false);

        // 提交门：计划步骤按物理上限放行，常规决策按策略上限关着。
        Assert.True(ExecutionWindowGates.Allows(intent, window, planStep: true));
        Assert.False(ExecutionWindowGates.Allows(intent, window));

        // 宿主侧的 live 校验不许再判一次窗口：它已经由上面那个函数回答过了，
        // 再判一次就等于让同一个事实有两个互相矛盾的答案。
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        Assert.Equal(ContractErrorCode.None, ((IActionExecutionHost)fixture.Service).ValidateLive(intent, CombatRoutineServiceFixture.ActualActionId, ResolvedActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot)));
    }
}
