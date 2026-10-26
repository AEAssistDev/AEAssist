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
        var procScript = ProcScriptDeriver.Derive(parse.Actions);

        var canonical = DirectWorldReplay.Run(parse, schedule, gcd, phase, StepMs, procScript, statusTimeline: true);
        var direct = DirectWorldReplay.Run(parse, schedule, gcd, phase, StepMs);
        var canonicalExecuted = Executed(canonical);
        var cast = FidelityMeasurement.MatchCasts(logCasts, canonicalExecuted);
        var directCast = FidelityMeasurement.MatchCasts(logCasts, Executed(direct));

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
            log.EventsAvailable,
            log.MissingReason,
            dot,
            buff,
            buffAnchored,
            dotExtra,
            log.UnmodelledBuffs,
            damageMeasured,
            canonicalRatio,
            directRatio);
        return new ParseRun(row, identityCast, identityDot, shiftCast, dotShift400, dotShift50, skipped,
            FidelityMeasurement.MatchDotTicksGlobal(log.DotTicks, worldTicks),
            log.DotWindows.Count, worldApplies, rejectedDotCasts);
    }

    private static FidelityLogTick[] ShiftTicks(IReadOnlyList<FidelityLogTick> ticks, long shiftMs)
    {
        var shifted = new FidelityLogTick[ticks.Count];
        for (var index = 0; index < ticks.Count; index++)
            shifted[index] = ticks[index] with { AtMs = ticks[index].AtMs + shiftMs };
        return shifted;
    }

    // 世界这一侧"被接受的执行"：时刻 = 实际提交时刻（排队接受之后的时刻，不是记录时刻）。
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
    bool EventsAvailable,
    string? EventsReason,
    FidelityMeasurement.DotMatch Dot,
    FidelityMeasurement.BuffMatch Buff,
    FidelityMeasurement.BuffAnchoredMatch BuffAnchored,
    FidelityMeasurement.ExtraTicks DotExtra,
    IReadOnlyList<FidelityUnmodelledBuff> Unmodelled,
    bool DamageMeasured,
    double CanonicalDamageRatio,
    double DirectDamageRatio);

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
