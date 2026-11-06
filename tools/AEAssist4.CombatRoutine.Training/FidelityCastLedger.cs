using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 一条原始 cast 事件的证据：日志里的目标 actor、包号、源行号。
///
/// <para>
/// 参考序列（`reference-sequences.jsonl`）只留归一化后的 `(t, id, target 桶)`，把"这条施法在原始事件流里
/// 是哪一行、包号是多少、打在哪个 actor 上"丢掉了。计划 §4.1 的行级对账表要求逐条记这些，所以它们必须
/// 从 `events.jsonl` 单独读回来（见 <see cref="FidelityLogData.Casts"/>）。
/// </para>
/// <para>
/// 对不上原始事件时整条证据缺席（`null`），**不是**填 0 冒充"包号是 0"：0 在 FFLogs 里是一个真实取值
/// （没写包号），拿它表示"没有证据"会让两种完全不同的情况长得一样。
/// </para>
/// </summary>
public readonly record struct FidelityCastEvidence(long TargetActorId, long PacketId, int Line);

/// <summary>世界侧一条执行事件的证据补充：记录时刻与排队等待（接受时刻见 <see cref="FidelityStrictMatcher.StrictWorldEvent"/>）。</summary>
public readonly record struct FidelityWorldEvidence(long RecordedAtMs, long QueuedMs);

/// <summary>
/// 世界侧一次**投递**（不分成败）。存在的理由是未匹配原因只有这一处能说清：
/// "世界压根没试过"与"世界试了但被拒"在 cast 计数上完全一样，修法却相反——
/// 前者是重放没把它排进队列，后者是世界的合法性/资源/复判定拒绝。
///
/// <para>
/// <paramref name="QueuedMs"/> 只在重排队时非 0：世界先拒了一次，重放按复唱/动画锁等了一会再投，
/// 于是这一发的接受时刻必然晚于日志记录时刻。它非 0 就说明这条投递不是重放按日志原样打出来的那一发。
/// </para>
/// </summary>
public readonly record struct FidelityWorldAttempt(
    uint ActionId,
    bool IsGcd,
    long TargetObjectId,
    long SubmittedAtMs,
    bool Accepted,
    string Reason,
    long QueuedMs = 0,
    SimulatedCombatWorld.QueueBlocker Blocker = SimulatedCombatWorld.QueueBlocker.None);


/// <summary>
/// 对账表里一行。**一行只讲一件事**：一次成功的配对、一条没被复现的日志事件、一条世界多出来的执行，
/// 或者一条不能进分母的日志事件。行的种类由 <see cref="Outcome"/> 决定，其余字段按种类留空。
///
/// <para>
/// 三个时刻是三个不同的问题，不能合并成一个数：
/// <list type="bullet">
/// <item><see cref="LogAtMs"/> —— 日志侧**记录**的施法时刻（参考序列的 `t`，与事件缓存的 `timestamp` 同口径）。</item>
/// <item><see cref="WorldRequestedAtMs"/> —— 世界侧**请求**时刻，即重放按日志时刻推进世界的那一帧。</item>
/// <item><see cref="WorldAcceptedAtMs"/> —— 世界侧**接受**时刻；它与请求时刻的差就是重排队等了多久
/// （<see cref="WorldQueuedMs"/>）。世界在接受的那一刻就结算，所以接受时刻同时就是生效时刻。</item>
/// </list>
/// </para>
/// </summary>
public sealed record FidelityCastLedgerRow(
    string Report,
    int FightId,
    int BardActorId,
    FidelityCastLedgerOutcome Outcome,
    string Lane,
    uint ActionId,
    long LogAtMs,
    int LogIndex,
    long WorldAcceptedAtMs,
    int WorldIndex,
    long WorldRequestedAtMs,
    long WorldQueuedMs,
    long WorldTargetObjectId,
    long LogTargetActorId,
    long LogPacketId,
    int LogLine,
    long DeltaMs,
    string? Reason)
{
    /// <summary>行类型标记。JSONL 的第一行是表头，同样带 `kind`，靠它区分，不靠行号。</summary>
    public string Kind { get; init; } = "row";
}

/// <summary>对账表一行的种类。名字即结论，不允许出现"未知"这种能进任何一档的取值。</summary>
public enum FidelityCastLedgerOutcome : byte
{
    /// <summary>日志与世界在 <see cref="FidelityStrictMatcher.CastWindowMs"/> 内一对一配上（动作、车道、目标全等）。</summary>
    Matched = 0,

    /// <summary>日志有、世界没有：世界漏打，或打在了别的目标 / 别的时刻。</summary>
    UnmatchedLog = 1,

    /// <summary>世界有、日志没有：世界多打了一发。</summary>
    UnmatchedWorld = 2,

    /// <summary>日志有但进不了分母（非 gcd/ogcd 车道、动作表里没有）。原因必须写明。</summary>
    Excluded = 3,
}

/// <summary>
/// 计划 §4.1 的行级 cast 对账表：把 <see cref="FidelityStrictMatcher.StrictMatch"/> 的计数摊成逐条事件。
///
/// <para>
/// **守恒是这张表的唯一用途**：`Matched + UnmatchedLog = LogTotal`、`Matched + UnmatchedWorld = WorldTotal`、
/// `Excluded` 单独一档。三个读数分头加总必须与同一份 <see cref="FidelityStrictMatcher.StrictMatch"/> 上的
/// 计数逐位相等——不相等就说明这张表漏了行，而漏行在汇总数里完全看不出来。
/// </para>
/// <para>
/// 这个类只做纯计算：输入已解码的两侧事件与它们的证据，输出行。它不读日志、不读世界，
/// 也不改变任何判据——配对结果原样取自 <see cref="FidelityStrictMatcher.StrictMatch.Pairs"/>。
/// </para>
/// </summary>
public static class FidelityCastLedger
{
    /// <summary>行级对账表的 schema 名。与报告里的 `brd-fidelity-summary-v2` 不是同一份东西，名字必须分开。</summary>
    public const string Schema = "brd-fidelity-cast-ledger-v1";

    /// <summary>把一次严格配对摊成行。行的顺序只是版面（按时刻），身份靠 <c>LogIndex</c> / <c>WorldIndex</c>。</summary>
    public static IReadOnlyList<FidelityCastLedgerRow> Build(
        string report,
        int fightId,
        int bardActorId,
        IReadOnlyList<FidelityStrictMatcher.StrictLogEvent> log,
        IReadOnlyList<FidelityCastEvidence?> logEvidence,
        IReadOnlyList<FidelityStrictMatcher.StrictWorldEvent> world,
        IReadOnlyList<FidelityWorldEvidence?> worldEvidence,
        FidelityStrictMatcher.StrictMatch match,
        IReadOnlyList<FidelityWorldAttempt>? attempts = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(logEvidence);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(worldEvidence);
        if (logEvidence.Count != log.Count)
        {
            throw new ArgumentException(
                $"cast ledger: {logEvidence.Count} log evidence rows for {log.Count} log events.", nameof(logEvidence));
        }

        if (worldEvidence.Count != world.Count)
        {
            throw new ArgumentException(
                $"cast ledger: {worldEvidence.Count} world evidence rows for {world.Count} world events.",
                nameof(worldEvidence));
        }

        var rows = new List<FidelityCastLedgerRow>(log.Count + world.Count + match.Excluded.Count);

        // 先按配对铺成功的那一半：配对是从日志侧出发的（`Match` 逐条日志事件找世界事件），
        // 所以每一对都自带日志下标，世界下标在 `Pairs` 里。
        var matchedLog = new bool[log.Count];
        for (var pairIndex = 0; pairIndex < match.Pairs.Count; pairIndex++)
        {
            var pair = match.Pairs[pairIndex];
            matchedLog[pair.LogIndex] = true;
            var entry = log[pair.LogIndex];
            var counterpart = world[pair.WorldIndex];
            var evidence = logEvidence[pair.LogIndex];
            var worldSide = worldEvidence[pair.WorldIndex];
            var queued = worldSide?.QueuedMs ?? 0;
            rows.Add(new FidelityCastLedgerRow(
                report,
                fightId,
                bardActorId,
                FidelityCastLedgerOutcome.Matched,
                entry.IsGcd ? "gcd" : "ogcd",
                entry.ActionId,
                entry.AtMs,
                pair.LogIndex,
                // 配对落在 cast 边（请求时刻），所以世界事件的时刻**就是**请求时刻；
                // 生效时刻要另加排队等待，不能拿同一个数冒充两个。
                counterpart.AtMs + queued,
                pair.WorldIndex,
                counterpart.AtMs,
                queued,
                counterpart.TargetId,
                evidence?.TargetActorId ?? 0,
                evidence?.PacketId ?? 0,
                evidence?.Line ?? 0,
                counterpart.AtMs - entry.AtMs,
                null));
        }

        // 未复现的日志事件：原因只在这里说清一次，且**必须区分"没试过"与"试了被拒"**——
        // 两者在 cast 计数上完全一样，修法却相反：前者是重放没排进队列，后者是世界的
        // 合法性/资源/复判定拒绝。以前这行只写"100 ms 内没有世界执行"，两种都长这样。
        for (var logIndex = 0; logIndex < log.Count; logIndex++)
        {
            if (matchedLog[logIndex])
                continue;
            var entry = log[logIndex];
            var evidence = logEvidence[logIndex];
            // 一旦定位到那条晚到的世界执行（或那次解释性的拒绝），就把它的时刻搬到这一行上——
            // 否则"世界在 1825 ms 才接受"只活在那句 reason 的自由文本里，读表的人得解析字符串。
            //
            // 请求时刻取 `SubmittedAtMs - QueuedMs`：那才是这条投递回答的那一发的日志时刻，
            // 重排队只是把投递时刻推后了，请求本身还是同一个。被拒的行同样有请求时刻，
            // 只是没有接受时刻——这正是"被拒"与"没投"在表上的区别。
            var late = FindExecution(entry, attempts);
            var denial = FindRejection(entry, attempts);
            var related = late ?? denial;
            rows.Add(new FidelityCastLedgerRow(
                report,
                fightId,
                bardActorId,
                FidelityCastLedgerOutcome.UnmatchedLog,
                entry.IsGcd ? "gcd" : "ogcd",
                entry.ActionId,
                entry.AtMs,
                logIndex,
                late?.SubmittedAtMs ?? 0,
                -1,
                related is { } request ? request.SubmittedAtMs - request.QueuedMs : 0,
                related?.QueuedMs ?? 0,
                entry.TargetId,
                evidence?.TargetActorId ?? 0,
                evidence?.PacketId ?? 0,
                evidence?.Line ?? 0,
                late is { } lag ? lag.SubmittedAtMs - entry.AtMs : 0,
                DescribeUnmatchedLog(entry, attempts)));
        }

        // 世界多出来的执行：`Match` 已经把用掉的世界事件标出来了，这里只补齐没被用到的。
        var usedWorld = new bool[world.Count];
        for (var pairIndex = 0; pairIndex < match.Pairs.Count; pairIndex++)
            usedWorld[match.Pairs[pairIndex].WorldIndex] = true;
        for (var worldIndex = 0; worldIndex < world.Count; worldIndex++)
        {
            if (usedWorld[worldIndex])
                continue;
            var entry = world[worldIndex];
            var worldSide = worldEvidence[worldIndex];
            rows.Add(new FidelityCastLedgerRow(
                report,
                fightId,
                bardActorId,
                FidelityCastLedgerOutcome.UnmatchedWorld,
                entry.IsGcd ? "gcd" : "ogcd",
                entry.ActionId,
                0,
                -1,
                entry.AtMs,
                worldIndex,
                worldSide?.RecordedAtMs ?? 0,
                worldSide?.QueuedMs ?? 0,
                entry.TargetId,
                0,
                0,
                0,
                0,
                "the world executed this action but no log cast of the same action on the same target "
                + $"lies within {FidelityStrictMatcher.CastWindowMs} ms"));
        }

        for (var exclusionIndex = 0; exclusionIndex < match.Excluded.Count; exclusionIndex++)
        {
            var exclusion = match.Excluded[exclusionIndex];
            rows.Add(new FidelityCastLedgerRow(
                report,
                fightId,
                bardActorId,
                FidelityCastLedgerOutcome.Excluded,
                exclusion.Event.IsGcd ? "gcd" : "ogcd",
                exclusion.Event.ActionId,
                exclusion.Event.AtMs,
                -1,
                0,
                -1,
                0,
                0,
                exclusion.Event.TargetId,
                0,
                0,
                0,
                0,
                exclusion.Reason));
        }

        // 版面只按时刻排；同一时刻用种类与下标兜底，保证同一份输入得到同一份字节。
        rows.Sort(static (left, right) =>
        {
            var byTime = LedgerSortKey(left).CompareTo(LedgerSortKey(right));
            if (byTime != 0)
                return byTime;
            var byKind = left.Outcome.CompareTo(right.Outcome);
            if (byKind != 0)
                return byKind;
            var byLog = left.LogIndex.CompareTo(right.LogIndex);
            return byLog != 0 ? byLog : left.WorldIndex.CompareTo(right.WorldIndex);
        });
        return rows;
    }

    // 行按"事件发生时刻"排：配对/未匹配日志用日志时刻，世界多余的用世界接受时刻，排除项用日志时刻。
    private static long LedgerSortKey(FidelityCastLedgerRow row) =>
        row.Outcome == FidelityCastLedgerOutcome.UnmatchedWorld ? row.WorldAcceptedAtMs : row.LogAtMs;

    /// <summary>
    /// 一条没被复现的日志事件的原因。五档，互斥，从"最具体"到"最笼统"：
    ///
    /// <list type="number">
    /// <item>重放**在到达世界之前就跳过了**这一发（`skipped`）→ 记"这张动作表里没有它"。</item>
    /// <item>世界在同动作、同车道、同目标上有过被拒投递 → 记那次的拒绝理由（真因果）。</item>
    /// <item>世界接受过、且就在窗口内 → 那一发已经被另一条日志事件配掉（一对一匹配）。</item>
    /// <item>世界接受过、但在窗口外 → 记"打晚了/打早了"（重放节流，不是世界判据）。</item>
    /// <item>世界投过这个动作、**但打在别的目标上** → 记那条投递的目标（路由问题，不是没投）。</item>
    /// </list>
    ///
    /// 都落空才记"没排进队列"。前两档与第五档各自把一类"看起来一样"的缺口分开：
    /// 第 1 档是**动作表缺口**（事实表里有、`BardActions` 目录里没有，重放连试都没试），
    /// 第 5 档是**路由缺口**（投了、投到别的目标格），两者与"重放没排进队列"的修法完全不同。
    /// </summary>
    private static string DescribeUnmatchedLog(
        FidelityStrictMatcher.StrictLogEvent entry,
        IReadOnlyList<FidelityWorldAttempt>? attempts)
    {
        var window = FidelityStrictMatcher.CastWindowMs;
        if (attempts is null)
        {
            return $"no world execution of the same action on target {entry.TargetId} within {window} ms";
        }

        // 第 1 档：重放自己在 `!row.Mapped || lane 不符 || !TryResolveAction` 那一支就 `continue` 了，
        // 世界一次都没被问过。`skipped` 的 attempt 目标恒为 0，所以必须在目标过滤**之前**判。
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (!attempt.Accepted
                && attempt.ActionId == entry.ActionId
                && attempt.IsGcd == entry.IsGcd
                && string.Equals(attempt.Reason, "skipped", StringComparison.Ordinal))
            {
                return FidelityMeasurement.Profile.IsDeliberatelyExcluded(entry.ActionId)
                    ? $"the replay skipped action {entry.ActionId} at {entry.AtMs} ms on purpose: "
                      + "the package deliberately keeps it out of the decision space (see BardActions.DeliberatelyExcludedActionIds), "
                      + "so the cast stays in the denominator and counts against recall"
                    : $"the replay skipped action {entry.ActionId} at {entry.AtMs} ms before reaching the world: "
                      + "the id resolves in the facts table but has no entry in the action catalog";
            }
        }

        // 第 2 档：世界把它**收进了队列，但到战斗结束都没放出来**。这一档必须排在"被拒"之前——
        // 它在 `Attempt` 上也是 `Accepted == false`（没打出去就是没打出去），但世界并没有拒绝它，
        // 是这一发还没轮到。两者的修法完全不同：前者要排程/加时长，后者要查合法性判据。
        // 判据用那条拒绝理由原文，不用 `Accepted`——两者在这一点上长一样。
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (attempt.Accepted
                || attempt.ActionId != entry.ActionId
                || attempt.IsGcd != entry.IsGcd
                || !string.Equals(attempt.Reason, FidelityReplayFacts.StrandedQueueReason, StringComparison.Ordinal))
            {
                continue;
            }

            if (Math.Abs(attempt.SubmittedAtMs - attempt.QueuedMs - entry.AtMs) > window)
                continue;

            return $"the world accepted action {entry.ActionId} into its queue at {entry.AtMs} ms "
                   + "but never fired it before the fight ended (queued behind a recast or the animation lock)";
        }

        if (FindRejection(entry, attempts) is { } denial)
        {
            var off = Math.Abs(denial.SubmittedAtMs - denial.QueuedMs - entry.AtMs);
            return $"world rejected the same action on target {entry.TargetId} at {denial.SubmittedAtMs} ms "
                   + $"({off} ms off the request): {denial.Reason}";
        }

        // 窗口内确实被接受过、却没配上：那一发世界事件已经被另一条日志事件用掉了（一对一匹配）。
        // 这条必须排在"晚到"之前，否则会被误报成"重放压根没投递"。
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (attempt.Accepted
                && attempt.ActionId == entry.ActionId
                && attempt.IsGcd == entry.IsGcd
                && attempt.TargetObjectId == entry.TargetId
                && Math.Abs(attempt.SubmittedAtMs - entry.AtMs) <= window)
            {
                return $"world accepted the same action on target {entry.TargetId} at {attempt.SubmittedAtMs} ms, "
                       + "but that execution is paired with another log entry";
            }
        }

        // 与行上 WorldAcceptedAtMs 用同一个查找，所以 reason 说的时刻与行上的时刻必然一致。
        if (FindExecution(entry, attempts) is { } landed)
        {
            var acceptedDelta = Math.Abs(landed.SubmittedAtMs - entry.AtMs);
            return $"world accepted the same action on target {entry.TargetId} at {landed.SubmittedAtMs} ms, "
                   + $"{acceptedDelta} ms outside the {window} ms window";
        }

        // 第四档：动作投过，但落在别的目标上。这与"没投"是两件事，修法也不同（路由 vs 排程）。
        // `TargetObjectId == 0` 的投递是"排进队列、战斗结束也没放出来"，它没有目标可言，
        // 不能算进这一档——那是排程缺口，与"打错了目标"是两回事。
        FidelityWorldAttempt? misplaced = null;
        long misplacedDelta = long.MaxValue;
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (attempt.ActionId != entry.ActionId
                || attempt.TargetObjectId == entry.TargetId
                || attempt.TargetObjectId == 0)
            {
                continue;
            }

            var delta = Math.Abs(attempt.SubmittedAtMs - attempt.QueuedMs - entry.AtMs);
            if (delta > window || delta >= misplacedDelta)
                continue;
            misplacedDelta = delta;
            misplaced = attempt;
        }

        if (misplaced is { } elsewhere)
        {
            var verb = elsewhere.Accepted ? "accepted" : "rejected";
            return $"world submitted the same action at {elsewhere.SubmittedAtMs} ms ({misplacedDelta} ms off) "
                   + $"but targeted object {elsewhere.TargetObjectId} instead of {entry.TargetId} "
                   + $"[{verb}{(elsewhere.Accepted ? string.Empty : ": " + elsewhere.Reason)}]";
        }

        return $"the world never submitted the same action on target {entry.TargetId} "
               + $"within {window} ms of {entry.AtMs} ms (replay did not schedule it)";
    }

    /// <summary>
    /// 找那条能解释"这一发为什么没打出去"的**拒绝**。判据按请求起点比，不按投递时刻比。
    ///
    /// <para>
    /// 重排队的那一次拒绝是这条请求推着世界往前走才发生的：`SubmittedAtMs - QueuedMs` 才是它回答的
    /// 那一发的日志时刻，而投递时刻天然晚最多 <see cref="DirectWorldReplay.RequeueLimitMs"/>（500 ms）。
    /// 按投递时刻比会把重排队后的那次拒绝筛出 100 ms 窗口，于是这一发被报成"重放没排进队列"，
    /// 而它其实是被世界拒了两次。实测来源：m2s `Y2HNPQgvhaxtfTjZ` 162 469 ms 的 7404。
    /// </para>
    /// <para>
    /// 同一请求起点上的多次拒绝取**最后一次**：那才是世界在这一发上给出的最终答案，
    /// 前一次的"当前不就绪"通常已经被重排队消化掉了。
    /// </para>
    /// </summary>
    private static FidelityWorldAttempt? FindRejection(
        FidelityStrictMatcher.StrictLogEvent entry,
        IReadOnlyList<FidelityWorldAttempt>? attempts)
    {
        if (attempts is null)
        {
            return null;
        }

        FidelityWorldAttempt? found = null;
        var best = long.MaxValue;
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (attempt.Accepted
                || attempt.ActionId != entry.ActionId
                || attempt.IsGcd != entry.IsGcd
                || attempt.TargetObjectId != entry.TargetId)
            {
                continue;
            }

            var delta = Math.Abs(attempt.SubmittedAtMs - attempt.QueuedMs - entry.AtMs);
            if (delta > FidelityStrictMatcher.CastWindowMs)
                continue;

            var better = delta < best
                         || (delta == best && found is { } previous && attempt.SubmittedAtMs > previous.SubmittedAtMs);
            if (!better)
                continue;

            best = delta;
            found = attempt;
        }

        return found;
    }

    /// <summary>
    /// 找那条"世界确实接受了、但落在匹配窗口之外"的执行，好把它的时刻写进这一行。
    /// 与 <see cref="DescribeUnmatchedLog"/> 的第二档同一条判据（同动作、同车道、同目标、取最近），
    /// 所以 reason 里说的时刻与行上 <see cref="FidelityCastLedgerRow.WorldAcceptedAtMs"/> 必然一致。
    ///
    /// <para>
    /// 上界是 <see cref="DirectWorldReplay.RequeueLimitMs"/>：重放只在被拒后 500 ms 内重投一次，
    /// 所以超过它的同动作执行不可能是被推后的这一发，而是后来另起的一发。不设这个上界的话，
    /// 一条从未被投递的日志事件会去认领 89 秒之后的另一次同名施法，把"没打"读成"打晚了"。
    /// </para>
    /// </summary>
    private static FidelityWorldAttempt? FindExecution(
        FidelityStrictMatcher.StrictLogEvent entry,
        IReadOnlyList<FidelityWorldAttempt>? attempts)
    {
        if (attempts is null)
        {
            return null;
        }

        FidelityWorldAttempt? found = null;
        var best = long.MaxValue;
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (!attempt.Accepted
                || attempt.ActionId != entry.ActionId
                || attempt.IsGcd != entry.IsGcd
                || attempt.TargetObjectId != entry.TargetId)
            {
                continue;
            }

            // 与配对同口径：比的是 **cast 边**（请求时刻），不是生效时刻。排队等待是落地延迟，
            // 拿生效时刻比会把"排了 130 ms 队"读成"这一发晚了 130 ms"，两处口径分家就会来回打架。
            var delta = Math.Abs(RequestedAtMs(attempt) - entry.AtMs);
            if (delta <= FidelityStrictMatcher.CastWindowMs
                || delta > SimulatedCombatWorld.QueueWindowMs
                || delta >= best)
            {
                continue;
            }

            best = delta;
            found = attempt;
        }

        return found;
    }

    /// <summary>一条世界投递的 cast 边时刻：推出去的那一刻。排队等待是之后才发生的。</summary>
    private static long RequestedAtMs(in FidelityWorldAttempt attempt) =>
        attempt.SubmittedAtMs - attempt.QueuedMs;
}
