using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **B4 执行回路**：方案按绝对时刻逐帧执行。
///
/// <para>
/// 这一组测试要回答的是计划 P5 第 1 项 ⑤ 那个悬了很久的问题：
/// "缓存方案以 `now=0` 为锚、重规划从第 0 步开始，两者在时间上不可组合"。
/// 结论是**可组合**，但前提是执行方式对着**活状态**逐步问，而不是把整条方案重放。
/// 所以每条测试都在制造"方案建好之后时间已经走过一段"的局面。
/// </para>
/// </summary>
public sealed class PlanExecutionLoopTests
{
    private const long Horizon = 30_000;

    private static BardPlanningKernel NewKernel() => new(Horizon);

    private static PlannerState StartWithTarget()
    {
        var kernel = NewKernel();
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));
        return start;
    }

    // 一条最小的、必定可用的方案：一个动作步。
    private static PlanCacheEntry EntryWith(PlannerState anchor, params PlanStep[] steps) =>
        new(anchor.Versions, steps, anchor.NowMs, Horizon, 0f);

    /// <summary>
    /// **时间已经走过一段之后，方案里剩下的动作步仍然能执行。**
    ///
    /// <para>
    /// 这是"可组合"的最小证据。旧实现把方案当剧本从 `now=0` 重放，于是活状态的时间
    /// 一旦超过方案起点就再也对不上；而回路只问"游标处那一步，此刻还能不能做"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnActionStepBuiltAtZeroStillExecutesAgainstALaterLiveState()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        // 找一条在起点合法、且在当前时刻仍然合法的真实动作。
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(anchor, buffer, out _);
        var action = default(PlanAction);
        var found = false;
        for (var index = 0; index < count && !found; index++)
        {
            if (buffer[index].IsWait)
                continue;
            if (kernel.IsLegal(anchor, buffer[index], out _))
            {
                action = buffer[index];
                found = true;
            }
        }

        Assert.True(found, "the bard candidate domain must contain at least one legal non-wait action at the start");

        var steps = new[] { PlanStep.FromAction(action) };
        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, steps));

        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        // 活状态：时间推进了 900ms（不止一个动画锁），标量都没变，版本也不变。
        var live = anchor;
        live.AdvanceTo(900);

        var report = loop.Step(live, anchor.Versions, out var next);

        Assert.True(
            report.Outcome == PlanLoopOutcome.ExecutedAction,
            $"expected the pending action to execute against the live state, got {report.Outcome} "
            + $"(drill={PlanDrill.Describe(report.Drill)}, reason={report.ReplanReason.Describe()})");
        Assert.True(next.NowMs >= live.NowMs, "executing an action may never move time backwards");
        Assert.True(loop.StepsExecuted == 1, "one step executed");
    }

    /// <summary>
    /// **落在过去的推进步被跳过，而不是被执行。**
    ///
    /// <para>
    /// 这是旧实现撞上的那个坑：`steps[1]` 是 `advance->600` 而此刻已经 1500，
    /// 内核正确地拒绝"推进到过去"。跳过它**不是**假装执行过——它要结算的被动事件
    /// 已经由现实结算了。跳过的数目必须如实记下，否则"时间锚旧了"这件事没有读数。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvancesThatHaveAlreadyPassedAreSkippedAndCounted()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        // 造一条 [advance(600), advance(1200)] 的尾部；两步都已经落在 1500 之前。
        var steps = new[]
        {
            PlanStep.Advance(600),
            PlanStep.Advance(1_200)
        };

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, steps));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        var live = anchor;
        live.AdvanceTo(1_500);

        var report = loop.Step(live, anchor.Versions, out _);

        // 两步都落在过去 ⇒ 没有可执行的剩余步 ⇒ 要重新产出方案（正常到期，不是异常）。
        Assert.True(
            report.NeedsPlan,
            $"a plan whose every remaining step is in the past must ask for a new plan, got {report.Outcome}");
        Assert.True(
            loop.SkippedAdvances == 2,
            $"both passed advances must be counted as skipped, got {loop.SkippedAdvances}");
        Assert.True(
            report.Drill == PlanDrillKind.None,
            $"skipping stale advances is not an exception, got drill={PlanDrill.Describe(report.Drill)}");
    }

    /// <summary>
    /// **推进步的时刻挪了就必须重规划，而不是照着旧的推进。**
    ///
    /// <para>
    /// 判据是 `!=`。只拒"更晚"会放过**唯一要紧的方向**——世界前进后重新导出的事件时刻会早于
    /// 方案记的那个，而那时后续每一步都会在错误的时刻上被验证。
    /// </para>
    /// </summary>
    [Fact]
    public void AnAdvanceWhoseInstantMovedAsksForANewPlan()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        // 先问内核此刻真正的下一个事件在哪一刻，然后故意记成一个不同的值。
        Assert.True(
            kernel.AdvanceToNextEvent(anchor, Horizon, out var realNext, out var realDue),
            "the bard kernel must expose at least one event within the horizon at the start state");
        Assert.True(realNext.NowMs > anchor.NowMs, "an advance must move time forward");

        var wrongAtMs = realDue.DueAtMs + 1;
        var steps = new[] { PlanStep.Advance(wrongAtMs) };

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, steps));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        var report = loop.Step(anchor, anchor.Versions, out var next);

        Assert.True(report.NeedsPlan, $"a moved advance instant must force a replan, got {report.Outcome}");
        Assert.True(
            report.Drill == PlanDrillKind.LateArrival,
            $"a moved advance is a late-arrival symptom, got {PlanDrill.Describe(report.Drill)}");
        Assert.True(next.NowMs == anchor.NowMs, "a refused advance must not move the caller's state");
        Assert.True(loop.StepsExecuted == 0, "nothing was executed");
    }

    /// <summary>
    /// **在途的动作让这一帧空转，而不是触发重规划。**
    ///
    /// <para>
    /// 这一条守的是一个具体的坏循环：在途时重规划会产出另一条同样以它开头的方案，
    /// 再次撞上在途，每帧一次，直到它生效。读数上只表现为掉帧。
    /// </para>
    /// </summary>
    [Fact]
    public void AnInFlightActionMakesTheFrameWaitInsteadOfReplanning()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(anchor, buffer, out _);
        var action = default(PlanAction);
        var found = false;
        for (var index = 0; index < count && !found; index++)
        {
            if (!buffer[index].IsWait && kernel.IsLegal(anchor, buffer[index], out _))
            {
                action = buffer[index];
                found = true;
            }
        }

        Assert.True(found, "need a legal action to submit");

        var ledger = new PlanExecutionLedger();
        ledger.Record(PlanExecutionRecord.OnSubmitted(action, attemptId: 1, submittedAtMs: 0));

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, PlanStep.FromAction(action)));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0, ledger);

        var report = loop.Step(anchor, anchor.Versions, out var next);

        Assert.True(
            report.IsWaiting,
            $"an in-flight action must make the loop wait, got {report.Outcome} "
            + $"(reason={report.ReplanReason.Describe()})");
        Assert.False(report.NeedsPlan, "waiting must never ask for a new plan");
        Assert.True(loop.ReplanRequests == 0, "waiting must not count as a replan request");
        Assert.True(loop.StepsExecuted == 0, "waiting executes nothing");
        Assert.True(next.NowMs == anchor.NowMs, "waiting must not move the caller's state");
    }

    /// <summary>
    /// **`SkippedSteps` 必须把本帧跳过的推进步带上，不能恒为 0。**
    ///
    /// <para>
    /// 评审指出两处同形状的问题：`SkippedSteps` 在 `StepAdvance`/`StepAction` 的所有
    /// 返回路径上都写死 0（于是"为什么需要这一格"那段文档描述的是一个不存在的行为），
    /// 且当同一帧既跳过了过去的推进步、又落到 `Waiting` 时，报告写 0 而
    /// `SkippedAdvances` 已经累加——同一帧的两个读数自相矛盾。
    /// </para>
    /// <para>
    /// 这条测试同时钉两件事：跳过计数**会**出现在报告里，且**与累计读数一致**。
    /// 光断言累计读数（既有的 `AdvancesThatHaveAlreadyPassedAreSkippedAndCounted`）
    /// 抓不到"报告里恒为 0"这个缺陷，因为那两处读数走的是不同字段。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReportedSkipCountMatchesTheRunningTotal()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        // 与 `AdvancesThatHaveAlreadyPassedAreSkippedAndCounted` 同形的尾部，
        // 但**后面留一步**，于是对齐之后仍有可执行的步可以走到底。
        var steps = new[]
        {
            PlanStep.Advance(600),
            PlanStep.Advance(1_200),
            PlanStep.FromAction(PlanAction.Wait(2_000))
        };

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, steps));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        // 两条推进步都已经落在 1200 之前。
        var live = anchor;
        live.AdvanceTo(1_200);

        var report = loop.Step(live, anchor.Versions, out _);

        Assert.True(
            report.SkippedSteps == loop.SkippedAdvances,
            $"the report says {report.SkippedSteps} skipped but the running total says "
            + $"{loop.SkippedAdvances}; the two readings must agree within one frame");
        Assert.True(
            report.SkippedSteps == 2,
            $"both passed advances must be reported as skipped, got {report.SkippedSteps}");
    }

    /// <summary>
    /// **游标前的步不会被执行第二次。**
    ///
    /// <para>
    /// 没有游标时，"首个动作是否合法"会被反复检查——而首步执行完之后它仍然留在数组里，
    /// 于是下一帧会去执行一个已经放过的动作。这是缓存那一轮修过的同一个错，
    /// 在执行回路上会以"同一个技能连放两发"的形式出现。
    /// </para>
    /// </summary>
    [Fact]
    public void ExecutedStepsAreNotExecutedTwice()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(anchor, buffer, out _);
        var action = default(PlanAction);
        var found = false;
        for (var index = 0; index < count && !found; index++)
        {
            if (!buffer[index].IsWait && kernel.IsLegal(anchor, buffer[index], out _))
            {
                action = buffer[index];
                found = true;
            }
        }

        Assert.True(found, "need a legal action");

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, PlanStep.FromAction(action)));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        var first = loop.Step(anchor, anchor.Versions, out var afterFirst);
        Assert.True(first.Outcome == PlanLoopOutcome.ExecutedAction, $"first step must execute, got {first.Outcome}");

        // 第二帧：游标已经越过唯一的一步，没有剩余步 ⇒ 要求新方案，而不是重放同一步。
        var second = loop.Step(afterFirst, afterFirst.Versions, out _);
        Assert.True(
            second.NeedsPlan,
            $"a consumed plan must ask for a new one rather than replaying it, got {second.Outcome}");
        Assert.True(loop.StepsExecuted == 1, $"exactly one step must have been executed, got {loop.StepsExecuted}");
    }

    /// <summary>
    /// **越过视界就不再执行。**
    ///
    /// <para>
    /// 越过视界不是异常，是正常到期：方案的意图只覆盖到那个时刻，之后的事它没有说过。
    /// </para>
    /// </summary>
    [Fact]
    public void APlanPastItsHorizonAsksForANewOneWithoutDrilling()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        var cache = new PlanReplanCache();
        cache.Store(new PlanCacheEntry(
            anchor.Versions, [PlanStep.Advance(600)], BuiltAtMs: 0, HorizonMs: 1_000, Score: 0f));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        var live = anchor;
        live.AdvanceTo(1_000);

        var report = loop.Step(live, anchor.Versions, out _);

        Assert.True(report.NeedsPlan, $"a plan past its horizon must ask for a new one, got {report.Outcome}");
        Assert.True(
            report.Drill == PlanDrillKind.None,
            $"horizon expiry is normal, not a drill, got {PlanDrill.Describe(report.Drill)}");
        Assert.True(
            report.ReplanReason is PlanReplanReason.StalePlan or PlanReplanReason.StateChanged,
            $"the reason must be recorded, got {report.ReplanReason.Describe()}");
    }

    /// <summary>
    /// **观测滞后时这一帧既不能执行也不能重算**：要求重读。
    ///
    /// <para>
    /// 这是演练处置 `Reobserve` 的**生产落点**。在此之前 `PlanDrill.ResponseOf` 没有调用者，
    /// 所以"五种演练各有处置"只是查表查对了。
    /// </para>
    /// <para>
    /// 为什么不能折成 `NeedsPlan`：重算要付一次搜索的钱，而搜索拿到的还是同一份旧观测，
    /// 于是下一帧仍然滞后、仍然重算——每一帧一次，直到观测追上。读数上只表现为帧率下降。
    /// </para>
    /// </summary>
    [Fact]
    public void AStaleObservationRefusesToDecideRatherThanReplanning()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, PlanStep.Advance(600)));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        // 观测比现在旧 5 秒，允许值 100ms ⇒ 判滞后。
        var stale = new PlanDrillObservation(
            ObservedAtMs: 0, NowMs: 5_000, AllowedLagMs: 100,
            ActionArrivedLate: false, SubmissionRejected: false,
            ControlChangedSincePlan: false, ModelLoadRefused: false);

        var report = loop.Step(anchor, anchor.Versions, out _, in stale);

        Assert.True(report.NeedsReobserve, $"a stale observation must ask for a reobserve, got {report.Outcome}");
        Assert.True(
            report.Drill == PlanDrillKind.StateLag,
            $"the drill must be state-lag, got {PlanDrill.Describe(report.Drill)}");
        Assert.True(loop.ReobserveRequests == 1, $"the reobserve must be counted, got {loop.ReobserveRequests}");
        Assert.True(loop.ReplanRequests == 0, $"a reobserve must not be charged as a replan, got {loop.ReplanRequests}");
        Assert.True(loop.StepsExecuted == 0, $"a stale observation must not execute anything, got {loop.StepsExecuted}");
    }

    /// <summary>
    /// **控制面变了就作废整份方案，而不是只报"要重算"。**
    ///
    /// <para>
    /// 差别是实打实的：只报 `NeedsPlan` 会把旧条目留在缓存里，而缓存键里的约束分量
    /// 只要调用方漏传一次就会把它放回来——那时它会继续执行一个"已经不许打"的方案。
    /// </para>
    /// </summary>
    [Fact]
    public void AControlChangeDiscardsTheCachedPlanInsteadOfKeepingIt()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, PlanStep.Advance(600)));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        var control = new PlanDrillObservation(
            ObservedAtMs: 0, NowMs: 0, AllowedLagMs: 0,
            ActionArrivedLate: false, SubmissionRejected: false,
            ControlChangedSincePlan: true, ModelLoadRefused: false);

        var report = loop.Step(anchor, anchor.Versions, out _, in control);

        Assert.True(report.NeedsPlan, $"a control change must ask for a new plan, got {report.Outcome}");
        Assert.True(
            report.Drill == PlanDrillKind.ControlChanged,
            $"the drill must be control-changed, got {PlanDrill.Describe(report.Drill)}");
        Assert.True(
            report.ReplanReason == PlanReplanReason.ConstraintsChanged,
            $"the reason must be constraint-driven, got {report.ReplanReason.Describe()}");
        Assert.False(cache.HasEntry, "a control change must clear the cached plan, not just flag it");
    }

    /// <summary>
    /// **不传观测时行为与从前逐位相同**：滞后检查默认关闭。
    ///
    /// <para>
    /// 这条测试钉的是默认值语义：`PlanDrillObservation` 的默认值让 `AllowedLagMs = 0`
    /// 命中 `IsLagging` 的第一道守卫，于是"不传"等于"不检查"，而不是"检查且判定已滞后"。
    /// 后者会让所有既有调用点在升级后突然拒绝执行。
    /// </para>
    /// <para>
    /// 断言只钉"没有被滞后挡住"而不钉"执行成功"：这条夹具里的推进步是手写的 600，
    /// 而内核现在报的机制边界不是 600，所以它会正常地落到 `NeedsPlan`（`LateArrival`）。
    /// 把 `Executed` 写进断言就变成了在测另一件事——那条路径由
    /// <see cref="AdvancesThatHaveAlreadyPassedAreSkippedAndCounted"/> 与
    /// <see cref="AnAdvanceWhoseInstantMovedAsksForANewPlan"/> 分别覆盖。
    /// </para>
    /// </summary>
    [Fact]
    public void TheDefaultObservationDisablesTheLagCheckRatherThanFailingIt()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        var cache = new PlanReplanCache();
        cache.Store(EntryWith(anchor, PlanStep.Advance(600)));
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs: 0);

        var report = loop.Step(anchor, anchor.Versions, out _);

        Assert.False(report.NeedsReobserve, $"the default observation must not stall on lag, got {report.Outcome}");
        Assert.True(loop.ReobserveRequests == 0, $"the default observation must not reobserve, got {loop.ReobserveRequests}");
        Assert.True(
            report.Drill != PlanDrillKind.StateLag,
            $"the default observation must never be read as lag, got {PlanDrill.Describe(report.Drill)}");
    }

    /// <summary>
    /// **方案是不是"证完了"，必须跟着方案一起过缓存边界。**
    ///
    /// <para>
    /// 这条测试钉的是一个曾经整条链都缺的东西：`PlanDeadline.Result` 里明明有
    /// `StopReason` 与 `IsIncumbent`，但 `PlanCacheEntry` 装不下它们，于是搜索交出方案的那一刻
    /// 这件事就丢了——执行方只能把"缓存里有条目"读成"我们知道最优方案"。
    /// </para>
    /// <para>
    /// 三组判据：
    /// </para>
    /// <list type="number">
    /// <item><description>暂定方案：执行**成功**（它照样可执行），但报告 `IsProvisional`，
    /// 且计数落在暂定那一栏；</description></item>
    /// <item><description>证完方案：同样的步、同样的状态，报告 `IsConclusive`；</description></item>
    /// <item><description>默认值：手工构造、不带这个字段的条目必须被读成暂定——
    /// "没有声明"绝不能默认成"证完了"。</description></item>
    /// <item><description>没执行的那一帧两个读数都不动。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TheConclusionTravelsWithThePlanInsteadOfBeingLostAtTheCacheBoundary()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(anchor, buffer, out _);
        var action = default(PlanAction);
        var found = false;
        for (var index = 0; index < count && !found; index++)
        {
            if (buffer[index].IsWait)
                continue;
            if (kernel.IsLegal(anchor, buffer[index], out _))
            {
                action = buffer[index];
                found = true;
            }
        }

        Assert.True(found, "the bard candidate domain must contain at least one legal non-wait action at the start");

        var steps = new[] { PlanStep.FromAction(action) };

        // ① 暂定方案：**能执行**，但报暂定。
        var provisionalCache = new PlanReplanCache();
        provisionalCache.Store(EntryWith(anchor, steps) with { IsConclusive = false });
        var provisionalLoop = new PlanExecutionLoop(kernel, provisionalCache, staleAfterMs: 0);
        var provisional = provisionalLoop.Step(anchor, anchor.Versions, out _);

        Assert.True(
            provisional.Outcome == PlanLoopOutcome.ExecutedAction,
            $"a provisional plan is still executable, got {provisional.Outcome}");
        Assert.True(provisional.IsProvisional, "the executed plan was provisional and the report must say so");
        Assert.False(provisional.IsConclusive, "a provisional plan must never be reported as conclusive");
        Assert.Equal(1, provisionalLoop.ProvisionalExecutions);
        Assert.Equal(0, provisionalLoop.ConclusiveExecutions);

        // ② 证完方案：同一个动作、同一个状态，只有这一位不同。
        var conclusiveCache = new PlanReplanCache();
        conclusiveCache.Store(EntryWith(anchor, steps) with { IsConclusive = true });
        var conclusiveLoop = new PlanExecutionLoop(kernel, conclusiveCache, staleAfterMs: 0);
        var conclusive = conclusiveLoop.Step(anchor, anchor.Versions, out _);

        Assert.True(
            conclusive.Outcome == PlanLoopOutcome.ExecutedAction,
            $"a conclusive plan must execute the same way, got {conclusive.Outcome}");
        Assert.True(conclusive.IsConclusive, "the executed plan was conclusive and the report must say so");
        Assert.False(conclusive.IsProvisional, "a conclusive plan must not be reported as provisional");
        Assert.Equal(1, conclusiveLoop.ConclusiveExecutions);
        Assert.Equal(0, conclusiveLoop.ProvisionalExecutions);

        // ③ 默认值取**不安全的那一侧不能自动成立**：不带这个字段 ⇒ 暂定。
        //
        // 必须用**构造函数**取默认值，不能用 `default(PlanCacheEntry)`：后者是结构体零值，
        // 属性初始化器根本不参与，于是它恒为 `false`——那条断言在默认值被改成 `true` 时
        // 仍然通过。第一次就是这么写的，变异 C 直接把这件事暴露了出来。
        Assert.False(
            EntryWith(anchor, steps).IsConclusive,
            "an entry built without naming a conclusion must never read as conclusive");

        // 下面这条是**文档性断言**，不是判据：结构体零值绕过属性初始化器，把它写成
        // `= true` 也不会让这条变红。留着是为了把"零值语义"写下来，
        // 真正的守护是上面走构造函数那条。
        Assert.False(default(PlanCacheEntry).IsConclusive, "an unset entry must never read as conclusive");

        // ④ 没执行的那一帧不拿任何方案下结论 ⇒ 两个读数都不动，且 `IsProvisional` 报 false。
        //
        // `IsProvisional` 那半条曾经是错的：它写成 `!IsConclusive`，于是一个**什么都没做**
        // 的帧会被报成"执行了一个暂定方案"。而调用方最可能拿它做的就是计数或告警。
        var idleCache = new PlanReplanCache();
        var idleLoop = new PlanExecutionLoop(kernel, idleCache, staleAfterMs: 0);
        var idle = idleLoop.Step(anchor, anchor.Versions, out _);
        Assert.True(idle.NeedsPlan, $"an empty cache must ask for a plan, got {idle.Outcome}");
        Assert.False(idle.IsConclusive, "a frame that executed nothing must not claim a conclusion");
        Assert.False(idle.IsProvisional, "a frame that executed nothing must not claim a provisional plan either");
        Assert.Equal(0, idleLoop.ProvisionalExecutions + idleLoop.ConclusiveExecutions);
    }

    /// <summary>
    /// **推进步也带结论档**——这条补的是上一个提交里的一处死代码。
    ///
    /// <para>
    /// `StepAdvance` 里把 `entry.IsConclusive` 接到两处（报告的 `IsConclusive` 与
    /// `RecordConclusion`），但上一条测试只用 `PlanStep.FromAction`，一次 `Advance` 都没执行。
    /// 独立评审（4/6）用三次变异证明了后果：advance 路径的**报告位**改成 `false`
    /// 单测全绿、CLI 读数逐位不变；advance 路径的**记账**改成 `RecordConclusion(false)`
    /// 单测仍全绿。也就是说那两处接线当时是死代码。
    /// </para>
    /// <para>
    /// 修法是照 action 那条的形状补一条，用真实的推进步：
    /// 暂定/证完两侧各执行一次 `ExecutedAdvance`，并分别断言报告位与计数。
    /// </para>
    /// </summary>
    [Fact]
    public void AnAdvanceStepAlsoCarriesTheConclusionAcrossTheCacheBoundary()
    {
        var kernel = NewKernel();
        var anchor = StartWithTarget();

        // 用内核真实的下一事件时刻建推进步，而不是手写一个数——
        // 手写会在内核的事件边界改变时静默失效，那时这条测试仍绿但什么也没证明。
        Assert.True(
            kernel.AdvanceToNextEvent(anchor, Horizon, out var realNext, out var realDue),
            "the bard kernel must expose at least one event within the horizon at the start state");
        var steps = new[] { PlanStep.Advance(realDue.DueAtMs) };

        // ① 暂定方案的推进步：执行成功，报告位与计数都落在暂定那一栏。
        var provisionalCache = new PlanReplanCache();
        provisionalCache.Store(EntryWith(anchor, steps) with { IsConclusive = false });
        var provisionalLoop = new PlanExecutionLoop(kernel, provisionalCache, staleAfterMs: 0);
        var provisional = provisionalLoop.Step(anchor, anchor.Versions, out var provisionalNext);

        Assert.True(
            provisional.Outcome == PlanLoopOutcome.ExecutedAdvance,
            $"a provisional advance is still executable, got {provisional.Outcome}");
        Assert.True(provisionalNext.NowMs > anchor.NowMs, "an executed advance must move time forward");
        Assert.True(provisional.IsProvisional, "the executed advance was provisional and the report must say so");
        Assert.False(provisional.IsConclusive, "a provisional advance must never be reported as conclusive");
        Assert.Equal(1, provisionalLoop.ProvisionalExecutions);
        Assert.Equal(0, provisionalLoop.ConclusiveExecutions);

        // ② 证完方案的推进步：同一步、同一状态，只有这一位不同。
        var conclusiveCache = new PlanReplanCache();
        conclusiveCache.Store(EntryWith(anchor, steps) with { IsConclusive = true });
        var conclusiveLoop = new PlanExecutionLoop(kernel, conclusiveCache, staleAfterMs: 0);
        var conclusive = conclusiveLoop.Step(anchor, anchor.Versions, out _);

        Assert.True(
            conclusive.Outcome == PlanLoopOutcome.ExecutedAdvance,
            $"a conclusive advance must execute the same way, got {conclusive.Outcome}");
        Assert.True(conclusive.IsConclusive, "the executed advance was conclusive and the report must say so");
        Assert.False(conclusive.IsProvisional, "a conclusive advance must not be reported as provisional");
        Assert.Equal(1, conclusiveLoop.ConclusiveExecutions);
        Assert.Equal(0, conclusiveLoop.ProvisionalExecutions);

        // ③ 两个累计数与 `StepsExecuted` 必须对得上。这条等式此前没有任何机械守护，
        // 而它正是"等待帧不脱钩"与"每条执行路径都记账"两件事合起来的判据。
        Assert.Equal(
            conclusiveLoop.StepsExecuted,
            conclusiveLoop.ConclusiveExecutions + conclusiveLoop.ProvisionalExecutions);
    }

    /// <summary>
    /// **晚到演练：一条真实搜索产出的方案，因为时间轴变了而失效。**
    ///
    /// <para>
    /// 这是计划 P5 第 4 项 (c) 那条悬了很久的缺口。此前 `LateArrival` 的两条出口
    /// 只有**手搓**的方案在测（见 <see cref="AnAdvanceWhoseInstantMovedAsksForANewPlan"/>），
    /// 而手搓的方案证明不了"真实搜索会走到需要重新对齐的那一刻"。
    /// </para>
    /// <para>
    /// 现在能构造了，因为时间轴事件有了消费者：起点里写一条 `Damage @ +600`，
    /// 它就成了推进路径上的第一站 `DamageTaken@600`（早于 `GcdReady@5000`），
    /// 于是搜索产出的方案**首步就是 `advance(600)`**。
    /// 再把那一刻挪到 700 —— 世界变了，但调用方声明的版本没跟上，这正是"晚到"的字面意思。
    /// </para>
    /// <para>
    /// <b>为什么不改 `Versions`。</b> 若"时间轴变了"同时让 `declared.EnvironmentVersion` 变了，
    /// `Step` 的 ② 会先判 `EnvironmentChanged` 并重算，`StepAdvance` **根本走不到**，
    /// 这条测试就退化成在测触发器。所以声明必须保持不变——那才是"没人告诉我世界变了"。
    /// </para>
    /// </summary>
    [Fact]
    public void ARealPlanWhoseTimelineMovedIsReportedAsALateArrival()
    {
        const long ShortHorizon = 12_000;
        var kernel = new BardPlanningKernel(ShortHorizon);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        // 一条已知的伤害事件，落在视界内且早于 GCD 就绪那一刻。
        start.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.Damage,
            AtMs = start.NowMs + 600,
            Subject = PlanTargetId.None,
            Stamp = PlanFactStamp.Observed,
        };
        start.TimelineEventCount = 1;

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];

        // 时钟必须**会到期**：`FakeClock` 默认的 `MicrosecondsPerRead = 0` 让预算永不到期，
        // 于是在这个规模上搜索会一直跑下去（实测过的坑，不是推测）。
        var deadline = PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 20 }, 1_000_000);
        var result = PlanDeadlineSearch.Run(
            kernel, start, ShortHorizon, deadline, maxDepth: 12,
            (state, horizon) => kernel.EstimateReturnToGo(state, horizon),
            candidateBuffer);

        Assert.True(result.HasPlan, $"the fixture must produce a plan, got {result.StopReason}");

        // 夹具的前提：首步必须就是那一刻。不成立的话这条测试什么也没证明，所以要显式断言。
        var first = result.Steps[0];
        Assert.True(
            first.IsAdvance && first.AdvancedToMs == 600,
            $"the fixture needs the timeline event as the first station, got {first}");

        var steps = new PlanStep[result.StepCount];
        result.Steps.CopyTo(steps.AsSpan());
        var entry = new PlanCacheEntry(
            start.Versions, steps, start.NowMs, ShortHorizon, result.Score);

        // ① 反向守护：时间轴不动时，同一条方案照常执行 —— 否则"改了才报晚到"
        //    可能只是"任何推进都报晚到"。
        var unchangedCache = new PlanReplanCache();
        unchangedCache.Store(entry);
        var unchangedLoop = new PlanExecutionLoop(kernel, unchangedCache, staleAfterMs: 0);
        var unchanged = unchangedLoop.Step(start, start.Versions, out var movedOn);

        Assert.True(
            unchanged.Outcome == PlanLoopOutcome.ExecutedAdvance,
            $"an unchanged timeline must let the advance through, got {unchanged.Outcome}");
        Assert.True(unchanged.Drill == PlanDrillKind.None, "nothing drilled on an unchanged timeline");
        Assert.Equal(600L, movedOn.NowMs);

        // ② 把那一刻挪到 700，`NowMs` 与 `Versions` 都不动。
        var shifted = start;
        shifted.TimelineEvents[0].AtMs = start.NowMs + 700;

        var shiftedCache = new PlanReplanCache();
        shiftedCache.Store(entry);
        var shiftedLoop = new PlanExecutionLoop(kernel, shiftedCache, staleAfterMs: 0);
        var report = shiftedLoop.Step(shifted, start.Versions, out var held);

        Assert.True(report.NeedsPlan, $"a moved timeline station must force a replan, got {report.Outcome}");
        Assert.True(
            report.ReplanReason == PlanReplanReason.StalePlan,
            $"a moved station is a stale plan, got {report.ReplanReason.Describe()}");
        Assert.True(
            report.Drill == PlanDrillKind.LateArrival,
            $"a moved timeline station is a late arrival, got {PlanDrill.Describe(report.Drill)}");
        Assert.Equal(shifted.NowMs, held.NowMs);
        Assert.Equal(0, shiftedLoop.StepsExecuted);

        // ③ **反方向也要查**：那一刻挪到 500（比方案记的**更早**）。
        //
        // 这一组守的是 `StepAdvance` 里 `!=` 与 `>` 的区别。若写成 `>`，
        // "事件提前"会被静默放过：`500 > 600` 为假 ⇒ 照常执行 ⇒ 后续每一步
        // 都在错误的时刻上被验证。那正是那行注释写着"唯一要紧的方向"的原因，
        // 而只测 600→700 时 `>` 与 `!=` 行为相同，测不出这个区别。
        var early = start;
        early.TimelineEvents[0].AtMs = start.NowMs + 500;

        var earlyCache = new PlanReplanCache();
        earlyCache.Store(entry);
        var earlyLoop = new PlanExecutionLoop(kernel, earlyCache, staleAfterMs: 0);
        var earlyReport = earlyLoop.Step(early, start.Versions, out var earlyHeld);

        Assert.True(
            earlyReport.Drill == PlanDrillKind.LateArrival,
            $"an earlier station is also a late arrival, got {PlanDrill.Describe(earlyReport.Drill)}");
        Assert.Equal(early.NowMs, earlyHeld.NowMs);
    }
}
