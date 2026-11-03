using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// `ActivePlan.ProgressSequence` 的语义是"**真有进展**"，不是"这一帧被处理过"。
//
// 判据（2026-10-18，`acr-combat-overlay` Task 4）：`ExecuteSelected` 是"这一帧选中了这一步"，
// 它**不算**进展。真机日志 `Output/Release/AEAssist4/Log/Log-2026101715.log`（17 分钟、4632 行）
// 里 `ACR plan:` 有 1009 行，其中同一个等待中的步骤 `08.raging-strikes#7 last=ExecuteSelected`
// 就占 249 行 / 2.4 秒——每帧一条。成因不是"在哪里探测"，而是"什么算进展"：
// 一个 GCD 步骤的意图在 GCD 没进排队窗口时会被提交门挡回来（`CombatScheduler.SelectIntent`
// 的 window-blocked 分支只 `return default`，不 `Fail`），于是它每帧都重新被选中、
// 每帧记一条 `ExecuteSelected`，而步骤本身一步没动。
//
// 代价不只是日志长：诊断环形缓冲只有 128 条，1.2 秒就被冲干净，出问题时打开面板
// 看到的永远只有最近一秒。
//
// 三条网各钉一件事：①选中不算进展、但历史序号照旧 +1；②确认这种**真**迁移不许被一起吞掉；
// ③迁移探测器的报出频率跟着降到"一件事一行"。
public sealed class PlanProgressSequenceTests
{
    // ① 一个"每帧都被选中、但一帧都没推进"的步骤连跑 30 帧：
    //    `ProgressSequence` 一步都不许走，而 `TransitionSequence` 照旧 +30。
    //
    //    两个序号是两件事：`TransitionSequence` 是**历史条目的序号**（连 `Waited` 也 +1，
    //    是"最近 64 条迁移"那份环形历史的编号），`ProgressSequence` 才是"有没有进展"。
    //    改之前这里 progress 也 +30（`ExecuteSelected` 被算成进展），所以两条断言都红。
    [Fact]
    public void AnExecuteSelectedStepDoesNotCountAsProgress()
    {
        const int frames = 30;
        var scheduler = new CombatScheduler();
        RegisterSingleStepPlan(scheduler);
        var rotation = new AlwaysSelectingRotation(Intent(30, ActionLane.Gcd));
        var host = new Host();
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));

        // 第一帧把 plan 激活起来（`Activated` 是**真**进展，所以它是基线的一部分，不是被测对象）。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 2_000), host, rotation, true, false), nowMs: 100);
        var progressBefore = scheduler.ActivePlanProgressSequence;
        var transitionBefore = scheduler.ActivePlanTransitionSequence;
        var planCallsBefore = rotation.PlanCalls;
        Assert.True(progressBefore > 0, $"the activation itself must count as progress: {progressBefore}");
        Assert.Equal(PlanState.Active, scheduler.PlanState);

        var nowMs = 116L;
        for (var index = 0; index < frames; index++)
        {
            var at = nowMs;
            WithFrame(frame => scheduler.ExecuteFrame(frame, State(at, gcd: 2_000), host, rotation, true, false), nowMs: at);
            nowMs += 16;
        }

        // 回调每帧都被调：步骤确实在重评，不是"没跑到"，而是"跑了没进展"。
        Assert.Equal(planCallsBefore + frames, rotation.PlanCalls);
        Assert.Equal(PlanState.Active, scheduler.PlanState);
        Assert.Equal(0, scheduler.ActivePlanSnapshot!.Value.RetryCount);
        // 进展一步都没走——这 30 帧里唯一的迁移是 `ExecuteSelected`。
        Assert.Equal(progressBefore, scheduler.ActivePlanProgressSequence);
        // 而历史序号照旧 +30：它是历史条目的编号，不是"有没有进展"。
        Assert.Equal(transitionBefore + frames, scheduler.ActivePlanTransitionSequence);
    }

    // ② 别为了降噪把真实迁移一起吞掉：服务器确认必须照旧推进进展序号。
    //
    // 这条是①的反向钉子。只把 `ExecuteSelected` 移出比较集就够了，但"顺手把 `Confirmed` 也降级"
    // 这类改动会让 plan 的所有推进在日志里消失——那时①照样绿，而排查的人什么都看不见。
    [Fact]
    public void AConfirmedStepStillCounts()
    {
        var scheduler = new CombatScheduler();
        scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit)
            .WithSteps([new("01.first"), new("02.second")])
            .WithCallback((_, _) => PlanStepResult.Wait)]);
        var rotation = new ScriptedStepsRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Wait]);
        var host = new Host();
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));

        // 帧 1：首步给出意图、提交成功（尝试绑定）。帧 2：服务器确认这一发 → 步骤推进到第二步。
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), nowMs: 100);
        var beforeConfirm = scheduler.ActivePlanProgressSequence;
        Assert.Equal("01.first", scheduler.ActivePlanSnapshot!.Value.StepKey);

        var confirmation = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), host, rotation, true, false), [confirmation], 110);

        // 确认这一步迁移本身就值 +1（它把步骤推到了下一步，没有人能说它不是进展）。
        Assert.Equal(beforeConfirm + 1, scheduler.ActivePlanProgressSequence);
        // 行尾的 `last=` 也钉住种类：这一次进展必须自称 Confirmed，别被后续的 `Waited` 顶掉。
        Assert.Contains(scheduler.Diagnostics, x => x.Contains("last=Confirmed", StringComparison.Ordinal));
        Assert.Equal("02.second", scheduler.ActivePlanSnapshot!.Value.StepKey);
    }

    // ③ 真机形状的报出频率：一个等待中的步骤连跑 30 帧，迁移探测最多产出 1 条 `ACR plan:`，
    //    且 `ProgressSequence` 未变。
    //
    //    这一条钉的是**面板**（诊断环形缓冲读的就是这些记录）：128 条的缓冲一旦按帧率写入，
    //    任何一次"卡住不动"都会把出事前那几秒冲掉。改之前这里 31 条（激活 + 30 个选中帧），
    //    改之后只剩激活那一条。
    [Fact]
    public void ConsecutiveExecuteSelectedEmitsASinglePlanLine()
    {
        const int frames = 30;
        var scheduler = new CombatScheduler();
        RegisterSingleStepPlan(scheduler);
        var rotation = new AlwaysSelectingRotation(Intent(30, ActionLane.Gcd));
        var host = new Host();
        Assert.Equal(PlanRequestResult.Accepted, scheduler.RequestPlan(new("plan", "test")));

        var nowMs = 100L;
        for (var index = 0; index < frames; index++)
        {
            var at = nowMs;
            WithFrame(frame => scheduler.ExecuteFrame(frame, State(at, gcd: 2_000), host, rotation, true, false), nowMs: at);
            nowMs += 16;
        }

        Assert.Equal(frames, rotation.PlanCalls);
        Assert.Single(scheduler.Diagnostics);
        Assert.Equal(1, scheduler.Diagnostics.Count(x => x.StartsWith("ACR plan:", StringComparison.Ordinal)));
        // 行尾的 `last=` 现在只报"让 progress 走到这个值的那一次迁移"——它不再可能是 `ExecuteSelected`。
        Assert.Contains("last=Activated", scheduler.Diagnostics[0], StringComparison.Ordinal);
        Assert.Equal(1, scheduler.ActivePlanProgressSequence);
    }

    private static void RegisterSingleStepPlan(CombatScheduler scheduler)
        => scheduler.RegisterPlans([PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit)
            .WithSteps([new("step")])
            .WithCallback((_, _) => PlanStepResult.Wait)]);



    // 每帧都给同一个意图、从不推进也不完成：一个"被选中但不推进"的步骤的形状。
    private sealed class AlwaysSelectingRotation(ActionIntent intent) : IRotationCallbackHost
    {
        public string Name => "test";
        public string Author => "test";
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", ResolverLane.Ogcd)];
        public int PlanCalls { get; private set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) { PlanCalls++; return PlanStepResult.Execute(intent); }
        public void Dispose() { }
    }

    private sealed class ScriptedStepsRotation(IReadOnlyList<PlanStepResult> results) : IRotationCallbackHost
    {
        private int _index;
        public string Name => "test";
        public string Author => "test";
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", ResolverLane.Ogcd)];
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
            => _index < results.Count ? results[_index++] : PlanStepResult.Wait;
        public void Dispose() { }
    }
}
