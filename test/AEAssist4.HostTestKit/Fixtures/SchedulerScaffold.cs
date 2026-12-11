using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器测试共用脚手架：构造意图、宿主状态、单帧快照与 plan 注册。
// 调用方通过 `using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;` 直接引用。
public static class SchedulerScaffold
{
public static (CombatScheduler Scheduler, Host Host, PlanRotation Rotation) PlanWithAttempt()
{
    var scheduler = new CombatScheduler();
    var host = new Host();
    var rotation = new PlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Wait]);
    RegisterPlan(scheduler, "plan", "step");
    scheduler.RequestPlan(new("plan", "test"));
    WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
    return (scheduler, host, rotation);
}

public static void RegisterPlan(CombatScheduler scheduler, string key, params string[] steps) => scheduler.RegisterPlans([PlanDefinition.Create(key, PlanKind.Sequence, PlanActivationPolicy.Explicit).WithSteps(steps.Select(x => new PlanStepDeclaration(x))).WithCallback((_, _) => PlanStepResult.Wait)]);
public static ActionIntent Intent(uint id, ActionLane lane = ActionLane.Ogcd, WeaveTiming weave = WeaveTiming.Asap) => new(new($"action-{id}"), lane == ActionLane.Gcd ? ActionKind.Gcd : ActionKind.Ogcd, lane, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, Weave: weave, Source: "test");
public static ActionIntent PotionIntent(uint id) => new(new($"action-{id}"), ActionKind.Potion, ActionLane.Ogcd, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, Source: "test");
// 道具快照：持有 + 复唱剩余（0 = 不在复唱）。
public static ActionStateSnapshot ItemState(ActionCatalogKey key, long remainingMs) => new(
    key, Availability.Available, 30, 30, true, remainingMs <= 0, 30_000, remainingMs, null, null, null, null, null, null, null, ActionTargetCompatibility.Self);
public static ExecutionHostState State(long now, float gcd = 1000, float animationLock = 0, bool casting = false, int maxWeaves = 2, bool allowTriple = false, float duration = 2500, long cycle = 1, float budget = 600) => new(now, 7, gcd, duration, animationLock, casting, maxWeaves, GcdCycle: cycle, AllowTripleWeave: allowTriple, WeaveLockBudgetMs: budget);
public static void WithFrame(Action<CombatFrame> callback, IReadOnlyList<CombatEvent>? events = null, long nowMs = 100) => new CombatFramePublisher(new Source(events ?? [], nowMs), new TargetMemory(), eventCapacity: 16).TryPublish(callback);

// 带倒计时的帧：`Encounter.CountdownRemainingMs` 由调用方指定，用来驱动 opener 的 Countdown 激活路径
// 与步骤的倒计时偏移（`CountdownOffsetMs`）。倒计时结束传 null，与真机上"计时器不再上报"同形。
public static void WithCountdownFrame(Action<CombatFrame> callback, long? countdownMs, long nowMs) => new CombatFramePublisher(new CountdownSource(nowMs, countdownMs), new TargetMemory(), eventCapacity: 16).TryPublish(callback);

// 带动作状态表的帧：道具的确认通道要看"复唱剩余"这一个事实，所以这里得真配一条采样条目。
public static void WithItemFrame(Action<CombatFrame> callback, long nowMs, long itemCooldownMs)
{
    var publisher = new CombatFramePublisher(new ItemSource(nowMs, itemCooldownMs), new TargetMemory(), eventCapacity: 16);
    publisher.ConfigureActions([new ActionSamplerEntry(new("action-30"), 30, 3, (byte)ActionTargetCompatibility.Self, false)]);
    publisher.TryPublish(callback);
}
}
