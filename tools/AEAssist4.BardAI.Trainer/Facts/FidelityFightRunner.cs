using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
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
        var damageTargetHits = 0;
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
        // §4.1 的行级对账表在整场这一层仍然逐条保留（不合并、不抽样）：它的价值就在"能翻到第几行"，
        // 汇总成计数以后它与上面的三个列表没有区别。默认不序列化，代价只落在开了开关的那次运行上。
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
        // 全目标口径（§4.4 ③）的累加器：与 `dot*` 那组并列，不共享。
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
        // 逐发因果的四档证据在整场上相加：`PacketExact` / `SingleEvidence` / `Ambiguous` / `Unmatched`。
        // 分开累加而不是只留一个"总数"，因为计划 §5.2 第 1 条要的是"歧义与缺失**看得见**"。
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
            // §4.4 ⑤：直伤的计数在这里相加，逐动作的明细在下面单独合并（不能只加总，
            // 否则报告说不出"是哪一个动作没映射上"）。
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
            // §4.4 ③ 的全目标口径（逐 parse 的在每行的 `DotAll` 上）。
            DotAll = new FidelityMeasurement.DotMatch(
                dotAllWindows, dotAllPassed, dotAllLogTicks, dotAllWorldTicks, dotAllMatchedTicks,
                [], 0, 0, 0, [], dotAllOffTargetWindows, dotAllOffTargetLogTicks)
            {
                EmptyWindows = dotAllEmptyWindows,
            },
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
            // §4.1 的行级对账表（整场）：与上面的 `Strict` 计数同源，逐条事件。
            CastLedger = castLedger,
            ProcGrants = new FidelityProcGrantDiagnostics(grantExact, grantSingle, grantAmbiguous, grantUnmatched),
        };
    }

    /// <summary>
    /// 把日志里的**真实目标 actor** 回填进参考序列的 <see cref="FflogsReferenceSequence.ActionRow.ActorTarget"/>。
    ///
    /// <para>
    /// `reference-102` 里的 `reference-sequences.jsonl` 是在 <c>actorTarget</c> 这一列加进 schema **之前**
    /// 生成的，反序列化后每一行都是 0——重放因此永远走不进"按 actor 分配落点"那条路，路由把
    /// `party` 桶里打在小怪身上的 GCD 全送进主目标格，再由世界正确地拒掉，账面读起来像是"世界错了"。
    /// 实测这一条让 m2s 的 `casts` 从 0.9950 掉到 0.9112，而 `[339900,392900)` 那 290 发是全部差额。
    /// </para>
    /// <para>
    /// 回填靠 `(abilityGuid, 相对时刻)` 这个**精确**连接：诗人 cast 事件与参考序列同源，实测 20 份
    /// parse 全部命中、0 缺失。不回写磁盘——`reference-sequences.jsonl` 是生成的产物，改它等于让
    /// 缓存与生成器脱钩；这里每次加载时补，生成器那边仍然是唯一的写入方。
    /// </para>
    /// <para>
    /// 已经带 `actorTarget` 的行**不动**：以后重新导入时这些值来自 `FflogsV2Importer`，与这里的连接
    /// 同源同值；只在为 0 时补，避免两套口径互相覆盖。
    /// </para>
    /// </summary>
    private static void BackfillActorTargets(FflogsReferenceSequence parse, FidelityLogData log)
    {
        if (parse.Actions.Count == 0 || log.Casts.Count == 0)
            return;

        var byKey = new Dictionary<(uint ActionId, long AtMs), long>(log.Casts.Count);
        for (var index = 0; index < log.Casts.Count; index++)
        {
            var cast = log.Casts[index];
            if (cast.TargetId > 0)
                byKey[(cast.ActionId, cast.AtMs)] = cast.TargetId;
        }

        if (byKey.Count == 0)
            return;

        for (var index = 0; index < parse.Actions.Count; index++)
        {
            var action = parse.Actions[index];
            if (action.ActorTarget != 0 || action.Id is <= 0 or > uint.MaxValue)
                continue;
            if (byKey.TryGetValue(((uint)action.Id, action.T), out var actorTarget))
                parse.Actions[index] = action with { ActorTarget = actorTarget };
        }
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
        BackfillActorTargets(parse, log);
        var phase = log.DotTicks.Count == 0 ? 0 : (3_000 - (log.DotTicks[0].AtMs % 3_000)) % 3_000;
        var gcd = MedianGcd(logCasts);
        // **两条推导互斥，不是取并集**：
        //   * 日志里有因果证据（packet / extraAbility 双路 join 成功）⇒ 只发有证据的那几发，
        //     不 OR 回看窗口、不补最近前驱、不回落到概率采样；证据为空也表示"日志证明零次发放"；
        //   * 没有因果证据（v0/v1 语料）⇒ 退回 cast-only 推断，并在报告里标成推断等级。
        // 取并集等于"哪个更容易给就给"：实测能白送 650 次假 grant、同时漏掉 50 次真的。
        var logHasCausalGrants = log.ProcGrants.Any(static grant => grant.IsCausal);
        var hawksPerAction = logHasCausalGrants
            ? ProcScriptDeriver.DeriveHawksEyePerAction(parse.Actions, log.ProcGrants)
            : null;
        var procScript = logHasCausalGrants
            ? ProcScriptDeriver.DeriveFromGrants(parse.Actions, log.ProcGrants).Script
            : ProcScriptDeriver.Derive(parse.Actions, acceptedPrefix: null);

        // **第二个落点由数据决定，2026-11-01 起默认开**：m2s 是两个 boss 交替，22.8 % 的诗人施法落在另一个
        // boss 上（20 份 parse 共 7591 发里 1731 发）。单目标世界把它们全算到主 boss 头上，
        // 于是"这个 DoT 挂在谁身上"表达不出来，`dot.offTarget` 只能在旁边挂窗口。
        //
        // 但**做对它之后读数更差**（2026-10-31 实测，`SECOND_TARGET=1` 与不设逐位相同）：
        //   * 只把主目标窗口计入门：298/426 = **70.0 %**（单目标重放是 316/426 = 74.2 %）；
        //   * 两个 boss 的窗口都计入门：480/805 = **59.6 %**，其中主目标 298/426、第二个 boss
        //     182/379 = 48 %。
        // 主目标自己也掉了 4.2 个点。**但这不等于"双目标更差"**——2026-11-01 量清了：
        // 单落点那一臂把**每一发 DoT 都砸在主目标身上**（20 份 m2s 共 815 发、第二落点 0 发），
        // 而日志把其中 371 发算在另一个 boss 上；双落点那臂按日志分派（主 444 / 第二 345）。
        // 两臂的 DoT 总时长几乎一样（21.16 M → 20.98 M ms，−0.86 %）⇒ 不是"窗口变短"、
        // 更不是"资源被分摊"（脚本重放从不重选 GCD，两臂 cast 逐位相同）。
        // 两个数**不是好/差，是两套口径**：`=0` 会白送主目标一批本属于另一个 boss 的施加。
        // 所以**别用 74.2 > 70.0 论证"双落点更差"**；要不要为 DoT 认目标身份是口径决定。
        //
        // 2026-11-01 起这一层**默认开**（`SECOND_TARGET=0` 才是关）：默认关的后果是把第二个 boss
        // 的 DoT 施加全砸在主 boss 身上，那与「不能把 add 合并为 boss」是同一个违反，只是方向相反
        // （§48 / §49 / §54）。小怪落点早就是默认开的，第二个 boss 没有理由例外。
        //
        // 代价（实测，20 份 m2s）：主目标口径 `dot-windows-main-target` 从 318/426 = **74.65 %**
        // 掉到 300/426 = **70.42 %**——掉的这 4.2 个点正是先前"借"来的那批施加；世界侧主目标
        // `worldTicks` 4 982 → 4 651。`dot-all-targets` 同时从 320/490 涨到 **484/869 = 55.70 %**
        // 且 `offTargetWindows` 归 0（残差清零）。两个数**不是好/差，是两套口径**，所以
        // `config/fidelity-thresholds.json` 的 m2s `dot` 按契约的机械规则重定到 0.684
        // （`floor(0.7042 − 2 pp, 0.1 %)`），而不是把开关退回去——退回等于为了守住一个数字
        // 保留一处已知的判据违反（§52 / §58 的教训）。
        var secondTarget = SecondTargetEnabled(Environment.GetEnvironmentVariable("SECOND_TARGET"))
                           && DirectWorldReplay.NeedsSecondTarget(parse);
        // 小怪落点：默认**开**（它是 §5.2 第 6 条「不能把 add 合并为 boss」的直接修复），
        // 但只在这份日志真有 add 目标 DoT 施法时才铺那个实体——没有 add 的日志一发都不会命中。
        // `ADD_TARGET=0` 可以关掉它做 A/B。
        var addTarget = Environment.GetEnvironmentVariable("ADD_TARGET") is not "0"
                        && DirectWorldReplay.NeedsAddTarget(parse);
        // 小怪的 actor 表必须**在重放之前**算出来：重放要用它把每条 DoT 施法路由到对应的世界落点。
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

        // R1.4 严格口径：按 (动作, 目标) 一对一、双向报遗漏。与上面的棘轮并行存在——
        // 棘轮管"有没有退步"，严格口径管"世界到底复现了日志没有"，两者分母不同，谁也不能替代谁。
        var strictLog = new List<FidelityStrictMatcher.StrictLogEvent>(parse.Actions.Count);
        var strictLogEvidence = new List<FidelityCastEvidence?>(parse.Actions.Count);
        var strictWorld = new List<FidelityStrictMatcher.StrictWorldEvent>(canonical.Attempts.Count);
        var strictWorldEvidence = new List<FidelityWorldEvidence?>(canonical.Attempts.Count);
        var strictExcluded = new List<FidelityStrictMatcher.StrictExclusion>();
        var strictCast = MeasureStrictCasts(
            parse, log.Casts, canonical, secondTarget, addTarget, addActorIds, strictLog, strictLogEvidence,
            strictWorld, strictWorldEvidence, strictExcluded);
        // §4.1 的行级对账表：同一份配对摊成逐条事件，不重算任何判据。
        // `attempts` 传的是**全部**投递（含被拒的）：没有它，未匹配只能写"100 ms 内没有世界执行"，
        // 而"世界压根没投递"与"世界投了被拒"在计数上完全一样、修法相反。
        var ledger = FidelityCastLedger.Build(
            parse.ReportId, parse.FightId, parse.BardActorId,
            strictLog, strictLogEvidence, strictWorld, strictWorldEvidence, strictCast,
            WorldAttempts(canonical));

        // 第二个落点没开时这两个读数都必须是 0：世界侧没有任何跳落在第二格上，
        // 换算表也就不该存在（否则日志侧第二 boss 的窗口会被当成"可比的"，世界永远交不出来）。
        var secondBossActorId = secondBossActorIdEarly;
        var addActorId = addActorIds.Length > 0 ? addActorIds[0] : 0L;
        var worldTicks = WorldDotTicks(canonical, parse.BossActorId, secondBossActorId, addActorId, addActorIds);
        // DoT 侧的两条负/正控制：拿 canonical 臂**自己的窗口与跳**，只把世界侧的跳整体平移，
        // 再走同一条 `MeasureDotWindows`。+400 ms 超出 ±100 ms 容差，必须把率压到阈值以下；
        // +50 ms 在容差内，必须保持通过。identity（同一份数据对同一份数据）钉的是确定性/口径，
        // 这两条钉的是"DoT 侧真的会因为时间错位而红/不红"。
        //
        // **两侧都必须留在世界自己的编号里**（`bossActorId: 0` 表示不换算）：这两条臂是把世界
        // 与自己比，一边换成日志 actor id 就会一个窗口都配不上（实测 `dotShift400 windows=0`、
        // `dotShift50=0.0%`），而那条读数的形状看起来像"DoT 控制坏了"。
        var worldWindows = WorldDotWindows(canonical, parse.DurationMs);
        var controlTicks = WorldDotTicks(canonical, bossActorId: 0);
        var dotShift400 = FidelityMeasurement.MeasureDotWindows(
            worldWindows, controlTicks, ShiftTicks(controlTicks, 400), (long)TrainingWorld.MainTargetObjectId);
        var dotShift50 = FidelityMeasurement.MeasureDotWindows(
            worldWindows, controlTicks, ShiftTicks(controlTicks, 50), (long)TrainingWorld.MainTargetObjectId);
        var untargetable = UntargetableWindows(schedule);

        // `dot`：**主目标口径**，指标名就是 `dot-windows-main-target`，它的分母只能数主目标
        // （`secondBossActorId` 在 `SECOND_TARGET=1` 时才非 0，那是它自己的口径记录）。把小怪窗口
        // 塞进这个数会改掉一个长期受门的指标的分母而**不改名**——读数会从 90.2 % 掉到 83.5 %，
        // 看起来像"退步"，实际只是换了问题（§52）。
        var dot = FidelityMeasurement.MeasureDotWindows(
            log.DotWindows, log.DotTicks, worldTicks, parse.BossActorId, untargetable,
            new HashSet<long>(log.BossActorIds));
        // `dotAll`：**全目标口径**（§4.4 ③）。把重放能表达的每一个目标都计入门：主目标 + 第二 boss
        // （开时）+ 每份 parse 里最强的那个小怪目标。世界只有一个 add 格，所以剩下的 add 窗口
        // 结构上表达不了，如实留在 `dot.offTarget` 当残差——不合并、也不假装通过。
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
            // 逐发因果的证据质量：这条必须与 `canonical` 一起走，因为 grant 流就是
            // `AlignProcScript` 反复重推导时用的那份输入。
            ProcGrants = log.ProcGrantDiagnostics,
            // 全目标口径（§4.4 ③）：与 `Dot` 用同一份世界跳，只是把能表达的目标都计进门。
            DotAll = dotAll,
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
            // 行级对账表：逐条事件，与上面的 `Strict` 计数同源。
            CastLedger = ledger,
        };
        return new ParseRun(row, identityCast, identityDot, shiftCast, dotShift400, dotShift50, skipped,
            // 全局跳召回必须与 `dot.logTicks` **同口径**：分母只数主目标上的日志跳（离目标的窗口在
            // `dot.coverage` 里被排除），所以分子也只能在主目标上配。传全部日志跳会把 add / 另一个 boss
            // 上的跳也算成"世界复现了"，m2s 会因此报出 5522/4720 = 117 %。
            FidelityMeasurement.MatchDotTicksGlobal(
                BossTargetTicks(log.DotTicks, parse.BossActorId), worldTicks),
            log.DotWindows.Count, worldApplies, rejectedDotCasts);
    }

    /// <summary>
    /// 只留某个目标上的 DoT 跳。全局召回的分母是"主目标日志跳"，分子就必须同口径；
    /// 世界侧本来就只有主目标一个，所以只筛日志这一侧。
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
    /// R1.4 严格 cast 对账：日志侧与 canonical 臂各取一份带目标的事件表，按 (动作, 车道, 目标) 一对一配对。
    /// 只收 `mapped` 的 gcd/ogcd——`item` / `unknown` 不是世界能执行的东西，进分母等于用不可比的动作扣分；
    /// 它们**显式**记进 `excluded` 并写明原因，而不是从视野里消失。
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
        // 原始事件按 (时刻, 动作) 建成队列：参考序列的一行只能认领**同一动作、同一时刻**的那条原始 cast。
        // 不认领"最近的一条"，否则两条同毫秒施法会互相领走对方的包号，而读数看起来完全正常。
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

            // 日志没记目标的施法（`target: none`）**不能排除**——2026-11-01 量出来的不对称：
            // 排除表只削减日志侧分母，而世界侧对同一发照样提交、照样留在 `worldTotal` 里，
            // 于是 precision 被"日志侧已经赦免过的那些事件"扣分。实测 lindwurm 20 份 parse 共
            // 361 条 `target: none`（全是 118/25785/7405/7408 这几个自身 buff 与少量 7409），
            // 它们在世界侧 346 条能配上 ⇒ 只砍日志分母这一件事就让 precision 从 96.52 % 掉到 90.65 %，
            // 而 recall 一分不涨（95.75 % vs 95.76 %）。
            //
            // 正确做法是**用世界同一条规则补目标**：`DirectWorldReplay` 对敌对动作落
            // 主目标/第二落点/小怪格、对非敌对动作落队友，与日志里记没记目标无关（见 `:56-58`）。
            // 这里照抄那条规则 ⇒ 两侧目标口径一致。风险是"敌对动作的 `target: none` 其实是打在
            // boss2/add 上"，此时它会落主目标、配不上、留在残差里——**保守方向**，不会白涨分。
            var hostile = HostileAction((uint)action.Id);
            // **目标必须用世界同一条规则算**，不能在这里另写一份。`HostileTargetFor` 是重放真正用的
            // 那一个（`DirectWorldReplay.cs` 里 `ResolvedActionTarget.ForObjectId(HostileTargetFor(...))`），
            // 它按参考序列这一行的 `Target`/`ActorTarget` 决定落主目标、第二 boss 还是某一格小怪。
            // 这里以前自己拼 `secondBoss`/`add` 两条特例，只对 `7406/7407/3560` 开小怪口子；而
            // 2026-11-02 起小怪落点对**所有** `party` 上的动作生效（`actorTarget` 回填之后），
            // 于是日志侧说"打主目标 7"、世界侧说"打小怪格 9"——同一发在严格口径里同时算漏打和
            // 多发。实测这一处不一致就是 m2s `casts` 卡在 0.911 的全部原因（`unmatchedLog=666`
            // 里绝大多数是 `[339900,392900)` 那段打在小怪身上的 GCD）。
            log.Add(new FidelityStrictMatcher.StrictLogEvent(
                (uint)action.Id,
                action.Kind == "gcd",
                hostile
                    ? (long)DirectWorldReplay.HostileTargetFor(action, secondTarget, addTarget, addActors)
                    : (long)TrainingWorld.PartyMemberObjectId,
                action.T));
            // 原始身份只在**能唯一认领**时给：同 (动作, 时刻) 有多条原始 cast 时按文件顺序先进先出，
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
            // 世界的 `SubmittedAtMs` 是**生效**时刻；对账比的是 **cast 边**，也就是请求推出去的那一刻
            //（`SubmittedAtMs - QueuedMs`）。计划 §4.2 ③ 要求"cast 边确认合法并冻结快照，延迟落地效果
            // 用因果队列"——世界的队列就是那个因果队列，排队等待是落地延迟，不是这一发打晚了。
            // 拿生效时刻去比窗口，会把每一次"冷却差 130 ms、排队放出来"都记成漏打一发外加多发一发。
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
    /// 把重放的**全部**投递（含被拒的）摊成对账表能读的形状。
    ///
    /// <para>
    /// 被拒的那一群是这张表真正的增量：`canonical.Attempts` 里每一条都自带 `Reason`
    /// （"当前不就绪" / 资源不足 / 复唱中 …），而 cast 计数只把它们抹成"少了一发"。
    /// 只传 <c>Accepted</c> 的话，对账表与旧的 `reasons` 汇总没有区别。
    /// </para>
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
            //
            // `GrantObserved` 档重推时仍走 grant-only：对齐只改"哪些 GCD 被接受"，不改"证据从哪来"。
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

    // 世界这一侧参与 cast 配对的时刻 = **cast 边**（这一发在世界的哪一毫秒被按下去），不是
    // 它真正落地的时刻。两条理由：
    //   * 日志侧给的是 cast 边。配对比的是"同一发有没有被复现"，那就得两边比同一只边；
    //     拿生效时刻比，等于要求世界的排队延迟也逐毫秒复现，而那不是这指标在问的事。
    //   * 真机的 500 ms 队列让生效时刻本来就该晚于 cast 边（`CombatScheduler.ActionQueueWindowMs`）。
    //     以前这里传 `SubmittedAtMs`，于是为了让排队成功的那 32–41 % 还能配上，配对容差不得不放到
    //     100 ms——一个容差同时替两种口径兜底，正是"同一个窗口两个答案"。
    // 现在两侧都落在 cast 边上（`SubmittedAtMs − QueuedMs`），误差是 0，容差才能收到 1 ms。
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
    /// 第二个敌对落点是否启用。**默认开**，只有环境变量显式写成 <c>0</c> 才关。
    ///
    /// <para>
    /// 2026-11-01 之前这里是"默认关、`SECOND_TARGET=1` 才开"，理由是"两个口径哪个算真还没裁定"。
    /// 那个理由站不住：默认关会把日志算在另一个 boss 上的 DoT 施加全砸到主 boss 头上，那与
    /// 「不能把 add 合并为 boss」是同一个违反，只是方向相反（§48 / §49 / §54）。小怪落点早就是
    /// 默认开的，第二个 boss 没有理由例外。
    /// </para>
    /// <para>
    /// 代价是可测的（20 份 m2s）：主目标口径 74.65 % → 70.42 %，掉的那 4.2 个点正是先前"借"来的
    /// 那批施加（世界侧主目标 `worldTicks` 4 982 → 4 651）；`dot-all-targets` 的残差 383 → 0，率也从
    /// 65.31 % 变到 55.70 %。两个数**不是好/差，是两套口径**，所以 `config/fidelity-thresholds.json`
    /// 的 m2s `dot` 按契约的机械规则重定到 0.684，而不是把开关退回去——退回等于为了守住一个数字
    /// 保留一处已知的判据违反。
    /// </para>
    /// </summary>
    /// <param name="configured">环境变量原值（<c>null</c> / 空串表示没设）。</param>
    internal static bool SecondTargetEnabled(string? configured) =>
        !string.Equals(configured, "0", StringComparison.Ordinal);

    /// <summary>
    /// 这次重放里第二个落点对应日志侧的哪个 actor；<c>0</c> 表示没有第二落点。
    ///
    /// <para>
    /// 判据是**日志自己把 DoT 挂在哪**，不是"`actors.json` 里第二个 `subType=Boss`"。第一版用的是后者，
    /// 在 20 份 m2s 里错了 18 份：那些 parse 的 `subType=Boss` 有 3–18 条（换阶段、召唤物、场景对象都
    /// 带着 Boss 标签），而 `bossActorIds` 按 id 排好序，于是"第一个不等于主 boss 的 id"多数时候是
    /// 个只出现 2–4 次 DoT 的杂兵，真正的第二个副本（主 boss 之外 DoT 第二多的那个，20 份里都有
    /// 16–24 次施加）被漏掉。读数表现是 `otherBossWindows` 仍挂 200 个、率从 74.2 % 掉到 63.1 %——
    /// 看起来像"双目标更差"，实际是**认错了第二个 boss**。
    /// </para>
    /// <para>
    /// 取"DoT 窗口数最多的非主 boss 目标"是数据自证的：日志里每个窗口的 `TargetId` 就是施加时刻的
    /// 真实目标，不需要再猜。只有一个 boss 的日志（lindwurm / m1s）里没有任何非主 boss 窗口，恒返回 0，
    /// 于是那两个副本的读数逐位不变。
    /// </para>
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

    /// <param name="bossActorId">主 boss 在日志侧的 actor id；**传 0 表示不换算**（identity 那条自比自的路径）。</param>
    /// <param name="secondBossActorId">
    /// 第二个 boss 在日志侧的 actor id；0 表示这次重放没有第二个落点。
    ///
    /// <para>
    /// **每个跳必须按它自己的目标换算，不能一律记成主 boss。** 2026-10-31 第一次跑双落点时这里
    /// 仍只传一个 `bossActorId`，于是第二个落点的跳全被贴成主 boss 的 id，主目标那些窗口凭空
    /// 多出 1400 多个世界跳 ⇒ `coverageExcess` 146/148 个窗口、DoT 覆盖率从 74.2 % 塌到 24.9 %。
    /// 读数看起来像"双目标把 DoT 弄坏了"，实际是**串目标**——正是 §5.2 第 6 条明令禁止的那件事。
    /// </para>
    /// </param>
    /// <summary>
    /// 小怪落点的跳在日志侧记成哪个 target id。
    ///
    /// <para>
    /// 用一个**不可能与任何真实 actor id 相撞的负值**：add 目标的窗口本来就不进计入门
    /// （`dot.offTarget` 那半边），这些跳只需要"不和主 boss 的窗口混在一起"。给它们一个独立的
    /// 负 id，`MeasureDotWindows` 会把它们归进 off-target，主目标的窗口因此**一条都不会被污染**。
    /// 真实 actor id 恒为正，所以这里不会撞车。
    /// </para>
    /// </summary>
    private const long AddTargetActorId = -2;

    /// <summary>
    /// 小怪落点对应日志侧的哪个 actor；<c>0</c> 表示这次重放没有小怪落点。
    ///
    /// <para>
    /// 与 <see cref="SecondBossActorId"/> 同一套"数据自证"判据：取**DoT 窗口数最多的非主目标、非第二 boss
    /// 目标**。不同之处是它**不要求**那个目标是 Boss——小怪落点本来就是给 `subType=NPC` 的小怪用的。
    /// </para>
    /// <para>
    /// **为什么必须逐 parse 只选一个，而不是把所有小怪窗口一律算进门。** 世界只有一个
    /// `AddTargetObjectId = 9`。实测 60 份 parse 里 27 份的小怪窗口横跨 2–3 个不同 actor
    /// （分布 `distinct=0:20 / 1:13 / 2:24 / 3:3`），且"每个 parse 里窗口最多的那个 actor"只覆盖
    /// 全部小怪窗口的 **83.4 %**（446 / 535）。把剩下 16.6 % 也塞进门，就意味着**把它们都映射到
    /// 同一个世界实体**——那正是 §5.2 第 6 条禁止的"把 add 合并成 boss"，只是这次合并到了
    /// "一个 add"身上，而且在读数上看起来更好看。
    /// </para>
    /// <para>
    /// 所以口径是：**一个 parse 里最强的那个小怪目标计入门，其余如实留在 `dot.offTarget` 当残差**。
    /// 门外那部分是单目标重放结构上表达不了的（只有一个 add 格），把它算作通过才是撒谎。
    /// </para>
    /// </summary>
    private static long AddActorId(FflogsReferenceSequence parse, FidelityLogData log, long secondBossActorId)
    {
        if (!DirectWorldReplay.NeedsAddTarget(parse))
            return 0;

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
    /// 这份 parse 里**真的被打过 DoT 的小怪 actor**，按窗口数从多到少，最多
    /// <see cref="TrainingWorld.AddTargetObjectIds"/>.Length 个。
    ///
    /// <para>
    /// 与 <see cref="SecondBossActorId"/> 同一套"数据自证"判据：不看副本名、不看 `subType`，只看
    /// **日志里哪个 actor 身上真挂着 DoT**。不同之处是它允许 Boss 之外的 actor（小怪本来就是
    /// `subType=NPC`），并且返回**一串**而不是一个。
    /// </para>
    /// <para>
    /// **为什么是一串。** 60 份 parse 的小怪 DoT 窗口按 actor 集中度：最强的 1 个覆盖 **83.6 %**、
    /// 前 2 个 **96.7 %**、前 3 个 **100 %**。只给一格时剩下 16.4 % 要么丢掉（判据欠账），要么塞进
    /// 同一格（add 之间互相合并，§5.2 第 6 条禁止）。三格把结构与日志对齐，剩下 0 % 才进残差。
    /// </para>
    /// <para>
    /// 排序的次要键用 actor id（小者优先），让同一份日志的落点分配**可复现**——否则
    /// `Dictionary` 的枚举顺序会让同一个窗口在两跑之间落进不同的世界实体。
    /// </para>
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
    /// 世界的 DoT 跳，目标字段**换成日志侧的 actor id**。
    ///
    /// <para>
    /// 世界用的是自己的 ObjectId（主目标 7 / 第二 boss 8 / 小怪格 9–11），日志用的是 FFLogs 的
    /// actor id（例如 12）。两套编号不换算就比目标，等于让每个窗口都匹配不到任何世界跳——实测会
    /// 从 84.4 % 直掉到 0.0 %（DoT 那一列），而 `cast` 列完全正常，很容易被读成"DoT 逻辑坏了"。
    /// </para>
    /// </summary>
    /// <param name="run">一次重放的结果。</param>
    /// <param name="bossActorId">主 boss 在日志侧的 actor id；**传 0 表示不换算**（identity 那条自比自的路径）。</param>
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
                // 有 add 格但这份 parse 没给出 actor 表（或表比格子短）：落一个**不可能撞车**的负 id，
                // 让这些跳必然落进 off-target 残差，而不是被主目标的窗口吸走。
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

    // 世界的 DoT 窗口：与日志侧同一条规则（每次施加/刷新开窗，下一次同状态、同目标事件或战斗结束关窗）。
    // 目标字段留**世界自己的 ObjectId**：这个函数只服务 identity 与两条平移控制臂，那几条是
    // 世界自比自；日志侧的窗口由 `FidelityLogEvents.BuildDotWindows` 自己按 actor id 建。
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
                // **必须同时比目标。** 只比状态会让"目标 B 上的刷新"提前关掉"目标 A 上的窗口"：
                // 双目标副本里两个 boss 各挂一套 DoT，按状态找下一个事件会在几秒内把另一边的
                // 窗口全截断，而读数只会显示"世界跳数偏少"，看不出是被谁关掉的。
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

    /// <summary>整场聚合的逐发因果证据质量（逐 parse 的读数在 <see cref="FidelityParseMeasurement.ProcGrants"/>）。</summary>
    public FidelityProcGrantDiagnostics ProcGrants { get; init; }

    /// <summary>
    /// 全目标口径的 DoT 对账（§4.4 ③），整场聚合。逐 parse 的在 <see cref="FidelityParseMeasurement.DotAll"/>。
    ///
    /// <para>
    /// 与主构造参数里的 <see cref="Dot"/> 并存，**不是替换**：`Dot` 喂 `dot-windows-main-target`，
    /// 它的分母只能数主目标。这一项把重放能表达的每个目标都计入门（主目标 + 第二 boss + 每份 parse
    /// 里最强的那个小怪），剩下表达不了的仍留在 `OffTargetWindows` 里当残差。
    /// </para>
    /// </summary>
    public FidelityMeasurement.DotMatch DotAll { get; init; }

    /// <summary>
    /// §4.1 的行级 cast 对账表（整场）。与 <see cref="Strict"/> 是同一份配对，逐条事件。
    /// 默认不进报告；开启行级输出的那次运行会把它写出来。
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
    /// §4.4 ⑤ 的直伤映射读数。放在 `init` 而不是主构造参数上，是为了不让既有夹具的
    /// 位置参数一个接一个地失配（这条记录有 15 个参数，再加一个就没人读得懂调用点了）。
    /// </summary>
    public FidelityMeasurement.DamageMatch Damage { get; init; }

    /// <summary>
    /// 逐发因果的证据质量：packet 两路一致 / 单路 / 歧义 / 完全对不上，各记了多少条。
    /// 计划 §5.2 第 1 条要求"packet 缺失或原因歧义**显式**记 unmatched/ambiguous"——
    /// 这条读数就是那个"显式"。少了它，`3861` 的发数高低说不出"是证据不够还是世界没挂"。
    /// </summary>
    public FidelityProcGrantDiagnostics ProcGrants { get; init; }

    /// <summary>
    /// 全目标口径的 DoT 对账（§4.4 ③）：主目标 + 第二 boss（开时）+ 每份 parse 里最强的那个小怪目标。
    ///
    /// <para>
    /// 与 <see cref="Dot"/> 并存，**不是替换**。`Dot` 是 `dot-windows-main-target` 的分母，
    /// 小数点后面每一位都已经写进历史读数；把 add 窗口悄悄塞进去等于改了一个长期受门的指标的分母
    /// 而不改名，读起来会像"退步"。
    /// </para>
    /// </summary>
    public FidelityMeasurement.DotMatch DotAll { get; init; }

    /// <summary>
    /// §4.1 的行级 cast 对账表（这条 parse 的全部行）。与 <see cref="Strict"/> 是同一份配对：
    /// 计数在 <see cref="Strict"/> 上，逐条事件在这里。默认不序列化（报告形状不变）。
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

