using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// B6 的四条对齐口径（纯函数，不读世界、不读文件）。报告里的每个比率都必须能由这几个函数算出来，
/// 这样"阈值改动"与"对齐器改动"是两件可以分开验证的事：
///
///   * **cast**：一对一贪心，键是 (actionId, lane)，容差 |executedAtMs − logT| ≤ 100 ms；
///     分母是日志里全部 mapped 的 GCD + oGCD 条目（含世界重放时跳过的那些）。
///   * **dot window**：每次施加/刷新开一个窗口（按 **状态 + 目标**），窗口内比较跳数（±1）与每跳时刻
///     （±100 ms，一对一）；只把**主目标**（该 parse 的 `bossActorId`）上的窗口计入门，挂在 add 上的
///     窗口单独计数——重放只会打一个目标，把 add 的跳算成世界的漏跳会冤枉世界。
///     失败窗口按 coverage-shortfall / coverage-excess / timing 归因。
///   * **dot global recall**：不分窗口，全部日志跳与世界跳按 (status, ±100 ms) 一对一配对（二级诊断）。
///   * **buff**：日志 on/off 区间与世界 on/off 区间一对一贪心，起止各 ±300 ms；刷新**不切段**
///     （applybuff / refreshbuff 都只是"打开或延长"，removebuff 才关段）。
/// </summary>
public static class FidelityMeasurement
{
    /// <summary>
    /// 当前职业的保真事实。由职业适配层在模块初始化时设置；测量本身不认任何职业 id。
    /// </summary>
    public static FidelityProfile Profile { get; set; } = FidelityProfile.Empty;

    /// <summary>cast 配对容差。</summary>
    public const long CastWindowMs = 100;

    /// <summary>DoT 跳配对容差。</summary>
    public const long DotTickWindowMs = 100;

    /// <summary>buff 区间起止配对容差。</summary>
    public const long BuffWindowMs = 300;


    /// <summary>
    /// 直伤配对容差。与 cast 的 <see cref="CastWindowMs"/> 取同一个数、但是**独立常量**：
    /// 两件事的容差可以分别变，共用一个会让"改 cast 容差"偷偷改掉直伤读数。
    /// </summary>
    public const long DamageWindowMs = 100;

    /// <summary>
    /// 日志 `cast -> damage` 的延迟上界：在这么久之内向前找施加动作。
    /// 实测最大 1955 ms，取 2000 留余量；再宽会把"上一发同类技能"误认成这一发的锚点。
    /// </summary>
    public const long DamageAnchorMs = 2_000;

    /// <summary>一条参与 cast 配对的日志施法。</summary>
    public readonly record struct LogCast(uint ActionId, bool IsGcd, long AtMs);

    /// <summary>一条参与 cast 配对的世界执行（被接受的那一发，时刻 = 实际提交时刻）。</summary>
    public readonly record struct ExecutedCast(uint ActionId, bool IsGcd, long AtMs);

    /// <summary>cast 配对结果；`Unmatched` 是没找到世界执行的日志施法（报告按动作 id 汇总原因用）。</summary>
    public readonly record struct CastMatch(
        int Matched,
        int Total,
        int GcdMatched,
        int GcdTotal,
        int OgcdMatched,
        int OgcdTotal,
        IReadOnlyList<LogCast> Unmatched)
    {
        /// <summary>matched / total；分母为 0 时返回 0（报告用，不伪装成 1）。</summary>
        public double Rate => FidelityMeasurement.Rate(Matched, Total);
    }

    /// <summary>DoT 窗口判定结果（只计主目标窗口；挂在 add 上的窗口单独报）。</summary>
    public readonly record struct DotMatch(
        int Windows,
        int Passed,
        int LogTicks,
        int WorldTicks,
        int MatchedTicks,
        IReadOnlyList<DotStatusMatch> Statuses,
        int CoverageDeficit,
        int CoverageExcess,
        int Timing,
        IReadOnlyList<DeltaBucket> TickCountDelta,
        int OffTargetWindows,
        int OffTargetLogTicks)
    {
        public double Rate => FidelityMeasurement.Rate(Passed, Windows);

        /// <summary>不分窗口的全局跳召回命中数（二级诊断；由 runner 逐 parse 累加进来）。</summary>
        public int GlobalMatchedTicks { get; init; }

        /// <summary>落在时间轴"不可选中"窗口里的世界跳数（归因：目标不在场时世界仍在跳伤害）。</summary>
        public int ExcessTicksInUntargetable { get; init; }

        /// <summary>挂在**另一个 Boss actor**（阶段切换）上的窗口 / 日志跳（重放只打一个目标，测不了）。</summary>
        public int OffTargetBossWindows { get; init; }

        /// <summary>挂在另一个 Boss actor 上的日志跳。</summary>
        public int OffTargetBossLogTicks { get; init; }

        /// <summary>挂在 add / pet 上的窗口 / 日志跳。</summary>
        public int OffTargetOtherWindows { get; init; }

        /// <summary>挂在 add / pet 上的日志跳。</summary>
        public int OffTargetOtherLogTicks { get; init; }

        /// <summary>主目标上**零日志跳**的窗口数：不进命中率分母，单独报 `dot.emptyWindows`。</summary>
        public int EmptyWindows { get; init; }
    }

    /// <summary>逐状态的 DoT 窗口判定与失败归因。</summary>
    public readonly record struct DotStatusMatch(
        uint StatusId,
        int Windows,
        int Passed,
        int LogTicks,
        int WorldTicks,
        int MatchedTicks,
        int CoverageDeficit,
        int CoverageExcess,
        int Timing,
        int OffTargetWindows,
        int OffTargetLogTicks)
    {
        /// <summary>该状态在主目标上零日志跳的窗口数（不进分母）。</summary>
        public int EmptyWindows { get; init; }
    }

    /// <summary>`worldTicks − logTicks` 的一个取值与它出现的窗口数。</summary>
    public readonly record struct DeltaBucket(int Delta, int Count);

    /// <summary>
    /// §4.4 ⑤ 的直伤对账：日志打过的每一次直伤**发动**，世界有没有在 `DamageWindowMs` 里打出同一动作。
    ///
    /// 五条口径写死在这里，因为它们各自都能让读数看起来更好：
    ///   * **逐条配对、一条世界事件只能用一次**（与 `MatchCasts` 同一个做法）。否则世界打 1 发可以
    ///     "配"上日志的 5 发，映射率凭空 100 %。
    ///   * **日志侧按"一次发动"计数，不按"命中一个目标"计数**。FFLogs 对 AoE 按目标各记一条
    ///     `damage`（同 `packetID`、时间戳差 130–270 ms），世界一次 `TryUseAction` 只结算一条。
    ///     不折叠的话分母按命中数、分子按发动数，这一项必然偏低，偏低多少完全由 AoE 密度决定
    ///     （实测 lindwurm 2.9 % / m1s 7.7 % / m2s 17.6 %）。折叠键是 `packetID`，缺包号的行不合并。
    ///   * **DoT 与直伤分开报**。日志的 DoT 伤害 `guid` 是 `1_000_000 + statusId`，世界的 DoT 跳也用
    ///     同一个空间；它们由 DoT 覆盖率那一项负责，混进这里会让"映射"变成重复计算。
    ///   * **只拿动作表里有的动作当分母**。药、自动攻击、其它职业的 id 世界根本没有，计进分母等于
    ///     用世界不具备的能力扣分——但它们必须逐条列进 `Unmapped`，不能静默消失。
    ///   * **日志侧比的是"动作锚点"，不是 `damage` 事件的时刻**。实测同一条 `cast -> damage` 延迟中位
    ///     约 1000 ms、范围 533–1955 ms（与 `applybuff` 的 −624 ms 是同一类"服务器按节拍回填"的延迟）。
    ///     世界在提交那一刻结算伤害，拿 `damage` 的 `timestamp` 直接比会把**每一发**判成没对上。
    ///     这与 buff 区间那道"用动作锚点比而不是 applybuff 时刻"是同一个决定，理由也一样。
    /// </summary>
    public static DamageMatch MatchDamage(
        IReadOnlyList<FidelityLogDamage> log,
        IReadOnlyList<DiagnosticDamageEvent> world,
        IReadOnlySet<uint> mappedActionIds,
        IReadOnlyList<LogCast> anchors)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(mappedActionIds);
        ArgumentNullException.ThrowIfNull(anchors);

        // 世界侧只留直伤；DoT 跳归 DoT 那本账。
        var direct = new List<DiagnosticDamageEvent>(world.Count);
        for (var index = 0; index < world.Count; index++)
        {
            var entry = world[index];
            if (!entry.IsDot)
                direct.Add(entry);
        }

        var used = new bool[direct.Count];
        var matched = 0;
        var dotLog = 0;
        var dotMatched = 0;
        var autoAttacks = 0;
        var unmapped = new List<FidelityLogDamage>();
        var missing = new List<FidelityLogDamage>();
        var inScope = new List<FidelityLogDamage>();
        var targetHits = 0;
        var perAction = new SortedDictionary<uint, (int Log, int Matched)>();

        // 先按「一次发动」折叠：同 `packetID` 的几条 `damage` 是 AoE 打在多个目标上，世界只结算一次。
        // 不折叠的话分母按目标命中数算，而分子按发动数算——两边的"一发"定义不同，这一项必然偏低，
        // 偏低多少由 AoE 密度决定（实测 m2s 17.6 %，见 `docs/ai-acr/negative-results.md` 第 57 节）。
        // 包号缺失（`0`）的行各算一次发动：**没有证据就不合并**，否则又会把"打了三发"读成"一发命中三次"。
        var executions = new List<FidelityLogDamage>();
        var executionOfPacket = new Dictionary<long, int>();

        for (var index = 0; index < log.Count; index++)
        {
            var entry = log[index];
            // 日志侧的 DoT 伤害也走 `damage` 类型，`guid` 是 `1_000_000 + statusId`，单独计数，
            // 不进直伤分母。**两种写法都要认**：读取器交出来的是原始 `guid`（`1_001_200`），
            // 而 `IsDot` 认的是状态 id（`1_200`）——只认后者会让 DoT 伤害被当成"表外动作"，
            // 静默滑进 `Unmapped`，于是这一项的分母少了一大块而没人发现。
            if (Profile.IsDot(entry.ActionId) || Profile.IsDot(DotStatusOf(entry.ActionId)))
            {
                dotLog++;
                var dotHit = false;
                // 世界侧记的是**状态 id 本身**（`1_200`），日志侧记的是 `ability.guid`（`1_001_200`）；
                // 两边都先归一到状态 id 再比，否则每一跳都会被判成没对上，而这件事不会抛。
                for (var candidate = 0; candidate < world.Count && !dotHit; candidate++)
                    dotHit = world[candidate].IsDot
                             && DotStatusOf(world[candidate].SourceId) == DotStatusOf(entry.ActionId)
                             && Math.Abs(world[candidate].AtMs - entry.AtMs) <= DamageWindowMs;
                if (dotHit)
                    dotMatched++;
                continue;
            }

            if (Profile.IsAutoAttack(entry.ActionId))
            {
                autoAttacks++;
                unmapped.Add(entry);
                continue;
            }

            if (!mappedActionIds.Contains(entry.ActionId))
            {
                unmapped.Add(entry);
                continue;
            }

            // 同包号的多条先并成一次发动；包号为 0（日志没给）时每条各自算一次。
            // 合并后的时刻取**最早**那条：世界在提交那一刻结算，而多目标命中里第一条最接近它。
            // `inScope` 只收**发动**（一次一条），它就是这个方法的分母；`targetHits` 数的是**每一条**
            // 进圈的日志行（同包的多目标各算一条），两者的差才是 AoE 多出来的那几条。
            targetHits++;
            var packet = entry.PacketId;
            if (packet != 0 && executionOfPacket.TryGetValue(packet, out var slot))
            {
                if (entry.AtMs < executions[slot].AtMs)
                    executions[slot] = entry;
                continue;
            }

            if (packet != 0)
                executionOfPacket[packet] = executions.Count;
            inScope.Add(entry);
            executions.Add(entry);
        }

        // 一次发动只跟世界的一发配对（`used[]` 保证世界那一发不会被用两次）。
        for (var index = 0; index < executions.Count; index++)
        {
            var entry = executions[index];
            // 拿**动作锚点**的时刻去比，不拿 `damage` 事件的时刻（见方法注释第四条）。
            // 找不到锚点时退回事件时刻：那样这一发多半会判成没对上，而"判没对上"是安全方向——
            // 静默放过才是把缺口藏起来。
            var anchorMs = AnchorOf(anchors, entry.ActionId, entry.AtMs) ?? entry.AtMs;
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var candidate = 0; candidate < direct.Count; candidate++)
            {
                if (used[candidate] || direct[candidate].SourceId != entry.ActionId)
                    continue;
                var delta = Math.Abs(direct[candidate].AtMs - anchorMs);
                if (delta > DamageWindowMs || delta >= bestDelta)
                    continue;
                best = candidate;
                bestDelta = delta;
            }

            var counts = perAction.GetValueOrDefault(entry.ActionId);
            counts.Log++;
            if (best >= 0)
            {
                used[best] = true;
                matched++;
                counts.Matched++;
            }
            else
            {
                missing.Add(entry);
            }

            perAction[entry.ActionId] = counts;
        }

        var actions = new List<DamageActionMatch>(perAction.Count);
        foreach (var (actionId, counts) in perAction)
        {
            var worldCount = 0;
            for (var index = 0; index < direct.Count; index++)
            {
                if (direct[index].SourceId == actionId)
                    worldCount++;
            }

            actions.Add(new DamageActionMatch(actionId, counts.Log, worldCount, counts.Matched));
        }

        var extra = 0;
        for (var index = 0; index < direct.Count; index++)
        {
            if (!used[index] && mappedActionIds.Contains(direct[index].SourceId))
                extra++;
        }

        return new DamageMatch(inScope.Count, direct.Count, matched, missing.Count, extra, dotLog, dotMatched,
            autoAttacks, actions, unmapped, missing) { TargetHits = targetHits };
    }

    /// <summary>
    /// 日志 `damage.guid` 里 DoT 那一类的状态 id：`1_000_000 + statusId` 的减法。
    /// 直伤的 `guid` 原样返回（它本来就是动作 id），所以可以直接喂给 `IsDot` 而不必先判大小。
    /// </summary>
    private static uint DotStatusOf(uint actionId) =>
        actionId >= FidelityReplayFacts.StatusGuidOffset ? actionId - FidelityReplayFacts.StatusGuidOffset : actionId;

    /// <summary>
    /// 一条 `damage` 事件对应的**施加动作时刻**：在同一动作 id 之前 <see cref="DamageAnchorMs"/> 内
    /// 找最近的一发 `cast`。
    ///
    /// 为什么要锚：日志里 `cast` 与它产生的 `damage` 之间隔着服务器的结算节拍（实测中位约 1000 ms、
    /// 范围 533–1955 ms），而世界在**提交那一刻**结算。直接比 `damage.timestamp` 会把每一发都判成
    /// 没对上，读数看起来像"世界完全没打伤害"，其实是两套时钟量的不是同一件事。
    ///
    /// 窗口取 2000 ms：实测最大 1955 ms，再紧一点就会漏掉最慢的那些。向前找而不是双向找——
    /// 伤害不可能早于产生它的施法。
    /// </summary>
    private static long? AnchorOf(IReadOnlyList<LogCast> anchors, uint actionId, long damageMs)
    {
        var best = -1L;
        var bestDelta = long.MaxValue;
        for (var index = 0; index < anchors.Count; index++)
        {
            var cast = anchors[index];
            if (cast.ActionId != actionId)
                continue;
            var delta = damageMs - cast.AtMs;
            if (delta < 0 || delta > DamageAnchorMs || delta >= bestDelta)
                continue;
            best = cast.AtMs;
            bestDelta = delta;
        }

        return best < 0 ? null : best;
    }

    /// <summary>
    /// 一条直伤的对账读数（§4.4 ⑤）：日志打了多少、世界打出了多少、逐动作的差异。
    ///
    /// **判据在这里不是"率"，而是"世界有没有打出日志打出的每一发"**：`critical-mapping` 要的是
    /// 100 % 映射，所以 `Missing` 必须为 0 才算过；`Extra` 单独报——世界多打一发同样是"没对上"，
    /// 但它与世界多算的机制是两回事，混成一个率会看不出是哪边错。
    ///
    /// 分母 `LogTotal` **只含动作表里有的动作**（`MappedActionIds`）：日志里那些世界根本没有的动作
    /// （药、自动攻击、其它职业的 id）不是"世界漏打"，它们被 `Unmapped` 逐条列出来。
    /// </summary>
    public readonly record struct DamageMatch(
        int LogTotal,
        int WorldTotal,
        int Matched,
        int Missing,
        int Extra,
        int DotLog,
        int DotMatched,
        int AutoAttacks,
        IReadOnlyList<DamageActionMatch> Actions,
        IReadOnlyList<FidelityLogDamage> Unmapped,
        IReadOnlyList<FidelityLogDamage> MissingEvents)
    {
        /// <summary>映射率 = matched / logTotal；分母为 0 时返回 0（不伪装成 1）。</summary>
        public double Rate => FidelityMeasurement.Rate(Matched, LogTotal);

        /// <summary>
        /// 日志侧的**目标命中数**（折叠前的行数）。`LogTotal` 是**发动数**，两者只在有 AoE 时不同；
        /// 差额就是"一发打中多个目标"多出来的那几条，单独报出来是为了让"分母为什么变了"可查。
        /// </summary>
        public int TargetHits { get; init; }

        /// <summary>整场聚合时的未映射动作汇总；逐 parse 那一份留空（它逐条都列着）。</summary>
        public IReadOnlyList<DamageUnmappedAction> UnmappedByAction { get; init; } = [];
    }

    /// <summary>逐动作的直伤对账：日志打了几发、世界打出几发、配上几发。</summary>
    public readonly record struct DamageActionMatch(uint ActionId, int Log, int World, int Matched);

    /// <summary>
    /// 日志里有、世界动作表里**没有**的伤害动作，按动作汇总条数。
    ///
    /// 这一份是 §4.4 ⑤ "非关键未知必须列明确排除名单，不能未知即排除"的落点：
    /// 药、自动攻击、别的职业 id 都在这儿点名，而不是从分母里静默消失。
    /// </summary>
    public readonly record struct DamageUnmappedAction(uint ActionId, int Count);

    /// <summary>buff 区间配对结果（总计 + 逐状态 + 前若干个未配对样例）。</summary>
    public readonly record struct BuffMatch(
        int LogIntervals,
        int WorldIntervals,
        int Matched,
        int StartUnobserved,
        IReadOnlyList<BuffStatusMatch> Statuses,
        IReadOnlyList<BuffMismatch> Examples)
    {
        public double Rate => FidelityMeasurement.Rate(Matched, LogIntervals);
    }

    /// <summary>逐状态的 buff 区间配对与偏差分位。</summary>
    public readonly record struct BuffStatusMatch(uint StatusId, int Log, int World, int Matched)
    {
        /// <summary>起边偏差（世界 − 日志）的 p50 / p90，毫秒；配不上的区间按最近的同状态世界区间算。</summary>
        public double StartDeltaP50Ms { get; init; }

        /// <summary>起边偏差 p90。</summary>
        public double StartDeltaP90Ms { get; init; }

        /// <summary>止边偏差的 p50。</summary>
        public double EndDeltaP50Ms { get; init; }

        /// <summary>止边偏差的 p90。</summary>
        public double EndDeltaP90Ms { get; init; }

        /// <summary>没配上且世界里整段没有该状态区间的条数。</summary>
        public int NoWorldInterval { get; init; }

        /// <summary>没配上且起边偏差超过 ±300 ms 的条数。</summary>
        public int StartOutsideWindow { get; init; }

        /// <summary>没配上且起边在窗内、止边超过 ±300 ms 的条数。</summary>
        public int EndOutsideWindow { get; init; }

        /// <summary>由 refreshbuff 打开、起点不可观测的区间条数（不进命中率分母）。</summary>
        public int StartUnobserved { get; init; }

        /// <summary>所有日志区间到配对（或最近）世界区间的起边偏差原文（聚合层要重算分位）。</summary>
        public IReadOnlyList<long> StartDeltas { get; init; } = [];

        /// <summary>同上，止边。</summary>
        public IReadOnlyList<long> EndDeltas { get; init; } = [];
    }

    /// <summary>一条没配上的 buff 区间与它最近的世界区间（最多进报告前 10 条）。</summary>
    public readonly record struct BuffMismatch(
        uint StatusId,
        long LogStartMs,
        long LogEndMs,
        long? WorldStartMs,
        long? WorldEndMs,
        string Cause);

    /// <summary>
    /// 门用的 buff 对齐：日志区间起点用**施加动作的 cast 时刻**（`AnchoredStartMs`），世界区间用状态时间线。
    /// 起边 ±300 ms；止边比**时长**（世界 on 时长 vs 日志 applybuff→removebuff 时长）±300 ms——
    /// 日志的 applybuff 与 removebuff 被同一个施加延迟整体后移，比绝对止边会把它当成时长错误。
    /// 剩下的按 missing / durationMismatch / extra / semantic 分类。
    /// </summary>
    public readonly record struct BuffAnchoredMatch(
        int Log,
        int Anchored,
        int Unanchored,
        int Matched,
        int Missing,
        int DurationMismatch,
        int Extra,
        int Semantic,
        double StartDeltaP50Ms,
        double StartDeltaP90Ms,
        double EndDeltaP50Ms,
        double EndDeltaP90Ms,
        IReadOnlyList<BuffAnchoredStatusMatch> Statuses)
    {
        public double Rate => FidelityMeasurement.Rate(Matched, Anchored);
    }

    /// <summary>逐状态的锚定 buff 对齐与时长。</summary>
    public readonly record struct BuffAnchoredStatusMatch(
        uint StatusId,
        int Log,
        int Anchored,
        int Unanchored,
        int Matched,
        int Missing,
        int DurationMismatch,
        int Extra,
        int Semantic,
        double StartDeltaP50Ms,
        double StartDeltaP90Ms,
        double EndDeltaP50Ms,
        double EndDeltaP90Ms,
        double LogDurationP50Ms,
        double WorldDurationP50Ms)
    {
        /// <summary>配对区间的起边偏差原文（聚合层重算分位用）。</summary>
        public IReadOnlyList<long> StartDeltas { get; init; } = [];

        /// <summary>配对区间的止边偏差原文。</summary>
        public IReadOnlyList<long> EndDeltas { get; init; } = [];

        /// <summary>日志侧区间时长（锚点到 removebuff）原文。</summary>
        public IReadOnlyList<long> LogDurations { get; init; } = [];

        /// <summary>世界侧区间时长原文。</summary>
        public IReadOnlyList<long> WorldDurations { get; init; } = [];
    }

    /// <summary>DoT 多余跳的一条按目标的分桶。</summary>
    public readonly record struct ExtraTickTarget(long TargetObjectId, int Count);

    /// <summary>DoT 多余跳的逐状态归因（每个多余跳只落一个桶）。</summary>
    public readonly record struct ExtraTickStatus(
        uint StatusId,
        int Count,
        int InUntargetable,
        int TargetDead,
        int AfterLogRemoval,
        int Unclassified);

    /// <summary>
    /// DoT 多余跳：世界侧配不上任何日志跳、且不落在任何日志窗口里的跳。
    /// `InsideWindow` 是"落在窗口里但时刻对不上"的另一类（不算多余跳，单独报）。
    /// 桶是**优先级互斥**的：dead &gt; idle &gt; afterRemoval，剩下的落 `Unclassified`，
    /// 因此 `TargetDead + InUntargetable + AfterLogRemoval + Unclassified == Total`（可加）。
    /// </summary>
    public readonly record struct ExtraTicks(
        int Total,
        int InsideWindow,
        int InUntargetable,
        int TargetDead,
        int AfterLogRemoval,
        int Unclassified,
        IReadOnlyList<ExtraTickTarget> ByTarget,
        IReadOnlyList<ExtraTickStatus> ByStatus);

    /// <summary>按状态与动作锚点对齐 buff 区间（门口径）。</summary>
    public static BuffAnchoredMatch MatchAnchoredBuffIntervals(
        IReadOnlyList<FidelityBuffInterval> log,
        IReadOnlyList<FidelityBuffInterval> world)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(world);

        // 铺行的范围 = 认证范围（全部建模的自身 buff）。**这不改动棘轮读数**：棘轮只读
        // status 141 那一行，而扩范围不会改变任何单个状态的配对（141 实测 89/100 不变）。
        var statusIds = new SortedSet<uint>();
        for (var index = 0; index < Profile.CertifiedBuffStatuses.Count; index++)
            statusIds.Add(Profile.CertifiedBuffStatuses[index]);
        for (var index = 0; index < log.Count; index++)
            statusIds.Add(log[index].StatusId);
        for (var index = 0; index < world.Count; index++)
            statusIds.Add(world[index].StatusId);

        var ordered = new List<uint>();
        foreach (var statusId in statusIds)
            ordered.Add(statusId);

        var startDeltas = new List<long>();
        var endDeltas = new List<long>();
        var rows = new List<BuffAnchoredStatusMatch>(ordered.Count);
        var totalLog = 0;
        var totalAnchored = 0;
        var totalUnanchored = 0;
        var totalMatched = 0;
        var totalMissing = 0;
        var totalDurationMismatch = 0;
        var totalExtra = 0;
        var totalSemantic = 0;

        for (var statusIndex = 0; statusIndex < ordered.Count; statusIndex++)
        {
            var statusId = ordered[statusIndex];
            var logAll = new List<FidelityBuffInterval>();
            for (var index = 0; index < log.Count; index++)
            {
                if (log[index].StatusId == statusId)
                    logAll.Add(log[index]);
            }

            var worldAll = new List<FidelityBuffInterval>();
            for (var index = 0; index < world.Count; index++)
            {
                if (world[index].StatusId == statusId)
                    worldAll.Add(world[index]);
            }

            var anchoredLog = new List<FidelityBuffInterval>();
            for (var index = 0; index < logAll.Count; index++)
            {
                if (logAll[index].AnchoredStartMs is not null)
                    anchoredLog.Add(logAll[index]);
            }

            anchoredLog.Sort(static (left, right) =>
                left.AnchoredStartMs.GetValueOrDefault().CompareTo(right.AnchoredStartMs.GetValueOrDefault()));
            var orderedWorld = SortIntervals(worldAll);
            var used = new bool[orderedWorld.Length];
            var matched = 0;
            var missing = 0;
            var durationMismatch = 0;
            var statusStart = new List<long>();
            var statusEnd = new List<long>();
            for (var index = 0; index < anchoredLog.Count; index++)
            {
                var interval = anchoredLog[index];
                var anchor = interval.AnchoredStartMs!.Value;
                var best = -1;
                var bestDelta = long.MaxValue;
                var logDuration = interval.EndMs - interval.StartMs;
                for (var candidate = 0; candidate < orderedWorld.Length; candidate++)
                {
                    if (used[candidate] || orderedWorld[candidate].StatusId != statusId)
                        continue;
                    var startDelta = Math.Abs(orderedWorld[candidate].StartMs - anchor);
                    // 止边比的是**时长**：日志的 applybuff 与 removebuff 被同一个施加延迟整体后移
                    // （141 实测 applybuff +624 ms、removebuff 也 +592 ms），比绝对止边会把这一个常量
                    // 当成世界时长错误。时长是这个世界真正拥有的量。
                    var worldDuration = orderedWorld[candidate].EndMs - orderedWorld[candidate].StartMs;
                    var endDelta = Math.Abs(worldDuration - logDuration);
                    // **止边有两条同样合法的证据，取更贴近的那条。**
                    //
                    // 这条口径的来历：世界的区间从**施加动作的 cast** 起算，而日志的 `removebuff`
                    // 在多数副本里是 `applybuff + 20 s`（实测 lindwurm `we - remove = −642 ms`，
                    // 因为 `applybuff` 本身就比 `cast` 晚一个动画锁）。拿绝对止边去比会把这个常量
                    // 记成"时长不符"，所以一直用**时长**比——那正好抵掉这个常量。
                    //
                    // 但另有一类：`removebuff` 落在 `cast + 时长` 上（实测 m2s 有 10/98 段，
                    // 世界末端与日志 `removebuff` **逐毫秒相同**、`we - remove = 0`）。这类用时长比
                    // 会差出一个动画锁（约 620 ms > 300 ms 窗）而被判失败，可两侧其实说的是同一个
                    // 物理时刻。所以止边认两条证据里的任一条：**时长相等**或**绝对止边相等**。
                    // 起边仍然只认 `cast` 锚点 ±300 ms，没有放宽。
                    var endAbsolute = Math.Abs(orderedWorld[candidate].EndMs - interval.EndMs);
                    if (endAbsolute < endDelta)
                        endDelta = endAbsolute;
                    if (startDelta > BuffWindowMs || endDelta > BuffWindowMs)
                        continue;
                    var delta = startDelta + endDelta;
                    if (delta >= bestDelta)
                        continue;
                    best = candidate;
                    bestDelta = delta;
                }

                if (best >= 0)
                {
                    used[best] = true;
                    matched++;
                    statusStart.Add(orderedWorld[best].StartMs - anchor);
                    statusEnd.Add((orderedWorld[best].EndMs - orderedWorld[best].StartMs) - logDuration);
                    continue;
                }

                // 起边在窗内、止边不在 = 时长不符；起边也不在 = 世界整段没有这段。
                var startInside = false;
                for (var candidate = 0; candidate < orderedWorld.Length; candidate++)
                {
                    if (orderedWorld[candidate].StatusId != statusId)
                        continue;
                    if (Math.Abs(orderedWorld[candidate].StartMs - anchor) > BuffWindowMs)
                        continue;
                    startInside = true;
                    break;
                }

                if (startInside)
                    durationMismatch++;
                else
                    missing++;

            }

            var usedCount = 0;
            for (var index = 0; index < used.Length; index++)
            {
                if (used[index])
                    usedCount++;
            }

            var extra = orderedWorld.Length - usedCount;
            var semantic = statusId is 2_216 or 2_217 or 2_218 ? extra : 0;
            var logDurations = new List<long>();
            for (var index = 0; index < anchoredLog.Count; index++)
                logDurations.Add(anchoredLog[index].EndMs - anchoredLog[index].StartMs);
            var worldDurations = new List<long>();
            for (var index = 0; index < orderedWorld.Length; index++)
                worldDurations.Add(orderedWorld[index].EndMs - orderedWorld[index].StartMs);

            rows.Add(new BuffAnchoredStatusMatch(
                statusId,
                logAll.Count,
                anchoredLog.Count,
                logAll.Count - anchoredLog.Count,
                matched,
                missing,
                durationMismatch,
                extra,
                semantic,
                PercentileOf(statusStart, 50),
                PercentileOf(statusStart, 90),
                PercentileOf(statusEnd, 50),
                PercentileOf(statusEnd, 90),
                MedianLong(logDurations),
                MedianLong(worldDurations))
            {
                StartDeltas = statusStart,
                EndDeltas = statusEnd,
                LogDurations = logDurations,
                WorldDurations = worldDurations,
            });

            totalLog += logAll.Count;
            totalAnchored += anchoredLog.Count;
            totalUnanchored += logAll.Count - anchoredLog.Count;
            totalMatched += matched;
            totalMissing += missing;
            totalDurationMismatch += durationMismatch;
            totalExtra += extra;
            totalSemantic += semantic;
            startDeltas.AddRange(statusStart);
            endDeltas.AddRange(statusEnd);
        }

        return new BuffAnchoredMatch(totalLog, totalAnchored, totalUnanchored, totalMatched, totalMissing,
            totalDurationMismatch, totalExtra, totalSemantic,
            PercentileOf(startDeltas, 50), PercentileOf(startDeltas, 90),
            PercentileOf(endDeltas, 50), PercentileOf(endDeltas, 90), rows);
    }

    /// <summary>
    /// DoT 多余跳归因：世界跳先与日志跳按 (状态, ±100 ms) 一对一配对，剩下的再看是否落在
    /// 某个日志窗口里；不在任何窗口里的才是"多余跳"，并按 不可选中 / 目标已死 / 日志窗口已关 分桶。
    /// </summary>
    public static ExtraTicks AttributeExtraTicks(
        IReadOnlyList<FidelityLogTick> logTicks,
        IReadOnlyList<FidelityLogTick> worldTicks,
        IReadOnlyList<FidelityDotWindow> logWindows,
        long bossTargetId,
        IReadOnlyList<(long StartMs, long EndMs)> untargetable,
        IReadOnlyList<FidelityLogDeath> deaths)
    {
        ArgumentNullException.ThrowIfNull(logTicks);
        ArgumentNullException.ThrowIfNull(worldTicks);
        ArgumentNullException.ThrowIfNull(logWindows);

        var orderedLog = Sort(logTicks);
        var orderedWorld = Sort(worldTicks);
        var usedLog = new bool[orderedLog.Length];
        var lastBossWindowEnd = new Dictionary<uint, long>();
        for (var index = 0; index < logWindows.Count; index++)
        {
            var window = logWindows[index];
            if (window.TargetId != bossTargetId)
                continue;
            lastBossWindowEnd[window.StatusId] = Math.Max(
                lastBossWindowEnd.GetValueOrDefault(window.StatusId), window.EndMs);
        }

        var outside = 0;
        var insideWindow = 0;
        var inUntargetable = 0;
        var targetDead = 0;
        var afterRemoval = 0;
        var unclassified = 0;
        var byTarget = new SortedDictionary<long, int>();
        var byStatus = new SortedDictionary<uint, (int Count, int Idle, int Dead, int AfterRemoval, int Unclassified)>();

        for (var worldIndex = 0; worldIndex < orderedWorld.Length; worldIndex++)
        {
            var tick = orderedWorld[worldIndex];
            var matched = false;
            for (var logIndex = 0; logIndex < orderedLog.Length; logIndex++)
            {
                if (usedLog[logIndex] || orderedLog[logIndex].StatusId != tick.StatusId)
                    continue;
                if (Math.Abs(orderedLog[logIndex].AtMs - tick.AtMs) > DotTickWindowMs)
                    continue;
                usedLog[logIndex] = true;
                matched = true;
                break;
            }

            if (matched)
                continue;

            var coversAnyWindow = false;
            for (var index = 0; index < logWindows.Count; index++)
            {
                var window = logWindows[index];
                if (window.StatusId != tick.StatusId || tick.AtMs < window.StartMs || tick.AtMs >= window.EndMs)
                    continue;
                coversAnyWindow = true;
                break;
            }

            if (coversAnyWindow)
            {
                insideWindow++;
                continue;
            }

            outside++;
            byTarget[tick.TargetId] = byTarget.GetValueOrDefault(tick.TargetId) + 1;
            var idle = false;
            for (var index = 0; index < untargetable.Count; index++)
            {
                if (tick.AtMs < untargetable[index].StartMs || tick.AtMs >= untargetable[index].EndMs)
                    continue;
                idle = true;
                break;
            }

            var dead = false;
            for (var index = 0; index < deaths.Count; index++)
            {
                if (deaths[index].TargetId != bossTargetId || deaths[index].AtMs > tick.AtMs)
                    continue;
                dead = true;
                break;
            }

            var closed = lastBossWindowEnd.TryGetValue(tick.StatusId, out var lastEnd) && tick.AtMs >= lastEnd;
            // 优先级互斥（dead > idle > afterRemoval）：一个跳同时满足多条时只记最具体的那一桶，
            // 剩下的落 unclassified，这样四桶之和恒等于 Total（报告里的 `additive` 才是真的）。
            var sum = byStatus.GetValueOrDefault(tick.StatusId);
            sum.Count++;
            if (dead)
            {
                targetDead++;
                sum.Dead++;
            }
            else if (idle)
            {
                inUntargetable++;
                sum.Idle++;
            }
            else if (closed)
            {
                afterRemoval++;
                sum.AfterRemoval++;
            }
            else
            {
                unclassified++;
                sum.Unclassified++;
            }

            byStatus[tick.StatusId] = sum;
        }

        var targetRows = new List<ExtraTickTarget>(byTarget.Count);
        foreach (var (target, count) in byTarget)
            targetRows.Add(new ExtraTickTarget(target, count));
        var statusRows = new List<ExtraTickStatus>(byStatus.Count);
        foreach (var (statusId, sum) in byStatus)
        {
            statusRows.Add(new ExtraTickStatus(
                statusId, sum.Count, sum.Idle, sum.Dead, sum.AfterRemoval, sum.Unclassified));
        }

        return new ExtraTicks(outside, insideWindow, inUntargetable, targetDead, afterRemoval, unclassified,
            targetRows, statusRows);
    }

    private static double MedianLong(List<long> values) => PercentileOf(values, 50);

    /// <summary>
    /// cast 一对一贪心：按日志顺序逐条找"同 (actionId, lane)、未用、|Δt| ≤ 100 ms 且 Δt 最小"的执行。
    /// 日志顺序固定、候选取最近，所以同样的输入永远给同样的配对。
    /// </summary>
    public static CastMatch MatchCasts(IReadOnlyList<LogCast> log, IReadOnlyList<ExecutedCast> executed)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(executed);
        var used = new bool[executed.Count];
        var gcdMatched = 0;
        var ogcdMatched = 0;
        var gcdTotal = 0;
        var ogcdTotal = 0;
        var unmatched = new List<LogCast>();
        for (var index = 0; index < log.Count; index++)
        {
            var cast = log[index];
            if (cast.IsGcd)
                gcdTotal++;
            else
                ogcdTotal++;

            var best = -1;
            var bestDelta = long.MaxValue;
            for (var candidate = 0; candidate < executed.Count; candidate++)
            {
                if (used[candidate] || executed[candidate].ActionId != cast.ActionId)
                    continue;
                if (executed[candidate].IsGcd != cast.IsGcd)
                    continue;
                var delta = Math.Abs(executed[candidate].AtMs - cast.AtMs);
                if (delta > CastWindowMs || delta >= bestDelta)
                    continue;
                best = candidate;
                bestDelta = delta;
            }

            if (best < 0)
            {
                unmatched.Add(cast);
                continue;
            }

            used[best] = true;
            if (cast.IsGcd)
                gcdMatched++;
            else
                ogcdMatched++;
        }

        var matched = gcdMatched + ogcdMatched;
        return new CastMatch(matched, log.Count, gcdMatched, gcdTotal, ogcdMatched, ogcdTotal, unmatched);
    }

    /// <summary>
    /// DoT 窗口判定。`bossTargetId` 是这条 parse 的主目标 actor id；只有挂在该目标上的窗口计入门。
    ///
    /// <para>
    /// 重放侧现在带两个敌对落点（主目标与第二个 boss），并且**每个窗口都按目标身份与跳比对**
    /// （<see cref="CollectWorldTicks"/> 比 `TargetId`）。<paramref name="secondBossTargetId"/>
    /// 非 0 时，第二个 boss 上的窗口**也计入门**——这正是计划 §5.2 第 6 条要的"同一 cast 对两目标的
    /// 合法效果各自计入"：日志里那是另一条独立生命周期，世界侧也有独立落点与独立的 DoT 槽，
    /// 两边按同一个目标身份比，没有任何串目标的余地。
    /// </para>
    /// <para>
    /// **小怪仍然计不进门**：世界只有两个敌对落点，没有小怪槽，硬算就是拿世界表达不了的事去判它。
    /// 那些窗口继续如实记进 `OffTargetOther*`，`dot.offTarget.measured` 说明哪一半进得了门。
    /// </para>
    /// <para>
    /// `untargetable` 是时间轴上"不可选中"的区间，用来归因"世界仍跳伤害"的那部分多余跳。
    /// </para>
    /// </summary>
    public static DotMatch MeasureDotWindows(
        IReadOnlyList<FidelityDotWindow> windows,
        IReadOnlyList<FidelityLogTick> logTicks,
        IReadOnlyList<FidelityLogTick> worldTicks,
        long bossTargetId,
        IReadOnlyList<(long StartMs, long EndMs)>? untargetable = null,
        IReadOnlySet<long>? bossActors = null,
        long secondBossTargetId = 0,
        long addTargetId = 0,
        IReadOnlyList<long>? addTargetIds = null)
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(logTicks);
        ArgumentNullException.ThrowIfNull(worldTicks);

        var statusIds = new SortedSet<uint>();
        for (var index = 0; index < Profile.DotStatuses.Count; index++)
            statusIds.Add(Profile.DotStatuses[index]);
        for (var index = 0; index < windows.Count; index++)
            statusIds.Add(windows[index].StatusId);

        var ordered = new List<uint>();
        foreach (var statusId in statusIds)
            ordered.Add(statusId);

        var aggregates = new Dictionary<uint, Aggregate>();
        for (var index = 0; index < ordered.Count; index++)
            aggregates[ordered[index]] = new Aggregate();

        var all = new Aggregate();
        var deltaCounts = new SortedDictionary<int, int>();
        for (var windowIndex = 0; windowIndex < windows.Count; windowIndex++)
        {
            var window = windows[windowIndex];
            var onTarget = bossTargetId > 0 && window.TargetId == bossTargetId;
            var onSecondBoss = secondBossTargetId > 0 && window.TargetId == secondBossTargetId;
            var onAdd = addTargetId > 0 && window.TargetId == addTargetId;
            if (!onAdd && addTargetIds is { Count: > 0 })
            {
                for (var slotIndex = 0; slotIndex < addTargetIds.Count; slotIndex++)
                {
                    if (addTargetIds[slotIndex] > 0 && window.TargetId == addTargetIds[slotIndex])
                    {
                        onAdd = true;
                        break;
                    }
                }
            }
            var log = CollectLogTicks(logTicks, window);
            if (!onTarget && !onSecondBoss && !onAdd)
            {
                all.OffTargetWindows++;
                all.OffTargetLogTicks += log.Count;
                if (bossActors is not null && bossActors.Contains(window.TargetId))
                {
                    all.OffTargetBossWindows++;
                    all.OffTargetBossLogTicks += log.Count;
                }
                else
                {
                    all.OffTargetOtherWindows++;
                    all.OffTargetOtherLogTicks += log.Count;
                }

                var offTargetStatus = aggregates[window.StatusId];
                offTargetStatus.OffTargetWindows++;
                offTargetStatus.OffTargetLogTicks += log.Count;
                aggregates[window.StatusId] = offTargetStatus;
                continue;
            }

            // 主目标（以及计入门的第二个 boss）上零日志跳的窗口进不了任何口径：既不能算
            // coverage-shortfall（没有可比的跳），也不能算通过。整窗排除出分母，单独计数（`dot.emptyWindows`）。
            if (log.Count == 0)
            {
                var empty = aggregates[window.StatusId];
                empty.EmptyWindows++;
                aggregates[window.StatusId] = empty;
                all.EmptyWindows++;
                continue;
            }

            var world = CollectWorldTicks(worldTicks, window);
            var matched = MatchTimes(log, world, DotTickWindowMs);
            var delta = world.Count - log.Count;

            // 每个窗口只记一次。这行以前被写了两次，于是 `tickCountDelta` 的每一档计数都是真实窗口数
            // 的两倍（m2s 实测 852 对 426 个窗口）——把"分布"和"窗口数"并排放时两边对不上，
            // 而两边各自看起来都很正常。修正后分布之和必须等于 `n`。
            deltaCounts[delta] = deltaCounts.GetValueOrDefault(delta) + 1;
            var excessIdle = 0;
            if (untargetable is { Count: > 0 })
            {
                for (var tickIndex = 0; tickIndex < world.Count; tickIndex++)
                {
                    for (var segmentIndex = 0; segmentIndex < untargetable.Count; segmentIndex++)
                    {
                        var segment = untargetable[segmentIndex];
                        if (world[tickIndex] < segment.StartMs || world[tickIndex] >= segment.EndMs)
                            continue;
                        excessIdle++;
                        break;
                    }
                }
            }

            var summed = aggregates[window.StatusId];
            summed.Windows++;
            summed.LogTicks += log.Count;
            summed.WorldTicks += world.Count;
            summed.MatchedTicks += matched;
            summed.ExcessTicksInUntargetable += excessIdle;
            all.Windows++;
            all.LogTicks += log.Count;
            all.WorldTicks += world.Count;
            all.MatchedTicks += matched;
            all.ExcessTicksInUntargetable += excessIdle;
            if (Math.Abs(delta) <= 1 && matched >= Math.Max(0, log.Count - 1))
            {
                summed.Passed++;
                all.Passed++;
            }
            else if (delta < -1)
            {
                summed.CoverageDeficit++;
                all.CoverageDeficit++;
            }
            else if (delta > 1)
            {
                summed.CoverageExcess++;
                all.CoverageExcess++;
            }
            else
            {
                summed.Timing++;
                all.Timing++;
            }

            aggregates[window.StatusId] = summed;
        }

        var rows = new List<DotStatusMatch>(ordered.Count);
        for (var index = 0; index < ordered.Count; index++)
        {
            var statusId = ordered[index];
            var sum = aggregates[statusId];
            rows.Add(new DotStatusMatch(statusId, sum.Windows, sum.Passed, sum.LogTicks, sum.WorldTicks,
                sum.MatchedTicks, sum.CoverageDeficit, sum.CoverageExcess, sum.Timing,
                sum.OffTargetWindows, sum.OffTargetLogTicks)
            {
                EmptyWindows = sum.EmptyWindows,
            });
        }

        var buckets = new List<DeltaBucket>(deltaCounts.Count);
        foreach (var (delta, count) in deltaCounts)
            buckets.Add(new DeltaBucket(delta, count));

        return new DotMatch(all.Windows, all.Passed, all.LogTicks, all.WorldTicks, all.MatchedTicks, rows,
            all.CoverageDeficit, all.CoverageExcess, all.Timing, buckets,
            all.OffTargetWindows, all.OffTargetLogTicks)
        {
            ExcessTicksInUntargetable = all.ExcessTicksInUntargetable,
            OffTargetBossWindows = all.OffTargetBossWindows,
            OffTargetBossLogTicks = all.OffTargetBossLogTicks,
            OffTargetOtherWindows = all.OffTargetOtherWindows,
            OffTargetOtherLogTicks = all.OffTargetOtherLogTicks,
            EmptyWindows = all.EmptyWindows,
        };
    }

    /// <summary>
    /// 不分窗口的全局 DoT 跳召回：按 (状态, ±100 ms) 一对一贪心。
    ///
    /// 传进来的两侧必须**同口径**：分母是 `dot.logTicks`（只数主目标上的日志跳），所以世界侧也必须
    /// 只给主目标。以前这里把 `canonical` 的全部世界跳（含挂在已被排除的 add / 另一个 boss 上的）
    /// 都递进来，于是 m2s 报出 `5522/4720 = 117 %` —— 一个召回率不可能超过 100 % 的读数，
    /// 而它看起来只是"世界跳得更多"。分母是"主目标日志跳"，分子就必须是"主目标世界跳"。
    /// </summary>
    public static int MatchDotTicksGlobal(
        IReadOnlyList<FidelityLogTick> logTicks,
        IReadOnlyList<FidelityLogTick> worldTicks)
    {
        ArgumentNullException.ThrowIfNull(logTicks);
        ArgumentNullException.ThrowIfNull(worldTicks);
        var orderedLog = Sort(logTicks);
        var orderedWorld = Sort(worldTicks);
        var used = new bool[orderedWorld.Length];
        var matched = 0;
        for (var index = 0; index < orderedLog.Length; index++)
        {
            var tick = orderedLog[index];
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var candidate = 0; candidate < orderedWorld.Length; candidate++)
            {
                if (used[candidate] || orderedWorld[candidate].StatusId != tick.StatusId)
                    continue;
                var delta = Math.Abs(orderedWorld[candidate].AtMs - tick.AtMs);
                if (delta > DotTickWindowMs || delta >= bestDelta)
                    continue;
                best = candidate;
                bestDelta = delta;
            }

            if (best < 0)
                continue;
            used[best] = true;
            matched++;
        }

        return matched;
    }

    /// <summary>
    /// buff 区间一对一贪心：按日志区间顺序，找同状态、起止都在 ±300 ms 内且总偏差最小的未用世界区间。
    /// 未配上的区间记一条样例与归因（no-world-interval / start-outside-window / end-outside-window）。
    /// </summary>
    public static BuffMatch MatchBuffIntervals(
        IReadOnlyList<FidelityBuffInterval> log,
        IReadOnlyList<FidelityBuffInterval> world)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(world);

        // 铺行的范围 = 认证范围（全部建模的自身 buff）。**这不改动棘轮读数**：棘轮只读
        // status 141 那一行，而扩范围不会改变任何单个状态的配对（141 实测 89/100 不变）。
        var statusIds = new SortedSet<uint>();
        for (var index = 0; index < Profile.CertifiedBuffStatuses.Count; index++)
            statusIds.Add(Profile.CertifiedBuffStatuses[index]);
        for (var index = 0; index < log.Count; index++)
            statusIds.Add(log[index].StatusId);
        for (var index = 0; index < world.Count; index++)
            statusIds.Add(world[index].StatusId);

        var ordered = new List<uint>();
        foreach (var statusId in statusIds)
            ordered.Add(statusId);

        var logCounts = new Dictionary<uint, int>();
        var worldCounts = new Dictionary<uint, int>();
        var matchedCounts = new Dictionary<uint, int>();
        var startDeltas = new Dictionary<uint, List<long>>();
        var endDeltas = new Dictionary<uint, List<long>>();
        var noWorld = new Dictionary<uint, int>();
        var startOutside = new Dictionary<uint, int>();
        var endOutside = new Dictionary<uint, int>();
        var unobserved = new Dictionary<uint, int>();
        for (var index = 0; index < ordered.Count; index++)
        {
            var statusId = ordered[index];
            logCounts[statusId] = 0;
            worldCounts[statusId] = 0;
            matchedCounts[statusId] = 0;
            startDeltas[statusId] = [];
            endDeltas[statusId] = [];
            noWorld[statusId] = 0;
            startOutside[statusId] = 0;
            endOutside[statusId] = 0;
            unobserved[statusId] = 0;
        }

        // refresh 开的区间起点不可观测：单独计数、不进分母（拿一条 refresh 的时刻当"施加时刻"比 ±300 是错的）。
        var observed = new List<FidelityBuffInterval>(log.Count);
        for (var index = 0; index < log.Count; index++)
        {
            var interval = log[index];
            if (interval.StartObserved)
            {
                observed.Add(interval);
                logCounts[interval.StatusId] = logCounts.GetValueOrDefault(interval.StatusId) + 1;
            }
            else
            {
                unobserved[interval.StatusId] = unobserved.GetValueOrDefault(interval.StatusId) + 1;
            }
        }

        for (var index = 0; index < world.Count; index++)
            worldCounts[world[index].StatusId] = worldCounts.GetValueOrDefault(world[index].StatusId) + 1;

        var orderedLog = SortIntervals(observed);
        var orderedWorld = SortIntervals(world);
        var used = new bool[orderedWorld.Length];
        var examples = new List<BuffMismatch>();
        for (var index = 0; index < orderedLog.Length; index++)
        {
            var interval = orderedLog[index];
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var candidate = 0; candidate < orderedWorld.Length; candidate++)
            {
                if (used[candidate] || orderedWorld[candidate].StatusId != interval.StatusId)
                    continue;
                var startDelta = Math.Abs(orderedWorld[candidate].StartMs - interval.StartMs);
                var endDelta = Math.Abs(orderedWorld[candidate].EndMs - interval.EndMs);
                if (startDelta > BuffWindowMs || endDelta > BuffWindowMs)
                    continue;
                var delta = startDelta + endDelta;
                if (delta >= bestDelta)
                    continue;
                best = candidate;
                bestDelta = delta;
            }

            if (best >= 0)
            {
                used[best] = true;
                matchedCounts[interval.StatusId] = matchedCounts.GetValueOrDefault(interval.StatusId) + 1;
                startDeltas[interval.StatusId].Add(orderedWorld[best].StartMs - interval.StartMs);
                endDeltas[interval.StatusId].Add(orderedWorld[best].EndMs - interval.EndMs);
                continue;
            }

            // 没配上：找最近的同状态世界区间，既算偏差也用来归因。
            var nearest = -1;
            var nearestDelta = long.MaxValue;
            for (var candidate = 0; candidate < orderedWorld.Length; candidate++)
            {
                if (orderedWorld[candidate].StatusId != interval.StatusId)
                    continue;
                var delta = Math.Abs(orderedWorld[candidate].StartMs - interval.StartMs);
                if (delta >= nearestDelta)
                    continue;
                nearest = candidate;
                nearestDelta = delta;
            }

            if (nearest < 0)
            {
                noWorld[interval.StatusId] = noWorld.GetValueOrDefault(interval.StatusId) + 1;
                examples.Add(new BuffMismatch(interval.StatusId, interval.StartMs, interval.EndMs, null, null,
                    "no-world-interval"));
                continue;
            }

            var start = orderedWorld[nearest].StartMs - interval.StartMs;
            var end = orderedWorld[nearest].EndMs - interval.EndMs;
            startDeltas[interval.StatusId].Add(start);
            endDeltas[interval.StatusId].Add(end);
            var cause = Math.Abs(start) > BuffWindowMs ? "start-outside-window" : "end-outside-window";
            if (cause == "start-outside-window")
                startOutside[interval.StatusId] = startOutside.GetValueOrDefault(interval.StatusId) + 1;
            else
                endOutside[interval.StatusId] = endOutside.GetValueOrDefault(interval.StatusId) + 1;
            examples.Add(new BuffMismatch(interval.StatusId, interval.StartMs, interval.EndMs,
                orderedWorld[nearest].StartMs, orderedWorld[nearest].EndMs, cause));
        }

        var rows = new List<BuffStatusMatch>(ordered.Count);
        var totalMatched = 0;
        for (var index = 0; index < ordered.Count; index++)
        {
            var statusId = ordered[index];
            var matched = matchedCounts.GetValueOrDefault(statusId);
            totalMatched += matched;
            rows.Add(new BuffStatusMatch(statusId, logCounts.GetValueOrDefault(statusId),
                worldCounts.GetValueOrDefault(statusId), matched)
            {
                StartDeltaP50Ms = PercentileOf(startDeltas[statusId], 50),
                StartDeltaP90Ms = PercentileOf(startDeltas[statusId], 90),
                EndDeltaP50Ms = PercentileOf(endDeltas[statusId], 50),
                EndDeltaP90Ms = PercentileOf(endDeltas[statusId], 90),
                NoWorldInterval = noWorld.GetValueOrDefault(statusId),
                StartOutsideWindow = startOutside.GetValueOrDefault(statusId),
                EndOutsideWindow = endOutside.GetValueOrDefault(statusId),
                StartUnobserved = unobserved.GetValueOrDefault(statusId),
                StartDeltas = startDeltas[statusId],
                EndDeltas = endDeltas[statusId],
            });
        }

        var unobservedTotal = 0;
        foreach (var (statusId, count) in unobserved)
            unobservedTotal += count;
        return new BuffMatch(observed.Count, world.Count, totalMatched, unobservedTotal, rows, examples);
    }

    /// <summary>有符号偏差的中位数（空表返回 0；偶数取中间两个的平均）。</summary>
    public static double MedianOf(IReadOnlyList<long> values) => PercentileOf(values, 50);

    /// <summary>
    /// 有符号偏差的百分位（最近秩次：`ceil(percent/100 * n) - 1`，先升序排序）。
    /// 空表返回 0；不是"绝对值分位"，方向信息保留下来（负数 = 世界比日志早）。
    /// </summary>
    public static double PercentileOf(IReadOnlyList<long> values, int percent)
    {
        if (values.Count == 0)
            return 0d;
        var ordered = new List<long>(values);
        ordered.Sort();
        var rank = (int)Math.Ceiling(percent / 100d * ordered.Count);
        return ordered[Math.Clamp(rank - 1, 0, ordered.Count - 1)];
    }

    /// <summary>比率；分母为 0 时返回 0（报告里另有 n，0 不会被当成"完美"）。</summary>
    public static double Rate(int matched, int total) => total <= 0 ? 0d : (double)matched / total;

    private static List<long> CollectLogTicks(IReadOnlyList<FidelityLogTick> ticks, in FidelityDotWindow window)
    {
        var result = new List<long>();
        for (var index = 0; index < ticks.Count; index++)
        {
            var tick = ticks[index];
            if (tick.StatusId != window.StatusId || tick.TargetId != window.TargetId
                || tick.AtMs < window.StartMs || tick.AtMs >= window.EndMs)
                continue;
            result.Add(tick.AtMs);
        }

        result.Sort();
        return result;
    }

    // 世界这一侧按**状态 + 目标**取跳。以前只按状态、注释还写着"世界只有一个目标"——
    // 那是单目标重放的旧前提。双目标重放里两个 boss 各挂一套 DoT，只按状态取跳会把
    // 另一边的跳算进这个窗口（时间上重叠时），于是"世界跳多了"其实是对面那个目标的。
    private static List<long> CollectWorldTicks(IReadOnlyList<FidelityLogTick> ticks, in FidelityDotWindow window)
    {
        var result = new List<long>();
        for (var index = 0; index < ticks.Count; index++)
        {
            var tick = ticks[index];
            if (tick.StatusId != window.StatusId || tick.TargetId != window.TargetId
                || tick.AtMs < window.StartMs || tick.AtMs >= window.EndMs)
                continue;
            result.Add(tick.AtMs);
        }

        result.Sort();
        return result;
    }

    // 一对一贪心：按时间顺序，每条日志跳找最近且未用的世界跳（≤ 容差）。
    private static int MatchTimes(IReadOnlyList<long> log, IReadOnlyList<long> world, long windowMs)
    {
        var used = new bool[world.Count];
        var matched = 0;
        for (var index = 0; index < log.Count; index++)
        {
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var candidate = 0; candidate < world.Count; candidate++)
            {
                if (used[candidate])
                    continue;
                var delta = Math.Abs(world[candidate] - log[index]);
                if (delta > windowMs || delta >= bestDelta)
                    continue;
                best = candidate;
                bestDelta = delta;
            }

            if (best < 0)
                continue;
            used[best] = true;
            matched++;
        }

        return matched;
    }

    private static FidelityLogTick[] Sort(IReadOnlyList<FidelityLogTick> ticks)
    {
        var copy = new FidelityLogTick[ticks.Count];
        for (var index = 0; index < ticks.Count; index++)
            copy[index] = ticks[index];
        Array.Sort(copy, static (left, right) =>
        {
            var byTime = left.AtMs.CompareTo(right.AtMs);
            return byTime != 0 ? byTime : left.StatusId.CompareTo(right.StatusId);
        });
        return copy;
    }

    private static FidelityBuffInterval[] SortIntervals(IReadOnlyList<FidelityBuffInterval> intervals)
    {
        var copy = new FidelityBuffInterval[intervals.Count];
        for (var index = 0; index < intervals.Count; index++)
            copy[index] = intervals[index];
        Array.Sort(copy, static (left, right) =>
        {
            var byStart = left.StartMs.CompareTo(right.StartMs);
            if (byStart != 0)
                return byStart;
            var byStatus = left.StatusId.CompareTo(right.StatusId);
            return byStatus != 0 ? byStatus : left.EndMs.CompareTo(right.EndMs);
        });
        return copy;
    }

    // 聚合累加器（可变，只在测量内部用）。
    private struct Aggregate
    {
        public int Windows;
        public int Passed;
        public int LogTicks;
        public int WorldTicks;
        public int MatchedTicks;
        public int CoverageDeficit;
        public int CoverageExcess;
        public int Timing;
        public int OffTargetWindows;
        public int OffTargetLogTicks;
        public int ExcessTicksInUntargetable;
        public int OffTargetBossWindows;
        public int OffTargetBossLogTicks;
        public int OffTargetOtherWindows;
        public int OffTargetOtherLogTicks;
        public int EmptyWindows;
    }
}
