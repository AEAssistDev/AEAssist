using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个副本的一次测量：读参考集 → 逐 parse 重放（canonical / direct / identity / shift300）→
/// 汇总 cast、DoT、buff、damage 与失配原因。只读，不改世界、不改包。
///
/// canonical 臂 = `ProcScriptDeriver` 的运气脚本 + `DirectWorldReplay` 的 500 ms 队列接受、20 ms 步长；
/// `direct` 臂同一份代码但不带 proc 脚本，只用于归因。identity / shift300 是控制组不是读数：
/// 前者把 canonical 自己接受的执行当成日志再放一遍（cast 与 DoT 都必须 ≥ 99 %），后者把施法时刻
/// 整体推后 300 ms 再对原日志测（cast 必须掉到阈值以下）。
/// </summary>
public static class FidelityFightRunner
{
    /// <summary>重放步长（与既有 500 ms 队列接受同一条口径）。</summary>
    public const int StepMs = 20;

    /// <summary>identity 控制的通过线。</summary>
    public const double IdentityThreshold = 0.99;

    /// <summary>shift300 的位移量。</summary>
    public const long ShiftMs = 300;

    // 哪些动作会挂 DoT：直接读技能表，不在报告里抄一份 id 表（抄件的失效方式很隐蔽）。
    private static readonly IReadOnlyList<uint> DotCastActionIds = [.. BardActionTable.BardDefaults
        .Where(static spec => spec.AppliedStatuses is { } statuses
                              && statuses.Any(static status => FidelityLogData.IsDot(status.StatusId)))
        .Select(static spec => spec.ActionId)];

    // 世界动作表里有的伤害动作 id：直伤对账的分母只认这些，从技能表推、不抄 id 表。
    // `ActionId` 与 `CanonicalId` 两个都要：升级形态只出现在 `CanonicalId` 那一侧，漏掉它会把正常替换判成未映射。
    private static readonly IReadOnlySet<uint> MappedDamageActionIds = BuildMappedDamageActionIds();


    private static IReadOnlySet<uint> BuildMappedDamageActionIds()
    {
        var ids = new HashSet<uint>();
        var specs = BardActionTable.BardDefaults;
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
        var damageTargetHits = 0;
        var damageMatched = 0;
        var damageMissing = 0;
        var damageExtra = 0;
        var damageDotLog = 0;
        var damageDotMatched = 0;
        var damageAutoAttacks = 0;
        var damageActions = new SortedDictionary<uint, (int Log, int World, int Matched)>();
        var damageUnmapped = new SortedDictionary<uint, int>();
        // 三个列表都按逐条事件累加：报告里的 `unmatchedLog` / `unmatchedWorld` / `excluded` 数的是
        // 列表长度，只留 `int` 计数会让它们恒为 0，而实际有几百发世界侧 cast 没配上。
        var strictUnmatchedLog = new List<FidelityStrictMatcher.StrictLogEvent>();
        var strictUnmatchedWorld = new List<FidelityStrictMatcher.StrictWorldEvent>();
        var strictExcluded = new List<FidelityStrictMatcher.StrictExclusion>();
        // 行级对账表逐条保留（不合并、不抽样）：它的价值就在"能翻到第几行"。默认不序列化。
        var castLedger = new List<FidelityCastLedgerRow>();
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
        // 全目标口径的累加器：与 `dot*` 那组并列，不共享。
        var dotAllWindows = 0;
        var dotAllPassed = 0;
        var dotAllEmptyWindows = 0;
        var dotAllLogTicks = 0;
        var dotAllWorldTicks = 0;
        var dotAllMatchedTicks = 0;
        var dotAllOffTargetWindows = 0;
        var dotAllOffTargetLogTicks = 0;
        var dotExcessInUntargetable = 0;
        var dotGlobalMatched = 0;
        var dotLogApplies = 0;
        var dotWorldApplies = 0;
        var dotRejectedCasts = 0;
        var buffLog = 0;
        var buffWorld = 0;
        // 逐发因果的四档证据（PacketExact / SingleEvidence / Ambiguous / Unmatched）分开累加：
        // 要的是"歧义与缺失看得见"，不是一个总数。
        var grantExact = 0;
        var grantSingle = 0;
        var grantAmbiguous = 0;
        var grantUnmatched = 0;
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

        // 按 parse 下标并行重放并回写预分配数组，主线程按原 parse 顺序合并计数、原因表与列表，保证逐位确定性。
        var measuredRuns = ReplicaReplay.Run(
            parses.Count,
            ReplicaReplay.DefaultThreads,
            index => MeasureParse(parses[index], schedule, request.RepositoryRoot));

        for (var runIndex = 0; runIndex < measuredRuns.Length; runIndex++)
        {
            var measured = measuredRuns[runIndex];
            foreach (var (reasonKey, count) in measured.Reasons)
                reasons[reasonKey] = reasons.GetValueOrDefault(reasonKey) + count;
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
            castLedger.AddRange(measured.Parse.CastLedger);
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
            dotAllWindows += measured.Parse.DotAll.Windows;
            dotAllPassed += measured.Parse.DotAll.Passed;
            dotAllEmptyWindows += measured.Parse.DotAll.EmptyWindows;
            dotAllLogTicks += measured.Parse.DotAll.LogTicks;
            dotAllWorldTicks += measured.Parse.DotAll.WorldTicks;
            dotAllMatchedTicks += measured.Parse.DotAll.MatchedTicks;
            dotAllOffTargetWindows += measured.Parse.DotAll.OffTargetWindows;
            dotAllOffTargetLogTicks += measured.Parse.DotAll.OffTargetLogTicks;
            dotExcessInUntargetable += measured.Parse.Dot.ExcessTicksInUntargetable;
            dotGlobalMatched += measured.GlobalDotMatched;
            dotLogApplies += measured.LogApplies;
            dotWorldApplies += measured.WorldApplies;
            dotRejectedCasts += measured.RejectedDotCasts;
            // 直伤只在整场上相加，逐动作明细在下面单独合并（否则报告说不出是哪个动作没映射上）。
            damageLogTotal += measured.Parse.Damage.LogTotal;
            damageWorldTotal += measured.Parse.Damage.WorldTotal;
            damageTargetHits += measured.Parse.Damage.TargetHits;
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
            grantExact += measured.Parse.ProcGrants.PacketExact;
            grantSingle += measured.Parse.ProcGrants.SingleEvidence;
            grantAmbiguous += measured.Parse.ProcGrants.Ambiguous;
            grantUnmatched += measured.Parse.ProcGrants.Unmatched;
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

        // 整场的直伤映射。逐动作明细按 `ActionId` 排序，报告读起来稳定。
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
            // 未映射的按动作汇总（整场两万多条，逐条列会把报告撑爆）；逐条原始事件留在每份 parse 的
            // `Damage.Unmapped` 里。
            UnmappedByAction = [.. damageUnmapped.Select(
                static pair => new FidelityMeasurement.DamageUnmappedAction((uint)pair.Key, pair.Value))],
            // 折叠前的日志侧目标命中数：与 `LogTotal`（发动数）的差就是 AoE 多出来的那几条。
            TargetHits = damageTargetHits,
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
            // 全目标口径（逐 parse 的在每行的 `DotAll` 上）。
            DotAll = new FidelityMeasurement.DotMatch(
                dotAllWindows, dotAllPassed, dotAllLogTicks, dotAllWorldTicks, dotAllMatchedTicks,
                [], 0, 0, 0, [], dotAllOffTargetWindows, dotAllOffTargetLogTicks)
            {
                EmptyWindows = dotAllEmptyWindows,
            },
            // 整场的直伤映射（逐 parse 的在每行的 `Damage` 上）。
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
            // 行级对账表（整场）：与上面的 `Strict` 计数同源，逐条事件。
            CastLedger = castLedger,
            ProcGrants = new FidelityProcGrantDiagnostics(grantExact, grantSingle, grantAmbiguous, grantUnmatched),
        };
    }

    /// <summary>
    /// 把日志里的真实目标 actor 回填进参考序列的 <see cref="FflogsReferenceSequence.ActionRow.ActorTarget"/>。
    /// `reference-102` 的参考序列生成时还没有 `actorTarget` 这一列，反序列化后每行都是 0，重放因此永远走不进
    /// "按 actor 分配落点"那条路——路由把打在 add 身上的 GCD 全送进主目标格，再由世界正确拒掉，账面像"世界错了"。
    /// 回填靠 `(abilityGuid, 相对时刻)` 精确连接，只在为 0 时补；不回写磁盘（`reference-sequences.jsonl`
    /// 是生成的产物，生成器仍是唯一写入方）。
    /// </summary>
    private static FflogsReferenceSequence BackfillActorTargets(FflogsReferenceSequence parse, FidelityLogData log)
    {
        if (parse.Actions.Count == 0 || log.Casts.Count == 0)
            return parse;

        var byKey = new Dictionary<(uint ActionId, long AtMs), long>(log.Casts.Count);
        for (var index = 0; index < log.Casts.Count; index++)
        {
            var cast = log.Casts[index];
            if (cast.TargetId > 0)
                byKey[(cast.ActionId, cast.AtMs)] = cast.TargetId;
        }

        if (byKey.Count == 0)
            return parse;

        List<FflogsReferenceSequence.ActionRow>? updated = null;
        for (var index = 0; index < parse.Actions.Count; index++)
        {
            var action = parse.Actions[index];
            if (action.ActorTarget != 0 || action.Id is <= 0 or > uint.MaxValue)
                continue;
            if (!byKey.TryGetValue(((uint)action.Id, action.T), out var actorTarget))
                continue;

            updated ??= new List<FflogsReferenceSequence.ActionRow>(parse.Actions);
            updated[index] = action with { ActorTarget = actorTarget };
        }

        return updated is null ? parse : parse with { Actions = updated };
    }

    // 一条 parse 的四次重放与对账（无共享可变状态，可安全跨 parse 并行执行）。
    private static ParseRun MeasureParse(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        string repositoryRoot)
    {
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        // 分母只数 mapped 的 gcd/ogcd（item/unknown 不是世界能执行的东西）；世界没有的仍留在分母里，
        // 只单独记 `casts.skipped`。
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
        parse = BackfillActorTargets(parse, log);
        var phase = log.DotTicks.Count == 0 ? 0 : (3_000 - (log.DotTicks[0].AtMs % 3_000)) % 3_000;
        var gcd = MedianGcd(logCasts);
        // 两条推导互斥，不取并集：有因果证据（packet / extraAbility 双路 join）就只发有证据的那几发
        // （证据为空即"日志证明零次发放"），没有证据（v0/v1 语料）才退回 cast-only 推断。取并集等于
        // "哪个更容易给就给"，实测能白送 650 次假 grant、同时漏掉 50 次真的。
        var logHasCausalGrants = log.ProcGrants.Any(static grant => grant.IsCausal);
        var hawksPerAction = logHasCausalGrants
            ? ProcScriptDeriver.DeriveHawksEyePerAction(parse.Actions, log.ProcGrants)
            : null;
        var procScript = logHasCausalGrants
            ? ProcScriptDeriver.DeriveFromGrants(parse.Actions, log.ProcGrants).Script
            : ProcScriptDeriver.Derive(parse.Actions, acceptedPrefix: null);

        // 第二个落点由数据决定，默认开（`SECOND_TARGET=0` 才是关）：m2s 两个 boss 交替，单目标世界会把
        // 落在另一个 boss 上的施法全算到主 boss 头上，"这个 DoT 挂在谁身上"就表达不出来——那与
        // 「不能把 add 合并为 boss」是同一个违反，只是方向相反。
        var secondTarget = SecondTargetEnabled(Environment.GetEnvironmentVariable("SECOND_TARGET"))
                           && DirectWorldReplay.NeedsSecondTarget(parse);
        // 小怪落点默认开（同样只在这份日志真有 add 目标 DoT 时才铺实体）；`ADD_TARGET=0` 可关掉做 A/B。
        var addTarget = Environment.GetEnvironmentVariable("ADD_TARGET") is not "0"
                        && DirectWorldReplay.NeedsAddTarget(parse);
        // 小怪的 actor 表必须在重放之前算出来：重放要用它把每条 DoT 施法路由到对应的世界落点。
        var secondBossActorIdEarly = secondTarget ? SecondBossActorId(parse, log) : 0L;
        var addActorIds = addTarget ? AddActorIds(parse, log, secondBossActorIdEarly) : [];
        var canonical = DirectWorldReplay.Run(
            parse, schedule, gcd, phase, StepMs, procScript, statusTimeline: true, secondTarget: secondTarget,
            addTarget: addTarget, addActors: addActorIds, secondBossActorId: secondBossActorIdEarly,
            actorGameIds: log.ActorGameIds);
        procScript = AlignProcScript(
            parse, schedule, gcd, phase, procScript, ref canonical, log.ProcGrants, hawksPerAction, secondTarget,
            addTarget, addActorIds, secondBossActorIdEarly, log.ActorGameIds);
        var direct = DirectWorldReplay.Run(
            parse, schedule, gcd, phase, StepMs, secondTarget: secondTarget, addTarget: addTarget,
            addActors: addActorIds, secondBossActorId: secondBossActorIdEarly, actorGameIds: log.ActorGameIds);
        var canonicalExecuted = Executed(canonical);
        var cast = FidelityMeasurement.MatchCasts(logCasts, canonicalExecuted);
        var directCast = FidelityMeasurement.MatchCasts(logCasts, Executed(direct));

        // 严格认证口径按 (动作, 目标) 一对一、双向报遗漏；与上面的棘轮并存——棘轮管"有没有退步"，
        // 严格口径管"世界到底复现了日志没有"，两者分母不同，谁也不能替代谁。
        var strictLog = new List<FidelityStrictMatcher.StrictLogEvent>(parse.Actions.Count);
        var strictLogEvidence = new List<FidelityCastEvidence?>(parse.Actions.Count);
        var strictWorld = new List<FidelityStrictMatcher.StrictWorldEvent>(canonical.Attempts.Count);
        var strictWorldEvidence = new List<FidelityWorldEvidence?>(canonical.Attempts.Count);
        var strictExcluded = new List<FidelityStrictMatcher.StrictExclusion>();
        var strictCast = MeasureStrictCasts(
            parse, log.Casts, canonical, secondTarget, addTarget, addActorIds, strictLog, strictLogEvidence,
            strictWorld, strictWorldEvidence, strictExcluded);
        // 行级对账表是同一份配对摊成逐条事件，不重算判据。`attempts` 传全部投递（含被拒的）：
        // 没有它，"世界压根没投递"与"世界投了被拒"在计数上完全一样，修法相反。
        var ledger = FidelityCastLedger.Build(
            parse.ReportId, parse.FightId, parse.BardActorId,
            strictLog, strictLogEvidence, strictWorld, strictWorldEvidence, strictCast,
            WorldAttempts(canonical));

        // 第二个落点没开时这两个读数都是 0：世界侧没有跳落在第二格上，换算表也就不该存在。
        var secondBossActorId = secondBossActorIdEarly;
        var addActorId = addActorIds.Length > 0 ? addActorIds[0] : 0L;
        var worldTicks = WorldDotTicks(canonical, parse.BossActorId, secondBossActorId, addActorId, addActorIds);
        // DoT 侧的两条负/正控制：拿 canonical 臂自己的窗口与跳，只把世界侧的跳平移再走同一条
        // `MeasureDotWindows`。+400 ms 超出 ±100 ms 容差必须压到阈值以下，+50 ms 在容差内必须保持通过。
        // 两侧都留在世界自己的编号里（`bossActorId: 0` 不换算）：一边换成日志 actor id 就一个窗口都配不上，
        // 而那条读数看起来像"DoT 控制坏了"。
        var worldWindows = WorldDotWindows(canonical, parse.DurationMs);
        var controlTicks = WorldDotTicks(canonical, bossActorId: 0);
        var dotShift400 = FidelityMeasurement.MeasureDotWindows(
            worldWindows, controlTicks, ShiftTicks(controlTicks, 400), (long)TrainingWorld.MainTargetObjectId);
        var dotShift50 = FidelityMeasurement.MeasureDotWindows(
            worldWindows, controlTicks, ShiftTicks(controlTicks, 50), (long)TrainingWorld.MainTargetObjectId);
        var untargetable = UntargetableWindows(schedule);

        // `dot`：主目标口径，分母只数主目标。把小怪窗口塞进来等于换掉一个长期受门的指标的分母
        // 却仍用同一个名字，读起来像"退步"，实际只是换了问题。
        var dot = FidelityMeasurement.MeasureDotWindows(
            log.DotWindows, log.DotTicks, worldTicks, parse.BossActorId, untargetable,
            new HashSet<long>(log.BossActorIds));
        // `dotAll`：全目标口径，把重放能表达的每个目标都计入门（主目标 + 第二 boss + 最强的那个小怪）。
        // 表达不了的如实留在 `dot.offTarget` 当残差，不合并、也不假装通过。
        var dotAll = FidelityMeasurement.MeasureDotWindows(
            log.DotWindows, log.DotTicks, worldTicks, parse.BossActorId, untargetable,
            new HashSet<long>(log.BossActorIds), secondBossActorId, addActorId, addActorIds);
        var worldBuff = WorldBuffIntervals(canonical, parse.DurationMs);
        var buff = FidelityMeasurement.MatchBuffIntervals(log.BuffIntervals, worldBuff);

        foreach (var attempt in canonical.Attempts)
        {
            if (attempt.Accepted)
                continue;
            var key = attempt.Reason == "skipped"
                ? DirectWorldReplay.IsDeliberatelyExcluded(attempt.ActionId)
                    ? $"action {attempt.ActionId}: not run on purpose (see BardActions.DeliberatelyExcludedActionIds)"
                    : $"action {attempt.ActionId}: skipped (not in the world action table)"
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
        // identity 自比自：传 0 表示不换算目标 id（两边都是世界自己的 ObjectId）。
        var identityTicks = WorldDotTicks(identityRun, bossActorId: 0);
        // identity 的"日志"就是世界自己：窗口与跳都来自同一次重放，主目标用世界的主目标 id。
        var identityDot = FidelityMeasurement.MeasureDotWindows(
            WorldDotWindows(identityRun, identityParse.DurationMs), identityTicks, identityTicks,
            (long)TrainingWorld.MainTargetObjectId);

        // shift300：整条施法序列推后 300 ms，再拿原日志的时刻去测。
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
            // 逐发因果的证据质量必须与 `canonical` 一起走：grant 流就是 `AlignProcScript` 重推导的输入。
            ProcGrants = log.ProcGrantDiagnostics,
            // 全目标口径：与 `Dot` 用同一份世界跳，只是把能表达的目标都计入门。
            DotAll = dotAll,
            // 直伤对账的锚点用日志侧 cast：要修的是"damage 时刻比施法晚"，修正必须在日志这一侧做。
            Damage = FidelityMeasurement.MatchDamage(
                log.DamageEvents, canonical.DamageLog, MappedDamageActionIds, logCasts) with
            {
                // 自动攻击在读取器里走另一条通道（`log.AutoAttacks`），不进 `DamageEvents`，只能从这里补。
                AutoAttacks = log.AutoAttacks.Count,
            },
            // 行级对账表：逐条事件，与上面的 `Strict` 计数同源。
            CastLedger = ledger,
        };
        return new ParseRun(row, identityCast, identityDot, shiftCast, dotShift400, dotShift50, skipped,
            // 全局跳召回必须与 `dot.logTicks` 同口径：分母只数主目标日志跳，分子也只能在主目标上配，
            // 否则 m2s 会报出 5522/4720 = 117 %。
            FidelityMeasurement.MatchDotTicksGlobal(
                BossTargetTicks(log.DotTicks, parse.BossActorId), worldTicks),
            log.DotWindows.Count, worldApplies, rejectedDotCasts, reasons);
    }

    /// <summary>
    /// 只留某个目标上的 DoT 跳：全局召回的分母是"主目标日志跳"，分子必须同口径。
    /// </summary>
    private static FidelityLogTick[] BossTargetTicks(
        IReadOnlyList<FidelityLogTick> ticks, long bossActorId)
    {
        if (bossActorId <= 0)
            return [];
        var result = new List<FidelityLogTick>(ticks.Count);
        for (var index = 0; index < ticks.Count; index++)
        {
            if (ticks[index].TargetId == bossActorId)
                result.Add(ticks[index]);
        }

        return result.ToArray();
    }

    /// <summary>
    /// 严格 cast 对账：日志侧与 canonical 臂各取一份带目标的事件表，按 (动作, 车道, 目标) 一对一配对。
    /// 只收 `mapped` 的 gcd/ogcd，其余显式记进 `excluded` 并写明原因，而不是从视野里消失。
    /// </summary>
    private static FidelityStrictMatcher.StrictMatch MeasureStrictCasts(
        FflogsReferenceSequence parse,
        IReadOnlyList<FidelityLogCast> logCasts,
        DirectWorldReplay.Result canonical,
        bool secondTarget,
        bool addTarget,
        IReadOnlyList<long> addActors,
        List<FidelityStrictMatcher.StrictLogEvent> log,
        List<FidelityCastEvidence?> logEvidence,
        List<FidelityStrictMatcher.StrictWorldEvent> world,
        List<FidelityWorldEvidence?> worldEvidence,
        List<FidelityStrictMatcher.StrictExclusion> excluded)
    {
        // 原始事件按 (时刻, 动作) 建成队列：参考序列的一行只能认领同一动作、同一时刻的那条原始 cast，
        // 不认领"最近的一条"，否则两条同毫秒施法会互相领走对方的包号。
        var evidenceByKey = new Dictionary<(uint ActionId, long AtMs), Queue<FidelityCastEvidence>>();
        for (var index = 0; index < logCasts.Count; index++)
        {
            var entry = logCasts[index];
            var key = (entry.ActionId, entry.AtMs);
            if (!evidenceByKey.TryGetValue(key, out var queue))
            {
                queue = new Queue<FidelityCastEvidence>();
                evidenceByKey[key] = queue;
            }

            queue.Enqueue(new FidelityCastEvidence(entry.TargetId, entry.PacketId, entry.Line));
        }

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

            // 日志没记目标的施法（`target: none`）不能排除：排除只削减日志侧分母，世界侧照样提交、
            // 照样留在 `worldTotal` 里，precision 就会被"已经赦免过的那些事件"扣分。按世界同一条规则补目标，
            // 表外情形落主目标、配不上、留在残差里——保守方向，不会白涨分。
            var hostile = HostileAction((uint)action.Id);
            // 目标必须用世界同一条规则算（`HostileTargetFor`，重放真正用的那一个）：另写一份目标特例
            // 会立刻分叉，同一发在严格口径里既算漏打又算多发。
            log.Add(new FidelityStrictMatcher.StrictLogEvent(
                (uint)action.Id,
                action.Kind == "gcd",
                hostile
                    ? (long)DirectWorldReplay.HostileTargetFor(action, secondTarget, addTarget, addActors)
                    : (long)TrainingWorld.PartyMemberObjectId,
                action.T));
            // 原始身份只在能唯一认领时给：同 (动作, 时刻) 有多条原始 cast 时按文件顺序先进先出，
            // 耗尽后留空——宁可没有证据，也不能把别人的包号贴到这一行上。
            var key = ((uint)action.Id, action.T);
            logEvidence.Add(evidenceByKey.TryGetValue(key, out var queue) && queue.Count > 0
                ? queue.Dequeue()
                : null);
        }

        foreach (var attempt in canonical.Attempts)
        {
            if (!attempt.Accepted)
                continue;
            // 世界的 `SubmittedAtMs` 是生效时刻；对账比的是 cast 边（`SubmittedAtMs - QueuedMs`）。
            // 排队等待是落地延迟，不是这一发打晚了；拿生效时刻比窗口会把每次"冷却差 130 ms、排队放出来"
            // 记成漏打一发外加多发一发。
            world.Add(new FidelityStrictMatcher.StrictWorldEvent(
                attempt.ActionId,
                attempt.Lane == ResolverLane.Gcd,
                (long)attempt.TargetObjectId,
                attempt.SubmittedAtMs - attempt.QueuedMs));
            // 世界侧的证据是现成的：`Attempt` 自带记录时刻与排队等待。
            worldEvidence.Add(new FidelityWorldEvidence(attempt.RecordedAtMs, attempt.QueuedMs));
        }

        return FidelityStrictMatcher.Match(log, world, excluded);
    }

    /// <summary>
    /// 把重放的全部投递（含被拒的）摊成对账表能读的形状。被拒的那一群是这张表真正的增量：
    /// 每一条都自带 `Reason`，而 cast 计数只把它们抹成"少了一发"。
    /// </summary>
    private static List<FidelityWorldAttempt> WorldAttempts(DirectWorldReplay.Result canonical)
    {
        var attempts = new List<FidelityWorldAttempt>(canonical.Attempts.Count);
        foreach (var attempt in canonical.Attempts)
        {
            attempts.Add(new FidelityWorldAttempt(
                attempt.ActionId,
                attempt.Lane == ResolverLane.Gcd,
                (long)attempt.TargetObjectId,
                attempt.SubmittedAtMs,
                attempt.Accepted,
                attempt.Reason,
                attempt.QueuedMs,
                attempt.Blocker));
        }

        return attempts;
    }

    /// <summary>这条动作在世界里是不是打敌对目标。定义查不到时按敌对处理（诗人绝大多数动作如此）。</summary>
    private static bool HostileAction(uint actionId) =>
        !BardActionTable.TryGetBardActionKey(actionId, out var key)
        || !BardActions.TryParseKey(key, out var action)
        || BardActions.Of(action).Target == ActionTargetCompatibility.Hostile;

    private static FidelityLogTick[] ShiftTicks(IReadOnlyList<FidelityLogTick> ticks, long shiftMs)
    {
        var shifted = new FidelityLogTick[ticks.Count];
        for (var index = 0; index < ticks.Count; index++)
            shifted[index] = ticks[index] with { AtMs = ticks[index].AtMs + shiftMs };
        return shifted;
    }

    /// <summary>
    /// `AlignProcScript` 的收敛判据：两份脚本逐序号相同吗。
    /// 判据必须是序号集合而不是数量——回看窗口会把计数补回同一个数，比数量会让对齐静默不生效。
    /// 诗心那一侧比行数与每行长度（对齐只动鹰眼）。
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

    /// <summary>
    /// 把运气脚本的武器技能序号对齐到世界实际接受的那几次，然后再重放一遍。脚本记的是"记录里第几发
    /// GCD"，而世界只给成功提交的 GCD 推进 `_weaponUseCount`：重放每漏一发，此后每个鹰眼序号就整体前移一位。
    /// 迭代 3 趟就够（改脚本会改接受集，但单调收敛）；不收敛也不抛，用最后一趟的读数。
    /// </summary>
    private static SimulatedProcScript AlignProcScript(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        long? gcd,
        long phase,
        SimulatedProcScript script,
        ref DirectWorldReplay.Result canonical,
        IReadOnlyList<FidelityProcGrant> logGrants,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyePerAction = null,
        bool secondTarget = false,
        bool addTarget = false,
        IReadOnlyList<long>? addActors = null,
        long secondBossActorId = 0,
        IReadOnlyDictionary<long, uint>? actorGameIds = null)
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
                // 这一发之前世界接受了几次：先取前缀，再看这一发自己成不成。
                acceptedPrefix[gcdSeen] = acceptedSoFar;
                if (index < canonical.Attempts.Count && canonical.Attempts[index].Accepted)
                {
                    acceptedSoFar++;
                    // 1-based，与 `acceptedPrefix` 的 `gcdSeen` 同口径。
                    acceptedGcdIndices.Add(gcdSeen);
                }
            }

            // 逐发接缝也要对齐：它按 `(动作, 这个动作自己的第几次成功提交)` 数序号，而世界的 `useOrdinal`
            // 只给成功提交推进。`GrantObserved` 档重推时仍走 grant-only：对齐不改"证据从哪来"。
            var next = script.HawksEyeEvidence == SimulatedProcEvidence.GrantObserved
                ? ProcScriptDeriver.DeriveFromGrants(parse.Actions, logGrants, acceptedGcdIndices).Script
                : ProcScriptDeriver.Derive(
                    parse.Actions,
                    acceptedPrefix,
                    hawksEyePerAction is null
                        ? null
                        : ProcScriptDeriver.DeriveHawksEyePerAction(parse.Actions, logGrants, acceptedGcdIndices));
            if (IsSameProcScript(next, script))
                return script;

            var rerun = DirectWorldReplay.Run(
                parse, schedule, gcd, phase, StepMs, next, statusTimeline: true, secondTarget: secondTarget,
                addTarget: addTarget, addActors: addActors, secondBossActorId: secondBossActorId,
                actorGameIds: actorGameIds);
            if (AcceptedCount(rerun) <= AcceptedCount(canonical))
            {
                // 对齐之后反而更差：留着前一轮那份，别为了"序号对齐"丢掉实际复现数。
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

    // 世界这一侧参与 cast 配对的时刻 = cast 边（`SubmittedAtMs − QueuedMs`），不是落到地上的时刻：
    // 日志侧给的也是 cast 边，两边同一只边才谈得上"复现"。拿生效时刻比就得把容差放大到 100 ms 去
    // 接住排队成功的那部分，一个容差替两种口径兜底；落在 cast 边上误差是 0，容差才能收到 1 ms。
    private static FidelityMeasurement.ExecutedCast[] Executed(DirectWorldReplay.Result run)
    {
        var accepted = new List<FidelityMeasurement.ExecutedCast>(run.Attempts.Count);
        for (var index = 0; index < run.Attempts.Count; index++)
        {
            var attempt = run.Attempts[index];
            if (!attempt.Accepted)
                continue;
            accepted.Add(new FidelityMeasurement.ExecutedCast(
                attempt.ActionId, attempt.Lane == ResolverLane.Gcd, attempt.SubmittedAtMs - attempt.QueuedMs));
        }

        return accepted.ToArray();
    }

    /// <summary>
    /// 第二个敌对落点是否启用：默认开，只有环境变量显式写成 <c>0</c> 才关。关掉会把日志算在另一个
    /// boss 上的 DoT 施加全砸到主 boss 头上，与「不能把 add 合并为 boss」是同一个违反，只是方向相反。
    /// </summary>
    /// <param name="configured">环境变量原值（<c>null</c> / 空串表示没设）。</param>
    internal static bool SecondTargetEnabled(string? configured) =>
        !string.Equals(configured, "0", StringComparison.Ordinal);

    /// <summary>
    /// 这次重放里第二个落点对应日志侧的哪个 actor；<c>0</c> 表示没有第二落点。
    /// 判据取"日志里 DoT 窗口数最多的非主 boss 目标"，不取"`actors.json` 里第二个 `subType=Boss`"——
    /// 后者常是个只挨了 2–4 次 DoT 的杂兵。只有一个 boss 的日志恒返回 0，读数逐位不变。
    /// </summary>
    private static long SecondBossActorId(FflogsReferenceSequence parse, FidelityLogData log)
    {
        if (!DirectWorldReplay.NeedsSecondTarget(parse))
            return 0;

        // 只数"日志侧确实是 Boss 的"目标：小怪上的 DoT 世界表达不了，不能拿它当第二落点。
        var bosses = new HashSet<long>(log.BossActorIds);
        var counts = new Dictionary<long, int>();
        for (var index = 0; index < log.DotWindows.Count; index++)
        {
            var targetId = log.DotWindows[index].TargetId;
            if (targetId == parse.BossActorId || targetId <= 0 || !bosses.Contains(targetId))
                continue;
            counts[targetId] = counts.GetValueOrDefault(targetId) + 1;
        }

        var best = 0L;
        var bestCount = 0;
        foreach (var pair in counts)
        {
            if (pair.Value > bestCount || (pair.Value == bestCount && pair.Key < best))
            {
                best = pair.Key;
                bestCount = pair.Value;
            }
        }

        return best;
    }

    /// <summary>
    /// 小怪落点的跳在日志侧记成哪个 target id：一个不可能与真实 actor id 相撞的负值。
    /// add 的跳本来就不进计入门，只要求"不和主 boss 的窗口混在一起"。
    /// </summary>
    private const long AddTargetActorId = -2;

    /// <summary>
    /// 这份 parse 里真的被打过 DoT 的小怪 actor，按窗口数从多到少，最多
    /// <see cref="TrainingWorld.AddTargetObjectIds"/>.Length 个。
    /// 与 <see cref="SecondBossActorId"/> 同一套"数据自证"判据，但不要求目标是 Boss（小怪是 `subType=NPC`）。
    /// 三格覆盖 100 % 的小怪窗口，只给一格剩 83.6 %；次要键用 actor id 让落点分配可复现。
    /// </summary>
    private static long[] AddActorIds(FflogsReferenceSequence parse, FidelityLogData log, long secondBossActorId)
    {
        if (!DirectWorldReplay.NeedsAddTarget(parse))
            return [];

        var counts = new Dictionary<long, int>();
        for (var index = 0; index < log.DotWindows.Count; index++)
        {
            var targetId = log.DotWindows[index].TargetId;
            if (targetId == parse.BossActorId || targetId <= 0 || targetId == secondBossActorId)
                continue;
            // 第二 boss 的窗口按 actor 分派，不能再当小怪。
            if (log.BossActorIds.Contains(targetId))
                continue;
            counts[targetId] = counts.GetValueOrDefault(targetId) + 1;
        }

        if (counts.Count == 0)
            return [];

        var ranked = new List<KeyValuePair<long, int>>(counts);
        ranked.Sort(static (left, right) => left.Value != right.Value
            ? right.Value.CompareTo(left.Value)
            : left.Key.CompareTo(right.Key));

        var take = Math.Min(ranked.Count, TrainingWorld.AddTargetObjectIds.Length);
        var actors = new long[take];
        for (var index = 0; index < take; index++)
            actors[index] = ranked[index].Key;

        return actors;
    }

    /// <summary>
    /// 世界的 DoT 跳，目标字段换成日志侧的 actor id。世界用自己的 ObjectId（主目标 7 / 第二 boss 8 /
    /// 小怪格 9–11），日志用 FFLogs 的 actor id：不换算就一个窗口都配不上（DoT 列从 84.4 % 掉到 0.0 %，
    /// 而 cast 列完全正常）。每个跳按它自己的目标换算，不能一律记成主 boss——那是串目标。
    /// </summary>
    /// <param name="run">一次重放的结果。</param>
    /// <param name="bossActorId">主 boss 在日志侧的 actor id；传 0 表示不换算（identity 那条自比自的路径）。</param>
    /// <param name="secondBossActorId">第二个 boss 在日志侧的 actor id；0 表示这次重放没有第二个落点。</param>
    /// <param name="addActorId">小怪落点在没有 actor 表时退化的目标 id（<see cref="AddTargetActorId"/>）。</param>
    /// <param name="addActors">小怪格的 actor 表，与 <see cref="TrainingWorld.AddTargetObjectIds"/> 顺序对齐。</param>
    private static FidelityLogTick[] WorldDotTicks(DirectWorldReplay.Result run, long bossActorId,
        long secondBossActorId = 0, long addActorId = 0, IReadOnlyList<long>? addActors = null)
    {
        var ticks = new List<FidelityLogTick>();
        for (var index = 0; index < run.DamageLog.Count; index++)
        {
            var entry = run.DamageLog[index];
            if (!FidelityLogData.IsDot(entry.SourceId))
                continue;
            // `bossActorId <= 0`：identity 那条两边都是世界自己的 ObjectId，换算反而会让两边对不上。
            long targetId;
            if (bossActorId <= 0)
            {
                targetId = (long)entry.TargetObjectId;
            }
            else if (entry.TargetObjectId == TrainingWorld.SecondaryTargetObjectId && secondBossActorId > 0)
            {
                targetId = secondBossActorId;
            }
            else if (AddSlotActorOf(entry.TargetObjectId, addActors) is { } slotActor)
            {
                targetId = slotActor;
            }
            else if (IsAddSlot(entry.TargetObjectId))
            {
                // 有 add 格但这份 parse 没给出 actor 表：落负 id，让这些跳必然进 off-target 残差。
                targetId = addActorId > 0 ? addActorId : AddTargetActorId;
            }
            else
            {
                targetId = bossActorId;
            }

            ticks.Add(new FidelityLogTick(entry.SourceId, targetId, entry.AtMs));
        }

        return ticks.ToArray();
    }

    private static bool IsAddSlot(ulong targetObjectId)
    {
        for (var index = 0; index < TrainingWorld.AddTargetObjectIds.Length; index++)
        {
            if (TrainingWorld.AddTargetObjectIds[index] == targetObjectId)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 世界的小怪格 → 日志 actor。第 0 格落 `addActors[0]`，第 1 格 `[1]`，第 2 格 `[2]`；
    /// 不是小怪格返回 <c>null</c>（调用方自己决定退回哪个）。
    /// </summary>
    private static long? AddSlotActorOf(ulong targetObjectId, IReadOnlyList<long>? addActors)
    {
        if (addActors is not { Count: > 0 })
            return null;

        for (var index = 0; index < addActors.Count && index < TrainingWorld.AddTargetObjectIds.Length; index++)
        {
            if (TrainingWorld.AddTargetObjectIds[index] == targetObjectId)
                return addActors[index];
        }

        return null;
    }

    // 世界这一侧的 buff on/off 区间：只取诗人自己身上、建模的那四个状态（刷新不切段）。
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

        // `StatusTimeline` 保证按时刻有序（同刻保持记录顺序），不用二次排序。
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

    // 世界的 DoT 窗口：与日志侧同一条规则（每次施加/刷新开窗，下一次同状态同目标事件或战斗结束关窗）。
    // 目标字段留世界自己的 ObjectId：本函数只服务 identity 与两条平移控制臂，那几条是世界自比自。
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

        // `StatusTimeline` 保证按时刻有序（同刻保持记录顺序），不用二次排序。
        var windows = new List<FidelityDotWindow>();
        for (var index = 0; index < events.Count; index++)
        {
            var current = events[index];
            var end = fightEndMs;
            for (var next = index + 1; next < events.Count; next++)
            {
                // 必须同时比目标：只比状态会让"目标 B 上的刷新"提前关掉"目标 A 上的窗口"，
                // 而读数只会显示"世界跳数偏少"，看不出是被谁关掉的。
                if (events[next].StatusId != current.StatusId
                    || events[next].TargetObjectId != current.TargetObjectId)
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
    // aDPS 缺失时不是"0 分"，是没测：`Available=false` + 原因，`Passed=null`。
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
        int RejectedDotCasts,
        IReadOnlyDictionary<string, int> Reasons);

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

/// <summary>一次测量的全部读数（报告层把它们摊平成 JSON）。</summary>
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

    /// <summary>整场聚合的直伤映射；只加计数，率由 `FidelityCertificationBuilder` 现算。</summary>
    public FidelityMeasurement.DamageMatch Damage { get; init; }

    /// <summary>
    /// 严格认证口径的 cast 对账（逐 parse 的在 <see cref="FidelityParseMeasurement.Strict"/>）：
    /// 与 <see cref="Cast"/> 并存是刻意的——棘轮管"有没有退步"，严格口径管"世界到底复现了日志没有"。
    /// </summary>
    public FidelityStrictMatcher.StrictMatch Strict { get; init; }

    /// <summary>整场聚合的逐发因果证据质量（逐 parse 的读数在 <see cref="FidelityParseMeasurement.ProcGrants"/>）。</summary>
    public FidelityProcGrantDiagnostics ProcGrants { get; init; }

    /// <summary>
    /// 全目标口径的 DoT 对账。与主构造参数里的 <see cref="Dot"/> 并存，不替换：`Dot` 喂
    /// `dot-windows-main-target`，它那一份分母长期受门，塞进别的窗口等于换掉指标的分母却仍用同一个名字。
    /// </summary>
    public FidelityMeasurement.DotMatch DotAll { get; init; }

    /// <summary>
    /// 行级 cast 对账表（整场）。与 <see cref="Strict"/> 是同一份配对，逐条事件；默认不进报告，
    /// 开启行级输出的那次运行才写出来。
    /// </summary>
    public IReadOnlyList<FidelityCastLedgerRow> CastLedger { get; init; } = [];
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
    /// 直伤映射读数。放 `init` 而不是主构造参数：这条记录已经有 15 个位置参数，再加一个就读不出调用点了。
    /// </summary>
    public FidelityMeasurement.DamageMatch Damage { get; init; }

    /// <summary>
    /// 逐发因果的证据质量：packet 两路一致 / 单路 / 歧义 / 对不上各记多少条。少了它，`3861` 的发数
    /// 高低说不出"是证据不够还是世界没挂"。
    /// </summary>
    public FidelityProcGrantDiagnostics ProcGrants { get; init; }

    /// <summary>
    /// 全目标口径的 DoT 对账：与 <see cref="Dot"/> 并存，不是替换——`Dot` 是受门的
    /// `dot-windows-main-target` 分母，把 add 窗口悄悄塞进去就是换分母却仍用同一个名字。
    /// </summary>
    public FidelityMeasurement.DotMatch DotAll { get; init; }

    /// <summary>
    /// 行级 cast 对账表（这条 parse 的全部行）：与 <see cref="Strict"/> 同一份配对，计数在那边、
    /// 逐条事件在这里。默认不序列化（报告形状不变）。
    /// </summary>
    public IReadOnlyList<FidelityCastLedgerRow> CastLedger { get; init; } = [];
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
/// 保真度的控制组：identity（cast/DoT 都必须过）与 shift300（cast 必须掉到阈值以下）；
/// DoT 侧另有 +400 ms（必须掉到阈值以下）与 +50 ms（必须保持通过）两条。
/// </summary>
public sealed record FidelityControls(
    FidelityControlResult IdentityCast,
    FidelityControlResult IdentityDot,
    FidelityControlResult ShiftCast,
    FidelityControlResult DotShift400,
    FidelityControlResult DotShift50,
    double ShiftThreshold);
