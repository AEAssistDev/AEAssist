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
    /// <summary>
    /// 被拒之后最多等多久再投一次。这个值**同时是"晚到的执行还算不算这一发"的上界**：
    /// 超过它的同动作投递是后来另起的一发，不是被推后的这一发。对账表按它给迟到定性，
    /// 所以两处必须同源——否则 89 秒后的一次同动作施法会被算成"这一发晚了 89 秒"。
    /// </summary>
    public const long RequeueLimitMs = 500;

    public static Result Run(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        long? gcdDurationMs,
        long dotPhaseMs,
        int stepMs,
        SimulatedProcScript? procScript = null,
        bool probe = false,
        bool statusTimeline = false,
        bool secondTarget = false,
        bool addTarget = false,
        IReadOnlyList<long>? addActors = null)
    {
        var world = TrainingWorld.Create(
            pullReady: true,
            gcdDurationMs,
            secondTarget,
            addTarget,
            addActors?.Count ?? 0);
        // B6 诊断：只在报告要读 buff 区间时打开；关着时世界不分配任何东西（默认关）。
        if (statusTimeline)
            world.EnableStatusTimeline();
        world.SetSchedule(schedule);
        world.SetDotTickPhase(dotPhaseMs);
        world.DeclareProcScript(procScript);
        var attempts = new List<Attempt>();
        var probes = new List<StatusProbe>();
        // 已排进队列、还没有真正放出来的那些发。世界的队列只有一格，所以这里正常情况下至多一条；
        // 用列表是因为"排进去的一发在放出来之前就被下一个动作顶掉"这件事必须能被观察到，不能静默丢。
        var pending = new List<PendingAttempt>();
        var firesSeen = 0;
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
            FlushQueuedFires(world, attempts, pending, ref firesSeen);
            var before = probe ? Snapshot(world) : [];
            ref readonly var definition = ref BardActions.Of(action);
            var target = definition.Target == ActionTargetCompatibility.Hostile
                ? ResolvedActionTarget.ForObjectId(HostileTargetFor(row, secondTarget, addTarget, addActors))
                : ResolvedActionTarget.ForObjectId(TrainingWorld.PartyMemberObjectId);
            var result = world.TryUseAction((uint)row.Id, ActionKind.Action, target);
            // 冷却还差一点时**世界自己收下这一发**（500 ms 队列语义，见 `SimulatedCombatWorld.Queue.cs`），
            // 到点再放出来。重放因此**不再推时钟重投**：那种近似会让同一发在账上出现两次
            //（一次 `unmatchedLog`、一次 `unmatchedWorld`），而且推出多少取决于预算而不是日志。
            //
            // 收下的那一发**此刻还没有执行**，所以它的 attempt 要等到真正放出来时才记：
            // 记在请求时刻会让对账表读成"世界在这一刻打了"，而实际生效的时刻是放出那一刻。
            var queued = result.Succeeded
                         && world.HasQueuedOnLane(row.Kind == "gcd")
                         && world.PeekQueuedActionIdOnLane(row.Kind == "gcd") == (uint)row.Id;
            if (probe)
                probes.Add(new StatusProbe(row.T, world.MonotonicTimeMs, (uint)row.Id,
                    row.Kind == "gcd" ? ResolverLane.Gcd : ResolverLane.Ogcd, result.Succeeded, target.ObjectId,
                    before, Snapshot(world)));
            if (queued)
            {
                pending.Add(new PendingAttempt(row.T, (uint)row.Id,
                    row.Kind == "gcd" ? ResolverLane.Gcd : ResolverLane.Ogcd, target.ObjectId));
            }
            else
            {
                attempts.Add(new Attempt(row.T, world.MonotonicTimeMs, (uint)row.Id,
                    row.Kind == "gcd" ? ResolverLane.Gcd : ResolverLane.Ogcd,
                    result.Succeeded,
                    result.Succeeded ? "accepted" : result.FailureReason ?? result.FailureKind.ToString(), 0,
                    target.ObjectId));
            }
        }

        var tail = parse.DurationMs - world.MonotonicTimeMs;
        if (tail > 0)
            world.Advance(tail);
        FlushQueuedFires(world, attempts, pending, ref firesSeen);
        // 到战斗结束还排在队列里没放出来的，如实记成"没打出去"，不补一个假时刻。
        // 目标必须跟着带上：漏了它，对账表会把"排进队列但没放出来"读成"打在别的目标上"，
        // 那是两个修法完全不同的缺口（排程 vs 路由）。
        foreach (var stranded in pending)
        {
            attempts.Add(new Attempt(stranded.RecordedAtMs, world.MonotonicTimeMs, stranded.ActionId,
                stranded.Lane, false, StrandedQueueReason, 0, stranded.TargetObjectId));
        }

        return new Result(attempts, world.DamageLog, probes, world.StatusTimeline, world.TotalDamageDealt,
            world.QueuedFires);
    }

    /// <summary>
    /// "排进了队列、到战斗结束都没放出来"这条拒绝理由的原文。对账表要靠它把这一档与真正的拒绝分开
    /// ——两者在 <see cref="Attempt.Accepted"/> 上长一样，修法却相反。
    /// </summary>
    public const string StrandedQueueReason = "queued but never fired before the fight ended";

    /// <summary>
    /// 把世界刚刚放出来的那些发转成 attempt。<see cref="Attempt.SubmittedAtMs"/> 取**真正生效的时刻**，
    /// <see cref="Attempt.QueuedMs"/> 取"请求到生效"的差——两者都是对账表要读的时刻，不能拿请求时刻顶替。
    /// </summary>
    private static void FlushQueuedFires(
        SimulatedCombatWorld world,
        List<Attempt> attempts,
        List<PendingAttempt> pending,
        ref int firesSeen)
    {
        var fires = world.QueuedFires;
        for (; firesSeen < fires.Count; firesSeen++)
        {
            var fire = fires[firesSeen];
            var index = pending.FindIndex(item => item.ActionId == fire.ActionId);
            if (index < 0)
            {
                // 世界放出的一发必须有一条对应的请求记录；对不上说明账本身错了，不能猜一个补上。
                continue;
            }

            var request = pending[index];
            pending.RemoveAt(index);
            attempts.Add(new Attempt(request.RecordedAtMs, fire.FireAtMs, fire.ActionId, request.Lane,
                fire.Succeeded, fire.Succeeded ? "accepted" : fire.FailureReason ?? "queued fire failed",
                Math.Max(0L, fire.FireAtMs - request.RecordedAtMs), request.TargetObjectId, fire.Blocker));
        }
    }

    // 排进队列、还没放出来的一发：日志里那一发的记录时刻、动作、车道、目标。
    private readonly record struct PendingAttempt(long RecordedAtMs, uint ActionId, ResolverLane Lane, ulong TargetObjectId);

    /// <summary>动作 id 是否在世界动作表里可执行；不可执行的 mapped cast 仍进 cast 分母，只记 `skipped`。</summary>
    public static bool IsExecutable(long actionId) => TryResolveAction(actionId, out _);

    /// <summary>
    /// 这一发是不是 DoT 施法（第一次铺或只续不铺都算）。
    ///
    /// <para>
    /// 它们丢一发的代价与别的动作不同：`3560`（Iron Jaws）的两条 DoT 是 `RefreshOnly`，目标身上没有
    /// 时它**什么也不挂**；`7406`/`7407` 是第一次铺。任何一个被拒导致 DoT 断档之后，续的那一类
    /// 整场都在空转。`DirectWorldReplay` 的重排队因此对这类动作额外补上「只被动画锁挡住」的情形
    /// （见 `Run` 里的 `wait &lt;= 0` 分支）。
    /// </para>
    ///
    /// <para>
    /// 判据直接读技能表，不抄 id 表——抄件的失效方式很隐蔽（换了表它还照样通过）。
    /// </para>
    /// </summary>
    internal static bool AppliesDot(uint actionId)
    {
        var specs = SimulatedActionSpecs.BardDefaults;
        for (var index = 0; index < specs.Count; index++)
        {
            if (specs[index].ActionId != actionId || specs[index].AppliedStatuses is not { } statuses)
                continue;
            for (var slot = 0; slot < statuses.Count; slot++)
            {
                if (FidelityLogData.IsDot(statuses[slot].StatusId))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 这一发敌对动作该落在哪个目标格。
    ///
    /// <para>
    /// 三档：`boss2` → 第二 boss；`party` 上的**单目标 DoT** → 小怪格；其余 → 主目标。
    /// </para>
    /// <para>
    /// **小怪这一档只对 `7406`/`7407`/`3560` 开。** `party` 同时装着"小怪"与"环境落点"
    /// （负 targetID 的 AoE 哨兵），2026-10-31 第一次尝试把 `party` 整体挪到第二落点，代价是
    /// 严格 cast 93.8 % → 76.6 %。但 AoE 打小怪本来就该由主目标代表，而**单目标 DoT 不可能
    /// 落在 AoE 哨兵上**——实测 20 份 m2s：`party` 上的 DoT 施法 309 条全正 id（`dotNeg=0`）。
    /// 所以对这一族不存在歧义，只对它开口子。
    /// </para>
    /// <para>
    /// 两个开关都为假时恒回主目标：单目标跑道没有别的格可落。
    /// </para>
    /// </summary>
    internal static ulong HostileTargetFor(
        FflogsReferenceSequence.ActionRow row,
        bool secondTarget,
        bool addTarget = false,
        IReadOnlyList<long>? addActors = null)
    {
        if (secondTarget && string.Equals(row.Target, "boss2", StringComparison.Ordinal))
            return TrainingWorld.SecondaryTargetObjectId;
        if (addTarget
            && string.Equals(row.Target, "party", StringComparison.Ordinal)
            && row.Id is 7_406 or 7_407 or 3_560)
        {
            // 有逐 actor 的落点表时按**日志里的真实 actor** 分配：同一个 parse 里三个不同的小怪
            // 各占一格，而不是全塞进第 0 格（那是 add 之间互相合并，§5.2 第 6 条禁止）。
            if (addActors is { Count: > 0 } actors && row.ActorTarget > 0)
            {
                for (var index = 0; index < actors.Count && index < TrainingWorld.AddTargetObjectIds.Length; index++)
                {
                    if (actors[index] == row.ActorTarget)
                        return TrainingWorld.AddTargetObjectIds[index];
                }

                // 表外的 actor（该 parse 第 4 个及以后的小怪）仍落第 0 格：这是**已知残差**，
                // 由 `dot.offTarget` 如实报出来，而不是悄悄算作通过。
            }

            return TrainingWorld.AddTargetObjectId;
        }

        return TrainingWorld.MainTargetObjectId;
    }

    /// <summary>
    /// 这份日志需不需要小怪落点：**当且仅当**有单目标 DoT 施法被归成 `party`。
    ///
    /// <para>
    /// 与 <see cref="NeedsSecondTarget"/> 同一条原则——由数据自己决定，不按副本名硬编码。没有 add 的
    /// 日志一发都不会命中，单目标跑道因此完全不受影响。
    /// </para>
    /// </summary>
    public static bool NeedsAddTarget(FflogsReferenceSequence parse)
    {
        foreach (var row in parse.Actions)
        {
            if (row.Id is 7_406 or 7_407 or 3_560
                && string.Equals(row.Target, "party", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 这份日志需不需要第二个敌对落点：**当且仅当**有施法被归成 `boss2`。
    ///
    /// <para>
    /// 由数据自己决定，而不是按副本名硬编码：`boss2` 是 `ClassifyTarget` 用 `actors.json` 的
    /// `subType=Boss` 判出来的，没有第二个 boss 的日志一份都不会有。反过来，只要有一发落在
    /// 第二个 boss 上，单目标世界里它无处可去，就只能被算到主 boss 头上——那正是要避免的事。
    /// </para>
    /// </summary>
    public static bool NeedsSecondTarget(FflogsReferenceSequence parse)
    {
        foreach (var row in parse.Actions)
        {
            if (string.Equals(row.Target, "boss2", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool TryResolveAction(long actionId, out BardAction action)
    {        action = default;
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
        ulong TargetObjectId = 0,
        SimulatedCombatWorld.QueueBlocker Blocker = SimulatedCombatWorld.QueueBlocker.None);

    public sealed record Result(
        IReadOnlyList<Attempt> Attempts,
        IReadOnlyList<DiagnosticDamageEvent> DamageLog,
        IReadOnlyList<StatusProbe> StatusProbes,
        IReadOnlyList<DiagnosticStatusEvent> StatusTimeline,
        long TotalDamageDealt,
        IReadOnlyList<SimulatedCombatWorld.QueuedFire> QueuedFires);
}
