using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 直接世界重放：不建调度器、不走 resolver，按记录时刻推进 world 后直接 `TryUseAction`。
/// 被拒就记原因，下一条仍按自己的记录时刻推进；冷却差一点的由世界的 500 ms 队列收下
/// （见 `SimulatedCombatWorld.Queue.cs`），重放本身不重投。
/// </summary>
public static class DirectWorldReplay
{
    /// <summary>
    /// 世界队列的接受窗口。对账表按它给迟到定性：超过它的同动作投递算另起一发。
    /// </summary>
    public const long RequeueLimitMs = 500;

    public static Result Run(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        long? gcdDurationMs,
        long dotPhaseMs,
        int stepMs,
        SimulatedProcScript? procScript = null,
        bool statusTimeline = false,
        bool secondTarget = false,
        bool addTarget = false,
        IReadOnlyList<long>? addActors = null,
        long secondBossActorId = 0,
        IReadOnlyDictionary<long, uint>? actorGameIds = null,
        IReplayRowObserver? observer = null,
        ulong? procSeed = null)
    {
        var world = TrainingWorld.Create(
            pullReady: true,
            gcdDurationMs,
            secondTarget,
            addTarget,
            addActors?.Count ?? 0);
        // 诊断：只在报告要读 buff 区间时打开；关着时世界不分配任何东西（默认关）。
        if (statusTimeline)
            world.EnableStatusTimeline();
        world.SetSchedule(BindTimelineTargets(schedule, secondTarget, parse.BossActorId, secondBossActorId, actorGameIds));
        world.SetDotTickPhase(dotPhaseMs);
        world.DeclareProcScript(procScript);
        // 显式给了种子就覆盖世界默认种子（未给时逐位保持原行为）。
        if (procSeed is { } procSeedValue)
            world.DeclareProcSeed(procSeedValue);
        var attempts = new List<Attempt>();
        // 已排进世界队列、还没放出来的发；正常至多一条，列表是为了让"被下一发顶掉"能被观察到。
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
            // 只读观察点：推进与排队发刷新之后、提交动作之前（observer 为 null 时无任何效果）。
            observer?.BeforeRow(world, row);
            ref readonly var definition = ref BardActions.Of(action);
            var target = definition.Target == ActionTargetCompatibility.Hostile
                ? ResolvedActionTarget.ForObjectId(HostileTargetFor(row, secondTarget, addTarget, addActors))
                : ResolvedActionTarget.ForObjectId(TrainingWorld.PartyMemberObjectId);
            var result = world.TryUseAction((uint)row.Id, ActionKind.Action, target);
            // 冷却还差一点时世界自己收下这一发并在到点后放出（500 ms 队列语义，见
            // `SimulatedCombatWorld.Queue.cs`）。收下的这一发此刻还没执行，attempt 要等真正放出来时才记：
            // 记在请求时刻会让对账表读成"世界在这一刻打了"。
            var queued = result.Succeeded
                         && world.HasQueuedOnLane(row.Kind == "gcd")
                         && world.PeekQueuedActionIdOnLane(row.Kind == "gcd") == (uint)row.Id;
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
        // 到战斗结束还排在队列里没放出来的，如实记成"没打出去"，不补假时刻。目标必须跟着带上：
        // 漏了它，对账表会把"排进队列没放出来"读成"打在别的目标上"，两者的修法相反。
        foreach (var stranded in pending)
        {
            attempts.Add(new Attempt(stranded.RecordedAtMs, world.MonotonicTimeMs, stranded.ActionId,
                stranded.Lane, false, StrandedQueueReason, 0, stranded.TargetObjectId));
        }

        return new Result(attempts, world.DamageLog, world.StatusTimeline, world.TotalDamageDealt,
            world.QueuedFires);
    }

    /// <summary>
    /// "排进了队列、到战斗结束都没放出来"的拒绝理由原文。对账表靠它把这一档与真正的拒绝分开：
    /// 两者在 <see cref="Attempt.Accepted"/> 上长一样，修法却相反。
    /// </summary>
    public const string StrandedQueueReason = "queued but never fired before the fight ended";

    /// <summary>
    /// 把世界刚放出来的发转成 attempt。<see cref="Attempt.SubmittedAtMs"/> 取生效时刻、
    /// <see cref="Attempt.QueuedMs"/> 取请求到生效的差，都不是请求时刻。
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
                // 世界放出的一发必须有一条对应的请求记录；对不上说明 ledger 本身错了，不能猜一个补上。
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
    /// 这一发是不是明知存在、但有意不打的动作（见 <see cref="BardActions.DeliberatelyExcludedActionIds"/>）。
    /// 与"世界动作表里根本没这个 id"分开：前者是取舍，后者是表没对齐，两者都记 `skipped` 但原因串不同。
    /// </summary>
    public static bool IsDeliberatelyExcluded(long actionId) =>
        actionId is > 0 and <= uint.MaxValue
        && Array.IndexOf(BardActions.DeliberatelyExcludedActionIds, (uint)actionId) >= 0;

    /// <summary>
    /// 这一发是不是 DoT 施法（第一次铺或只续不铺都算）。判据直接读技能表，不抄 id 表。
    /// </summary>
    internal static bool AppliesDot(uint actionId)
    {
        var specs = BardActionTable.BardDefaults;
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
    /// 把时间轴里声明的目标绑到这条跑道实际铺出来的格子上。
    ///
    /// <para>
    /// 时间轴按 `DataId` 说"这是谁"，而训练跑道铺的是同一个木桩模板（DataId 全为 1），靠 DataId
    /// 一个也绑不上；绑不上就意味着目标级事实（可选中区间）进不了世界。对位按 actor 的实际角色，
    /// 不按声明顺序：`bossActorId` 的 gameID → 主目标格，`secondBossActorId` 的 gameID → 第二格，
    /// 因为 `HostileTargetFor` 已经把 `boss` / `boss2` 的行分别送到这两格。声明了这条跑道没铺的目标
    /// （第三个小怪、单 boss 副本）留着不绑——世界会自己新建实体，比"悄悄绑到主目标上"诚实。
    /// </para>
    /// <para>
    /// `internal` 是为了让 `ScenarioLandscape` 调用同一份实现去回答"目标级区间绑上了没有"。
    /// </para>
    /// </summary>
    internal static FightSchedule BindTimelineTargets(
        FightSchedule schedule,
        bool secondTarget,
        long bossActorId,
        long secondBossActorId,
        IReadOnlyDictionary<long, uint>? actorGameIds)
    {
        var targets = schedule.Timeline.Targets;
        if (targets.Count == 0 || actorGameIds is not { Count: > 0 })
            return schedule;

        var mainGameId = actorGameIds.TryGetValue(bossActorId, out var mainId) ? mainId : 0u;
        var secondGameId = secondTarget && actorGameIds.TryGetValue(secondBossActorId, out var secondId)
            ? secondId
            : 0u;
        if (mainGameId == 0 && secondGameId == 0)
            return schedule;

        var bound = new TimelineTarget[targets.Count];
        var changed = false;
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            if (target.ObjectId != 0)
            {
                bound[index] = target;
                continue;
            }

            if (mainGameId != 0 && target.DataId == mainGameId)
            {
                bound[index] = target.BindTo(TrainingWorld.MainTargetObjectId);
                changed = true;
                continue;
            }

            if (secondGameId != 0 && target.DataId == secondGameId)
            {
                bound[index] = target.BindTo(TrainingWorld.SecondaryTargetObjectId);
                changed = true;
                continue;
            }

            // 声明了一个这条跑道没铺的目标（第三个小怪、或只有一个 boss 的副本）：
            // 留着不绑。世界按 DataId 找不到就自己新建一个实体——那比"悄悄绑到主目标上"诚实，
            // 后者会把两份可选中区间叠成一团，而且没人能从读数里看出来。
            bound[index] = target;
        }

        if (!changed)
            return schedule;

        var timeline = schedule.Timeline;
        return schedule.WithTimeline(new TimelineSchedule(
            timeline.LengthMs,
            timeline.Segments,
            timeline.DotBlacklist,
            bound,
            timeline.BurstWindows));
    }

    /// <summary>
    /// 这一发敌对动作该落在哪个目标格：`boss2` → 第二 boss；`party` 上带真实 actor 的施法 → 对应小怪格；
    /// 其余 → 主目标。两个开关都为假时恒回主目标。
    /// </summary>
    /// <remarks>
    /// `party` 同时装着"小怪"与"环境落点"（负 targetID 的 AoE 哨兵），整体挪到第二落点会把
    /// 严格 cast 从 93.8 % 压到 76.6 %；`ActorTarget &gt; 0` 挡掉哨兵，表外 actor 走 DoT 族的第 0 格兜底。
    /// </remarks>
    internal static ulong HostileTargetFor(
        FflogsReferenceSequence.ActionRow row,
        bool secondTarget,
        bool addTarget = false,
        IReadOnlyList<long>? addActors = null)
    {
        if (secondTarget && string.Equals(row.Target, "boss2", StringComparison.Ordinal))
            return TrainingWorld.SecondaryTargetObjectId;

        // `party` 上的施法按日志里的真实 actor 找小怪格，不区分动作族：限制在 DoT 族会让
        // 两个 boss 同时不可选中时的 290 发 `16495`（`target=party`）全被送回主目标 7 并被世界拒收，
        // 而日志证明打的是小怪——错的是路由，不是世界。
        if (addTarget
            && string.Equals(row.Target, "party", StringComparison.Ordinal)
            && row.ActorTarget > 0
            && addActors is { Count: > 0 } routedActors)
        {
            for (var index = 0; index < routedActors.Count && index < TrainingWorld.AddTargetObjectIds.Length; index++)
            {
                if (routedActors[index] == row.ActorTarget)
                    return TrainingWorld.AddTargetObjectIds[index];
            }
        }

        if (addTarget
            && string.Equals(row.Target, "party", StringComparison.Ordinal)
            && row.Id is 7_406 or 7_407 or 3_560)
        {
            // DoT 族落在表外 actor 上时仍给第 0 格：已知残差，由 `dot.offTarget` 如实报出来。
            // 非 DoT 动作不借这一格——那会把本该打在 boss 上的普通 GCD 记到假目标头上。
            return TrainingWorld.AddTargetObjectId;
        }

        return TrainingWorld.MainTargetObjectId;
    }

    /// <summary>
    /// 这份日志需不需要小怪落点：当且仅当有单目标 DoT 施法被归成 `party`。由数据自己决定，
    /// 不按副本名硬编码——没有 add 的日志一发都不会命中。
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
    /// 这份日志需不需要第二个敌对落点：当且仅当有施法被归成 `boss2`（`ClassifyTarget` 用
    /// `actors.json` 的 `subType=Boss` 判的）。有一发落上去，单目标世界就只能把它算到主 boss 头上。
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
    {
        action = default;
        if (actionId is <= 0 or > uint.MaxValue)
            return false;
        return BardActionTable.TryGetBardActionKey((uint)actionId, out var key)
               && BardActions.TryParseKey(key, out action);
    }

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
        IReadOnlyList<DiagnosticStatusEvent> StatusTimeline,
        long TotalDamageDealt,
        IReadOnlyList<SimulatedCombatWorld.QueuedFire> QueuedFires);
}
