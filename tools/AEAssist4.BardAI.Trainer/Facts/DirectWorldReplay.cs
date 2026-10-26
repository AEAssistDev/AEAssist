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
        world.SetDotTickPhaseForDiagnostics(dotPhaseMs);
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
                var wait = (long)Math.Max(world.GetRemainingGCDMs(), world.GetCooldownMs((uint)row.Id));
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
                result.Succeeded, result.Succeeded ? "accepted" : result.FailureReason ?? result.FailureKind.ToString(), queuedMs));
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
        long QueuedMs = 0);

    public sealed record Result(
        IReadOnlyList<Attempt> Attempts,
        IReadOnlyList<DiagnosticDamageEvent> DamageLog,
        IReadOnlyList<StatusProbe> StatusProbes,
        IReadOnlyList<DiagnosticStatusEvent> StatusTimeline,
        long TotalDamageDealt);
}
