using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine.Tests;

// CombatScheduler 的前半：窗口与 weave 容量、lane 之间的提交排序、plan 步骤与生命周期、
// 命名命令与 publication 装载。结算与终态在 `CombatSchedulerTests.Settlement.cs`。
public sealed partial class CombatSchedulerTests
{

    [Fact]
    public void SharedHarnessRunsUtilityAndCancellationEndToEnd()
    {
        var harness = new HeadlessCombatHarness();
        var scheduler = new CombatScheduler();
        Assert.True(scheduler.RequestUtility(Intent(10)).Succeeded);
        harness.Execute(scheduler, new HarnessExecutionHost());
        Assert.Single(scheduler.Attempts);
        scheduler.Stop();
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
    }

    [Fact]
    public void AttemptIsCreatedOnlyAfterRequestIsAccepted()
    {
        var scheduler = new CombatScheduler();
        var host = new Host { Accept = false };
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, new TestRotation(Intent(10)), true, false));
        Assert.Equal(ContractErrorCode.RequestNotAccepted, scheduler.LastResult.ErrorCode);
        Assert.Empty(scheduler.Attempts);
        host.Accept = true;
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), host, new TestRotation(Intent(10)), true, false), nowMs: 101);
        Assert.Single(scheduler.Attempts);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);
    }

    /// <summary>
    /// 一次成功提交只关联一个 <see cref="AttemptId"/>，重复终态不再签发新 attempt。
    ///
    /// <para>
    /// `AttemptLedgerTests.ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce` 钉的是历史条数；
    /// 这一条钉的是签发处：`LastResult.AttemptId` 必须就是那条 attempt 自己的 id，
    /// 且重复确认不会让 `SubmittedCount` 涨、不会多出第二条 attempt——一个"每次结算都新建一条"的实现
    /// 在 ledger 上是干净的（历史里每条都对应一条 attempt），只有从这个入口看才露馅。
    /// </para>
    /// </summary>
    [Fact]
    public void ASubmissionLinksItsResultToTheOneAttemptItCreated()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_500, duration: 2_500), host, new TestRotation(Intent(10)), true, false));

        var id = scheduler.LastResult.AttemptId;
        Assert.NotNull(id);
        Assert.Equal(scheduler.Attempts[0].Id, id!.Value);
        Assert.Equal(1L, scheduler.SubmittedCount);

        // 两次确认：第一次结算这一发，第二次匹配不到任何在途 attempt（记 External），
        // 两条都不许让提交计数或 attempt 条数再涨。
        var first = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 101, 2, 1);
        var second = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 101, 2, 2);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101, gcd: 2_500, duration: 2_500), host, null, true, false), [first, second], 101);

        Assert.Single(scheduler.Attempts);
        Assert.Equal(1L, scheduler.SubmittedCount);
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
    }

    [Fact]
    public void HostReceivesFrozenLocationTarget()
    {
        var host = new Host { Target = ResolvedActionTarget.ForLocation(new(10, 20, 30)) };
        var scheduler = new CombatScheduler();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, new TestRotation(Intent(10)), true, false));
        Assert.Equal(ResolvedActionTargetKind.Location, host.RequestTarget.Kind);
        Assert.Equal(new System.Numerics.Vector3(10, 20, 30), host.RequestTarget.Location);
        Assert.Null(scheduler.Attempts[0].TargetObjectId);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, 1_499L)]
    public void BossModCastRestrictionSkipsACastAndLetsTheNextInstantResolverRun(bool moving, long? maxCastTime)
    {
        var hardcast = Intent(10, ActionLane.Gcd);
        var instant = Intent(11, ActionLane.Gcd);
        var scheduler = new CombatScheduler();
        var host = new Host();
        using var rotation = new ScriptedRotation(
            [new("spell", ResolverLane.Gcd), new("instant", ResolverLane.Gcd)],
            [ResolverResult.Execute(hardcast), ResolverResult.Execute(instant), ResolverResult.Execute(hardcast)]);
        ActionStateSnapshot[] spells =
        [
            ItemState(hardcast.ActionKey, 0) with { CastTimeMs = 1_500, ResolvedId = 10 },
            ItemState(instant.ActionKey, 0) with { CastTimeMs = 0, ResolvedId = 11 }
        ];
        WithFrame(frame => scheduler.ExecuteFrame(frame with { ActionStates = spells },
            State(100, gcd: 0) with { HoldCasts = moving, MaxCastTimeMs = maxCastTime }, host, rotation, true, false));

        Assert.Equal(11u, Assert.Single(scheduler.Attempts).ActualId);
        var block = Assert.IsType<CastBlockVerdict>(scheduler.Verdicts.LastCastBlock);
        Assert.Equal(moving, block.Movement);
        Assert.Equal(maxCastTime, block.MaxCastTimeMs);
        Assert.Equal(1_500L, block.CastTimeMs);

        WithFrame(frame => scheduler.ExecuteFrame(frame with { ActionStates = spells },
            State(300, gcd: 0, cycle: 2) with { MaxCastTimeMs = 1_500 }, host, rotation, true, false), nowMs: 300);
        Assert.Equal(new uint[] { 11, 10 }, scheduler.Attempts.Select(attempt => attempt.ActualId));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, 0L)]
    public void BossModCastRestrictionAllowsTheSameSpellWhenItsCurrentCastTimeIsZero(bool moving, long? maxCastTime)
    {
        var spell = Intent(10, ActionLane.Gcd);
        var scheduler = new CombatScheduler();
        var host = new Host();
        using var rotation = new ScriptedRotation([new("spell", ResolverLane.Gcd)],
            [ResolverResult.Execute(spell), ResolverResult.Execute(spell)]);

        WithFrame(frame => Cast(frame, 1_500), nowMs: 100);
        Assert.Empty(scheduler.Attempts);
        WithFrame(frame => Cast(frame, 0), nowMs: 200);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);

        void Cast(CombatFrame frame, long castTime)
        {
            ActionStateSnapshot[] actions = [ItemState(spell.ActionKey, 0) with { CastTimeMs = castTime, ResolvedId = 10 }];
            scheduler.ExecuteFrame(frame with { ActionStates = actions },
                State(frame.Header.SampledAtMs, gcd: 0) with { HoldCasts = moving, MaxCastTimeMs = maxCastTime }, host, rotation, true, false);
        }
    }

    [Fact]
    public void ANewBossModCastLimitDoesNotCancelASubmittedSpell()
    {
        var spell = Intent(10, ActionLane.Gcd);
        var scheduler = new CombatScheduler();
        var host = new Host();
        using var rotation = new ScriptedRotation([new("spell", ResolverLane.Gcd)], [ResolverResult.Execute(spell)]);
        ActionStateSnapshot[] spells = [ItemState(spell.ActionKey, 0) with { CastTimeMs = 1_500, ResolvedId = 10 }];
        WithFrame(frame => scheduler.ExecuteFrame(frame with { ActionStates = spells },
            State(100, gcd: 0), host, rotation, true, false), nowMs: 100);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);
        WithFrame(frame => scheduler.ExecuteFrame(frame with { ActionStates = spells },
            State(200) with { IsCasting = true, MaxCastTimeMs = 0 }, host, rotation, true, false), nowMs: 200);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        var effect = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 1_400, 2, 1);
        WithFrame(frame => scheduler.ExecuteFrame(frame with { ActionStates = spells },
            State(1_400) with { MaxCastTimeMs = 0 }, host, rotation, true, false), [effect], 1_400);
        Assert.Equal(ActionAttemptState.Confirmed, Assert.Single(scheduler.Attempts).State);
        Assert.Equal(1, host.Requests);
    }

    [Fact]
    public void CorrelationDeduplicatesBatchIdentityAndMatchesAttemptsFifo()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        // 长窗口（2.5s GCD 容 3 插）：确认第一发后仍可提交第二发，聚焦关联语义本身。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_500, duration: 2_500), host, new TestRotation(Intent(10)), true, false));
        var confirmation = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 101, 2, 1);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101, gcd: 2_500, duration: 2_500), host, new TestRotation(Intent(10)), true, false), [confirmation, confirmation], 101);
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(120, gcd: 2_500, duration: 2_500), host, null, true, false), [confirmation], 120);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);
        Assert.Single(scheduler.Diagnostics, x => x.StartsWith("Confirmed:", StringComparison.Ordinal));
    }

    [Fact]
    public void WindowsRespectQueueCastingAnimationLockAndReservations()
    {
        var scheduler = new CombatScheduler();
        // GCD 排队窗口（≤500ms）内只有 GCD lane：锁预算 + 延迟 + 余量放不下一个 oGCD。
        Assert.False(scheduler.CalculateWindow(State(100, gcd: 501)).CanSubmitGcd);
        Assert.False(scheduler.CalculateWindow(State(100, gcd: 501)).CanSubmitOgcd);
        Assert.True(scheduler.CalculateWindow(State(100, gcd: 500)).CanSubmitGcd);
        Assert.False(scheduler.CalculateWindow(State(100, animationLock: 1)).CanSubmitOgcd);
        var casting = scheduler.CalculateWindow(State(100, gcd: 0, casting: true));
        Assert.False(casting.CanSubmitGcd);
        Assert.False(casting.CanSubmitOgcd);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), new TestRotation(Intent(10)), true, false));
        // 提交即预留：下一帧动画锁还在（600ms），剩余容量按"从现在起"算就是 0；锁走满后再按剩余时间重算。
        var reserved = scheduler.CalculateWindow(State(101, animationLock: 600));
        Assert.Equal(1, reserved.SubmittedReservations);
        Assert.Equal(0, reserved.RemainingWeaveCapacity);
        Assert.False(reserved.CanSubmitOgcd);
    }

    // 未结算的 GCD 预留只关它自己那一圈：周期翻页后 GCD lane 必须重新打开。
    //
    // 钉的失败模式：`Summarize` 的 Submitted 那一半不按 GCD 周期过滤，
    // 于是"游戏那边认不出这一发、attempt 挂到 3000ms 超时"的期间 GCD lane 一直关着，
    // 日志里表现为 GCD 间隔 3.00s / 3.68s。周期翻页本身就是"上一发确实打出去了"的证据
    // （复唱真的重新起转才会翻页），所以那一圈的预留对新一圈不该有约束力。
    [Fact]
    public void AnUnconfirmedGcdReservationOnlyClosesItsOwnCycle()
    {
        var scheduler = new CombatScheduler();
        // resolver 注册在 Gcd lane 上（基类 `Rotation` 固定注册在 Ogcd lane，意图会被 lane 门挡下）。
        var rotation = new ScriptedRotation([new("resolver", ResolverLane.Gcd)], [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, cycle: 1), new Host(), rotation, true, false));
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);

        // 同一圈：不许对同一个 GCD 周期再发第二个 GCD。
        Assert.False(scheduler.CalculateWindow(State(110, gcd: 400, cycle: 1)).CanSubmitGcd);
        // 圈号翻页：这一发不再挡路。
        Assert.True(scheduler.CalculateWindow(State(2_500, gcd: 400, cycle: 2)).CanSubmitGcd);
    }

    // GCD 预留必须有第二条释放路径：一次"游戏接下请求、但没执行"的 GCD 不许把 GCD lane 关满超时窗口。
    //
    // 预留只在 attempt 状态变化或 GCD 周期翻页时释放，而周期翻页要求复唱真的重新起转
    // ——也就是要求这一发真的执行了。于是失败态下释放条件绕回了失败本身，唯一的出口是
    // `ActionAttemptWindowMs`（3000ms），真机形态就是 3.00s / 3.68s 的 GCD 间隔。
    //
    // 释放判据：复唱已经转好（剩余归零）并停住超过宽限，就说明排队的那一发不会再来。
    // 宽限必须从"这一发提交之后、复唱第一次转好"起算——从提交时刻起算会在执行前那一帧就放手。
    [Fact]
    public void AnUnconfirmedGcdReservationReleasesTheLaneOnceTheGcdHasBeenReadyForAWhile()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ScriptedRotation([new("resolver", ResolverLane.Gcd)], [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);
        // 复唱已经转好（剩余 0）：这一发在排队窗口里交出去，而游戏没有执行它。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, cycle: 1), new Host(), rotation, true, false));
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);

        // 同一圈、复唱一直停在全好上：先照旧挡住（不许提交当帧就放行）。
        Assert.False(scheduler.CalculateWindow(State(110, gcd: 0, cycle: 1)).CanSubmitGcd);
        Assert.False(scheduler.CalculateWindow(State(250, gcd: 0, cycle: 1)).CanSubmitGcd);
        // 宽限过去之后放手：这一发不会再来，再等下去就是三秒空洞。
        Assert.True(scheduler.CalculateWindow(State(300, gcd: 0, cycle: 1)).CanSubmitGcd);
    }

    // 反方向：复唱还在走的时候一律不放。
    // 排队中的 GCD 正是在复唱归零那一刻执行，提前放手会让同一拍落下两发 GCD
    // （后一发要么被送进已经排队的队列里白掉，要么盖掉真正要打的那一发）。
    [Fact]
    public void TheGcdReservationIsNotReleasedWhileTheRecastIsStillRunning()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ScriptedRotation([new("resolver", ResolverLane.Gcd)], [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);
        // 排队窗口末尾提交（复唱还剩 500ms）。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 500, cycle: 1), new Host(), rotation, true, false));
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);

        // 复唱一路走到底：全程都挡住，哪怕已经超过了宽限时长。
        Assert.False(scheduler.CalculateWindow(State(400, gcd: 200, cycle: 1)).CanSubmitGcd);
        Assert.False(scheduler.CalculateWindow(State(700, gcd: 0, cycle: 1)).CanSubmitGcd);
        // 转好之后停住超过宽限才放行（700 是"转好"的第一帧，900 才满足宽限）。
        Assert.True(scheduler.CalculateWindow(State(900, gcd: 0, cycle: 1)).CanSubmitGcd);
    }

    // 未结算的 oGCD 预留只占插槽容量，不许把整条 oGCD lane 关掉。
    // 容量本来就把它算进 `usedWeaves`，再加一道"在途就整条关"只会让一次认不出变成 3 秒静默
    // （真机上就是"充能满了的 Empyreal Arrow 出不去"）。
    [Fact]
    public void AnUnconfirmedOgcdReservationDoesNotCloseTheOgcdLane()
    {
        var scheduler = new CombatScheduler();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_000), new Host(), new TestRotation(Intent(10)), true, false));
        var window = scheduler.CalculateWindow(State(110, gcd: 1_900));
        // 它在途、也确实占着一个插槽。
        Assert.Equal(1, window.SubmittedReservations);
        Assert.Equal(1, window.SubmittedWeaveReservations);
        Assert.Equal(1, window.RemainingWeaveCapacity);
        // 但容量还剩一格，所以还能再插一发。
        Assert.True(window.CanSubmitOgcd);
    }

    // ── 提交排序：GCD 优先于"有位置就插"的 oGCD ─────────────────────
    //
    // 为什么要这样排：Asap oGCD 与紧接的 GCD 撞在同一个 GCD 边界时，游戏先执行 oGCD，
    // 它的动画锁会让那一圈 GCD 晚起转几百毫秒。
    // 判据是"GCD 现在就能交出去"：本帧先让 GCD lane 出招，plan 那一步顺延到下一帧。
    [Fact]
    public void AnAsapPlanOgcdYieldsToAGcdThatIsReadyRightNow()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        // GCD 复唱组从未起转（剩余 0、时长 0）：两条 lane 同时开放，正是真机上撞车的那一格。
        var rotation = new PlanAndResolverRotation([PlanStepResult.Execute(Intent(10))], [ResolverResult.Execute(Intent(30, ActionLane.Gcd))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, duration: 0), new Host(), rotation, true, false));

        Assert.Single(scheduler.Attempts);
        Assert.Equal(30u, scheduler.Attempts[0].ActualId);
    }

    // 让位不等于丢掉：resolver 链没给出 GCD 时，plan 那一步必须照旧出手（否则就是拿"排序"换"卡死"）。
    [Fact]
    public void ADeferredPlanOgcdStillFiresWhenTheGcdLaneHasNothing()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanAndResolverRotation([PlanStepResult.Execute(Intent(10))], [ResolverResult.NoDecision]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, duration: 0), new Host(), rotation, true, false));

        Assert.Single(scheduler.Attempts);
        Assert.Equal(10u, scheduler.Attempts[0].ActualId);
    }

    // GCD 还没进排队窗口（真机上就是 GCD 刚起、还剩两秒）：这一步不许被无谓顺延。
    [Fact]
    public void AnAsapPlanOgcdIsNotDeferredWhileTheGcdIsStillRunning()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanAndResolverRotation([PlanStepResult.Execute(Intent(10))], [ResolverResult.Execute(Intent(30, ActionLane.Gcd))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 1_000, duration: 2_500), new Host(), rotation, true, false));

        Assert.Single(scheduler.Attempts);
        Assert.Equal(10u, scheduler.Attempts[0].ActualId);
    }

    // 提交门把 plan 的 oGCD 挡回来时，本帧不许连 GCD lane 一起停：GCD 已经能交出去就交给 resolver。
    // 挡回后直接返回的话，这一格 GCD 会一直空到步骤预算耗尽（StepTimedOut → Skip 之后才补）。
    // 本周期物理插槽为 0 时 resolver 只会跑 Always + Gcd（`ResolverLaneRunner` 按 `CanSubmitOgcd` 决定），
    // 所以放行它不会挤掉 plan 想要的插槽。
    [Theory]
    [InlineData(WeaveTiming.Asap)]
    [InlineData(WeaveTiming.SecondHalf)]
    public void AWindowBlockedPlanOgcdDoesNotStarveAReadyGcd(WeaveTiming weave)
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        scheduler.RequestPlan(new("plan", "test"));
        var rotation = new PlanAndResolverRotation(
            [PlanStepResult.Execute(Intent(10, weave: weave))],
            [ResolverResult.Execute(Intent(30, ActionLane.Gcd))]);
        // GCD 已进排队窗口（500ms）：GCD lane 开、插槽容量 0，plan 的 oGCD 必被提交门挡回。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 500, duration: 2_500), new Host(), rotation, true, false));

        Assert.Single(scheduler.Attempts);
        Assert.Equal(30u, scheduler.Attempts[0].ActualId);
    }

    [Fact]
    public void WeaveCapacityDerivesFromGcdTimeline()
    {
        var scheduler = new CombatScheduler();
        // GCD 刚起（自身后摇 500ms 中）：物理容量由剩余时间推导（预算 600/延迟 80/余量 100），策略上限只封顶。
        var shortWindow = scheduler.CalculateWindow(State(100, gcd: 1_500, animationLock: 500, duration: 1_500));
        Assert.Equal(1, shortWindow.WeavesThatFit);
        Assert.Equal(1, shortWindow.RemainingWeaveCapacity);
        var two = scheduler.CalculateWindow(State(100, gcd: 2_000, animationLock: 500, duration: 2_000));
        Assert.Equal(2, two.WeavesThatFit);
        Assert.Equal(2, two.RemainingWeaveCapacity);
        var borderline = scheduler.CalculateWindow(State(100, gcd: 2_500, animationLock: 500, duration: 2_500));
        Assert.Equal(3, borderline.WeavesThatFit);
        Assert.Equal(2, borderline.RemainingWeaveCapacity);
        var longWindow = scheduler.CalculateWindow(State(100, gcd: 3_000, animationLock: 500, duration: 3_000));
        Assert.Equal(3, longWindow.WeavesThatFit);
        Assert.Equal(2, longWindow.RemainingWeaveCapacity);
        // 非法预算视为不可插。
        Assert.Equal(0, scheduler.CalculateWindow(State(100, gcd: 3_000, animationLock: 0, duration: 3_000, budget: 0)).WeavesThatFit);
    }

    // weave 容量算式在药水的 1500ms 动画锁下依然成立
    //（药水的锁是普通 oGCD 的 2.5 倍，算式不需要为它开第二套）：
    // 锁在手时 oGCD lane 整条关（`ogcdQueueOpen` 要求 `AnimationLockMs <= 0`），容量按算式归零；
    // 锁走满那一拍起，容量按"GCD 剩余 − 延迟 − 余量"恢复。
    [Fact]
    public void WeaveCapacitySurvivesThePotionAnimationLock()
    {
        var scheduler = new CombatScheduler();
        // 刚喝下药（锁 1500 在手、GCD 剩 1900）：lane 必须关，容量按算式是
        // (1900 − 1500 − 80 − 100) / 600 截断 = 0。
        var locked = scheduler.CalculateWindow(State(100, gcd: 1_900, animationLock: 1_500));
        Assert.False(locked.CanSubmitOgcd);
        Assert.Equal(0, locked.WeavesThatFit);
        // 同一拍若锁已清零则是 (1900 − 180) / 600 = 2——对照钉住"锁真的被算式减掉了"。
        var unlocked = scheduler.CalculateWindow(State(100, gcd: 1_900, animationLock: 0));
        Assert.Equal(2, unlocked.WeavesThatFit);
        Assert.True(unlocked.CanSubmitOgcd);
        // 2500 窗口里药水落在第一插（锁 1500 < 剩余 1900，GCD 不被推迟），锁走满时剩 400：
        // 容量 0、lane 开着也插不进——这正是起手里"药水之后的 SecondHalf oGCD 等下一个 GCD 周期"的落点。
        var tailOfCycle = scheduler.CalculateWindow(State(100, gcd: 400, animationLock: 0));
        Assert.Equal(0, tailOfCycle.WeavesThatFit);
        // 下个周期过半（剩 1000）：容量恢复 1，SecondHalf 那发（如猛者强击）在这里落地。
        var nextCycle = scheduler.CalculateWindow(State(100, gcd: 1_000, animationLock: 0));
        Assert.Equal(1, nextCycle.WeavesThatFit);
        Assert.True(nextCycle.CanSubmitOgcd);
    }

    [Fact]
    public void GcdQueueBandAndOgcdLaneDoNotOverlap()
    {
        var scheduler = new CombatScheduler();
        // 排队段（≤500）只有 GCD；锁预算迟边界以下 oGCD 关闭；两 lane 无重叠区间。
        var queue = scheduler.CalculateWindow(State(100, gcd: 500));
        Assert.True(queue.CanSubmitGcd);
        Assert.False(queue.CanSubmitOgcd);
        var gap = scheduler.CalculateWindow(State(100, gcd: 600));
        Assert.False(gap.CanSubmitGcd);
        Assert.False(gap.CanSubmitOgcd);
        var weave = scheduler.CalculateWindow(State(100, gcd: 780));
        Assert.False(weave.CanSubmitGcd);
        Assert.True(weave.CanSubmitOgcd);
    }

    // "GCD 复唱组从未起转过"与"GCD 读不到"是两个不同的状态，两个都会让 `GcdDurationMs` 报 0，
    // 所以只判总时长一个 0 会把它们混为一谈。区分点是剩余：从未起转时剩余也是 0，
    // 读不到时剩余是 600 哨兵（`MemApiAction.GcdUnreadableRemainingMs`）。
    //
    // 方向刚好相反，所以这条区分是安全边界而不是细节：
    //   从未起转 → 没有 GCD 周期可插 → oGCD 不该被插槽容量挡住（非战斗/开场前的正常状态）；
    //   读不到   → 谁也不知道现在能不能按 → 两条 lane 都关（保守）。
    // 搞混的后果是"读不到 GCD"时 oGCD lane 敞开——比返回 0（只放行 GCD lane）更糟。
    // 读不到那一半的更完整回归网在 `SimulatedObjectLayerTests.AnUnreadableGcdDoesNotReportTheGcdAsReady`
    // （它拿真实适配器的返回值算窗口）；这条用显式标量把两侧的判据本身钉住。
    [Fact]
    public void AnIdleGcdCycleOpensTheOgcdLaneButAnUnreadableGcdDoesNot()
    {
        var scheduler = new CombatScheduler();

        // 从未起转：总时长 0 + 剩余 0。没有周期可插，oGCD 按策略上限放开。
        var idle = scheduler.CalculateWindow(State(100, gcd: 0, duration: 0));
        Assert.True(idle.CanSubmitGcd, "没有 GCD 在转时 GCD 本来就该能按");
        Assert.True(idle.CanSubmitOgcd, "没有 GCD 周期时 oGCD 不该被插槽容量挡住");
        Assert.Equal(2, idle.AllowedWeaves);

        // 读不到：总时长 0 + 剩余 600 哨兵。两条 lane 都必须关。
        var unreadable = scheduler.CalculateWindow(State(100, gcd: 600, duration: 0));
        Assert.False(unreadable.CanSubmitGcd, "读不到 GCD 时不许说 GCD 可以提交");
        Assert.False(unreadable.CanSubmitOgcd, "读不到 GCD 时不许说 oGCD 可以插");
        Assert.Equal(0, unreadable.WeavesThatFit);
    }

    // GCD 已就绪（remaining = 0）但周期仍在跑（duration = 2500）时，oGCD lane 必须关：
    // 这一拍按 oGCD 会把下一个 GCD 推后一格。
    [Fact]
    public void AReadyGcdInsideARunningCycleClosesTheOgcdLane()
    {
        var scheduler = new CombatScheduler();

        var ready = scheduler.CalculateWindow(State(100, gcd: 0));
        Assert.True(ready.CanSubmitGcd, "GCD 就绪时本来就该能按下");
        Assert.Equal(0, ready.WeavesThatFit);
        Assert.False(ready.CanSubmitOgcd, "GCD 已就绪的周期里不许再挤 oGCD");

        // 同一周期里还剩一段复唱时容量按剩余算，lane 才是开的。
        var weaving = scheduler.CalculateWindow(State(100, gcd: 900));
        Assert.True(weaving.WeavesThatFit > 0);
        Assert.True(weaving.CanSubmitOgcd);
    }

    [Fact]
    public void ACountdownAllowsPreparationAbilitiesBeforeTheFirstGcd()
    {
        var scheduler = new CombatScheduler();
        var ready = scheduler.CalculateWindow(State(100, gcd: 0), prePullOpenMs: 4_000);
        Assert.True(ready.CanSubmitGcd);
        Assert.True(ready.CanSubmitOgcd);
        Assert.Equal(2, ready.RemainingWeaveCapacity);
        Assert.False(scheduler.CalculateWindow(State(100, gcd: 0)).CanSubmitOgcd);
        Assert.False(scheduler.CalculateWindow(State(100, gcd: 0), prePullOpenMs: 0).CanSubmitOgcd);
    }

    [Fact]
    public void ACountdownDoesNotOpenWeavesWhenTheGcdCannotBeRead()
    {
        var scheduler = new CombatScheduler();
        var unreadable = scheduler.CalculateWindow(State(100, gcd: 600, duration: 0), prePullOpenMs: 4_000);
        Assert.False(unreadable.CanSubmitGcd);
        Assert.False(unreadable.CanSubmitOgcd);
    }

    [Fact]
    public void ConfirmedWeaveCountIsScopedToCurrentGcdCycle()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        // 周期 1：提交并确认一发 oGCD，本周期容量相应扣减。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, cycle: 1), host, new TestRotation(Intent(10)), true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110, cycle: 1), host, null, true, false), [new(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1)], 110);
        Assert.Equal(1, scheduler.CalculateWindow(State(111, gcd: 400, cycle: 1)).ConfirmedWeaveCount);
        Assert.False(scheduler.CalculateWindow(State(111, gcd: 400, cycle: 1)).CanSubmitOgcd);
        // 新周期：上一周期的确认不扣减预算，oGCD lane 照常开放。
        var next = scheduler.CalculateWindow(State(2_600, cycle: 2));
        Assert.Equal(0, next.ConfirmedWeaveCount);
        Assert.True(next.CanSubmitOgcd);
    }

    [Fact]
    public void SecondHalfGatesOnBackHalfPhase()
    {
        var scheduler = new CombatScheduler();
        // 2.5s GCD：后半段阈值 (2500-500)/2 = 1000ms。剩余 1400ms 未到相位，拒绝且不创建 attempt。
        var early = State(100, gcd: 1_400, duration: 2_500);
        Assert.False(scheduler.CalculateWindow(early).SecondHalfOpen);
        WithFrame(frame => scheduler.ExecuteFrame(frame, early, new Host(), new TestRotation(Intent(10, weave: WeaveTiming.SecondHalf)), true, false));
        Assert.Empty(scheduler.Attempts);
        // 剩余 1000ms（相位阈值）放行。
        var open = State(2_500, gcd: 1_000, duration: 2_500);
        Assert.True(scheduler.CalculateWindow(open).SecondHalfOpen);
        WithFrame(frame => scheduler.ExecuteFrame(frame, open, new Host(), new TestRotation(Intent(10, weave: WeaveTiming.SecondHalf)), true, false));
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void ThirdWeaveFollowsHostPolicyForRegularIntents()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        ConfirmTwoWeaves(scheduler, host);
        // 两插已确认：策略只给两插时不放行，打开策略后按普通意图放行。
        Assert.Equal(2, scheduler.CalculateWindow(State(121, gcd: 3_000, duration: 3_000, maxWeaves: 3)).AllowedWeaves);
        Assert.Equal(3, scheduler.CalculateWindow(State(121, gcd: 3_000, duration: 3_000, maxWeaves: 3, allowTriple: true)).AllowedWeaves);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(121, gcd: 3_000, duration: 3_000, maxWeaves: 3), host, new TestRotation(Intent(12)), true, false));
        Assert.Equal(2, scheduler.Attempts.Count);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(122, gcd: 3_000, duration: 3_000, maxWeaves: 3, allowTriple: true), host, new TestRotation(Intent(12)), true, false));
        Assert.Equal(3, scheduler.Attempts.Count);
    }

    [Fact]
    public void PlanStepsAreNotCappedByHostWeavePolicy()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        ConfirmTwoWeaves(scheduler, host);
        Assert.Equal(2, scheduler.CalculateWindow(State(121, gcd: 3_000, duration: 3_000)).AllowedWeaves);
        // plan 的序列布局就是它的容量声明：一个 GCD 后面连续排了三个 oGCD 步，宿主策略只给两插也照放，
        // 只要物理塞得下（这里是 3.0s GCD）。
        RegisterPlan(scheduler, "burst", "step");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("burst", "test")));
        var planRotation = new PlanRotation([PlanStepResult.Execute(Intent(12))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(121, gcd: 3_000, duration: 3_000), host, planRotation, true, false));
        Assert.Equal(3, scheduler.Attempts.Count);
    }

    [Fact]
    public void PlanStepCanHoldGcdCycleAndResolversCannotFillIt()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        // plan 的 GCD 步要求先把本 GCD 周期关掉：这一拍打完本周期不再出任何动作，等下个 GCD。
        var holdingGuard = Intent(10) with { HoldGcdCycle = true };
        // resolver 挂 Always lane：这个 lane 永远参与解析，所以下面第二帧挡住的只可能是关闸本身，
        // 而不是"oGCD lane 因为容量/队列被跳过"。
        var rotation = new ScriptedPlanRotation([PlanStepResult.Execute(holdingGuard), PlanStepResult.Wait, PlanStepResult.Execute(holdingGuard)], ResolverLane.Always);
        RegisterPlan(scheduler, "opener", "start");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("opener", "test")));

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 2_000, duration: 2_500), host, rotation, true, false), nowMs: 200);
        Assert.Empty(scheduler.Attempts);
        Assert.True(scheduler.LastWindow.ClosedForCycle);

        // 同周期内 plan 让出本帧、resolver 想插一脚：规则确实跑到了，但关闸把它的意图挡了回来。
        var callsBefore = rotation.Calls;
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(300, gcd: 1_900, duration: 2_500), host, rotation, true, false), nowMs: 300);
        Assert.True(rotation.Calls > callsBefore);
        Assert.True(scheduler.LastWindow.ClosedForCycle);
        Assert.Empty(scheduler.Attempts);

        // GCD 周期翻页：关闸自动放行，plan 这一步当帧打出去。
        // 帧间隔保持在一帧的量级——步骤预算按"这一步能动却没用"的墙钟时间计费，跳时间等于凭空烧预算。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(400, gcd: 2_400, duration: 2_500, cycle: 2), host, rotation, true, false), nowMs: 400);
        Assert.False(scheduler.LastWindow.ClosedForCycle);
        Assert.Single(scheduler.Attempts);
        Assert.Equal(10u, scheduler.Attempts[0].ActualId);
    }

    [Fact]
    public void CancellingTheHoldingPlanReleasesTheCycle()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new ScriptedPlanRotation([PlanStepResult.Execute(Intent(10) with { HoldGcdCycle = true })]);
        RegisterPlan(scheduler, "opener", "start");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("opener", "test")));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 2_000, duration: 2_500), host, rotation, true, false), nowMs: 200);
        Assert.True(scheduler.LastWindow.ClosedForCycle);

        // 关闸属于那次 plan 激活：plan 被取消后关闸立刻失效，不能白空一个 GCD 周期。
        scheduler.CancelPlan(PlanCancellationReason.DeathOrStopCondition, 300);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(300, gcd: 1_900, duration: 2_500), host, rotation, true, false), nowMs: 300);
        Assert.False(scheduler.LastWindow.ClosedForCycle);
    }

    // 3.0s GCD（物理容 3 插）下确认两发 oGCD，把本周期推到"只剩第三插"的状态。
    private static void ConfirmTwoWeaves(CombatScheduler scheduler, Host host)
    {
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 3_000, duration: 3_000, maxWeaves: 3, allowTriple: true), host, new TestRotation(Intent(10)), true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110, gcd: 3_000, duration: 3_000, maxWeaves: 3, allowTriple: true), host, null, true, false), [new(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1)], 110);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(111, gcd: 3_000, duration: 3_000, maxWeaves: 3, allowTriple: true), host, new TestRotation(Intent(11)), true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(120, gcd: 3_000, duration: 3_000, maxWeaves: 3, allowTriple: true), host, null, true, false), [new(CombatEventKind.ActionEffect, 7, 11, 120, 1, 2)], 120);
    }

    [Fact]
    public void DeadlineAndWindowBlockersCreateNoAttemptAndDoNotRetry()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var expired = Intent(10) with { DeadlineMs = 99 };
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, new TestRotation(expired), true, false));
        Assert.Equal(ContractErrorCode.DeadlineExpired, scheduler.LastResult.ErrorCode);
        Assert.Empty(scheduler.Attempts);
        Assert.Equal(0, host.Requests);
    }

    [Fact]
    public void DynamicPlanExecutesWaitsConfirmsAndCompletes()
    {
        var scheduler = new CombatScheduler();
        var rotation = new PlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Wait, PlanStepResult.Complete]);
        RegisterPlan(scheduler, "burst", "hit", "done");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("burst", "test")));
        Assert.Equal(PlanRequestResult.Busy, scheduler.RequestPlan(new("burst", "second")));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), new Host(), rotation, true, false), [new(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1)], 110);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(111), new Host(), rotation, true, false), nowMs: 111);
        Assert.Equal(PlanState.Completed, scheduler.PlanState);
    }

    [Fact]
    public void OutOfCombatFramesSkipPlanAdvanceAndResolversButKeepUpdateAndUtility()
    {
        var harness = new HeadlessCombatHarness();
        harness.Encounter = new EncounterSnapshot(false, 0, null, null, null, DutyState.None, null, false, false, false, null);
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
        var rotation = new CountingRotation(Intent(10));
        harness.Execute(scheduler, new HarnessExecutionHost(), rotation);
        // 战斗外（无倒计时）：Plan 推进与 Resolver 都不运行，OnUpdate 照常（与是否在战斗中无关），无提交。
        Assert.Empty(scheduler.Attempts);
        Assert.Equal(0, rotation.Calls);
        Assert.Equal(1, rotation.Updates);
        // 显式发起的宿主 utility 不被战斗相关性 gate 拦截。
        Assert.True(scheduler.RequestUtility(Intent(11)).Succeeded);
        harness.Execute(scheduler, new HarnessExecutionHost(), rotation);
        Assert.Single(scheduler.Attempts);
    }

    [Theory]
    [InlineData(true, false, null, true)]
    [InlineData(true, false, 5_000L, true)]
    [InlineData(false, true, null, false)]
    [InlineData(null, true, null, false)]
    public void OnlyTheCurrentTargetsCombatStateCanStartResolversBeforeThePlayerEntersCombat(
        bool? currentInCombat, bool otherInCombat, long? countdownMs, bool shouldAttack)
    {
        var harness = new HeadlessCombatHarness();
        harness.Encounter = harness.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = countdownMs };
        harness.Player = harness.Player!.Value with { InCombat = false };
        harness.Entities[0] = harness.Entities[0] with { InCombat = currentInCombat };
        harness.Entities.Add(harness.Entities[0] with { ObjectId = 8, InCombat = otherInCombat });
        var scheduler = new CombatScheduler();
        var rotation = new CountingRotation(Intent(11));

        harness.Execute(scheduler, new HarnessExecutionHost(), rotation);

        Assert.Equal(shouldAttack ? 1 : 0, rotation.Calls);
        Assert.Equal(shouldAttack ? 1 : 0, scheduler.Attempts.Count);
        Assert.Null(scheduler.LastWindow.PrePullOpenMs);
        Assert.False(scheduler.LastFrame.Encounter.InCombat);
        Assert.False(scheduler.LastFrame.Player.InCombat);
    }

    [Fact]
    public void CountdownWindowRunsPlansAndOnlyAcceptsPrePullFromResolvers()
    {
        var harness = new HeadlessCombatHarness();
        harness.Encounter = new EncounterSnapshot(false, null, 15_000, 1, null, DutyState.InProgress, null, false, true, false, null);
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "plan", "step");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));
        var planRotation = new PlanRotation([PlanStepResult.Execute(Intent(10))]);
        harness.Execute(scheduler, new HarnessExecutionHost(), planRotation);
        // 倒计时窗口视为战斗相关：Plan（opener）照常推进并提交。
        Assert.Single(scheduler.Attempts);

        // 同窗口内 Resolver 照常被调用，但它交出的意图只有显式声明 `PrePull` 的才落地。
        //
        // 谁该预拉、预拉哪一发，由 owner 从当帧事实决定；宿主只回答两件事：
        // 还在倒计时吗（`PrePullOpenMs` 非 null）、这一发声明了预拉吗。
        // 所以这里钉两件事：①lane 被问到了（`Calls == 1`，与"被静默跳过"截然不同）；
        // ②它交出的非预拉意图一发都没提交（`Attempts` 不增长）。
        var resolverRotation = new CountingRotation(Intent(11));
        harness.Execute(scheduler, new HarnessExecutionHost(), resolverRotation);
        Assert.Equal(1, resolverRotation.Calls);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void CountdownWindowAcceptsPrePullIntentButNotAPlainOne()
    {
        // 两个窗口一起钉，因为宿主对两者的待遇相同——这正是这条用例要守的语义。
        //
        // `PrePullOpenMs` 覆盖整个倒计时，不封顶在某个固定提前量：爆发药能提前几秒喝、
        // 武器技能只能压到最后一刻，两者的差别宿主看不见，判据在包的规划内核里。
        // 宿主只区分"声明了预拉"与"没声明"。
        var near = new HeadlessCombatHarness();
        near.Encounter = new EncounterSnapshot(false, null, 1_200, 1, null, DutyState.InProgress, null, false, true, false, null);
        var farOut = new HeadlessCombatHarness();
        farOut.Encounter = new EncounterSnapshot(false, null, 15_000, 1, null, DutyState.InProgress, null, false, true, false, null);

        // 非预拉：两个窗口都一颗不提交。
        var nearPlainScheduler = new CombatScheduler();
        var nearPlain = new CountingRotation(Intent(11));
        near.Execute(nearPlainScheduler, new HarnessExecutionHost(), nearPlain);
        Assert.Equal(1, nearPlain.Calls);
        Assert.Empty(nearPlainScheduler.Attempts);

        var farPlainScheduler = new CombatScheduler();
        var farPlain = new CountingRotation(Intent(11));
        farOut.Execute(farPlainScheduler, new HarnessExecutionHost(), farPlain);
        Assert.Equal(1, farPlain.Calls);
        Assert.Empty(farPlainScheduler.Attempts);

        // 预拉：两个窗口都放行——宿主不再替规划器决定"太早了"。
        var nearPrePullScheduler = new CombatScheduler();
        var nearPrePull = new CountingRotation(Intent(12) with { PrePull = true });
        near.Execute(nearPrePullScheduler, new HarnessExecutionHost(), nearPrePull);
        Assert.Equal(1, nearPrePull.Calls);
        Assert.Single(nearPrePullScheduler.Attempts);

        var farPrePullScheduler = new CombatScheduler();
        var farPrePull = new CountingRotation(Intent(13) with { PrePull = true });
        farOut.Execute(farPrePullScheduler, new HarnessExecutionHost(), farPrePull);
        Assert.Equal(1, farPrePull.Calls);
        Assert.Single(farPrePullScheduler.Attempts);
    }

    [Fact]
    public void ResolverPlanRequestActivatesPlanAndSequenceOwnsNextFrame()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "burst", "hit");
        var rotation = new TriggerPlanRotation(ResolverResult.RequestPlan(new("burst", "trigger")));
        // 帧 1：触发规则命中 → RequestPlan Accepted → 本帧不再出动作。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Empty(scheduler.Attempts);
        Assert.Contains(scheduler.Diagnostics, x => x == "Plan:burst:Accepted");
        // 帧 2：序列先于 resolver 推进并提交首步。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), new Host(), rotation, true, false), nowMs: 110);
        var attempt = Assert.Single(scheduler.Attempts);
        Assert.Equal(new("action-10"), attempt.ActionKey);
        // 帧 3：确认后序列完成。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(111), new Host(), rotation, true, false), [new(CombatEventKind.ActionEffect, 7, 10, 111, 1, 1)], 111);
        Assert.Equal(PlanState.Completed, scheduler.PlanState);
    }

    [Fact]
    public void BusyPlanRequestFallsThroughToSubsequentRules()
    {
        var scheduler = new CombatScheduler();
        RegisterPlan(scheduler, "burst", "hit");
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("burst", "test")));
        // 已有 plan 激活时触发规则 → Busy 结构化拒绝 → 同 lane 后续规则照常出动作。
        var rotation = new ScriptedRotation([new("trigger", ResolverLane.Ogcd), new("fallback", ResolverLane.Ogcd)],
        [
            ResolverResult.RequestPlan(new("burst", "trigger")),
            ResolverResult.Execute(Intent(11))
        ]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Contains(scheduler.Diagnostics, x => x == "Plan:burst:Busy");
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        var attempt = Assert.Single(scheduler.Attempts);
        Assert.Equal(new("action-11"), attempt.ActionKey);
    }

    [Fact]
    public void UnknownPlanRequestIsRejectedAndLaneContinues()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ScriptedRotation([new("trigger", ResolverLane.Ogcd), new("fallback", ResolverLane.Ogcd)],
        [
            ResolverResult.RequestPlan(new("missing", "trigger")),
            ResolverResult.Execute(Intent(11))
        ]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Contains(scheduler.Diagnostics, x => x == "Plan:missing:UnknownPlan");
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void ClosedWindowsSkipResolversAndFinalValidationIsRechecked()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new TestRotation(Intent(10));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, animationLock: 1000, casting: true), host, rotation, true, false));
        Assert.Equal(0, rotation.Calls);
        host.Validation = ContractErrorCode.WindowUnavailable;
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), host, rotation, true, false), nowMs: 101);
        Assert.Equal(ContractErrorCode.WindowUnavailable, scheduler.LastResult.ErrorCode);
        Assert.Empty(scheduler.Attempts);
    }

    [Fact]
    public void ResolverOrderingStopsLaneAndThrowingResolverIsSkipped()
    {
        var scheduler = new CombatScheduler();
        // 异常 resolver 在 registry 边界吞掉并视为 NoDecision，不 sticky 禁用，后续候选仍每帧尝试。
        var rotation = new ScriptedRotation(
            [new("first", ResolverLane.Ogcd), new("late", ResolverLane.Ogcd), new("last", ResolverLane.Ogcd)],
            [null, ResolverResult.StopLane, ResolverResult.Execute(Intent(20))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        Assert.Equal(2, rotation.Calls);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), new Host(), rotation, true, false), nowMs: 101);
        // results 数组跨帧消费：帧1 消耗 null(抛→NoDecision)+StopLane；帧2 消耗 Execute。
        Assert.Equal(["first", "late", "first"], rotation.Keys);
        Assert.Equal(3, rotation.Calls);
    }

    [Fact]
    public void PlanRequestsAndNamedCommandsHaveClosedOutcomes()
    {
        var scheduler = new CombatScheduler();
        var rotation = new NamedRotation();
        scheduler.InstallPublication(rotation);
        // plan 只能由 ACR 自己的代码按 plan key 请求——这里直接走那条内部路径；没有"按外部名字请求"的入口。
        Assert.Equal(PlanRequestResult.UnknownPlan, scheduler.RequestPlan(new("unknown-plan", "resolver")));
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("burst-plan", "resolver")));
        Assert.Equal(PlanRequestResult.Busy, scheduler.RequestPlan(new("burst-plan", "resolver")));
        WithFrame(frame =>
        {
            Assert.Equal(NamedCommandOutcome.Completed, scheduler.InvokeNamedCommand("complete", frame, rotation).Outcome);
            Assert.Equal(NamedCommandOutcome.Rejected, scheduler.InvokeNamedCommand("reject", frame, rotation).Outcome);
            Assert.Equal(NamedCommandOutcome.Rejected, scheduler.InvokeNamedCommand("request", frame, rotation).Outcome);
            // Execute 原样交回调用方去包装成 forced 请求（包装要用会话身份，调度器这里没有）。
            var execute = scheduler.InvokeNamedCommand("execute", frame, rotation);
            Assert.Equal(NamedCommandOutcome.Execute, execute.Outcome);
            Assert.Equal("burst-plan", execute.Intent.ActionKey.Value);
        });
        Assert.Throws<ArgumentException>(() => scheduler.InstallPublication(new DuplicateCommandRotation()));
        Assert.Equal(PlanRequestResult.Busy, scheduler.RequestPlan(new("burst-plan", "resolver")));
    }

    [Fact]
    public void NamedCommandsSurviveStopAndResume()
    {
        var scheduler = new CombatScheduler();
        var rotation = new NamedRotation();
        scheduler.InstallPublication(rotation);
        WithFrame(frame =>
        {
            scheduler.Stop(rotation, frame);
            scheduler.Resume();
            // 停止/恢复不换包，作者声明的命名命令仍然有效——作废队列不该顺手清掉命令名集合，
            // 否则绑到热键的命名命令会静默变成 no-op（全链路不报日志）。
            Assert.Equal(NamedCommandOutcome.Completed, scheduler.InvokeNamedCommand("complete", frame, rotation).Outcome);
        });
    }

    [Fact]
    public void UnloadPublicationClearsStateCancelsAttemptsAndAdvancesEpoch()
    {
        var scheduler = new CombatScheduler();
        var rotation = new NamedRotation();
        scheduler.InstallPublication(rotation);
        Assert.True(scheduler.RequestUtility(Intent(10)).Succeeded);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), null, true, false));
        var epoch = scheduler.Epoch;
        scheduler.UnloadPublication();
        Assert.Equal(epoch + 1, scheduler.Epoch);
        Assert.Equal(PlanRequestResult.UnknownPlan, scheduler.RequestPlan(new("burst-plan", "resolver")));
        Assert.Contains(scheduler.Attempts, x => x.State == ActionAttemptState.Cancelled);
    }

    [Fact]
    public void UtilityAndResolverSubmitAtMostOncePerFrameAndReentrancyIsBlocked()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        host.OnRequest = () => scheduler.RequestUtility(Intent(99));
        Assert.True(scheduler.RequestUtility(Intent(10)).Succeeded);
        Assert.False(scheduler.RequestUtility(Intent(11)).Succeeded);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, new TestRotation(Intent(12)), true, false));
        Assert.Equal(1, host.Requests);
        Assert.Single(scheduler.Attempts);
        Assert.True(scheduler.RequestUtility(Intent(13)).Succeeded);
    }

    [Fact]
    public void PauseStopResumeAndRestartPreserveLifecycleRules()
    {
        var scheduler = new CombatScheduler();
        var rotation = new EventRotation(Intent(10));
        scheduler.Enter(rotation);
        scheduler.Enter(rotation);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, true));
        Assert.Empty(scheduler.Attempts);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), new Host(), rotation, true, false), nowMs: 101);
        WithFrame(frame => { scheduler.Stop(rotation, frame); scheduler.Stop(rotation, frame); }, nowMs: 102);
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        var epoch = scheduler.Epoch;
        scheduler.Restart(rotation);
        scheduler.Restart(rotation);
        Assert.Equal(epoch + 1, scheduler.Epoch);
        // Stop 只投 Exit，Reset 不是独立时机，所以顺序里没有它。
        Assert.Equal(["Enter", "Submitted", "Cancelled", "Exit", "Enter"], rotation.Events);
    }

}
