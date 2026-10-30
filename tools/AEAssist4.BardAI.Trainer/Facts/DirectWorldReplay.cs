using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// B6 直接世界重放：不建调度器、不走 resolver，按记录时刻推进 world 后直接 `TryUseAction`。
/// 被拒就记原因，下一条仍按自己的记录时刻推进，不排队/不重试。
/// </summary>
public static class DirectWorldReplay
{
    public static Result Run(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        long? gcdDurationMs,
        long dotPhaseMs,
        int stepMs,
        SimulatedProcScript? procScript = null,
        bool probe = false,
        bool statusTimeline = false)
    {
        var world = TrainingWorld.Create(pullReady: true, gcdDurationMs);
        // B6 诊断：只在报告要读 buff 区间时打开；关着时世界不分配任何东西（默认关）。
        if (statusTimeline)
            world.EnableStatusTimeline();
        world.SetSchedule(schedule);
        world.SetDotTickPhase(dotPhaseMs);
        world.DeclareProcScript(procScript);
        var attempts = new List<Attempt>();
        var probes = new List<StatusProbe>();
        foreach (var row in parse.Actions.OrderBy(action => action.T))
        {
            if (!row.Mapped || row.Kind is not ("gcd" or "ogcd") || !TryResolveAction(row.Id, out var action))
            {
                attempts.Add(new Attempt(row.T, world.MonotonicTimeMs, (uint)Math.Max(0, row.Id),
                    row.Kind == "gcd" ? ResolverLane.Gcd : ResolverLane.Ogcd, false, "skipped"));
                continue;
            }

            var delta = row.T - world.MonotonicTimeMs;
            if (delta > 0)
                world.Advance(delta);
            var before = probe ? Snapshot(world) : [];
            ref readonly var definition = ref BardActions.Of(action);
            var target = definition.Target == ActionTargetCompatibility.Hostile
                ? ResolvedActionTarget.ForObjectId(TrainingWorld.MainTargetObjectId)
                : ResolvedActionTarget.ForObjectId(TrainingWorld.PartyMemberObjectId);
            var result = world.TryUseAction((uint)row.Id, ActionKind.Action, target);
            var queuedMs = 0L;
            if (!result.Succeeded && result.FailureReason?.Contains("当前不就绪", StringComparison.Ordinal) == true)
            {
                // **oGCD 不等 GCD 转好。** 它本来就插在 GCD 之间打，等 GCD 归零等于把每一个
                // 编织动作推到下一个 GCD 起点——症状是"日志里这一发明明就在 GCD 中间"，
                // 而重放把它记成"当前不就绪"。实测（m1s）：3558 自己的复唱只剩 25 ms，
                // 却因为 `max(gcd 1684, cd 25)` 超过 500 ms 的等待上限而被直接放弃。
                // 决定它能不能出手的是**动画锁与自己的复唱**，不是 GCD 剩余。
                var wait = row.Kind == "gcd"
                    ? (long)Math.Max(world.GetRemainingGCDMs(), world.GetCooldownMs((uint)row.Id))
                    : (long)Math.Max(world.AnimationLock, world.GetCooldownMs((uint)row.Id));
                if (wait is > 0 and <= 500)
                {
                    world.Advance(wait);
                    queuedMs = wait;
                    result = world.TryUseAction((uint)row.Id, ActionKind.Action, target);
                }
            }
            if (probe)
                probes.Add(new StatusProbe(row.T, world.MonotonicTimeMs, (uint)row.Id,
                    row.Kind == "gcd" ? ResolverLane.Gcd : ResolverLane.Ogcd, result.Succeeded, target.ObjectId,
                    before, Snapshot(world)));
            attempts.Add(new Attempt(row.T, world.MonotonicTimeMs, (uint)row.Id,
                row.Kind == "gcd" ? ResolverLane.Gcd : ResolverLane.Ogcd,
                result.Succeeded, result.Succeeded ? "accepted" : result.FailureReason ?? result.FailureKind.ToString(), queuedMs,
                target.ObjectId));
        }

        var tail = parse.DurationMs - world.MonotonicTimeMs;
        if (tail > 0)
            world.Advance(tail);
        return new Result(attempts, world.DamageLog, probes, world.StatusTimeline, world.TotalDamageDealt);
    }

    /// <summary>动作 id 是否在世界动作表里可执行；不可执行的 mapped cast 仍进 cast 分母，只记 `skipped`。</summary>
    public static bool IsExecutable(long actionId) => TryResolveAction(actionId, out _);

    private static bool TryResolveAction(long actionId, out BardAction action)
    {
        action = default;
        if (actionId is <= 0 or > uint.MaxValue)
            return false;
        return SimulatedActionSpecs.TryGetBardActionKey((uint)actionId, out var key)
               && BardActions.TryParseKey(key, out action);
    }

    private static StatusSample[] Snapshot(SimulatedCombatWorld world)
    {
        var buffer = new StatusSnapshot[128];
        if (!world.TryCopyStatuses(buffer, out var count))
            return [];
        var result = new List<StatusSample>(count);
        for (var index = 0; index < count; index++)
        {
            var status = buffer[index];
            if (status.StatusId is 1_200 or 1_201)
                result.Add(new StatusSample(status.StatusId, status.TargetObjectId, status.RemainingMs));
        }

        return result.ToArray();
    }

    public readonly record struct StatusSample(uint StatusId, ulong TargetObjectId, long? RemainingMs);

    public readonly record struct StatusProbe(
        long RecordedAtMs,
        long SubmittedAtMs,
        uint ActionId,
        ResolverLane Lane,
        bool Accepted,
        ulong TargetObjectId,
        IReadOnlyList<StatusSample> Before,
        IReadOnlyList<StatusSample> After);

    public readonly record struct Attempt(
        long RecordedAtMs,
        long SubmittedAtMs,
        uint ActionId,
        ResolverLane Lane,
        bool Accepted,
        string Reason,
        long QueuedMs = 0,
        ulong TargetObjectId = 0);

    public sealed record Result(
        IReadOnlyList<Attempt> Attempts,
        IReadOnlyList<DiagnosticDamageEvent> DamageLog,
        IReadOnlyList<StatusProbe> StatusProbes,
        IReadOnlyList<DiagnosticStatusEvent> StatusTimeline,
        long TotalDamageDealt);
}
