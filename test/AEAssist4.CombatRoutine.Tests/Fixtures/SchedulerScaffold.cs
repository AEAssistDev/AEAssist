using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器测试的共用脚手架（S16）：造意图、造宿主状态、造一帧、注册 plan。
//
// 这些方法原先在 `CombatSchedulerTests` 与 `PlanProgressSequenceTests` 里各有一份，`Intent`/`State`/`WithFrame`
// 三者的形状完全相同，只有 `State` 的参数表宽窄不同——**取宽的**（scheduler 那份），窄的那边少传的参数
// 走同样的默认值，所以两个文件的调用点一行都不用改。
//
// 单个测试自己的替身（`AlwaysSelectingRotation` 之类）**不在这里**：它们各服务一个用例的语义，
// 合并会削弱覆盖（见 `S16` 卡的 review 第 2 条）。
//
// 调用方通过 `using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;` 拿到裸名字。
internal static class SchedulerScaffold
{
internal static (CombatScheduler Scheduler, Host Host, PlanRotation Rotation) PlanWithAttempt()
{
    var scheduler = new CombatScheduler();
    var host = new Host();
    var rotation = new PlanRotation([PlanStepResult.Execute(Intent(10)), PlanStepResult.Wait]);
    RegisterPlan(scheduler, "plan", "step");
    scheduler.RequestPlan(new("plan", "test"));
    WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
    return (scheduler, host, rotation);
}

internal static void RegisterPlan(CombatScheduler scheduler, string key, params string[] steps) => scheduler.RegisterPlans([PlanDefinition.Create(key, PlanKind.Sequence, PlanActivationPolicy.Explicit).WithSteps(steps.Select(x => new PlanStepDeclaration(x))).WithCallback((_, _) => PlanStepResult.Wait)]);
internal static ActionIntent Intent(uint id, ActionLane lane = ActionLane.Ogcd, WeaveTiming weave = WeaveTiming.Asap) => new(new($"action-{id}"), lane == ActionLane.Gcd ? ActionKind.Gcd : ActionKind.Ogcd, lane, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, Weave: weave, Source: "test");
internal static ActionIntent PotionIntent(uint id) => new(new($"action-{id}"), ActionKind.Potion, ActionLane.Ogcd, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, Source: "test");
// 道具快照：持有 + 复唱剩余（0 = 不在复唱）。
internal static ActionStateSnapshot ItemState(ActionCatalogKey key, long remainingMs) => new(
    key, Availability.Available, 30, 30, true, remainingMs <= 0, 30_000, remainingMs, null, null, null, null, null, null, null, ActionTargetCompatibility.Self);
internal static ExecutionHostState State(long now, float gcd = 1000, float animationLock = 0, bool casting = false, int maxWeaves = 2, bool allowTriple = false, float duration = 2500, long cycle = 1, float budget = 600) => new(now, 7, gcd, duration, animationLock, casting, maxWeaves, GcdCycle: cycle, AllowTripleWeave: allowTriple, WeaveLockBudgetMs: budget);
internal static void WithFrame(Action<CombatFrame> callback, IReadOnlyList<CombatEvent>? events = null, long nowMs = 100) => new CombatFramePublisher(new Source(events ?? [], nowMs), new TargetMemory(), eventCapacity: 16).TryPublish(callback);

// 带倒计时的帧：`Encounter.CountdownRemainingMs` 由调用方指定，用来驱动 opener 的 Countdown 激活路径
// 与步骤的倒计时偏移（`CountdownOffsetMs`）。倒计时结束传 null，与真机上"计时器不再上报"同形。
internal static void WithCountdownFrame(Action<CombatFrame> callback, long? countdownMs, long nowMs) => new CombatFramePublisher(new CountdownSource(nowMs, countdownMs), new TargetMemory(), eventCapacity: 16).TryPublish(callback);

// 带动作状态表的帧：道具的确认通道要看"复唱剩余"这一个事实，所以这里得真配一条采样条目。
internal static void WithItemFrame(Action<CombatFrame> callback, long nowMs, long itemCooldownMs)
{
    var publisher = new CombatFramePublisher(new ItemSource(nowMs, itemCooldownMs), new TargetMemory(), eventCapacity: 16);
    publisher.ConfigureActions([new ActionSamplerEntry(new("action-30"), 30, 3, (byte)ActionTargetCompatibility.Self, false)]);
    publisher.TryPublish(callback);
}
}
