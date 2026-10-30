using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个副本的一次 B6 测量：读参考集 → 逐 parse 重放（canonical / direct / identity / shift300）→
/// 汇总 cast、DoT、buff、damage 与失配原因。只读；不改世界、不改包。
///
/// **canonical 臂** = `ProcScriptDeriver` 的运气脚本 + `DirectWorldReplay` 的 500 ms 队列接受，
/// 20 ms 步长。`direct` 臂同一份代码但**不带 proc 脚本**，只用于归因（差多少是运气假设造成的）。
///
/// **identity / shift300 是这套度量的控制组**，不是读数：identity 把 canonical 臂自己接受的执行
/// （时刻 = 实际执行时刻）当成日志再放一遍，cast 与 DoT 都必须 ≥ 99 %；shift300 把所有施法时刻
/// 整体推后 300 ms 再对原日志测，cast 必须掉到阈值以下。前者证明错配不是匹配器的锅，后者证明门会红。
/// </summary>
public static class FidelityFightRunner
{
    /// <summary>B6 重放步长（与既有 500 ms 队列接受同一条口径）。</summary>
    public const int StepMs = 20;

    /// <summary>identity 控制的通过线。</summary>
    public const double IdentityThreshold = 0.99;

    /// <summary>shift300 的位移量。</summary>
    public const long ShiftMs = 300;

    // 哪些动作会挂 DoT：直接读技能表，不在报告里抄一份 id 表（抄件的失效方式很隐蔽）。
    private static readonly IReadOnlyList<uint> DotCastActionIds = [.. SimulatedActionSpecs.BardDefaults
        .Where(static spec => spec.AppliedStatuses is { } statuses
                              && statuses.Any(static status => FidelityLogData.IsDot(status.StatusId)))
        .Select(static spec => spec.ActionId)];

    // 世界动作表里**有**的伤害动作 id：直伤对账的分母只认这些。
    //
    // 从技能表推，不抄 id 表：日志里有、这张表里没有的（药、自动攻击、别的职业 id）不是"世界漏打"，
    // 而是世界根本不具备这个动作——它们逐条进 `Unmapped`，不进分母。
    // `ActionId` 与 `CanonicalId` **两个都要**：日志记的是真机解析后的 id，而技能表的键是 `ActionId`；
    // 升级形态（低级 id 在高级解析成高级动作）只出现在 `CanonicalId` 那一侧，漏掉它会把正常的替换判成未映射。
    private static readonly IReadOnlySet<uint> MappedDamageActionIds = BuildMappedDamageActionIds();


    private static IReadOnlySet<uint> BuildMappedDamageActionIds()
    {
        var ids = new HashSet<uint>();
        var specs = SimulatedActionSpecs.BardDefaults;
        for (var index = 0; index < specs.Count; index++)
        {
            var spec = specs[index];
            if (spec.Kind is not (SimulatedActionKind.Gcd or SimulatedActionKind.Ogcd))
                continue;
            ids.Add(spec.ActionId);
            // 0 表示"与 ActionId 相同"，不是动作 id 本身。
            if (spec.CanonicalId != 0)
                ids.Add(spec.CanonicalId);
        }

        return ids;
    }
    /// <summary>跑一个副本。</summary>
    public static FidelityFightMeasurement Measure(FidelityFightRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sequencesPath = Path.Combine(
            request.RepositoryRoot, "artifacts", "fflogs", request.Set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(sequencesPath))
        {
            throw new InvalidDataException(
                $"fidelity: no reference sequences at {RepositoryPath.Display(sequencesPath)}.");
        }

        var parses = FflogsSequenceImporter.ReadSequences(sequencesPath);
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve(request.Fight);

        var rows = new List<FidelityParseMeasurement>(parses.Count);
        var castMatched = 0;
        var castTotal = 0;
        var gcdMatched = 0;
        var gcdTotal = 0;
        var ogcdMatched = 0;
        var ogcdTotal = 0;
        var directMatched = 0;
        var directTotal = 0;
        var strictMatched = 0;
        var strictLogTotal = 0;
        var strictWorldTotal = 0;
        var strictGcdMatched = 0;
        var strictGcdLogTotal = 0;
        var strictGcdWorldTotal = 0;
        var strictOgcdMatched = 0;
        var strictOgcdLogTotal = 0;
        var strictOgcdWorldTotal = 0;
        var damageLogTotal = 0;
        var damageWorldTotal = 0;
        var damageMatched = 0;
        var damageMissing = 0;
        var damageExtra = 0;
        var damageDotLog = 0;
        var damageDotMatched = 0;
        var damageAutoAttacks = 0;
        var damageActions = new SortedDictionary<uint, (int Log, int World, int Matched)>();
        var damageUnmapped = new SortedDictionary<uint, int>();
        // 三项都按**逐条事件**累加，不按数量：报告里的 `unmatchedLog` / `unmatchedWorld` /
        // `excluded` 数的是列表长度，早先这里累加的是 `int` 计数、构造 `StrictMatch` 时又把
        // 列表位置填成字面量 `[]` ⇒ 整场汇总的这三个读数**恒为 0**，而 m2s 实际有几百发
        // 世界侧 cast 没配上。数字看起来"干净"恰恰因为它丢掉了要说的话。
        var strictUnmatchedLog = new List<FidelityStrictMatcher.StrictLogEvent>();
        var strictUnmatchedWorld = new List<FidelityStrictMatcher.StrictWorldEvent>();
        var strictExcluded = new List<FidelityStrictMatcher.StrictExclusion>();
        var dotWindows = 0;
        var dotPassed = 0;
        var dotEmptyWindows = 0;
        var dotLogTicks = 0;
        var dotWorldTicks = 0;
        var dotMatchedTicks = 0;
        var dotCoverageDeficit = 0;
        var dotCoverageExcess = 0;
        var dotTiming = 0;
        var dotOffTargetWindows = 0;
        var dotOffTargetLogTicks = 0;
        var dotOffTargetBossWindows = 0;
        var dotOffTargetBossLogTicks = 0;
        var dotOffTargetOtherWindows = 0;
        var dotOffTargetOtherLogTicks = 0;
        var dotExcessInUntargetable = 0;
        var dotGlobalMatched = 0;
        var dotLogApplies = 0;
        var dotWorldApplies = 0;
        var dotRejectedCasts = 0;
        var buffLog = 0;
        var buffWorld = 0;
        var buffMatched = 0;
        var buffStartUnobserved = 0;
        var buffAnchored = new BuffAnchoredAggregate();
        var dotExtra = new ExtraTicksAggregate();
        var identityCastMatched = 0;
        var identityCastTotal = 0;
        var identityDotPassed = 0;
        var identityDotWindows = 0;
        var shiftCastMatched = 0;
        var shiftCastTotal = 0;
        var dotShift400Passed = 0;
        var dotShift400Windows = 0;
        var dotShift50Passed = 0;
        var dotShift50Windows = 0;
        var castSkipped = 0;
        var dotByStatus = new SortedDictionary<uint, DotAggregate>();
        var dotDelta = new SortedDictionary<int, int>();
        var buffByStatus = new SortedDictionary<uint, BuffAggregate>();
        var unmodelled = new SortedDictionary<uint, (int Applied, int Refreshed)>();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var buffExamples = new List<FidelityMeasurement.BuffMismatch>();
        var canonicalDamage = new List<double>();
        var directDamage = new List<double>();
        var canonicalUnmeasured = 0;
        var directUnmeasured = 0;

        foreach (var parse in parses)
        {
            var measured = MeasureParse(parse, schedule, request.RepositoryRoot, ref reasons);
            rows.Add(measured.Parse);

            castMatched += measured.Parse.Cast.Matched;
            castTotal += measured.Parse.Cast.Total;
            gcdMatched += measured.Parse.Cast.GcdMatched;
            gcdTotal += measured.Parse.Cast.GcdTotal;
            ogcdMatched += measured.Parse.Cast.OgcdMatched;
            ogcdTotal += measured.Parse.Cast.OgcdTotal;
            directMatched += measured.Parse.Direct.Matched;
            directTotal += measured.Parse.Direct.Total;
            strictMatched += measured.Parse.Strict.Matched;
            strictLogTotal += measured.Parse.Strict.LogTotal;
            strictWorldTotal += measured.Parse.Strict.WorldTotal;
            strictGcdMatched += measured.Parse.Strict.GcdMatched;
            strictGcdLogTotal += measured.Parse.Strict.GcdLogTotal;
            strictGcdWorldTotal += measured.Parse.Strict.GcdWorldTotal;
            strictOgcdMatched += measured.Parse.Strict.OgcdMatched;
            strictOgcdLogTotal += measured.Parse.Strict.OgcdLogTotal;
            strictOgcdWorldTotal += measured.Parse.Strict.OgcdWorldTotal;
            strictUnmatchedLog.AddRange(measured.Parse.Strict.UnmatchedLog);
            strictUnmatchedWorld.AddRange(measured.Parse.Strict.UnmatchedWorld);
            strictExcluded.AddRange(measured.Parse.Strict.Excluded);
            dotWindows += measured.Parse.Dot.Windows;
            dotPassed += measured.Parse.Dot.Passed;
            dotEmptyWindows += measured.Parse.Dot.EmptyWindows;
            dotLogTicks += measured.Parse.Dot.LogTicks;
            dotWorldTicks += measured.Parse.Dot.WorldTicks;
            dotMatchedTicks += measured.Parse.Dot.MatchedTicks;
            dotCoverageDeficit += measured.Parse.Dot.CoverageDeficit;
            dotCoverageExcess += measured.Parse.Dot.CoverageExcess;
            dotTiming += measured.Parse.Dot.Timing;
            dotOffTargetWindows += measured.Parse.Dot.OffTargetWindows;
            dotOffTargetLogTicks += measured.Parse.Dot.OffTargetLogTicks;
            dotOffTargetBossWindows += measured.Parse.Dot.OffTargetBossWindows;
            dotOffTargetBossLogTicks += measured.Parse.Dot.OffTargetBossLogTicks;
            dotOffTargetOtherWindows += measured.Parse.Dot.OffTargetOtherWindows;
            dotOffTargetOtherLogTicks += measured.Parse.Dot.OffTargetOtherLogTicks;
            dotExcessInUntargetable += measured.Parse.Dot.ExcessTicksInUntargetable;
            dotGlobalMatched += measured.GlobalDotMatched;
            dotLogApplies += measured.LogApplies;
            dotWorldApplies += measured.WorldApplies;
            dotRejectedCasts += measured.RejectedDotCasts;
            // §4.4 ⑤：直伤的计数在这里相加，逐动作的明细在下面单独合并（不能只加总，
            // 否则报告说不出"是哪一个动作没映射上"）。
            damageLogTotal += measured.Parse.Damage.LogTotal;
            damageWorldTotal += measured.Parse.Damage.WorldTotal;
            damageMatched += measured.Parse.Damage.Matched;
            damageMissing += measured.Parse.Damage.Missing;
            damageExtra += measured.Parse.Damage.Extra;
            damageDotLog += measured.Parse.Damage.DotLog;
            damageDotMatched += measured.Parse.Damage.DotMatched;
            damageAutoAttacks += measured.Parse.Damage.AutoAttacks;
            foreach (var action in measured.Parse.Damage.Actions)
            {
                var sum = damageActions.GetValueOrDefault(action.ActionId);
                damageActions[action.ActionId] = (sum.Log + action.Log, sum.World + action.World,
                    sum.Matched + action.Matched);
            }

            foreach (var unmappedEntry in measured.Parse.Damage.Unmapped)
                damageUnmapped[unmappedEntry.ActionId] = damageUnmapped.GetValueOrDefault(unmappedEntry.ActionId) + 1;
            buffLog += measured.Parse.Buff.LogIntervals;
            buffWorld += measured.Parse.Buff.WorldIntervals;
            buffMatched += measured.Parse.Buff.Matched;
            buffStartUnobserved += measured.Parse.Buff.StartUnobserved;
            buffAnchored.Add(measured.Parse.BuffAnchored);
            dotExtra.Add(measured.Parse.DotExtra);
            identityCastMatched += measured.IdentityCast.Matched;
            identityCastTotal += measured.IdentityCast.Total;
            identityDotPassed += measured.IdentityDot.Passed;
            identityDotWindows += measured.IdentityDot.Windows;
            shiftCastMatched += measured.ShiftCast.Matched;
            shiftCastTotal += measured.ShiftCast.Total;
            dotShift400Passed += measured.DotShift400.Passed;
            dotShift400Windows += measured.DotShift400.Windows;
            dotShift50Passed += measured.DotShift50.Passed;
            dotShift50Windows += measured.DotShift50.Windows;
            castSkipped += measured.SkippedCasts;
            if (measured.Parse.DamageMeasured)
            {
                canonicalDamage.Add(measured.Parse.CanonicalDamageRatio);
                directDamage.Add(measured.Parse.DirectDamageRatio);
            }
            else
            {
                canonicalUnmeasured++;
                directUnmeasured++;
            }

            foreach (var row in measured.Parse.Dot.Statuses)
            {
                var sum = dotByStatus.GetValueOrDefault(row.StatusId);
                sum.Windows += row.Windows;
                sum.Passed += row.Passed;
                sum.EmptyWindows += row.EmptyWindows;
                sum.LogTicks += row.LogTicks;
                sum.WorldTicks += row.WorldTicks;
                sum.MatchedTicks += row.MatchedTicks;
                sum.CoverageDeficit += row.CoverageDeficit;
                sum.CoverageExcess += row.CoverageExcess;
                sum.Timing += row.Timing;
                sum.OffTargetWindows += row.OffTargetWindows;
                sum.OffTargetLogTicks += row.OffTargetLogTicks;
                dotByStatus[row.StatusId] = sum;
            }

            foreach (var bucket in measured.Parse.Dot.TickCountDelta)
                dotDelta[bucket.Delta] = dotDelta.GetValueOrDefault(bucket.Delta) + bucket.Count;

            foreach (var row in measured.Parse.Buff.Statuses)
            {
                var sum = buffByStatus.GetValueOrDefault(row.StatusId);
                sum.Log += row.Log;
                sum.World += row.World;
                sum.Matched += row.Matched;
                sum.NoWorldInterval += row.NoWorldInterval;
                sum.StartOutsideWindow += row.StartOutsideWindow;
                sum.EndOutsideWindow += row.EndOutsideWindow;
                sum.StartUnobserved += row.StartUnobserved;
                sum.StartDeltas ??= [];
                sum.EndDeltas ??= [];
                sum.StartDeltas.AddRange(row.StartDeltas);
                sum.EndDeltas.AddRange(row.EndDeltas);
                buffByStatus[row.StatusId] = sum;
            }

            if (buffExamples.Count < 10)
            {
                for (var index = 0; index < measured.Parse.Buff.Examples.Count && buffExamples.Count < 10; index++)
                    buffExamples.Add(measured.Parse.Buff.Examples[index]);
            }

            for (var index = 0; index < measured.Parse.Unmodelled.Count; index++)
            {
                var row = measured.Parse.Unmodelled[index];
                var sum = unmodelled.GetValueOrDefault(row.StatusId);
                unmodelled[row.StatusId] = (sum.Applied + row.Applied, sum.Refreshed + row.Refreshed);
            }
        }

        var dotStatuses = new List<FidelityMeasurement.DotStatusMatch>(dotByStatus.Count);
        foreach (var (statusId, sum) in dotByStatus)
        {
            dotStatuses.Add(new FidelityMeasurement.DotStatusMatch(
                statusId, sum.Windows, sum.Passed, sum.LogTicks, sum.WorldTicks, sum.MatchedTicks,
                sum.CoverageDeficit, sum.CoverageExcess, sum.Timing, sum.OffTargetWindows, sum.OffTargetLogTicks)
            {
                EmptyWindows = sum.EmptyWindows,
            });
        }

        var dotBuckets = new List<FidelityMeasurement.DeltaBucket>(dotDelta.Count);
        foreach (var (delta, count) in dotDelta)
            dotBuckets.Add(new FidelityMeasurement.DeltaBucket(delta, count));

        var buffStatuses = new List<FidelityMeasurement.BuffStatusMatch>(buffByStatus.Count);
        foreach (var (statusId, sum) in buffByStatus)
        {
            buffStatuses.Add(new FidelityMeasurement.BuffStatusMatch(statusId, sum.Log, sum.World, sum.Matched)
            {
                StartDeltaP50Ms = FidelityMeasurement.PercentileOf(sum.StartDeltas, 50),
                StartDeltaP90Ms = FidelityMeasurement.PercentileOf(sum.StartDeltas, 90),
                EndDeltaP50Ms = FidelityMeasurement.PercentileOf(sum.EndDeltas, 50),
                EndDeltaP90Ms = FidelityMeasurement.PercentileOf(sum.EndDeltas, 90),
                StartDeltas = sum.StartDeltas,
                EndDeltas = sum.EndDeltas,
            });
        }

        var unmodelledRows = new List<FidelityUnmodelledBuff>(unmodelled.Count);
        foreach (var (statusId, sum) in unmodelled)
            unmodelledRows.Add(new FidelityUnmodelledBuff(statusId, sum.Applied, sum.Refreshed));

        var buffAnchoredRows = new List<FidelityMeasurement.BuffAnchoredStatusMatch>(buffAnchored.ByStatus.Count);
        foreach (var (statusId, sum) in buffAnchored.ByStatus)
        {
            buffAnchoredRows.Add(new FidelityMeasurement.BuffAnchoredStatusMatch(
                statusId, sum.Log, sum.Anchored, sum.Unanchored, sum.Matched, sum.Missing, sum.DurationMismatch,
                sum.Extra, sum.Semantic,
                FidelityMeasurement.PercentileOf(sum.StartDeltas, 50),
                FidelityMeasurement.PercentileOf(sum.StartDeltas, 90),
                FidelityMeasurement.PercentileOf(sum.EndDeltas, 50),
                FidelityMeasurement.PercentileOf(sum.EndDeltas, 90),
                FidelityMeasurement.PercentileOf(sum.LogDurations, 50),
                FidelityMeasurement.PercentileOf(sum.WorldDurations, 50))
            {
                StartDeltas = sum.StartDeltas,
                EndDeltas = sum.EndDeltas,
                LogDurations = sum.LogDurations,
                WorldDurations = sum.WorldDurations,
            });
        }

        var buffAnchoredMatch = new FidelityMeasurement.BuffAnchoredMatch(
            buffAnchored.Log, buffAnchored.Anchored, buffAnchored.Unanchored, buffAnchored.Matched,
            buffAnchored.Missing, buffAnchored.DurationMismatch, buffAnchored.Extra, buffAnchored.Semantic,
            FidelityMeasurement.PercentileOf(buffAnchored.StartDeltas, 50),
            FidelityMeasurement.PercentileOf(buffAnchored.StartDeltas, 90),
            FidelityMeasurement.PercentileOf(buffAnchored.EndDeltas, 50),
            FidelityMeasurement.PercentileOf(buffAnchored.EndDeltas, 90),
            buffAnchoredRows);

        // §4.4 ⑤：整场的直伤映射。逐动作明细按 `ActionId` 排序，报告读起来稳定。
        var damageActionRows = new List<FidelityMeasurement.DamageActionMatch>(damageActions.Count);
        foreach (var (actionId, sum) in damageActions)
            damageActionRows.Add(new FidelityMeasurement.DamageActionMatch(actionId, sum.Log, sum.World, sum.Matched));

        var damageMatch = new FidelityMeasurement.DamageMatch(
            damageLogTotal,
            damageWorldTotal,
            damageMatched,
            damageMissing,
            damageExtra,
            damageDotLog,
            damageDotMatched,
            damageAutoAttacks,
            damageActionRows,
            [],
            [])
        {
            // 未映射的**按动作汇总**：整场两万多条，逐条列会把报告撑爆；按动作才看得出是药、自动攻击
            // 还是别的 id。逐条的原始事件留在每个 parse 的 `Damage.Unmapped` 里。
            UnmappedByAction = [.. damageUnmapped.Select(
                static pair => new FidelityMeasurement.DamageUnmappedAction((uint)pair.Key, pair.Value))],
        };

        var extraTargets = new List<FidelityMeasurement.ExtraTickTarget>(dotExtra.ByTarget.Count);
        foreach (var (target, count) in dotExtra.ByTarget)
            extraTargets.Add(new FidelityMeasurement.ExtraTickTarget(target, count));
        var extraStatuses = new List<FidelityMeasurement.ExtraTickStatus>(dotExtra.ByStatus.Count);
        foreach (var (statusId, sum) in dotExtra.ByStatus)
        {
            extraStatuses.Add(new FidelityMeasurement.ExtraTickStatus(
                statusId, sum.Count, sum.Idle, sum.Dead, sum.AfterRemoval, sum.Unclassified));
        }

        var dotExtraTicks = new FidelityMeasurement.ExtraTicks(
            dotExtra.Total, dotExtra.InsideWindow, dotExtra.InUntargetable, dotExtra.TargetDead,
            dotExtra.AfterLogRemoval, dotExtra.Unclassified, extraTargets, extraStatuses);

        return new FidelityFightMeasurement(
            request.Set,
            request.Fight,
            rows.Count,
            new FidelityMeasurement.CastMatch(castMatched, castTotal, gcdMatched, gcdTotal, ogcdMatched, ogcdTotal, []),
            new FidelityMeasurement.CastMatch(directMatched, directTotal, 0, 0, 0, 0, []),
            new FidelityMeasurement.DotMatch(dotWindows, dotPassed, dotLogTicks, dotWorldTicks, dotMatchedTicks,
                dotStatuses, dotCoverageDeficit, dotCoverageExcess, dotTiming, dotBuckets,
                dotOffTargetWindows, dotOffTargetLogTicks)
            {
                GlobalMatchedTicks = dotGlobalMatched,
                ExcessTicksInUntargetable = dotExcessInUntargetable,
                OffTargetBossWindows = dotOffTargetBossWindows,
                OffTargetBossLogTicks = dotOffTargetBossLogTicks,
                OffTargetOtherWindows = dotOffTargetOtherWindows,
                OffTargetOtherLogTicks = dotOffTargetOtherLogTicks,
                EmptyWindows = dotEmptyWindows,
            },
            new FidelityMeasurement.BuffMatch(buffLog, buffWorld, buffMatched, buffStartUnobserved, buffStatuses, buffExamples),
            buffAnchoredMatch,
            dotExtraTicks,
            new FidelityDotApplies(dotLogApplies, dotWorldApplies, dotRejectedCasts),
            unmodelledRows,
            rows,
            new FidelityControls(
                new FidelityControlResult(identityCastMatched, identityCastTotal,
                    FidelityMeasurement.Rate(identityCastMatched, identityCastTotal),
                    FidelityMeasurement.Rate(identityCastMatched, identityCastTotal) >= IdentityThreshold),
                new FidelityControlResult(identityDotPassed, identityDotWindows,
                    FidelityMeasurement.Rate(identityDotPassed, identityDotWindows),
                    FidelityMeasurement.Rate(identityDotPassed, identityDotWindows) >= IdentityThreshold),
                new FidelityControlResult(shiftCastMatched, shiftCastTotal,
                    FidelityMeasurement.Rate(shiftCastMatched, shiftCastTotal),
                    FidelityMeasurement.Rate(shiftCastMatched, shiftCastTotal) < request.Thresholds.Cast),
                new FidelityControlResult(dotShift400Passed, dotShift400Windows,
                    FidelityMeasurement.Rate(dotShift400Passed, dotShift400Windows),
                    dotShift400Windows > 0
                    && FidelityMeasurement.Rate(dotShift400Passed, dotShift400Windows) < request.Thresholds.Dot),
                new FidelityControlResult(dotShift50Passed, dotShift50Windows,
                    FidelityMeasurement.Rate(dotShift50Passed, dotShift50Windows),
                    dotShift50Windows > 0
                    && FidelityMeasurement.Rate(dotShift50Passed, dotShift50Windows) >= IdentityThreshold),
                request.Thresholds.Cast),
            TopReasons(reasons),
            DamageArm(canonicalDamage, canonicalUnmeasured, "canonical"),
            DamageArm(directDamage, directUnmeasured, "direct"))
        {
            CastSkipped = castSkipped,
            // §4.4 ⑤：整场的直伤映射（逐 parse 的在每行的 `Damage` 上）。
            Damage = damageMatch,
            Strict = new FidelityStrictMatcher.StrictMatch(
                strictMatched,
                strictLogTotal,
                strictWorldTotal,
                strictGcdMatched,
                strictGcdLogTotal,
                strictGcdWorldTotal,
                strictOgcdMatched,
                strictOgcdLogTotal,
                strictOgcdWorldTotal,
                strictUnmatchedLog,
                strictUnmatchedWorld,
                strictExcluded),
        };
    }

    // 一条 parse 的四次重放与对账。
    private static ParseRun MeasureParse(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        string repositoryRoot,
        ref SortedDictionary<string, int> reasons)
    {
        // 分母只数 mapped 的 gcd/ogcd：item/unknown 不是世界能执行的东西，计进去等于用不可比的动作扣分。
        // 其中"世界里没有这个动作"的那些仍留在分母（本轮不改口径），只单独记 `casts.skipped`。
        var logCasts = new List<FidelityMeasurement.LogCast>();
        var skipped = 0;
        for (var index = 0; index < parse.Actions.Count; index++)
        {
            var action = parse.Actions[index];
            if (!action.Mapped || action.Kind is not ("gcd" or "ogcd") || action.Id is <= 0 or > uint.MaxValue)
                continue;
            if (!DirectWorldReplay.IsExecutable(action.Id))
                skipped++;
            logCasts.Add(new FidelityMeasurement.LogCast((uint)action.Id, action.Kind == "gcd", action.T));
        }

        var log = FidelityLogEvents.Load(repositoryRoot, parse);
        var phase = log.DotTicks.Count == 0 ? 0 : (3_000 - (log.DotTicks[0].AtMs % 3_000)) % 3_000;
        var gcd = MedianGcd(logCasts);
        // 逐发通道：把日志里每个鹰眼发放锚点换成 `(动作 id, 这个动作自己的第几次提交)`。
        // 与按全局武器技能序号声明的那条**并存**：那条给的是"这一发之后该有鹰眼"的可达范围，
        // 这条给的是"日志证明这一发真的给了"的逐发事实。
        var hawksPerAction = ProcScriptDeriver.DeriveHawksEyePerAction(parse.Actions, log.ProcAnchors);
        var procScript = ProcScriptDeriver.Derive(parse.Actions, acceptedPrefix: null, hawksPerAction);

        var canonical = DirectWorldReplay.Run(parse, schedule, gcd, phase, StepMs, procScript, statusTimeline: true);
        procScript = AlignProcScript(parse, schedule, gcd, phase, procScript, ref canonical, log.ProcAnchors, hawksPerAction);
        var direct = DirectWorldReplay.Run(parse, schedule, gcd, phase, StepMs);
        var canonicalExecuted = Executed(canonical);
        var cast = FidelityMeasurement.MatchCasts(logCasts, canonicalExecuted);
        var directCast = FidelityMeasurement.MatchCasts(logCasts, Executed(direct));

        // R1.4 严格口径：按 (动作, 目标) 一对一、双向报遗漏。与上面的棘轮并行存在——
        // 棘轮管"有没有退步"，严格口径管"世界到底复现了日志没有"，两者分母不同，谁也不能替代谁。
        var strictCast = MeasureStrictCasts(parse, canonical);

        var worldTicks = WorldDotTicks(canonical);
        // DoT 侧的两条负/正控制：拿 canonical 臂**自己的窗口与跳**，只把世界侧的跳整体平移，
        // 再走同一条 `MeasureDotWindows`。+400 ms 超出 ±100 ms 容差，必须把率压到阈值以下；
        // +50 ms 在容差内，必须保持通过。identity（同一份数据对同一份数据）钉的是确定性/口径，
        // 这两条钉的是"DoT 侧真的会因为时间错位而红/不红"。
        var worldWindows = WorldDotWindows(canonical, parse.DurationMs);
        var dotShift400 = FidelityMeasurement.MeasureDotWindows(
            worldWindows, worldTicks, ShiftTicks(worldTicks, 400), (long)TrainingWorld.MainTargetObjectId);
        var dotShift50 = FidelityMeasurement.MeasureDotWindows(
            worldWindows, worldTicks, ShiftTicks(worldTicks, 50), (long)TrainingWorld.MainTargetObjectId);
        var untargetable = UntargetableWindows(schedule);

        var dot = FidelityMeasurement.MeasureDotWindows(
            log.DotWindows, log.DotTicks, worldTicks, parse.BossActorId, untargetable,
            new HashSet<long>(log.BossActorIds));
        var worldBuff = WorldBuffIntervals(canonical, parse.DurationMs);
        var buff = FidelityMeasurement.MatchBuffIntervals(log.BuffIntervals, worldBuff);

        foreach (var attempt in canonical.Attempts)
        {
            if (attempt.Accepted)
                continue;
            var key = attempt.Reason == "skipped"
                ? $"action {attempt.ActionId}: skipped (not in the world action table)"
                : $"action {attempt.ActionId}: {attempt.Reason}";
            reasons[key] = reasons.GetValueOrDefault(key) + 1;
        }

        foreach (var missing in cast.Unmatched)
        {
            var key = $"action {missing.ActionId}: log cast has no world match within {FidelityMeasurement.CastWindowMs} ms";
            reasons[key] = reasons.GetValueOrDefault(key) + 1;
        }

        // identity：把 canonical 臂真正接受的执行当成一份新日志，再放一遍。
        var accepted = canonical.Attempts.Where(static attempt => attempt.Accepted).ToArray();
        var identityParse = Synthetic(parse, accepted
            .Select(static attempt => new FflogsReferenceSequence.ActionRow
            {
                T = attempt.SubmittedAtMs,
                Id = attempt.ActionId,
                Kind = attempt.Lane == ResolverLane.Gcd ? "gcd" : "ogcd",
                Mapped = true,
                Target = "boss",
            })
            .ToArray());
        var identityRun = DirectWorldReplay.Run(identityParse, schedule, gcd, phase, StepMs, procScript, statusTimeline: true);
        var identityCasts = new List<FidelityMeasurement.LogCast>(accepted.Length);
        for (var index = 0; index < identityParse.Actions.Count; index++)
        {
            var action = identityParse.Actions[index];
            identityCasts.Add(new FidelityMeasurement.LogCast((uint)action.Id, action.Kind == "gcd", action.T));
        }

        var identityCast = FidelityMeasurement.MatchCasts(identityCasts, Executed(identityRun));
        var identityTicks = WorldDotTicks(identityRun);
        // identity 的"日志"就是世界自己：窗口与跳都来自同一次重放，主目标用世界的主目标 id。
        var identityDot = FidelityMeasurement.MeasureDotWindows(
            WorldDotWindows(identityRun, identityParse.DurationMs), identityTicks, identityTicks,
            (long)TrainingWorld.MainTargetObjectId);

        // shift300：整条施法序列推后 300 ms，再拿**原日志**的时刻去测。
        var shiftParse = Synthetic(parse, parse.Actions
            .Where(static action => action.Mapped
                                    && action.Kind is "gcd" or "ogcd"
                                    && action.Id is > 0 and <= uint.MaxValue)
            .Select(static action => new FflogsReferenceSequence.ActionRow
            {
                T = action.T + ShiftMs,
                Id = action.Id,
                Kind = action.Kind,
                Mapped = true,
                Target = action.Target,
            })
            .ToArray());
        var shiftRun = DirectWorldReplay.Run(shiftParse, schedule, gcd, phase, StepMs, procScript);
        var shiftCast = FidelityMeasurement.MatchCasts(logCasts, Executed(shiftRun));

        var damageBase = parse.ADps * parse.DurationMs / 1000d;
        var damageMeasured = damageBase > 0;
        var canonicalRatio = damageMeasured ? canonical.TotalDamageDealt / damageBase : 0d;
        var directRatio = damageMeasured ? direct.TotalDamageDealt / damageBase : 0d;

        // 归因：日志的施加/刷新事件数 vs 世界真的挂上的次数，以及被拒的 DoT 施法数。
        // 世界的 DoT 只在成功的 DoT 动作上挂，缺的那些窗口就是 shortfall 的来源。
        var worldApplies = 0;
        for (var index = 0; index < canonical.StatusTimeline.Count; index++)
        {
            var entry = canonical.StatusTimeline[index];
            if (!FidelityLogData.IsDot(entry.StatusId) || entry.Change == DiagnosticStatusChange.Removed)
                continue;
            worldApplies++;
        }

        var rejectedDotCasts = 0;
        for (var index = 0; index < canonical.Attempts.Count; index++)
        {
            var attempt = canonical.Attempts[index];
            if (!attempt.Accepted && DotCastActionIds.Contains(attempt.ActionId))
                rejectedDotCasts++;
        }

        var buffAnchored = FidelityMeasurement.MatchAnchoredBuffIntervals(log.BuffIntervals, worldBuff);
        var dotExtra = FidelityMeasurement.AttributeExtraTicks(
            log.DotTicks, worldTicks, log.DotWindows, parse.BossActorId, untargetable, log.Deaths);

        var row = new FidelityParseMeasurement(
            parse.ReportId,
            parse.FightId,
            logCasts.Count,
            cast,
            directCast,
            strictCast,
            log.EventsAvailable,
            log.MissingReason,
            dot,
            buff,
            buffAnchored,
            dotExtra,
            log.UnmodelledBuffs,
            damageMeasured,
            canonicalRatio,
            directRatio)
        {
            // §4.4 ⑤ 的直伤对账：日志打过、世界也打过的那些，逐条映射。
            // 锚点用**日志侧**的 cast（`logCasts` 就在上面按 mapped 的 gcd/ogcd 铺好），
            // 因为要修的是"日志的 damage 时刻比它的施法晚"，修正必须在日志这一侧做。
            Damage = FidelityMeasurement.MatchDamage(
                log.DamageEvents, canonical.DamageLog, MappedDamageActionIds, logCasts) with
            {
                // 自动攻击在读取器里走的是**另一条通道**（`log.AutoAttacks`），不进 `DamageEvents`，
                // 所以这个数只能从这里补。补不上就会报 "excluded: none"——把实测存在的排除项说没了。
                AutoAttacks = log.AutoAttacks.Count,
            },
        };
        return new ParseRun(row, identityCast, identityDot, shiftCast, dotShift400, dotShift50, skipped,
            FidelityMeasurement.MatchDotTicksGlobal(log.DotTicks, worldTicks),
            log.DotWindows.Count, worldApplies, rejectedDotCasts);
    }

    /// <summary>
    /// R1.4 严格 cast 对账：日志侧与 canonical 臂各取一份带目标的事件表，按 (动作, 车道, 目标) 一对一配对。
    /// 只收 `mapped` 的 gcd/ogcd——`item` / `unknown` 不是世界能执行的东西，进分母等于用不可比的动作扣分；
    /// 它们**显式**记进 `excluded` 并写明原因，而不是从视野里消失。
    /// </summary>
    private static FidelityStrictMatcher.StrictMatch MeasureStrictCasts(
        FflogsReferenceSequence parse,
        DirectWorldReplay.Result canonical)
    {
        var log = new List<FidelityStrictMatcher.StrictLogEvent>(parse.Actions.Count);
        var excluded = new List<FidelityStrictMatcher.StrictExclusion>();
        foreach (var action in parse.Actions.OrderBy(action => action.T))
        {
            if (action.Id is <= 0 or > uint.MaxValue)
                continue;
            if (action.Kind is not ("gcd" or "ogcd"))
            {
                excluded.Add(new FidelityStrictMatcher.StrictExclusion(
                    new FidelityStrictMatcher.StrictLogEvent((uint)action.Id, IsGcd: false, 0, action.T),
                    $"lane '{action.Kind}': the world has no equivalent action"));
                continue;
            }

            if (!action.Mapped)
            {
                excluded.Add(new FidelityStrictMatcher.StrictExclusion(
                    new FidelityStrictMatcher.StrictLogEvent((uint)action.Id, action.Kind == "gcd", 0, action.T),
                    "unmapped: the guid is not in the bard action table"));
                continue;
            }

            // 日志没记目标的施法（`target: none`）在世界里也无从对齐，记进排除表而不是拿 0 去撞任何目标。
            // 注意只排除 `none`：`party` 这个标签本身不可信（见下），不能拿它当排除依据。
            if (string.Equals(action.Target, "none", StringComparison.Ordinal))
            {
                excluded.Add(new FidelityStrictMatcher.StrictExclusion(
                    new FidelityStrictMatcher.StrictLogEvent((uint)action.Id, action.Kind == "gcd", 0, action.T),
                    "target 'none': the log records no target, so no world object can be compared"));
                continue;
            }

            // 目标侧的映射不能信日志的 `target` 字符串：`FflogsSequenceImporter.ClassifyTarget` 把
            // "不是诗人、也不是占多数的那个 boss" 一律记成 `party`，而在 m2s 里那些其实是第二个 boss
            // 和小怪（Burst Shot / Ladonsbite / Bloodletter 全被打上 `party`）。判敌我要按**动作定义**：
            // 世界执行这条动作时用的是哪个目标格，日志侧就映射到同一个格。
            var hostile = HostileAction((uint)action.Id);
            log.Add(new FidelityStrictMatcher.StrictLogEvent(
                (uint)action.Id,
                action.Kind == "gcd",
                TargetIdFor(hostile),
                action.T));
        }

        var world = new List<FidelityStrictMatcher.StrictWorldEvent>(canonical.Attempts.Count);
        foreach (var attempt in canonical.Attempts)
        {
            if (!attempt.Accepted)
                continue;
            world.Add(new FidelityStrictMatcher.StrictWorldEvent(
                attempt.ActionId,
                attempt.Lane == ResolverLane.Gcd,
                (long)attempt.TargetObjectId,
                attempt.SubmittedAtMs));
        }

        return FidelityStrictMatcher.Match(log, world, excluded);
    }

    /// <summary>
    /// 日志里的目标格换成**世界**的 object id。两侧必须在同一个 id 空间里比：
    /// 日志里的 boss 是 FFLogs actor id（例如 24），世界里的 boss 是 `TrainingWorld.MainTargetObjectId`（7）。
    /// 直接拿 actor id 去比会让每一条都判"目标不符"。
    ///
    /// 敌我判定以动作定义为准、不看日志的 target 字段：那个字段把"第二个 boss / 小怪"也叫 `party`。
    /// </summary>
    private static long TargetIdFor(bool hostile) =>
        hostile ? (long)TrainingWorld.MainTargetObjectId : (long)TrainingWorld.PartyMemberObjectId;

    /// <summary>这条动作在世界里是不是打敌对目标。定义查不到时按敌对处理（诗人绝大多数动作如此）。</summary>
    private static bool HostileAction(uint actionId) =>
        !SimulatedActionSpecs.TryGetBardActionKey(actionId, out var key)
        || !BardActions.TryParseKey(key, out var action)
        || BardActions.Of(action).Target == ActionTargetCompatibility.Hostile;

    private static FidelityLogTick[] ShiftTicks(IReadOnlyList<FidelityLogTick> ticks, long shiftMs)
    {
        var shifted = new FidelityLogTick[ticks.Count];
        for (var index = 0; index < ticks.Count; index++)
            shifted[index] = ticks[index] with { AtMs = ticks[index].AtMs + shiftMs };
        return shifted;
    }

    // 世界这一侧"被接受的执行"：时刻 = 实际提交时刻（排队接受之后的时刻，不是记录时刻）。
    /// <summary>
    /// 把运气脚本的武器技能序号对齐到**世界实际接受**的那几次，然后再重放一遍。
    ///
    /// 为什么要重放：脚本记的是"记录里第几发 GCD"，世界只给成功提交的 GCD 推进 `_weaponUseCount`。
    /// 重放每漏一发（前提不满足 / 动画锁 / 目标不可选中），此后每个鹰眼序号就整体前移一位，
    /// 辉煌箭再也对不上——实测 m1s 因此丢掉 276 发 `7409`，而"前提不满足"的失配正是它。
    ///
    /// 迭代 3 轮就够：改脚本会改变接受集，接受集会改脚本，但这是个单调收敛的过程（每一轮接受数不减），
    /// 第 2 轮起前缀基本不动。**不收敛也不抛**，用最后一轮的读数——报告要的是"世界复现了多少"，
    /// 不是"这个不动点解出来了"。
    /// </summary>
    /// <summary>
    /// `AlignProcScript` 的收敛判据：两份脚本**逐序号相同**吗。
    ///
    /// 判据必须是**序号集合**而不是数量。对齐改的是序号（位置），而集合大小常常不变——
    /// `HawksEyeLookbackGcds = 12` 的回看窗口会把计数补回同一个数，于是"比数量"在**最常见的情况下**
    /// 让对齐静默不生效：函数返回的还是对齐前那份脚本，而症状只是读数差一点点，不会红。
    /// 实测这条比数量时 `cast` 只差 1 发（7 348 → 7 349）、`3861` 只差 1 条（307 → 308）。
    /// 诗心那一侧比行数与每行长度（对齐只动鹰眼，诗心不参与）。
    /// </summary>
    internal static bool IsSameProcScript(SimulatedProcScript left, SimulatedProcScript right)
    {
        if (!left.HawksEyeAfterWeaponUse.SetEquals(right.HawksEyeAfterWeaponUse))
            return false;
        if (left.HawksEyeAfterActionUse.Count != right.HawksEyeAfterActionUse.Count)
            return false;
        foreach (var (actionId, ordinals) in left.HawksEyeAfterActionUse)
        {
            if (!right.HawksEyeAfterActionUse.TryGetValue(actionId, out var other)
                || !ordinals.SetEquals(other))
            {
                return false;
            }
        }
        if (left.RepertoirePerSong.Count != right.RepertoirePerSong.Count)
            return false;
        for (var index = 0; index < left.RepertoirePerSong.Count; index++)
        {
            if (left.RepertoirePerSong[index].Count != right.RepertoirePerSong[index].Count)
                return false;
        }

        return true;
    }

    private static SimulatedProcScript AlignProcScript(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        long? gcd,
        long phase,
        SimulatedProcScript script,
        ref DirectWorldReplay.Result canonical,
        IReadOnlyList<FidelityProcAnchor> logAnchors,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyePerAction = null)
    {
        var gcdRows = parse.Actions.Where(static row => row.Kind == "gcd").ToArray();
        if (gcdRows.Length == 0)
            return script;

        // 记录里的 GCD 行 → 它在 `DirectWorldReplay` 的 attempts 里的下标。attempts 与
        // `parse.Actions.OrderBy(t)` 一一对应（跳过未映射的也补一条 `skipped`），所以按顺序对上即可。
        var ordered = parse.Actions.OrderBy(static action => action.T).ToArray();
        var acceptedPrefix = new int[gcdRows.Length + 1];
        var acceptedGcdIndices = new HashSet<int>();

        for (var round = 0; round < 3; round++)
        {
            var acceptedSoFar = 0;
            var gcdSeen = 0;
            acceptedPrefix[0] = 0;
            acceptedGcdIndices.Clear();
            for (var index = 0; index < ordered.Length; index++)
            {
                if (ordered[index].Kind != "gcd")
                    continue;
                gcdSeen++;
                // 这一发**之前**世界接受了几次：先取前缀，再看这一发自己成不成。
                acceptedPrefix[gcdSeen] = acceptedSoFar;
                if (index < canonical.Attempts.Count && canonical.Attempts[index].Accepted)
                {
                    acceptedSoFar++;
                    // 1-based，与 `acceptedPrefix` 的 `gcdSeen` 同口径。
                    acceptedGcdIndices.Add(gcdSeen);
                }
            }

            // 逐发接缝也要对齐：它按 `(动作, 这个动作自己的第几次成功提交)` 数序号，而世界的
            // `useOrdinal` 只给**成功提交**推进。按记录数会把被拒的那几发算进去，此后每个序号前移一位。
            var perAction = hawksEyePerAction is null
                ? null
                : ProcScriptDeriver.DeriveHawksEyePerAction(parse.Actions, logAnchors, acceptedGcdIndices);
            var next = ProcScriptDeriver.Derive(parse.Actions, acceptedPrefix, perAction);
            if (IsSameProcScript(next, script))
                return script;

            var rerun = DirectWorldReplay.Run(parse, schedule, gcd, phase, StepMs, next, statusTimeline: true);
            if (AcceptedCount(rerun) <= AcceptedCount(canonical))
            {
                // 对齐之后反而更差：留着上一轮那份，别为了"序号对齐"丢掉实际复现数。
                return script;
            }

            script = next;
            canonical = rerun;
        }

        return script;
    }

    private static int AcceptedCount(DirectWorldReplay.Result run)
    {
        var accepted = 0;
        for (var index = 0; index < run.Attempts.Count; index++)
        {
            if (run.Attempts[index].Accepted)
                accepted++;
        }

        return accepted;
    }

    private static FidelityMeasurement.ExecutedCast[] Executed(DirectWorldReplay.Result run)
    {
        var accepted = new List<FidelityMeasurement.ExecutedCast>(run.Attempts.Count);
        for (var index = 0; index < run.Attempts.Count; index++)
        {
            var attempt = run.Attempts[index];
            if (!attempt.Accepted)
                continue;
            accepted.Add(new FidelityMeasurement.ExecutedCast(
                attempt.ActionId, attempt.Lane == ResolverLane.Gcd, attempt.SubmittedAtMs));
        }

        return accepted.ToArray();
    }

    private static FidelityLogTick[] WorldDotTicks(DirectWorldReplay.Result run)
    {
        var ticks = new List<FidelityLogTick>();
        for (var index = 0; index < run.DamageLog.Count; index++)
        {
            var entry = run.DamageLog[index];
            if (!FidelityLogData.IsDot(entry.SourceId))
                continue;
            ticks.Add(new FidelityLogTick(entry.SourceId, (long)entry.TargetObjectId, entry.AtMs));
        }

        return ticks.ToArray();
    }

    // 世界这一侧的 buff on/off 区间：只取诗人自己身上、B6 建模的那四个状态。
    // applied / refreshed 都是"打开或延长"（刷新不切段），removed 关段。
    private static List<FidelityBuffInterval> WorldBuffIntervals(DirectWorldReplay.Result run, long fightEndMs)
    {
        var events = new List<DiagnosticStatusEvent>();
        for (var index = 0; index < run.StatusTimeline.Count; index++)
        {
            var entry = run.StatusTimeline[index];
            if (!FidelityLogData.IsModelledBuff(entry.StatusId)
                || entry.TargetObjectId != TrainingWorld.PartyMemberObjectId)
                continue;
            events.Add(entry);
        }

        // `StatusTimeline` 现在保证按时刻有序（同刻保持记录顺序），这里不再二次排序。
        var open = new Dictionary<uint, long>();
        var intervals = new List<FidelityBuffInterval>();
        for (var index = 0; index < events.Count; index++)
        {
            var entry = events[index];
            switch (entry.Change)
            {
                case DiagnosticStatusChange.Applied:
                case DiagnosticStatusChange.Refreshed:
                    if (!open.ContainsKey(entry.StatusId))
                        open[entry.StatusId] = entry.AtMs;
                    break;

                case DiagnosticStatusChange.Removed:
                    if (open.Remove(entry.StatusId, out var start) && entry.AtMs > start)
                        intervals.Add(new FidelityBuffInterval(entry.StatusId, start, entry.AtMs));
                    break;
            }
        }

        foreach (var (statusId, start) in open)
        {
            if (fightEndMs > start)
                intervals.Add(new FidelityBuffInterval(statusId, start, fightEndMs));
        }

        intervals.Sort(static (left, right) =>
        {
            var byStart = left.StartMs.CompareTo(right.StartMs);
            return byStart != 0 ? byStart : left.StatusId.CompareTo(right.StatusId);
        });
        return intervals;
    }

    // identity 的 DoT 窗口：与日志侧同一条规则（每次施加/刷新开窗，下一次同状态、同目标事件或战斗结束关窗）。
    private static List<FidelityDotWindow> WorldDotWindows(DirectWorldReplay.Result run, long fightEndMs)
    {
        var events = new List<DiagnosticStatusEvent>();
        for (var index = 0; index < run.StatusTimeline.Count; index++)
        {
            var entry = run.StatusTimeline[index];
            if (!FidelityLogData.IsDot(entry.StatusId))
                continue;
            if (entry.Change == DiagnosticStatusChange.Removed)
                continue;
            events.Add(entry);
        }

        // `StatusTimeline` 现在保证按时刻有序（同刻保持记录顺序），这里不再二次排序。
        var windows = new List<FidelityDotWindow>();
        for (var index = 0; index < events.Count; index++)
        {
            var current = events[index];
            var end = fightEndMs;
            for (var next = index + 1; next < events.Count; next++)
            {
                if (events[next].StatusId != current.StatusId)
                    continue;
                end = Math.Min(events[next].AtMs, fightEndMs);
                break;
            }

            if (end <= current.AtMs)
                continue;
            windows.Add(new FidelityDotWindow(current.StatusId, (long)current.TargetObjectId, current.AtMs, end));
        }

        return windows;
    }

    // 时间轴上"不可选中"的区间：DoT 跳伤害的归因要用（目标不在场时世界仍在跳，log 没有那几跳）。
    private static (long StartMs, long EndMs)[] UntargetableWindows(FightSchedule schedule)
    {
        var result = new List<(long StartMs, long EndMs)>();
        for (var index = 0; index < schedule.Segments.Count; index++)
        {
            var segment = schedule.Segments[index];
            if ((segment.Window & FightWindow.Untargetable) != 0)
                result.Add((segment.StartMs, segment.EndMs));
        }

        return result.ToArray();
    }

    private static FflogsReferenceSequence Synthetic(
        FflogsReferenceSequence source,
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions) =>
        new()
        {
            Rank = source.Rank,
            Player = source.Player,
            Server = source.Server,
            Patch = source.Patch,
            ReportId = source.ReportId,
            FightId = source.FightId,
            BardActorId = source.BardActorId,
            BossActorId = source.BossActorId,
            ADps = source.ADps,
            RDps = source.RDps,
            DurationMs = source.DurationMs,
            Kill = source.Kill,
            Actions = [.. actions],
            DowntimeWindows = [],
            Deaths = [],
        };

    private static long? MedianGcd(IReadOnlyList<FidelityMeasurement.LogCast> casts)
    {
        var gcdTimes = new List<long>();
        for (var index = 0; index < casts.Count; index++)
        {
            if (casts[index].IsGcd)
                gcdTimes.Add(casts[index].AtMs);
        }

        var intervals = new List<long>();
        for (var index = 1; index < gcdTimes.Count; index++)
        {
            var interval = gcdTimes[index] - gcdTimes[index - 1];
            if (interval is >= 1_500 and <= 3_500)
                intervals.Add(interval);
        }

        if (intervals.Count < 10)
            return null;
        intervals.Sort();
        var middle = intervals.Count / 2;
        return intervals.Count % 2 == 1
            ? intervals[middle]
            : (intervals[middle - 1] + intervals[middle]) / 2;
    }

    // 一条臂的 damage 读数：逐 parse 的 DamageDealt / (aDPS × 时长) 比值的均值与离散度。
    // aDPS 缺失时不是"0 分"，是**没测**：`Available=false` + 原因，`Passed=null`。
    private static FidelityDamageArm DamageArm(List<double> ratios, int unmeasured, string arm)
    {
        var mean = ratios.Count == 0 ? 0d : ratios.Average();
        var spread = mean <= 0 ? 0d : (ratios.Max() - ratios.Min()) / mean;
        var reason = unmeasured == 0
            ? null
            : $"{unmeasured} parse(s) have no aDPS in the reference sequence (v2 import writes ADps=0); "
              + "DamageDealt / (aDPS * duration) is not measurable for them";
        return new FidelityDamageArm(arm, ratios.Count > 0, ratios.Count, unmeasured, reason, mean, spread,
            ratios.Count > 0 ? spread < 0.5 : null);
    }

    private static IReadOnlyList<FidelityReason> TopReasons(SortedDictionary<string, int> reasons)
    {
        var rows = new List<FidelityReason>(reasons.Count);
        foreach (var (reason, count) in reasons)
            rows.Add(new FidelityReason(reason, count));
        rows.Sort(static (left, right) =>
        {
            var byCount = right.Count.CompareTo(left.Count);
            return byCount != 0 ? byCount : string.CompareOrdinal(left.Reason, right.Reason);
        });
        return rows.Count <= 12 ? rows : rows.GetRange(0, 12);
    }

    private readonly record struct ParseRun(
        FidelityParseMeasurement Parse,
        FidelityMeasurement.CastMatch IdentityCast,
        FidelityMeasurement.DotMatch IdentityDot,
        FidelityMeasurement.CastMatch ShiftCast,
        FidelityMeasurement.DotMatch DotShift400,
        FidelityMeasurement.DotMatch DotShift50,
        int SkippedCasts,
        int GlobalDotMatched,
        int LogApplies,
        int WorldApplies,
        int RejectedDotCasts);

    private sealed class BuffAnchoredAggregate
    {
        public int Log;
        public int Anchored;
        public int Unanchored;
        public int Matched;
        public int Missing;
        public int DurationMismatch;
        public int Extra;
        public int Semantic;
        public List<long> StartDeltas = [];
        public List<long> EndDeltas = [];
        public SortedDictionary<uint, BuffAnchoredStatusAggregate> ByStatus = new();

        public void Add(FidelityMeasurement.BuffAnchoredMatch match)
        {
            Log += match.Log;
            Anchored += match.Anchored;
            Unanchored += match.Unanchored;
            Matched += match.Matched;
            Missing += match.Missing;
            DurationMismatch += match.DurationMismatch;
            Extra += match.Extra;
            Semantic += match.Semantic;
            for (var index = 0; index < match.Statuses.Count; index++)
            {
                var row = match.Statuses[index];
                if (!ByStatus.TryGetValue(row.StatusId, out var sum))
                {
                    sum = new BuffAnchoredStatusAggregate();
                    ByStatus[row.StatusId] = sum;
                }

                sum.Add(row);
            }
        }
    }

    private sealed class BuffAnchoredStatusAggregate
    {
        public int Log;
        public int Anchored;
        public int Unanchored;
        public int Matched;
        public int Missing;
        public int DurationMismatch;
        public int Extra;
        public int Semantic;
        public List<long> StartDeltas = [];
        public List<long> EndDeltas = [];
        public List<long> LogDurations = [];
        public List<long> WorldDurations = [];

        public void Add(FidelityMeasurement.BuffAnchoredStatusMatch row)
        {
            Log += row.Log;
            Anchored += row.Anchored;
            Unanchored += row.Unanchored;
            Matched += row.Matched;
            Missing += row.Missing;
            DurationMismatch += row.DurationMismatch;
            Extra += row.Extra;
            Semantic += row.Semantic;
            StartDeltas.AddRange(row.StartDeltas);
            EndDeltas.AddRange(row.EndDeltas);
            LogDurations.AddRange(row.LogDurations);
            WorldDurations.AddRange(row.WorldDurations);
        }
    }

    private sealed class ExtraTicksAggregate
    {
        public int Total;
        public int InsideWindow;
        public int InUntargetable;
        public int TargetDead;
        public int AfterLogRemoval;
        public int Unclassified;
        public SortedDictionary<long, int> ByTarget = new();
        public SortedDictionary<uint, (int Count, int Idle, int Dead, int AfterRemoval, int Unclassified)> ByStatus = new();

        public void Add(FidelityMeasurement.ExtraTicks extra)
        {
            Total += extra.Total;
            InsideWindow += extra.InsideWindow;
            InUntargetable += extra.InUntargetable;
            TargetDead += extra.TargetDead;
            AfterLogRemoval += extra.AfterLogRemoval;
            Unclassified += extra.Unclassified;
            for (var index = 0; index < extra.ByTarget.Count; index++)
            {
                var row = extra.ByTarget[index];
                ByTarget[row.TargetObjectId] = ByTarget.GetValueOrDefault(row.TargetObjectId) + row.Count;
            }

            for (var index = 0; index < extra.ByStatus.Count; index++)
            {
                var row = extra.ByStatus[index];
                var sum = ByStatus.GetValueOrDefault(row.StatusId);
                ByStatus[row.StatusId] = (sum.Count + row.Count, sum.Idle + row.InUntargetable,
                    sum.Dead + row.TargetDead, sum.AfterRemoval + row.AfterLogRemoval,
                    sum.Unclassified + row.Unclassified);
            }
        }
    }

    private struct DotAggregate
    {
        public int Windows;
        public int Passed;
        public int EmptyWindows;
        public int LogTicks;
        public int WorldTicks;
        public int MatchedTicks;
        public int CoverageDeficit;
        public int CoverageExcess;
        public int Timing;
        public int OffTargetWindows;
        public int OffTargetLogTicks;
    }

    private struct BuffAggregate
    {
        public int Log;
        public int World;
        public int Matched;
        public int NoWorldInterval;
        public int StartOutsideWindow;
        public int EndOutsideWindow;
        public int StartUnobserved;
        public List<long> StartDeltas;
        public List<long> EndDeltas;
    }
}

/// <summary>一次副本测量的输入：参考集、副本 id、机制轴与三条脚本化的阈值（控制组要读 cast 阈值）。</summary>
public sealed record FidelityFightRequest(
    string RepositoryRoot,
    string Set,
    string Fight,
    FidelityFightThresholds Thresholds);

/// <summary>一次 B6 测量的全部读数（报告层把它们摊平成 JSON）。</summary>
public sealed record FidelityFightMeasurement(
    string Set,
    string Fight,
    int ParseCount,
    FidelityMeasurement.CastMatch Cast,
    FidelityMeasurement.CastMatch Direct,
    FidelityMeasurement.DotMatch Dot,
    FidelityMeasurement.BuffMatch Buff,
    FidelityMeasurement.BuffAnchoredMatch BuffAnchored,
    FidelityMeasurement.ExtraTicks DotExtra,
    FidelityDotApplies DotApplies,
    IReadOnlyList<FidelityUnmodelledBuff> Unmodelled,
    IReadOnlyList<FidelityParseMeasurement> Parses,
    FidelityControls Controls,
    IReadOnlyList<FidelityReason> Reasons,
    FidelityDamageArm DamageCanonical,
    FidelityDamageArm DamageDirect)
{
    /// <summary>mapped 但世界动作表里没有、在重放里被记成 `skipped` 的日志施法数（仍留在 cast 分母里）。</summary>
    public int CastSkipped { get; init; }

    /// <summary>
    /// §4.4 ⑤：整场聚合的直伤映射（逐 parse 的读数在 <see cref="FidelityParseMeasurement.Damage"/>）。
    /// 聚合只把各 parse 的计数相加——率由 `FidelityCertificationBuilder` 现算，不在这一层缓存。
    /// </summary>
    public FidelityMeasurement.DamageMatch Damage { get; init; }

    /// <summary>
    /// R1.4 严格口径的 cast 对账：按 (动作, 目标) 一对一，双向报遗漏。
    /// 与 <see cref="Cast"/> 并存是刻意的——棘轮管"有没有退步"，严格口径管"世界到底复现了日志没有"。
    /// </summary>
    public FidelityStrictMatcher.StrictMatch Strict { get; init; }
}

/// <summary>DoT 施加次数对账（归因用）：日志事件、世界真的挂上的次数、被拒的 DoT 施法。</summary>
public sealed record FidelityDotApplies(int Log, int World, int RejectedCasts);

/// <summary>一条 parse 的读数。</summary>
public sealed record FidelityParseMeasurement(
    string Report,
    int FightId,
    int CastTotal,
    FidelityMeasurement.CastMatch Cast,
    FidelityMeasurement.CastMatch Direct,
    FidelityStrictMatcher.StrictMatch Strict,
    bool EventsAvailable,
    string? EventsReason,
    FidelityMeasurement.DotMatch Dot,
    FidelityMeasurement.BuffMatch Buff,
    FidelityMeasurement.BuffAnchoredMatch BuffAnchored,
    FidelityMeasurement.ExtraTicks DotExtra,
    IReadOnlyList<FidelityUnmodelledBuff> Unmodelled,
    bool DamageMeasured,
    double CanonicalDamageRatio,
    double DirectDamageRatio)
{
    /// <summary>
    /// §4.4 ⑤ 的直伤映射读数。放在 `init` 而不是主构造参数上，是为了不让既有夹具的
    /// 位置参数一个接一个地失配（这条记录有 15 个参数，再加一个就没人读得懂调用点了）。
    /// </summary>
    public FidelityMeasurement.DamageMatch Damage { get; init; }
}

/// <summary>一条失配原因与它的出现次数。</summary>
public sealed record FidelityReason(string Reason, int Count);

/// <summary>
/// 一条 damage 臂的读数。`Available=false` = 没有可比的 aDPS（不是 0 分），`Passed=null`。
/// </summary>
public sealed record FidelityDamageArm(
    string Arm,
    bool Available,
    int N,
    int Unmeasured,
    string? Reason,
    double MeanRatio,
    double Spread,
    bool? Passed);

/// <summary>一条控制组的读数。</summary>
public sealed record FidelityControlResult(int Matched, int Total, double Rate, bool Passed);

/// <summary>
/// B6 的控制组：identity（cast/DoT 都必须过）与 shift300（cast 必须掉到阈值以下）；
/// DoT 侧另有 +400 ms（必须掉到阈值以下）与 +50 ms（必须保持通过）两条。
/// </summary>
public sealed record FidelityControls(
    FidelityControlResult IdentityCast,
    FidelityControlResult IdentityDot,
    FidelityControlResult ShiftCast,
    FidelityControlResult DotShift400,
    FidelityControlResult DotShift50,
    double ShiftThreshold);
