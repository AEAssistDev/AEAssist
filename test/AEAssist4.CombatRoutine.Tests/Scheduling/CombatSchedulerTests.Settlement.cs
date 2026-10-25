using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine.Tests;

// CombatSchedulerTests 的后半（S16 拆的，**纯移动**）：结算与终态、计划中断、Update 诊断、
// 步骤重试与预算、同帧再决策。拆的是**文件**不是类型——本文件与 CombatSchedulerTests.cs
// 合起来仍是一个 partial 类型，所以私有辅助（ConfirmTwoWeaves 等）跨文件照旧互见，
// **不要**为了编过把成员改成 internal。
public sealed partial class CombatSchedulerTests
{
    [Fact]
    public void RejectionTimeoutAndConflictingEvidenceReachOneTerminalState()
    {
        var rejected = PlanWithAttempt();
        WithFrame(frame => rejected.Scheduler.ExecuteFrame(frame, State(101), rejected.Host, rejected.Rotation, true, false), [new(CombatEventKind.ActionEffect, 7, 10, 101, 1, 1, 7, ErrorCode.RequestNotAccepted)], 101);
        Assert.Equal(PlanAbortReason.AttemptRejected, rejected.Scheduler.PlanAbortReason);

        var timedOut = PlanWithAttempt();
        var success = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1);
        WithFrame(frame => timedOut.Scheduler.ExecuteFrame(frame, State(110), timedOut.Host, timedOut.Rotation, true, false), [success, success with { SourceOrdinal = 2, ErrorCode = ErrorCode.RequestNotAccepted }], 110);
        Assert.Equal(ActionAttemptState.Submitted, timedOut.Scheduler.Attempts[0].State);
        WithFrame(frame => timedOut.Scheduler.ExecuteFrame(frame, State(3100), timedOut.Host, timedOut.Rotation, true, false), nowMs: 3100);
        Assert.Equal(ActionAttemptState.TimedOut, timedOut.Scheduler.Attempts[0].State);
        Assert.Equal(PlanAbortReason.AttemptTimedOut, timedOut.Scheduler.PlanAbortReason);
        Assert.Single(timedOut.Scheduler.Diagnostics, x => x.StartsWith("TimedOut:", StringComparison.Ordinal));
    }

    [Fact]
    public void DynamicPlanCallbackFaultExplicitAbortAndRequestFailureAbort()
    {
        var faulted = new CombatScheduler();
        RegisterPlan(faulted, "plan", "step");
        faulted.RequestPlan(new("plan", "test"));
        WithFrame(frame => faulted.ExecuteFrame(frame, State(100), new Host(), new PlanRotation([], true), true, false));
        Assert.Equal(PlanAbortReason.CallbackFault, faulted.PlanAbortReason);

        var explicitAbort = new CombatScheduler();
        RegisterPlan(explicitAbort, "plan", "step");
        explicitAbort.RequestPlan(new("plan", "test"));
        WithFrame(frame => explicitAbort.ExecuteFrame(frame, State(100), new Host(), new PlanRotation([PlanStepResult.Abort(PlanAbortReason.TargetResolution)]), true, false));
        Assert.Equal(PlanAbortReason.TargetResolution, explicitAbort.PlanAbortReason);

        var rejected = new CombatScheduler();
        RegisterPlan(rejected, "plan", "step");
        rejected.RequestPlan(new("plan", "test"));
        var rotation = new PlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Execute(Intent(10))]);
        var host = new Host { Accept = false };
        WithFrame(frame => rejected.ExecuteFrame(frame, State(100), host, rotation, true, false));
        WithFrame(frame => rejected.ExecuteFrame(frame, State(101), host, rotation, true, false), nowMs: 101);
        Assert.Equal(1, host.Requests);
        Assert.Equal(PlanAbortReason.RequestRejected, rejected.PlanAbortReason);
    }

    [Fact]
    public void PlanWaitBusyIdentityAndInterruptionAreDeterministic()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        var rotation = new CapturingPlanRotation([PlanStepResult.Wait, PlanStepResult.Complete]);
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "first")));
        Assert.Equal(PlanRequestResult.Busy, scheduler.RequestPlan(new("plan", "second")));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Empty(scheduler.Attempts);
        var activation = scheduler.ActivePlanSnapshot!.Value.ActivationId;
        scheduler.InterruptPlan(101);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(102), new Host(), rotation, true, false), nowMs: 102);
        Assert.Equal(activation, rotation.Invocations[1].ActivationId);
        Assert.Equal(PlanPreviousOutcome.Interrupted, rotation.Invocations[1].PreviousOutcome);
        Assert.Equal(PlanState.Completed, scheduler.PlanState);

        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "next")));
        Assert.NotEqual(activation, scheduler.ActivePlanSnapshot!.Value.ActivationId);
    }

    // 打断必须真的把当前步放回可求值状态（spec 的 plans:44："preemption SHALL re-evaluate the current step
    // against a fresh frame before further submission"）。这里刻意用**已绑定 attempt** 的步骤做载体：
    // 只有 `_bound` 被清掉，这一步下一帧才会重新 eligible。断言落在"下一帧回调真的又被调了一次"，
    // 而不是"等到某个超时之后字段变了"——等超时的话，坏代码也照样绿。
    [Fact]
    public void InterruptingAPlanLetsTheCurrentStepBeReevaluated()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        var rotation = new CapturingPlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Wait]);
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));

        // 帧 1：本步被求值一次并绑上 attempt——此后它就该等到这次 attempt 结算为止。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false), nowMs: 100);
        Assert.Single(rotation.Invocations);
        Assert.Single(scheduler.Attempts);

        scheduler.InterruptPlan(101);

        // 帧 2（t=110）：距离帧 1 只有 10ms，远早于 3000ms 的 attempt 超时，也远早于 1000ms 的步骤预算。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), new Host(), rotation, true, false), nowMs: 110);

        // 重新求值 = 回调又被调了一次（第二次拿到的 previousOutcome 必须是 Interrupted）。
        Assert.Equal(2, rotation.Invocations.Count);
        Assert.Equal(PlanPreviousOutcome.Interrupted, rotation.Invocations[1].PreviousOutcome);
        Assert.Equal("step", rotation.Invocations[1].StepKey);
        // 而且没有把这次打断算成"这一步超时了"：plan 仍然活着，卡住的形态根本没出现。
        Assert.Equal(PlanState.Active, scheduler.PlanState);
    }

    // 打断必须在诊断里看得见。以前探测器的比较集只有 State/AbortReason/CancellationReason/ActivationId，
    // 而 Interrupt 一个都不改——于是"按了应急热键、起手就不动了"这件事在面板与日志里都不存在。
    // 判据分两层：ActivePlan 的**进展**序号确实变了（探测器唯一读得起的形状），
    // 以及探测器真的把这次迁移写进了诊断环形缓冲（面板与日志共用同一个判据）。
    [Fact]
    public void InterruptIsVisibleInThePlanTransitionLog()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        var rotation = new CapturingPlanRotation([PlanStepResult.Wait]);
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false), nowMs: 100);

        var before = scheduler.ActivePlanProgressSequence;
        scheduler.InterruptPlan(101);
        var interrupted = scheduler.ActivePlanProgressSequence;
        // 打断本身必须推进进展序号——它就是探测器唯一能比的标量，不推进就等于不可见。
        Assert.True(interrupted > before, $"progress sequence did not advance: {before} -> {interrupted}");

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), new Host(), rotation, true, false), nowMs: 110);
        // 别的迁移也会落进这个环形缓冲，所以只认这一条：序号必须是被打断之后的那一个。
        // 用 `progress=N `（带尾随空格）而不是 Contains 裸数字：`progress=3` 与 `progress=30` 在裸 Contains 下分不开，
        // 而这一行后面还有 `last=` 字段，所以 EndsWith 也不再成立——边界靠那个空格守住。
        Assert.Contains(scheduler.Diagnostics, x => x.Contains($"progress={interrupted} ", StringComparison.Ordinal));
        // 顺带钉住这次迁移的种类：打断必须自称 Interrupted，别被后一帧的 `Waited` 顶掉。
        Assert.Contains(scheduler.Diagnostics, x => x.Contains("last=Interrupted", StringComparison.Ordinal));
    }

    // 报出频率的网：连续 N 个 Wait 帧只许发一行。
    //
    // 等待型步骤**每帧**都会产生一条 `Waited` 迁移（参考 ACR 在动作不可用时就是每帧返回 Wait），
    // 所以探测器比的那个标量不能把 `Waited` 算进去——否则 `ACR plan:` 的频率就等于帧率：
    // 一条 Info 加一条诊断环形缓冲，128 条的缓冲几秒内被冲干净，面板上别的行全被挤掉。
    // 比 `ProgressSequence`（非 `Waited` 才 +1）则只在真有进展时报。
    // 实测：改之前 30 帧 30 行，改之后 30 帧 1 行。
    [Fact]
    public void ConsecutiveWaitFramesEmitASinglePlanLine()
    {
        const int frames = 30;
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit).WithSteps([new("step")]).WithCallback((_, _) => PlanStepResult.Wait)]);
        var rotation = new WaitOnlyRotation();
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));

        var nowMs = 100L;
        for (var index = 0; index < frames; index++)
        {
            var at = nowMs;
            WithFrame(frame => scheduler.ExecuteFrame(frame, State(at), new Host(), rotation, true, false), nowMs: at);
            nowMs += 16;
        }

        // 回调每帧都被调（步骤确实在重评），但报出的行只有激活那一行。
        Assert.Equal(frames, rotation.PlanCalls);
        Assert.Single(scheduler.Diagnostics);
        Assert.Equal(1, scheduler.Diagnostics.Count(x => x.StartsWith("ACR plan:", StringComparison.Ordinal)));
        // 行里点名"是哪一次迁移让 progress 走到这里的"：30 个 Wait 帧一次都不许改这个值。
        // 没有它，`progress=27` 只能说明"发生过 27 次进展"，答不出是重试、跳过还是被 forced 请求反复打断——
        // 2026-10-17 真机上起手卡在某一步时，日志里就是这样一个无法归因的数字。
        Assert.Contains("last=Activated", scheduler.Diagnostics[0], StringComparison.Ordinal);
    }

    // 进展序号只在真进展时走：一个"执行 → 完成"的步骤必须照常报出（别为了降噪把真实迁移也吞掉）。
    [Fact]
    public void PlanCompletionStillEmitsATransitionLine()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
        var rotation = new CapturingPlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Complete]);
        var host = new Host();

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), nowMs: 100);
        // 帧 2：服务器确认首步 → 步骤完成、plan 随之 Completed。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), host, rotation, true, false), [new(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1)], 110);

        Assert.Equal(PlanState.Completed, scheduler.PlanState);
        Assert.Contains(scheduler.Diagnostics, x => x.Contains("state=Completed", StringComparison.Ordinal));
    }

    // 打断一个"已经关掉本 GCD 周期"的步骤：关闸必须活到它自己的释放条件（周期翻页），
    // 而被打断的那一步在关闸期间**不得**再提交任何东西。
    //
    // 这条钉的是 `PlanCoordinator.IsCycleClosed` 的 `_activePlan is { State: PlanState.Active }` 那个模式：
    // 打断把步骤放回可求值状态（Task 1.6）之后，plan 仍然活着、仍然持有同一次激活，所以关闸照旧生效。
    // 若哪天改成"打断即交出激活"，关闸会当场失效，这一步会在同一周期里立刻补一发。
    [Fact]
    public void InterruptingAStepStillHonoursTheClosedCycleUntilItReleases()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new CapturingPlanRotation([
            PlanStepResult.Execute(Intent(10) with { HoldGcdCycle = true }),
            PlanStepResult.Wait,
            PlanStepResult.Execute(Intent(11))
        ]);
        RegisterPlan(scheduler, "plan", "step");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));

        // 帧 1：本步要求先关掉本 GCD 周期——本帧不出动作，关闸生效。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 2_000, duration: 2_500), host, rotation, true, false), nowMs: 200);
        Assert.Empty(scheduler.Attempts);
        Assert.True(scheduler.LastWindow.ClosedForCycle);

        scheduler.InterruptPlan(201);

        // 帧 2：同周期。本步确实被重新求值了（回调又被调了一次），但关闸把它的意图挡了回来。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(300, gcd: 1_900, duration: 2_500), host, rotation, true, false), nowMs: 300);
        Assert.Equal(2, rotation.Invocations.Count);
        Assert.True(scheduler.LastWindow.ClosedForCycle);
        Assert.Empty(scheduler.Attempts);

        // 帧 3：GCD 周期翻页，关闸按自己的条件释放——打断没有把它变成"永远关着"。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(400, gcd: 2_400, duration: 2_500, cycle: 2), host, rotation, true, false), nowMs: 400);
        Assert.False(scheduler.LastWindow.ClosedForCycle);
        var attempt = Assert.Single(scheduler.Attempts);
        Assert.Equal(11u, attempt.ActualId);
    }

    // 打断一个 **GCD 步骤**：它被重新求值之后仍然要按"等 GCD 进排队窗口"计费，不能在等窗口时烧光步骤预算。
    //
    // 钉的是 `Interrupt` 必须把 `_lastIntentKind` / `_lastIntentLane` 按重置前的值装回去
    // （`ResetStepBudget` 会把它们清成 null）。清空了 `StepLane` 就是 null，`PlanCoordinator.CanStepAct` 的
    // `StepLane != ActionLane.Gcd` 分支就会放行 → 预算在"等排队窗口"的帧里照常累加 → 1 秒后
    // `Fail(PlanStepTimedOut)` 中止 plan。而 spec 的 plans:55 说窗口关闭属于等待、不 Abort。
    [Fact]
    public void InterruptingAGcdStepDoesNotBurnItsBudgetWhileWaiting()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
        // GCD lane + SecondHalf：前半段提交门不放行，所以"等窗口"这段正是预算该被豁免的那段。
        var step = PlanStepResult.Execute(Intent(30, ActionLane.Gcd) with { Weave = WeaveTiming.SecondHalf });
        var rotation = new CapturingPlanRotation([step, step, step]);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_000), new Host(), rotation, true, false), nowMs: 100);
        Assert.Empty(scheduler.Attempts);
        scheduler.InterruptPlan(101);

        // t=1800：距首帧 1700ms，远超 1000ms 的步骤预算。这一步一直动不了（GCD 还剩 2 秒、没进排队窗口），
        // 所以预算一秒都不该走——plan 必须还活着。
        // （实测把 `Interrupt` 里那对 intent 读数的装回去删掉，这里就变成 Aborted/StepTimedOut。）
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(1_800, gcd: 2_000), new Host(), rotation, true, false), nowMs: 1_800);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Equal(PlanAbortReason.None, scheduler.PlanAbortReason);
    }

    // 声明了倒计时偏移的步骤必须在倒计时到点之前「只等待、不烧步骤预算」。
    //
    // 这是参考诗人 opener 的真实形状：opener 由倒计时自动激活（**倒计时一开始就激活**，不是最后一刻），
    // 而第一步 `01.windbite` 声明 `CountdownOffsetMs: 1_500`，意思是"还剩 1.5 秒时才打"。
    // 中间那十几秒既不是"等不到机会"，也不是"动作不可用"——它就是时机没到。
    //
    // 以前 `CheckBoundaries` 只看物理条件（`CanStepAct`），于是这十几秒照常烧那 1 秒的步骤预算，
    // 到点时 plan 早就 `StepTimedOut` 中止了，真机上表现为"倒计时结束了，一个技能都没放出去"。
    // 修法是把状态机自己的"轮到我了吗"（`IsEligible`）叠加进 `canAct`。
    [Fact]
    public void ACountdownOffsetStepWaitsForItsMomentWithoutBurningTheBudget()
    {
        var scheduler = new CombatScheduler();
        // 整段 45 秒截止时间，与参考诗人 opener 一致：等待倒计时不该撞上 plan 自己的 deadline。
        scheduler.RegisterPlans([PlanDefinition.Create("opener", PlanKind.Opener, PlanActivationPolicy.Countdown, 45_000)
            .WithSteps([new("01.windbite", CountdownOffsetMs: 1_500)])
            .WithCallback((_, _) => PlanStepResult.Execute(Intent(10)))]);
        var rotation = new CapturingPlanRotation([PlanStepResult.Execute(Intent(10))]);
        var host = new Host();

        // 倒计时还有 13 秒：opener 当帧由 Countdown policy 自动激活，但这一步远没到点。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 13_000, nowMs: 100);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Empty(scheduler.Attempts);
        // 步骤回调根本不该被调：`Advance` 的 `IsEligible` 闸门在编排层就把它挡住了。
        Assert.Empty(rotation.Invocations);

        // 13 秒是 1 秒步骤预算的十三倍。等待期间预算一秒都不许走，plan 必须还活着、也没有重试。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(13_100), host, rotation, true, false), countdownMs: 13_000, nowMs: 13_100);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Equal(PlanAbortReason.None, scheduler.PlanAbortReason);
        Assert.Equal(0, scheduler.ActivePlanSnapshot!.Value.RetryCount);
        Assert.Empty(scheduler.Attempts);

        // 倒计时进到偏移以内（1400 ≤ 1500）：这一步才出手，动作真的交出去。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(13_200), host, rotation, true, false), countdownMs: 1_400, nowMs: 13_200);
        Assert.Single(scheduler.Attempts);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
    }

    // 取消倒计时**不许**让 opener 开打。
    //
    // 2026-10-18 真机：玩家在 6.6 秒取消 `/countdown`，Demo 的 `01.windbite` 立刻提交
    // （`ACR submit ok: action=windbite source=plan.01.windbite`，此时 `countdown=` 已经变成 `-`）。
    // 根因是 `IsEligible` 把"倒计时事实消失"一律当成归零，而取消与归零只能靠**消失前最后读到的值**
    // 区分。顺带钉住第二件事：取消之后重新 `/countdown`，这个 opener 必须还能再激活
    // （去重记录是按 scope 记的，不撤就永远失效）。
    [Fact]
    public void ACancelledCountdownNeverFiresTheOpenerAndLetsItReactivate()
    {
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("opener", PlanKind.Opener, PlanActivationPolicy.Countdown, 45_000)
            .WithSteps([new("01.windbite", CountdownOffsetMs: 1_500)])
            .WithCallback((_, _) => PlanStepResult.Execute(Intent(10)))]);
        var rotation = new CapturingPlanRotation([PlanStepResult.Execute(Intent(10))]);
        var host = new Host();

        // 倒计时还有 6.5 秒：plan 已激活，离偏移还远。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 6_500, nowMs: 100);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Empty(scheduler.Attempts);

        // 取消：倒计时事实消失，而消失前最后读到的是 6.5 秒——这不是归零。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, false), countdownMs: null, nowMs: 200);
        Assert.Equal(PlanState.Cancelled, scheduler.PlanState);
        Assert.Equal(PlanCancellationReason.CountdownCancelled, scheduler.ActivePlanSnapshot!.Value.CancellationReason);
        Assert.Empty(scheduler.Attempts);

        // 重新 `/countdown`：去重已撤，opener 必须能再激活，并在进偏移之后真的出手。
        // 帧间隔保持 ≤ 500ms：步骤预算按"能动的帧"累计，跨一个 3 秒的大步会当场 StepTimedOut
        // ——那测的是测试自己的走秒方式，不是被取消的那条行为。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(300), host, rotation, true, false), countdownMs: 3_000, nowMs: 300);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(800), host, rotation, true, false), countdownMs: 2_500, nowMs: 800);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_300), host, rotation, true, false), countdownMs: 2_000, nowMs: 1_300);
        Assert.Empty(scheduler.Attempts);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_800), host, rotation, true, false), countdownMs: 1_500, nowMs: 1_800);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void PlanRetryIsBoundedAndUsesFreshCallbackEvaluation()
    {
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit).WithSteps([new("step", MaxRetries: 1, FailurePolicy: PlanFailurePolicy.Retry)]).WithCallback((_, _) => PlanStepResult.Wait)]);
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new CapturingPlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Execute(Intent(11))]);
        var host = new Host { Accept = false };
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
        Assert.Equal(1, scheduler.ActivePlanSnapshot!.Value.RetryCount);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), host, rotation, true, false), nowMs: 101);
        Assert.Equal(PlanState.Aborted, scheduler.PlanState);
        Assert.Equal(2, rotation.Invocations.Count);
        Assert.Equal(PlanPreviousOutcome.Retrying, rotation.Invocations[1].PreviousOutcome);
        Assert.Empty(scheduler.Attempts);
    }

    [Theory]
    [InlineData(PlanFailurePolicy.Skip, PlanState.Completed)]
    [InlineData(PlanFailurePolicy.Abort, PlanState.Aborted)]
    public void PlanFailurePolicySkipsOrAborts(PlanFailurePolicy policy, PlanState expected)
    {
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit).WithSteps([new("step", FailurePolicy: policy)]).WithCallback((_, _) => PlanStepResult.Wait)]);
        scheduler.RequestPlan(new("plan", "test"));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host { Accept = false }, new PlanRotation([PlanStepResult.Execute(Intent(10))]), true, false));
        Assert.Equal(expected, scheduler.PlanState);
    }

    [Fact]
    public void PlanDeadlineTimeoutPauseAndCancellationBoundariesAreExact()
    {
        var deadline = new CombatScheduler();
        deadline.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit, 10).WithSteps([new("step")]).WithCallback((_, _) => PlanStepResult.Wait)]);
        deadline.RequestPlan(new("plan", "test"));
        WithFrame(frame => deadline.ExecuteFrame(frame, State(100), new Host(), new PlanRotation([PlanStepResult.Wait]), true, false));
        WithFrame(frame => deadline.ExecuteFrame(frame, State(109), new Host(), new PlanRotation([PlanStepResult.Wait]), true, false), nowMs: 109);
        Assert.Equal(PlanState.Active, deadline.PlanState);
        deadline.SetPaused(true, 109);
        WithFrame(frame => deadline.ExecuteFrame(frame, State(200), new Host(), null, true, true), nowMs: 200);
        deadline.SetPaused(false, 200);
        WithFrame(frame => deadline.ExecuteFrame(frame, State(200), new Host(), new PlanRotation([PlanStepResult.Wait]), true, false), nowMs: 200);
        Assert.Equal(PlanState.Active, deadline.PlanState);
        WithFrame(frame => deadline.ExecuteFrame(frame, State(201), new Host(), null, true, false), nowMs: 201);
        Assert.Equal(PlanAbortReason.DeadlineExpired, deadline.PlanAbortReason);

        foreach (var reason in Enum.GetValues<PlanCancellationReason>().Where(x => x != PlanCancellationReason.None))
        {
            var scheduler = new CombatScheduler();
            RegisterPlan(scheduler, "plan", "step");
            scheduler.RequestPlan(new("plan", "test"));
            scheduler.CancelPlan(reason, 100);
            Assert.Equal(reason, scheduler.ActivePlanSnapshot!.Value.CancellationReason);
            Assert.Equal(PlanState.Cancelled, scheduler.PlanState);
        }
    }

    [Fact]
    public void UpdateFailureIsDiagnosedAndDoesNotEscape()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ThrowingUpdateRotation();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), new Host(), rotation, true, false), nowMs: 101);
        Assert.Equal(2, rotation.UpdateCalls);
        Assert.Equal(2, scheduler.Diagnostics.Count(x => x.StartsWith("LifecycleError:Update:", StringComparison.Ordinal)));
    }

    [Fact]
    public void FireAndForgetConfirmsImmediatelyWithoutServerEvidence()
    {
        var scheduler = new CombatScheduler();
        var intent = Intent(10) with { ConfirmPolicy = ConfirmPolicy.FireAndForget };
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), new TestRotation(intent), true, false));
        // 提交成功当帧即 Confirmed，无需 CombatEvent；无 3 秒超时风险。
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
    }

    [Fact]
    public void FireAndForgetPlanStepAdvancesSameFrame()
    {
        var scheduler = new CombatScheduler();
        // 单步 plan：FireAndForget 提交成功当帧确认 → 无需等服务器，同帧步进完成。
        RegisterPlan(scheduler, "plan", "step1");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanRotation([PlanStepResult.Execute(Intent(10) with { ConfirmPolicy = ConfirmPolicy.FireAndForget })]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Equal(PlanState.Completed, scheduler.PlanState);
    }

    // 刚中止的同一个 plan 不许立刻原样重来。
    //
    // 钉的是一次真机故障（2026-10-17）：某 ACR 的恢复序列首步必然被拒（射程），于是
    // "触发条件成立 → plan 激活 → 重试 3 帧 → 中止 → 条件仍然成立 → 立刻再激活"以约 26 次/秒
    // 空转，每秒往共享日志灌约 200 行，把 10MB 上限的滚动日志冲掉。而**作者拿不到任何回调**
    // 去实现退避——`ValidateLive` 失败时不创建 attempt，也就没有执行事件——所以这道闸只能在宿主侧。
    //
    // 窗口内返回 `Busy`，`ResolverLaneRunner` 按既有约定继续往下扫，低优先规则照常兜底：
    // 循环从"空转刷日志"变成"正常打循环 + 恢复序列半秒重试一次"。
    [Fact]
    public void APlanThatJustAbortedIsThrottledBeforeItCanBeRequestedAgain()
    {
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit)
            .WithSteps([new("step")])
            .WithCallback((_, _) => PlanStepResult.Wait)]);
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
        var rotation = new PlanRotation([PlanStepResult.Wait]);

        // 步骤预算 1 秒：跨过它这一步就判超时，plan 中止（真机上恢复序列就是这个形态）。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false), nowMs: 100);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(1_300), new Host(), rotation, true, false), nowMs: 1_300);
        Assert.Equal(PlanState.Aborted, scheduler.PlanState);
        Assert.Equal(PlanAbortReason.StepTimedOut, scheduler.PlanAbortReason);

        // 刚中止（t=1300）：同一个 plan 立刻重来被挡回去。
        Assert.Equal(PlanRequestResult.Busy, scheduler.RequestPlan(new("plan", "test")));
        // 别的键不受影响——节流只管刚中止的那一个 plan，不是"一律拒绝"。
        // （目录里只有这一个 plan，所以未知键照旧报 UnknownPlan。）
        Assert.Equal(PlanRequestResult.UnknownPlan, scheduler.RequestPlan(new("other", "test")));

        // 过了节流窗口（t=1900，距中止 600ms > 500ms）就放行。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(1_900), new Host(), rotation, true, false), nowMs: 1_900);
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
    }

    [Fact]
    public void PlanStepRetriesAtMostTwiceThenAborts()
    {
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit)
            .WithSteps([new("step", MaxRetries: 2, FailurePolicy: PlanFailurePolicy.Retry)])
            .WithCallback((_, _) => PlanStepResult.Wait)]);
        scheduler.RequestPlan(new("plan", "test"));
        var host = new Host();
        // 初发：Submit → Submitted → plan Bind；服务器 Rejected → plan Fail → Retry(1)。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, new PlanRotation([PlanStepResult.Execute(Intent(10))]), true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), host, new PlanRotation([PlanStepResult.Execute(Intent(10))]), true, false), [new(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1, ErrorCode: ContractErrorCode.ActionUnavailable)], 110);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Equal(1, scheduler.ActivePlanSnapshot!.Value.RetryCount);
        // 那一次进展是一次**重试**，日志必须这么说——`progress` 涨了却不说是什么，等于没写。
        Assert.Contains(scheduler.Diagnostics, x => x.Contains("last=Retry", StringComparison.Ordinal));
        // 重试 1：再次 Submit → Rejected → Retry(2)。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(120), host, new PlanRotation([PlanStepResult.Execute(Intent(10))]), true, false), [new(CombatEventKind.ActionEffect, 7, 10, 120, 1, 2, ErrorCode: ContractErrorCode.ActionUnavailable)], 120);
        Assert.Equal(2, scheduler.ActivePlanSnapshot!.Value.RetryCount);
        // 重试 2（最后一次）：Rejected 且 retryCount 已到 MaxRetries → Abort（不再重试）。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(130), host, new PlanRotation([PlanStepResult.Execute(Intent(10))]), true, false), [new(CombatEventKind.ActionEffect, 7, 10, 130, 1, 3, ErrorCode: ContractErrorCode.ActionUnavailable)], 130);
        Assert.Equal(PlanState.Aborted, scheduler.PlanState);
        Assert.Equal(PlanAbortReason.AttemptRejected, scheduler.PlanAbortReason);
    }

    [Fact]
    public void PotionStepGetsTheHostsOneAndAHalfSecondAttemptWindow()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanRotation([PlanStepResult.Execute(PotionIntent(30))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Single(scheduler.Attempts);
        Assert.Equal(ActionKind.Potion, scheduler.Attempts[0].ActionKind);
        // 道具不看服务器回包，等的是自己那口复唱起转：窗口是 1.5 秒，不是动作的 3 秒。
        Assert.Equal(1_600, scheduler.Attempts[0].DeadlineMs);
    }

    [Fact]
    public void PotionStepIsSkippedWhenTheHostCannotUseTheItem()
    {
        var scheduler = new CombatScheduler();
        // 作者给这一步声明的是 Abort，但道具/药水的失败由宿主兜底：跳过本步、plan 继续。
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanRotation([PlanStepResult.Execute(PotionIntent(30))]);
        var host = new Host { Validation = ContractErrorCode.ItemUnavailable };
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
        Assert.Empty(scheduler.Attempts);
        Assert.Equal(PlanState.Completed, scheduler.PlanState);
    }

    [Fact]
    public void PotionAttemptConfirmsWhenTheItemGoesOnRecast()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanRotation([PlanStepResult.Execute(PotionIntent(30))]);
        // 第一帧：道具不在复唱，提交成功。
        WithItemFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false), nowMs: 100, itemCooldownMs: 0);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);
        // 第二帧：道具自己的复唱起转了——这就是"喝下去了"的证据，不用等服务器事件。
        WithItemFrame(frame => scheduler.ExecuteFrame(frame, State(110), new Host(), rotation, true, false), nowMs: 110, itemCooldownMs: 30_000);
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
        Assert.Equal(PlanState.Completed, scheduler.PlanState);
    }

    [Fact]
    public void PotionAttemptTimesOutIntoASkipNotAnAbort()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanRotation([PlanStepResult.Execute(PotionIntent(30))]);
        WithItemFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false), nowMs: 100, itemCooldownMs: 0);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);
        // 复唱始终没起转：attempt 超时，本步跳过，plan 继续往下走。
        WithItemFrame(frame => scheduler.ExecuteFrame(frame, State(1_700), new Host(), rotation, true, false), nowMs: 1_700, itemCooldownMs: 0);
        Assert.Equal(ActionAttemptState.TimedOut, scheduler.Attempts[0].State);
        Assert.Equal(PlanState.Completed, scheduler.PlanState);
    }

    [Theory]
    [InlineData(ActionKind.Ogcd, 1_000, PlanState.Aborted)]
    [InlineData(ActionKind.Potion, 1_500, PlanState.Completed)]
    public void StepBudgetRunsOnlyWhileTheStepCanActAndDependsOnTheKind(ActionKind kind, long budgetMs, PlanState expected)
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        // SecondHalf 在 GCD 前半段放行不了：意图一直被提交门挡着，预算就一直在走。
        var intent = kind == ActionKind.Potion ? PotionIntent(30) : Intent(30);
        var rotation = new PlanRotation([PlanStepResult.Execute(intent with { Weave = WeaveTiming.SecondHalf })]);
        // 前半段判定要求 gcd 剩余 > (时长 − 后摇)/2，这里 2000 > 1000，确认处于前半段。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_000), new Host(), rotation, true, false));
        Assert.Empty(scheduler.Attempts);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100 + budgetMs - 100, gcd: 2_000), new Host(), rotation, true, false), nowMs: 100 + budgetMs - 100);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100 + budgetMs + 100, gcd: 2_000), new Host(), rotation, true, false), nowMs: 100 + budgetMs + 100);
        Assert.Equal(expected, scheduler.PlanState);
    }

    [Fact]
    public void GcdStepBudgetDoesNotBurnWhileWaitingForTheGcd()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var step = PlanStepResult.Execute(Intent(30, ActionLane.Gcd));
        var rotation = new PlanRotation([step, step, step]);
        // GCD 还剩 2 秒：这一步根本动不了，预算一帧都不该走，所以耗掉整整一个预算时长也还是 Active。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_000), new Host(), rotation, true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(2_000, gcd: 2_000), new Host(), rotation, true, false), nowMs: 2_000);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        // GCD 进排队窗口：这一步立刻动得了，不再需要预算兜底。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(2_100, gcd: 400), new Host(), rotation, true, false), nowMs: 2_100);
        Assert.Single(scheduler.Attempts);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
    }

    [Fact]
    public void NonPlanRejectionRedecidesWithinSameFrame()
    {
        var scheduler = new CombatScheduler();
        // resolver 首帧提交 action-10，随后服务器拒绝；同帧结算已落地 → 决策管线当帧再跑一次，
        // 下一个候选 action-11 被提交。用 ScriptedRotation 先出 10 再出 11。
        var rotation = new ScriptedRotation([new("resolver", ResolverLane.Ogcd)], [ResolverResult.Execute(Intent(10)), ResolverResult.Execute(Intent(11))]);
        var host = new Host();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
        Assert.Single(scheduler.Attempts);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);
        // 服务器拒绝 action-10：结算先于决策 → lane 当帧可用 → resolver 再决策出 action-11。
        var rejection = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1, ErrorCode: ContractErrorCode.ActionUnavailable);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), host, rotation, true, false), [rejection], 110);
        Assert.Equal(ActionAttemptState.Rejected, scheduler.Attempts[0].State);
        Assert.Equal(2, scheduler.Attempts.Count);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);
        Assert.Equal(11u, scheduler.Attempts[1].ActualId);
    }
}
