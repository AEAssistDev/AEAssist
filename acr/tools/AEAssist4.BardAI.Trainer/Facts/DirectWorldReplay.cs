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
/// 被拒就记原因，下一条仍按自己的记录时刻推进，不排队/不重试。
/// </summary>
public static class DirectWorldReplay
{
    /// <summary>
    /// 被拒之后最多等多久再投一次。这个值同时是"晚到的执行还算不算这一发"的上界：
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
        // 天花板的 CRN 接缝：显式给了种子就覆盖世界默认种子（未给时逐位保持原行为）。
        if (procSeed is { } procSeedValue)
            world.DeclareProcSeed(procSeedValue);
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
            // R 读数的只读观察点：推进与排队发刷新之后、提交动作之前（observer 为 null 时无任何效果）。
            observer?.BeforeRow(world, row);
            var before = probe ? Snapshot(world) : [];
            ref readonly var definition = ref BardActions.Of(action);
            var target = definition.Target == ActionTargetCompatibility.Hostile
                ? ResolvedActionTarget.ForObjectId(HostileTargetFor(row, secondTarget, addTarget, addActors))
                : ResolvedActionTarget.ForObjectId(TrainingWorld.PartyMemberObjectId);
            var result = world.TryUseAction((uint)row.Id, ActionKind.Action, target);
            // 冷却还差一点时世界自己收下这一发（500 ms 队列语义，见 `SimulatedCombatWorld.Queue.cs`），
            // 到点再放出来。重放因此不再推时钟重投：那种近似会让同一发在账上出现两次
            //（一次 `unmatchedLog`、一次 `unmatchedWorld`），而且推出多少取决于预算而不是日志。
            //
            // 收下的那一发此刻还没有执行，所以它的 attempt 要等到真正放出来时才记：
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
    /// 把世界刚刚放出来的那些发转成 attempt。<see cref="Attempt.SubmittedAtMs"/> 取真正生效的时刻，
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
                // 世界放出的一发必须有一条对应的请求记录；对不上说明ledger身错了，不能猜一个补上。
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
    /// 这一发是不是我们明知存在、但有意不打的动作（见
    /// <see cref="BardActions.DeliberatelyExcludedActionIds"/>）。
    ///
    /// <para>
    /// 与"世界动作表里根本没这个 id"分开：前者是我们做出的取舍，后者是表没对齐。两者都记
    /// `skipped`、都留在 cast 分母里，但报告里的原因串不同——否则将来有人看到"跳过 6 发"
    /// 会以为缺口是漏配，然后花时间去加一个决定过不要的动作。
    /// </para>
    /// </summary>
    public static bool IsDeliberatelyExcluded(long actionId) =>
        actionId is > 0 and <= uint.MaxValue
        && Array.IndexOf(BardActions.DeliberatelyExcludedActionIds, (uint)actionId) >= 0;

    /// <summary>
    /// 这一发是不是 DoT 施法（第一次铺或只续不铺都算）。
    ///
    /// <para>
    /// 它们丢一发的代价与别的动作不同：`3560`（Iron Jaws）的两条 DoT 是 `RefreshOnly`，目标身上没有
    /// 时它什么也不挂；`7406`/`7407` 是第一次铺。任何一个被拒导致 DoT 断档之后，续的那一类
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
    /// 时间轴按 `DataId` 说"这是谁"（实战里 ObjectId 每次进本都变），而训练跑道铺的是同一个木桩模板
    /// （DataId 全为 1），靠 DataId 一个也绑不上。绑不上就意味着目标级事实（可选中区间）进不了世界——
    /// 世界于是只按全局窗判，两个 boss 各自升降这件事直接丢掉。
    /// </para>
    /// <para>
    /// 对位按 actor 的实际角色，不按声明顺序：`bossActorId` 这个 actor 的 gameID → 主目标格，
    /// `secondBossActorId` 的 gameID → 第二 boss 格。理由是 `HostileTargetFor` 已经把
    /// `target = boss` 的行送到主目标格、`boss2` 的行送到第二格——声明若按相反顺序绑，
    /// 世界就会拿 Deep Blue 的可选中区间去裁决落在 Red Hot 上的施法，两边的账同时错。
    /// </para>
    /// <para>
    /// 没有声明目标、或没有 actor↔gameID 证据时原样返回，行为与以前逐位一致。
    /// </para>
    /// <para>
    /// `internal` 而不是 `private`：场景闭环的尺子（`ScenarioLandscape`）要在报告里回答"这条轴的
    /// 目标级区间绑上了没有"，判据只能是"绑定是否真的改写了目标表"——那必须调用同一份实现，
    /// 另写一份近似会在两边漂开之后给出"绑上了"的假答案。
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
    /// 这一发敌对动作该落在哪个目标格。
    ///
    /// <para>
    /// 三档：`boss2` → 第二 boss；`party` 上的单目标 DoT → 小怪格；其余 → 主目标。
    /// </para>
    /// <para>
    /// 小怪这一档只对 `7406`/`7407`/`3560` 开。 `party` 同时装着"小怪"与"环境落点"
    /// （负 targetID 的 AoE 哨兵），把 `party` 整体挪到第二落点的代价是严格 cast
    /// 93.8 % → 76.6 %。但 AoE 打小怪本来就该由主目标代表，而**单目标 DoT 不可能
    /// 落在 AoE 哨兵上**——20 份 m2s：`party` 上的 DoT 施法 309 条全正 id（`dotNeg=0`）。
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

        // `party` 上的施法按日志里的真实 actor 找小怪格，不区分动作族。
        //
        // 把这一支限制在 DoT 族（`7406`/`7407`/`3560`）会掉 m2s 7.2 个点：那份日志在
        // `[339900,392900)`（两个 boss 同时不可选中）里有 290 发 `16495` 的 `target=party`，
        // 全部被送回主目标 7，而 7 当时不可选中 ⇒ 世界如实拒收 ⇒ `casts.strict` 0.9938 → 0.9215，
        // 失败理由里「目标 7 已死亡或不可选中」290 条。日志证明诗人当时打的是小怪
        // （actor 24 Watery Grave），所以错的是路由，不是世界。
        //
        // 安全性来自两个已有的守卫：`ActorTarget > 0` 挡掉负 targetID 的环境 AoE 哨兵
        // （它们归 `party` 但不是 actor），表外 actor 走下面的兜底。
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
            // DoT 族落在表外 actor 上时仍给第 0 格：这是已知残差，由 `dot.offTarget`
            // 如实报出来，而不是悄悄算作通过。非 DoT 动作落表外 actor 时不借这一格——
            // 那会把一发本该打在 boss 上的普通 GCD 记到一个假目标头上。
            return TrainingWorld.AddTargetObjectId;
        }

        return TrainingWorld.MainTargetObjectId;
    }

    /// <summary>
    /// 这份日志需不需要小怪落点：当且仅当有单目标 DoT 施法被归成 `party`。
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
    /// 这份日志需不需要第二个敌对落点：当且仅当有施法被归成 `boss2`。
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
        return BardActionTable.TryGetBardActionKey((uint)actionId, out var key)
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

