using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器测试的 rotation 替身（S16，13 个，从 `CombatSchedulerTests` 提出）。
//
// 基类是 `Rotation`：默认"每帧给同一个意图 + plan 永远 Wait"，其余 12 个各改一处行为
// （计数、按脚本吐 plan 步骤、抛异常、只 Wait、命名命令重复…）。**它们不是同一个替身的不同参数**——
// 每一条用的是一个具体的行为差异，合并成"一个可配置的 Rotation"会让"这条用例到底在测哪个差异"消失。

internal class TestRotation(ActionIntent intent) : IRotationCallbackHost
{
    public string Name => "test";
    public string Author => "test";
    public virtual IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", ResolverLane.Ogcd)];
    public int Calls { get; private set; }
    public virtual ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) { Calls++; return ResolverResult.Execute(intent); }
    public virtual PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) => PlanStepResult.Wait;
    public virtual LifecycleNoticeResult OnEnter() => LifecycleNoticeResult.Success;
    public virtual LifecycleNoticeResult OnExit() => LifecycleNoticeResult.Success;
    public virtual void OnUpdate(ICombatFrame frame, long epoch) { }
    public virtual void OnExecutionEvent(ExecutionEvent value, ICombatFrame frame) { }
    public void Dispose() { }
}

internal sealed class CountingRotation(ActionIntent intent) : TestRotation(intent)
{
    public int Updates { get; private set; }
    public override void OnUpdate(ICombatFrame frame, long epoch) => Updates++;
}

internal sealed class PlanRotation(IReadOnlyList<PlanStepResult> results, bool throws = false) : TestRotation(Intent(99))
{
    private int _index;
    public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
    public override PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
    {
        if (throws) throw new InvalidOperationException("test");
        return _index < results.Count ? results[_index++] : PlanStepResult.Wait;
    }
}

// 提交排序测试用：plan 那一步与 resolver 链**同时**给得出意图，才测得了"谁先出"。
// 副作用是两条脚本各自独立推进：plan 侧耗尽后一直等待，resolver 侧耗尽后不再决策。
internal sealed class PlanAndResolverRotation(
    IReadOnlyList<PlanStepResult> planResults,
    IReadOnlyList<ResolverResult> resolverResults) : TestRotation(Intent(99))
{
    private int _planIndex;
    private int _resolverIndex;
    public override IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", ResolverLane.Gcd)];
    public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        => _resolverIndex < resolverResults.Count ? resolverResults[_resolverIndex++] : ResolverResult.NoDecision;
    public override PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
        => _planIndex < planResults.Count ? planResults[_planIndex++] : PlanStepResult.Wait;
}

// 关闸测试用：plan 侧按脚本逐步给出结果，脚本耗尽后一直等待（让出本帧落到 resolver 上）；
// resolver 侧沿用基类行为（照常返回 Intent(99)），用来验证关闸是否也挡住了非 plan 路径。
internal sealed class ScriptedPlanRotation(IReadOnlyList<PlanStepResult> results, ResolverLane lane = ResolverLane.Ogcd) : TestRotation(Intent(99))
{
    private int _index;
    public override IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", lane)];
    public override PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
        => _index < results.Count ? results[_index++] : PlanStepResult.Wait;
}

internal sealed class CapturingPlanRotation(IReadOnlyList<PlanStepResult> results) : TestRotation(Intent(99))
{
    private int _index;
    public List<PlanInvocation> Invocations { get; } = [];
    public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
    public override PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) { Invocations.Add(invocation); return _index < results.Count ? results[_index++] : PlanStepResult.Wait; }
}

// 报出频率测试用：每帧都返回 Wait（等待型步骤的常态），只数 plan 回调次数。
// 注意别叫 `Calls`：基类 `Rotation.Calls` 数的是 resolver 调用，重名会把它藏起来。
internal sealed class WaitOnlyRotation() : TestRotation(Intent(99))
{
    public int PlanCalls { get; private set; }
    public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
    public override PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) { PlanCalls++; return PlanStepResult.Wait; }
}

// 触发规则路径用：resolver 首次调用返回脚本结果（RequestPlan），plan 推进首步出动作后完成。
internal sealed class TriggerPlanRotation(ResolverResult resolveResult) : TestRotation(Intent(0))
{
    private bool _triggered;
    private int _step;
    public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        if (_triggered)
            return ResolverResult.NoDecision;
        _triggered = true;
        return resolveResult;
    }
    public override PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
        => _step++ == 0 ? PlanStepResult.Execute(Intent(10)) : PlanStepResult.Complete;
}

internal sealed class ScriptedRotation(IReadOnlyList<ResolverRegistration> registrations, IReadOnlyList<ResolverResult?> results) : IRotationCallbackHost
{
    private int _index;
    public string Name => "scripted"; public string Author => "test";
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => registrations;
    public int Calls { get; private set; }
    public List<string> Keys { get; } = [];
    public ResolverResult Resolve(ICombatFrame frame, string key, long epoch) { Calls++; Keys.Add(key); var value = _index < results.Count ? results[_index++] : ResolverResult.NoDecision; return value ?? throw new InvalidOperationException("test"); }
    public void Dispose() { }
}

internal class NamedRotation : IRotationCallbackHost
{
    public string Name => "named"; public string Author => "test";
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("none", ResolverLane.Always)];
    public virtual IReadOnlyList<PlanDefinition> Plans => [PlanDefinition.Create("burst-plan", PlanKind.Sequence, PlanActivationPolicy.Explicit).WithSteps([new("step")]).WithCallback((_, _) => PlanStepResult.Wait)];
    public virtual IReadOnlyList<Command> NamedCommands => [new("complete"), new("reject"), new("request"), new("execute")];
    public ResolverResult Resolve(ICombatFrame frame, string key, long epoch) => ResolverResult.NoDecision;
    public NamedCommandResult InvokeNamedCommand(ICombatFrame frame, string name, long epoch) => name switch { "complete" => NamedCommandResult.Completed, "request" => NamedCommandResult.Request(new("burst-plan", "command")), "execute" => NamedCommandResult.Execute(new(new("burst-plan"), ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "command.execute")), _ => NamedCommandResult.Rejected };
    public void Dispose() { }
}

internal sealed class DuplicateCommandRotation : NamedRotation
{
    public override IReadOnlyList<Command> NamedCommands => [new("same"), new("same")];
}

internal sealed class EventRotation(ActionIntent intent) : TestRotation(intent)
{
    public List<string> Events { get; } = [];
    public override LifecycleNoticeResult OnEnter() { Events.Add("Enter"); return LifecycleNoticeResult.Success; }
    public override LifecycleNoticeResult OnExit() { Events.Add("Exit"); return LifecycleNoticeResult.Success; }
    public override void OnExecutionEvent(ExecutionEvent value, ICombatFrame frame) => Events.Add(value.AttemptState?.ToString() ?? value.Kind.ToString());
}

internal sealed class ThrowingUpdateRotation : TestRotation
{
    public ThrowingUpdateRotation() : base(Intent(10)) { }
    public int UpdateCalls { get; private set; }
    public override void OnUpdate(ICombatFrame frame, long epoch) { UpdateCalls++; throw new InvalidOperationException("test"); }
}
