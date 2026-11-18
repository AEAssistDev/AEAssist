using System.Diagnostics;
using System.Globalization;
using System.Text;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 三槽穷举：在 apex/blast 决策点上把**连续三格 GCD** 的全部合法组合各重放一遍，
/// 读 <c>[0, prefixMs)</c> 的前缀威力，回答「这一对 GCD 是不是已经放在最赚的位置」。
///
/// <para>
/// 与 `analyze deviation` 的区别是后悔值口径：那边只换**一格**，量的是单步贪心；
/// 这里换的是**一串**，后两格退回默认策略，量的是「这一步之后的两拍怎么排」。
/// 单点替代做不出排序反转（模型序第一的爆破箭实得 0、第三名填充实得 +110），
/// 因为反转的收益落在第二、三拍上，只在多格一起换的时候才进读数。
/// </para>
/// <para>
/// 候选域**不另建、不缩窄**：每一格的候选就是生产候选管道当时给出的那一个域
/// （<see cref="GreedyCandidates"/> 展开 → 合法性 → 门 → 覆盖率放大），由
/// <see cref="SequencePolicy"/> 在重放中现场捕获。搜索重放只把世界推进到
/// <c>prefixMs + AdvanceSlackMs</c>，但每个点的赢家都用整场重放复核，
/// 且每集基线本身先做一次「截断 == 整场」的逐位对照——这是缩短推进的前提，不是省掉的步骤。
/// </para>
/// </summary>
internal sealed class ApexSpikeExperiment
{
    // 判定用的噪声线：与 `analyze deviation` 共用同一常量，避免两处各写一个百分比。
    private const double NoiseLinePercent = DeviationRules.NoiseLinePercent;

    private readonly ApexSpikeOptions _options;
    private readonly Dictionary<string, SetPlan> _plans = new(StringComparer.Ordinal);
    private readonly List<string> _setOrder = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, GreedyCandidate[]> _winners = new(StringComparer.Ordinal);
    private int _replays;
    private int _identityChecks;
    private int _identityExact;
    private int _fullChecks;
    private int _fullExact;
    private int _forceExact;
    private int _forceApproximated;
    private int _forceMissed;
    private int _repeatChecks;
    private int _repeatIdentical;

    /// <summary>构造。</summary>
    public ApexSpikeExperiment(ApexSpikeOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>跑完整套穷举并返回报告。</summary>
    public ApexSpikeReport Run()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.Horizon, 2);
        var watch = Stopwatch.StartNew();

        var baselines = new List<ApexBaselineRow>();
        foreach (var set in DistinctSets())
        {
            var plan = MeasureBaseline(set);
            _plans[set] = plan;
            _setOrder.Add(set);
            baselines.Add(plan.Baseline);
        }

        var points = new List<PointContext>();
        foreach (var set in _setOrder)
            points.AddRange(SelectPoints(_plans[set]));

        var runs = new ApexPointRow?[points.Count];
        var parallelism = Math.Clamp(_options.Threads, 1, Math.Max(1, Environment.ProcessorCount));
        Parallel.For(
            0,
            points.Count,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism },
            index => runs[index] = Search(points[index]));

        var rows = runs.Select(row => row ?? throw new InvalidDataException("a search slot was never filled.")).ToList();
        var repeats = RepeatCheck(points, rows);
        for (var index = 0; index < repeats.Count; index++)
        {
            Interlocked.Increment(ref _repeatChecks);
            if (repeats[index])
                Interlocked.Increment(ref _repeatIdentical);
        }

        watch.Stop();
        return Build(baselines, rows, points, watch.Elapsed.TotalSeconds);
    }

    // 去掉重复集名并保持命令行顺序。
    private IEnumerable<string> DistinctSets()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in _options.Sets)
        {
            if (string.IsNullOrWhiteSpace(set))
                continue;
            if (seen.Add(set))
                yield return set;
        }
    }

    // 基线：默认策略一遍（对照）、录制包装两遍（确定性）、截断推进一遍（等价性）。
    private SetPlan MeasureBaseline(string set)
    {
        var parse = SetReplayContext.LoadParse(set);
        var landscape = SetReplayContext.Resolve(_options.Landscape, set, parse);
        var scale = landscape.Scale;
        var window = DeviationPrefix.Window(_options.PrefixMs);

        var recorder = new RecordingPolicy(new GreedyPolicy());
        var recorded = ScenarioRunner.Run(parse, set, policy: recorder, landscape: scale, windowMs: window);
        var defaultReading = ScenarioRunner.Run(parse, set, landscape: scale, windowMs: window);
        var repeat = ScenarioRunner.Run(
            parse,
            set,
            policy: new RecordingPolicy(new GreedyPolicy()),
            landscape: scale,
            windowMs: window);
        var truncated = ScenarioRunner.Run(
            parse,
            set,
            policy: new RecordingPolicy(new GreedyPolicy()),
            landscape: scale,
            windowMs: window,
            advanceLimitMs: AdvanceLimit(),
            includeReference: false);

        var error = recorded.Error ?? defaultReading.Error ?? repeat.Error ?? truncated.Error;
        if (error is not null)
            throw new InvalidDataException($"baseline replay failed for set '{set}': {error}");

        var prefix = DeviationPrefix.Of(recorded);
        var repeatPrefix = DeviationPrefix.Of(repeat);
        var truncatedPrefix = DeviationPrefix.Of(truncated);
        var deterministic = recorded.DecisionHash == repeat.DecisionHash
            && recorded.PolicyPotency == repeat.PolicyPotency
            && prefix == repeatPrefix;
        if (!deterministic)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline is not deterministic for set '{set}': hash 0x{recorded.DecisionHash:X16} vs 0x{repeat.DecisionHash:X16}, "
                + $"potency {recorded.PolicyPotency:0.###} vs {repeat.PolicyPotency:0.###}, prefix {prefix:0.###} vs {repeatPrefix:0.###}."));
        }

        var wrapperMatches = recorded.DecisionHash == defaultReading.DecisionHash
            && recorded.PolicyPotency == defaultReading.PolicyPotency
            && prefix == DeviationPrefix.Of(defaultReading);
        if (!wrapperMatches)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"the recording wrapper changes behaviour for set '{set}': hash 0x{recorded.DecisionHash:X16} vs 0x{defaultReading.DecisionHash:X16}."));
        }

        // 截断推进必须逐位复现整场的前缀威力：这是把搜索重放缩到 175 秒的唯一依据。
        if (truncatedPrefix != prefix)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"advancing only to {AdvanceLimit()} ms for set '{set}' does not reproduce the prefix: "
                + $"{truncatedPrefix:0.###} vs {prefix:0.###}. The search ruler is not the reported ruler."));
        }

        var gcdFrames = 0;
        var casts = new List<DecisionRecord>();
        var chosen = 0;
        var missed = 0;
        var debug = Environment.GetEnvironmentVariable("APEX_DEBUG") == "1";

        // 折叠成施放级。宿主在 GCD 就绪期间会反复问同一个决定（世界直到真的打出去才进冷却），
        // 所以一次施放对应**一段**连续记录，真正生效的是这一段里的最后一次提交：
        // 段与段之间隔着一个 GCD，用「间隔 ≥ 1 秒」切段。
        for (var index = 0; index < recorder.Records.Count; index++)
        {
            var record = recorder.Records[index];
            if (record.Lane != PlanActionKind.Gcd)
                continue;

            gcdFrames++;
            if (!IsLastOfCast(recorder.Records, index))
                continue;

            casts.Add(record);
            if (debug && casts.Count <= 12)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"debug cast#{casts.Count - 1} frame#{record.LaneIndex} at={record.NowMs} "
                    + $"domain={record.Candidates.Length} sel={(record.HasSelection ? record.Selected.Catalog.ToString() : "none")} "
                    + $"ready={record.GcdReady} remain={record.GcdRemainingMs}"));
            }

            if (!TouchesApexOrBlast(record))
                continue;
            if (IsApexOrBlast(record.HasSelection ? record.Selected.Catalog : null))
                chosen++;
            else
                missed++;
        }

        if (debug)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"debug gcdFrames={gcdFrames} casts={casts.Count} "
                + $"castsInPrefix={casts.Count(record => record.NowMs < _options.PrefixMs)}"));
        }

        var baseline = new ApexBaselineRow
        {
            Set = set,
            Rank = parse.Rank,
            DurationMs = parse.DurationMs,
            PolicyPotency = recorded.PolicyPotency,
            PrefixPotency = prefix,
            ReferencePrefixPotency = recorded.ReferenceWindowPotency ?? double.NaN,
            DecisionHash = FormatHash(recorded.DecisionHash),
            RecordedDecisions = recorder.Records.Count,
            GcdFrames = gcdFrames,
            GcdCasts = casts.Count,
            ChosenPoints = chosen,
            MissedPoints = missed,
            TruncatedMatchesFull = true,
            TruncatedPrefixPotency = truncatedPrefix,
            Deterministic = deterministic,
            WrapperMatchesDefault = wrapperMatches,
        };

        return new SetPlan
        {
            Set = set,
            Parse = parse,
            Scale = scale,
            Landscape = landscape,
            Baseline = baseline,
            BaselinePrefix = prefix,
            Records = recorder.Records,
            Casts = casts,
        };
    }

    // 挑点：先取「基线选了 apex/blast」的全量（受每集上限约束），再等距抽「本可以打但没打」。
    // 点按**施放**编号，不按帧：同一格 GCD 的逐帧记录只在第一帧上算一个点。
    private IEnumerable<PointContext> SelectPoints(SetPlan plan)
    {
        var horizon = _options.Horizon;
        var chosen = new List<PointContext>();
        var missed = new List<PointContext>();
        for (var cast = 0; cast + horizon <= plan.Casts.Count; cast++)
        {
            var record = plan.Casts[cast];
            if (_options.PrefixMs > 0 && record.NowMs >= _options.PrefixMs)
                continue;
            if (record.Candidates.Length < 2)
                continue;
            if (!TouchesApexOrBlast(record))
                continue;

            var isChosen = record.HasSelection && IsApexOrBlast(record.Selected.Catalog);
            (isChosen ? chosen : missed).Add(
                new PointContext(plan, cast, record, isChosen ? PointKind.Chosen : PointKind.Missed));
        }

        foreach (var point in Take(chosen, _options.MaxChosenPointsPerSet))
            yield return point;
        foreach (var point in Sample(missed, _options.MaxMissedPointsPerSet))
            yield return point;
    }

    // 前 N 个；N < 0 表示不限，N == 0 表示一个都不要。
    private static IEnumerable<PointContext> Take(List<PointContext> points, int max)
    {
        if (max < 0)
            return points;
        return max == 0 ? [] : points.Take(max);
    }

    // 等距抽样：避免只测开场，也避免同一个爆发窗被抽满。N == 0 表示不测这一类。
    private static List<PointContext> Sample(List<PointContext> points, int max)
    {
        if (max < 0 || points.Count <= max)
            return points;

        var sampled = new List<PointContext>(max);
        var seen = new HashSet<int>();
        for (var index = 0; index < max; index++)
        {
            var at = (int)((long)index * points.Count / max);
            if (seen.Add(at))
                sampled.Add(points[at]);
        }

        for (var cursor = 0; sampled.Count < max && cursor < points.Count; cursor++)
        {
            if (seen.Add(cursor))
                sampled.Add(points[cursor]);
        }

        return sampled;
    }

    // 一个点的整棵三槽树：第 0/1 层重放用来拿下一层的域，第 2 层重放读前缀。
    private ApexPointRow Search(PointContext context)
    {
        var watch = Stopwatch.StartNew();
        var plan = context.Plan;
        var record = context.Record;
        var cast = context.Cast;
        var firstAtMs = record.NowMs;
        var horizon = _options.Horizon;
        var leaves = new List<Leaf>();
        var deadEnds = 0;
        var failures = 0;
        var compressed = 0;
        var sequence = new GreedyCandidate[horizon];

        void Walk(int depth, GreedyCandidate[] domain)
        {
            for (var index = 0; index < domain.Length; index++)
            {
                sequence[depth] = domain[index];
                if (depth + 1 == horizon)
                {
                    var leafProbe = Replay(plan, firstAtMs, sequence, captureSlot: -1);
                    if (leafProbe.Error is not null)
                    {
                        failures++;
                        continue;
                    }

                    // 三格必须真的是三次施放：中间有一格没交出去（同一步里重来）时，这条序列不是三槽序列。
                    if (!IsGcdSpaced(leafProbe.SlotAtMs))
                    {
                        compressed++;
                        continue;
                    }

                    CountForced(leafProbe);
                    leaves.Add(new Leaf(
                        [.. sequence],
                        leafProbe.SlotAtMs,
                        leafProbe.Prefix,
                        leafProbe.PolicyPotency));
                    continue;
                }

                // 捕获「下一槽」在这一条分支上的候选域：槽位序号从被强制的第一格算起。
                var nextDomain = Replay(plan, firstAtMs, sequence[..(depth + 1)], captureSlot: depth + 1);
                if (nextDomain.Error is not null || nextDomain.CapturedDomain is null)
                {
                    deadEnds++;
                    continue;
                }

                Walk(depth + 1, nextDomain.CapturedDomain);
            }
        }

        Walk(0, record.Candidates);
        if (leaves.Count == 0)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"no legal {horizon}-slot sequence at {plan.Set} cast#{cast} ({firstAtMs} ms): "
                + $"domain {record.Candidates.Length}, failures {failures}, compressed {compressed}, dead ends {deadEnds}."));
        }

        // 排序：前缀威力降序，同分按发现顺序（DFS 顺序是确定的，所以名次也是确定的）。
        var order = Enumerable.Range(0, leaves.Count)
            .OrderByDescending(index => leaves[index].PrefixPotency)
            .ThenBy(index => index)
            .ToList();
        var best = leaves[order[0]];

        // 基线三连：这三格在基线轨迹上的选择。强制它们必须逐位复现基线前缀——整条测量链的自证。
        var baselineSequence = BaselineSequence(plan, cast, horizon);
        var identityIndex = -1;
        if (baselineSequence is not null)
        {
            for (var index = 0; index < leaves.Count; index++)
            {
                if (!SameIdentity(leaves[index].Sequence, baselineSequence))
                    continue;
                identityIndex = index;
                break;
            }
        }

        Interlocked.Increment(ref _identityChecks);
        var identityExact = identityIndex >= 0 && leaves[identityIndex].PrefixPotency == plan.BaselinePrefix;
        if (identityExact)
            Interlocked.Increment(ref _identityExact);
        else
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"forcing the baseline sequence at {plan.Set} cast#{cast} did not reproduce the baseline prefix: "
                + $"{(identityIndex >= 0 ? leaves[identityIndex].PrefixPotency : double.NaN):0.###} vs {plan.BaselinePrefix:0.###}."));
        }

        var baselineRank = identityIndex < 0 ? 0 : order.IndexOf(identityIndex) + 1;
        var fullVerified = false;
        var fullPrefix = double.NaN;
        var fullPotency = double.NaN;
        if (_options.VerifyFullLength)
        {
            var full = Replay(plan, firstAtMs, best.Sequence, captureSlot: -1, advanceLimitMs: null, includeReference: true);
            Interlocked.Increment(ref _fullChecks);
            if (full.Error is not null)
                throw new InvalidDataException($"full-length replay of the winner failed at {plan.Set} cast#{cast}: {full.Error}");
            fullVerified = full.Prefix == best.PrefixPotency;
            fullPrefix = full.Prefix;
            fullPotency = full.PolicyPotency;
            if (fullVerified)
                Interlocked.Increment(ref _fullExact);
            else
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"the winner at {plan.Set} cast#{cast} reads {best.PrefixPotency:0.###} on the truncated ruler "
                    + $"and {full.Prefix:0.###} on the full-length ruler; the two rulers must agree."));
            }
        }

        var delta = best.PrefixPotency - plan.BaselinePrefix;
        var note = BuildNote(best, _options.PrefixMs);
        watch.Stop();
        _winners[PointKey(plan.Set, cast)] = best.Sequence;

        return new ApexPointRow
        {
            Set = plan.Set,
            Rank = plan.Parse.Rank,
            Kind = context.Kind == PointKind.Chosen ? "chosen" : "missed",
            LaneIndex = cast,
            FrameIndex = record.LaneIndex,
            AtMs = record.NowMs,
            InBurstWindow = record.InBurstWindow,
            DomainCount = record.Candidates.Length,
            Selected = record.HasSelection ? StepRow(plan, cast, record.NowMs, record.Selected) : null,
            CurrentPrefixPotency = plan.BaselinePrefix,
            BestPrefixPotency = best.PrefixPotency,
            Delta = delta,
            DeltaPercent = plan.BaselinePrefix <= 0 ? double.NaN : delta / plan.BaselinePrefix * 100d,
            BaselineRank = baselineRank,
            LeafCount = leaves.Count,
            DeadEnds = deadEnds,
            CompressedLeaves = compressed,
            Failures = failures,
            IdentityExact = identityExact,
            FullVerified = fullVerified,
            FullPrefixPotency = fullPrefix,
            FullPolicyPotency = fullPotency,
            ElapsedSeconds = watch.Elapsed.TotalSeconds,
            BestSequence = best.Sequence
                .Select((candidate, offset) => StepRow(plan, cast + offset, best.SlotAtMs[offset], candidate))
                .ToList(),
            Alternatives = order
                .Take(5)
                .Select(index => new ApexLeafRow
                {
                    PrefixPotency = leaves[index].PrefixPotency,
                    Delta = leaves[index].PrefixPotency - plan.BaselinePrefix,
                    Sequence = leaves[index].Sequence
                        .Select((candidate, offset) => StepRow(plan, cast + offset, leaves[index].SlotAtMs[offset], candidate))
                        .ToList(),
                })
                .ToList(),
            Note = note,
        };
    }

    // 三格时刻必须严格递增且相隔不少于一秒：短于一秒说明中间那一格没真的交出去，同一步里重来了。
    private static bool IsGcdSpaced(long[] slotAtMs)
    {
        for (var index = 1; index < slotAtMs.Length; index++)
        {
            if (slotAtMs[index] - slotAtMs[index - 1] < 1_000)
                return false;
        }

        return slotAtMs.Length == 0 || slotAtMs[0] > 0;
    }

    // 一次重放：从 firstAtMs 起钉住连续若干次施放，可选在某个槽位上捕获候选域。
    private Probe Replay(
        SetPlan plan,
        long firstAtMs,
        GreedyCandidate[] targets,
        int captureSlot,
        long? advanceLimitMs = null,
        bool includeReference = false)
    {
        var replays = Interlocked.Increment(ref _replays);
        if (replays > _options.MaxReplays)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"replay budget exhausted ({_options.MaxReplays}); narrow --max-points/--max-missed or raise --max-replays."));
        }

        var policy = new SequencePolicy(new GreedyPolicy(), PlanActionKind.Gcd, firstAtMs, targets, captureSlot);
        try
        {
            var reading = ScenarioRunner.Run(
                plan.Parse,
                plan.Set,
                policy: policy,
                landscape: plan.Scale,
                windowMs: DeviationPrefix.Window(_options.PrefixMs),
                advanceLimitMs: advanceLimitMs ?? AdvanceLimit(),
                includeReference: includeReference);
            if (reading.Error is not null)
                return Probe.Failed(reading.Error);

            return new Probe(
                DeviationPrefix.Of(reading),
                reading.PolicyPotency,
                reading.DecisionHash,
                policy.CapturedDomain,
                policy.SlotAtMs.ToArray(),
                policy.SlotApplied.ToArray(),
                policy.SlotApproximated.ToArray(),
                policy.SlotMissed.ToArray(),
                null);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return Probe.Failed(exception.Message);
        }
    }

    // 赢家重复重放：同参数两遍必须逐位相同。抽每集第一个点。
    private List<bool> RepeatCheck(List<PointContext> points, List<ApexPointRow> rows)
    {
        var results = new List<bool>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < points.Count; index++)
        {
            if (!seen.Add(points[index].Plan.Set))
                continue;
            var row = rows[index];
            if (!_winners.TryGetValue(PointKey(points[index].Plan.Set, points[index].Cast), out var sequence))
                continue;
            var replay = Replay(points[index].Plan, points[index].Record.NowMs, sequence, captureSlot: -1);
            results.Add(replay.Error is null && replay.Prefix == row.BestPrefixPotency);
        }

        return results;
    }

    // 点的键：集名 + 施放序号。
    private static string PointKey(string set, int cast) =>
        string.Create(CultureInfo.InvariantCulture, $"{set}#{cast}");

    // 基线三连：这三格在基线轨迹上的选择；任何一格没有选择就返回 null。
    private static GreedyCandidate[]? BaselineSequence(SetPlan plan, int cast, int horizon)
    {
        var sequence = new GreedyCandidate[horizon];
        for (var offset = 0; offset < horizon; offset++)
        {
            var record = plan.Casts[cast + offset];
            if (!record.HasSelection)
                return null;
            sequence[offset] = record.Selected;
        }

        return sequence;
    }

    // 两条序列是否逐格同身份（目录动作 + 规划动作）。
    private static bool SameIdentity(GreedyCandidate[] left, GreedyCandidate[] right)
    {
        if (left.Length != right.Length)
            return false;
        for (var index = 0; index < left.Length; index++)
        {
            if (left[index].Catalog != right[index].Catalog || !left[index].Action.Equals(right[index].Action))
                return false;
        }

        return true;
    }

    // 一格的报告行。
    private static ApexStepRow StepRow(SetPlan plan, int laneIndex, long atMs, in GreedyCandidate candidate) => new()
    {
        LaneIndex = laneIndex,
        AtMs = atMs,
        Action = ActionToken(candidate.Catalog),
        ActionId = candidate.Action.ActionId,
        Target = TargetToken(candidate.Action),
        Gain = candidate.Coverage == 0 ? candidate.Gain : candidate.Gain / candidate.Coverage,
        IsApexOrBlast = IsApexOrBlast(candidate.Catalog),
    };

    // 这一条 GCD 记录是不是所在施放段的最后一条：下一条 GCD 记录隔了至少一个 GCD，或者它已是最后一条。
    private static bool IsLastOfCast(IReadOnlyList<DecisionRecord> records, int index)
    {
        for (var next = index + 1; next < records.Count; next++)
        {
            if (records[next].Lane != PlanActionKind.Gcd)
                continue;
            return records[next].NowMs - records[index].NowMs >= SequencePolicy.CastGapMs;
        }

        return true;
    }

    // 是否 apex/blast。
    private static bool IsApexOrBlast(BardAction? action) =>
        action is BardAction.ApexArrow or BardAction.BlastArrow;

    // 该点的域里有没有 apex/blast（含「本可以打但没打」的点）。
    private static bool TouchesApexOrBlast(DecisionRecord record)
    {
        foreach (var candidate in record.Candidates)
        {
            if (IsApexOrBlast(candidate.Catalog))
                return true;
        }

        return false;
    }

    // 强制命中计数：只统计真正落进读数的叶子。
    private void CountForced(in Probe probe)
    {
        for (var index = 0; index < probe.Applied.Length; index++)
        {
            if (probe.Applied[index])
                Interlocked.Increment(ref _forceExact);
            else if (probe.Approximated[index])
                Interlocked.Increment(ref _forceApproximated);
            else
                Interlocked.Increment(ref _forceMissed);
        }
    }

    // 附加说明：槽位时刻没有严格递增（提交失败原地重来），或末槽贴近前缀边界。
    private static string? BuildNote(in Leaf best, long prefixMs)
    {
        for (var index = 1; index < best.SlotAtMs.Length; index++)
        {
            if (best.SlotAtMs[index] <= best.SlotAtMs[index - 1])
                return "slot timestamps are not strictly increasing: a forced cast failed to submit and the same GCD was retried.";
        }

        if (prefixMs > 0 && best.SlotAtMs[^1] >= prefixMs - 3_000)
            return "the last slot lands within 3 s of the prefix boundary, so part of its damage falls outside the prefix.";
        return null;
    }

    // 截断推进的上限：前缀 + 余量。前缀为 0（整场口径）时不截断。
    private long? AdvanceLimit() => _options.PrefixMs > 0 ? _options.PrefixMs + _options.AdvanceSlackMs : null;

    // 汇总成报告。
    private ApexSpikeReport Build(
        List<ApexBaselineRow> baselines,
        List<ApexPointRow> rows,
        List<PointContext> points,
        double elapsedSeconds)
    {
        rows.Sort(static (left, right) =>
        {
            var bySet = string.CompareOrdinal(left.Set, right.Set);
            return bySet != 0 ? bySet : left.LaneIndex.CompareTo(right.LaneIndex);
        });

        var summary = new List<ApexSetSummaryRow>();
        foreach (var set in _setOrder)
        {
            var plan = _plans[set];
            summary.Add(BuildSummary(set, plan.BaselinePrefix, rows.Where(row => row.Set == set).ToList()));
        }

        summary.Add(BuildSummary("all", _plans.Values.Sum(plan => plan.BaselinePrefix), rows));

        var notes = new List<string>
        {
            "前缀威力的口径 = `ScenarioReplicaReading.PolicyWindowPotency`（`DamageLog` 里 `AtMs < prefixMs` 的事件威力之和），与 `eval scenario --window`、`analyze deviation` 同一个字段。",
            "搜索重放只把世界推进到 `prefixMs + AdvanceSlackMs`，但副本时长、收尾判据仍按原长算；每个点的赢家另用整场重放复核，每集基线也先做一次「截断 == 整场」的逐位对照。",
            "候选域不另建、不缩窄：每一格的域都是生产候选管道在重放里当场给出的那一个（`BardCatalog` × `IsLegalIgnoringConstraints` × `BardCandidateGate`）。域随被强制的选择而变，所以第二、三格的域是**该分支上**的域，不是基线域。",
            "树展开：第 0 层 |D0| 次重放拿 D1，第 1 层 Σ|D1| 次重放拿 D2，第 2 层 Σ|D2| 次重放读前缀。叶子是「前两格钉住、第三格也钉住、之后回默认策略」。",
            "`chosen` = 基线在这一格打了 apex/blast；`missed` = 域里有 apex/blast 但基线打了别的（本可以打但没打）。`missed` 点的全量可能远多于被测数，报告只覆盖抽样点。",
            "差额按该集**整场前缀**归一：`deltaPercent = (最优前缀 − 当前前缀) / 该集基线前缀 × 100`，与 `analyze deviation` 的 `DeltaPercent` 同口径。逐点差额之和是独立上界——不能同时兑现，因为每个点都假设后面两格也照它的最优序列走。",
            "基线三连的强制回放必须逐位复现基线前缀，否则工具直接失败：命中判据、截断推进、前缀口径三者只要有一处偏移，这条检查就会非零。",
            "copies=1：每集取按 Rank 升序的第一条 parse，与 `eval scenario --copies=1` 一致。",
            "proc 时点来自 `DeclareProcScript(parse.Actions)`：改 GCD 顺序不会像真机那样移动 proc 流，本报告是模型读数，不是对真机循环的裁定。",
        };

        return new ApexSpikeReport
        {
            GeneratedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            Command = CommandLine(),
            AllowResearch = _options.AllowResearch,
            Set = string.Join(',', _setOrder),
            Sets = _setOrder.ToList(),
            LandscapeRequest = _options.Landscape,
            Landscapes = _setOrder.Select(set => new LandscapeRow
            {
                Set = set,
                Landscape = _plans[set].Landscape.Name,
                ScheduleFile = _plans[set].Landscape.ScheduleFile is { } scheduleFile
                    ? RepositoryPath.Display(scheduleFile)
                    : null,
                ScheduleHash = _plans[set].Landscape.ScheduleHash,
                ScheduleLengthMs = _plans[set].Scale.Schedule.LengthMs,
                DurationMs = _plans[set].Parse.DurationMs,
                DotPhaseMs = _plans[set].Scale.DotPhaseMs,
            }).ToList(),
            Copies = 1,
            ProfileId = TrainingWorld.Profile.Id,
            ProfileHash = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults),
            PrefixMs = _options.PrefixMs,
            AdvanceLimitMs = AdvanceLimit() ?? 0,
            PrefixDefinition = _options.PrefixMs > 0
                ? "ScenarioReplicaReading.PolicyWindowPotency: DamageLog event potency summed over AtMs < prefixMs "
                  + "(same field eval scenario --window reports); replay length is the full parse duration"
                : "ScenarioReplicaReading.PolicyPotency: whole-fight DamageLog potency sum",
            NoiseLinePercent = NoiseLinePercent,
            Horizon = _options.Horizon,
            MaxChosenPointsPerSet = _options.MaxChosenPointsPerSet,
            MaxMissedPointsPerSet = _options.MaxMissedPointsPerSet,
            PlannedReplays = _replays,
            TotalReplays = _replays,
            ElapsedSeconds = elapsedSeconds,
            Threads = _options.Threads,
            Baselines = baselines,
            Points = rows,
            Summary = summary,
            Verification = new ApexVerificationRow
            {
                BaselineTwiceIdentical = baselines.All(row => row.Deterministic),
                WrapperMatchesDefault = baselines.All(row => row.WrapperMatchesDefault),
                TruncationExact = baselines.All(row => row.TruncatedMatchesFull),
                IdentityChecks = _identityChecks,
                IdentityExact = _identityExact,
                FullLengthChecks = _fullChecks,
                FullLengthExact = _fullExact,
                RepeatChecks = _repeatChecks,
                RepeatIdentical = _repeatIdentical,
                ForceExact = _forceExact,
                ForceApproximated = _forceApproximated,
                ForceMissed = _forceMissed,
            },
            Notes = notes,
        };
    }

    // 一集的汇总（`all` 行用同样的算式，分母换成各集基线前缀之和）。
    private static ApexSetSummaryRow BuildSummary(string set, double baselinePrefix, List<ApexPointRow> rows)
    {
        var deltas = rows.Select(row => row.Delta).ToList();
        var percents = rows.Select(row => row.DeltaPercent).ToList();
        var sum = deltas.Sum();
        return new ApexSetSummaryRow
        {
            Set = set,
            BaselinePrefixPotency = baselinePrefix,
            Points = rows.Count,
            ChosenPoints = rows.Count(row => row.Kind == "chosen"),
            MissedPoints = rows.Count(row => row.Kind == "missed"),
            AboveNoise = rows.Count(row => row.DeltaPercent > NoiseLinePercent),
            SumDelta = sum,
            SumDeltaPercent = baselinePrefix <= 0 ? double.NaN : sum / baselinePrefix * 100d,
            MaxDelta = deltas.Count == 0 ? double.NaN : deltas.Max(),
            MaxDeltaPercent = percents.Count == 0 ? double.NaN : percents.Max(),
            MedianDeltaPercent = Median(percents),
            Leaves = rows.Sum(row => row.LeafCount),
            ElapsedSeconds = rows.Sum(row => row.ElapsedSeconds),
        };
    }

    // 中位数；空集合返回 NaN。
    private static double Median(List<double> values)
    {
        if (values.Count == 0)
            return double.NaN;
        var sorted = values.OrderBy(value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 0
            ? (sorted[middle - 1] + sorted[middle]) / 2d
            : sorted[middle];
    }

    // 目录动作名转 kebab-case（与 `analyze deviation` 的报告口径一致）。
    private static string ActionToken(BardAction action) => DeviationExperiment.ActionToken(action);

    // 目标形状的可读标识。
    private static string TargetToken(in PlanAction action) => DeviationExperiment.TargetToken(action);

    // 决策哈希的固定十六进制写法。
    private static string FormatHash(ulong hash) => string.Create(CultureInfo.InvariantCulture, $"0x{hash:X16}");

    // 等价命令行，写进报告供复现。
    private string CommandLine()
    {
        var builder = new StringBuilder("analyze apex");
        if (_options.AllowResearch)
            builder.Append(" --allow-research");
        builder.Append(" --set=").Append(string.Join(',', DistinctSets()));
        builder.Append(" --landscape=").Append(_options.Landscape);
        builder.Append(" --max-points=").Append(_options.MaxChosenPointsPerSet.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --max-missed=").Append(_options.MaxMissedPointsPerSet.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --horizon=").Append(_options.Horizon.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --prefix-ms=").Append(_options.PrefixMs.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --threads=").Append(_options.Threads.ToString(CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    // 点的种类。
    private enum PointKind
    {
        /// <summary>基线在这一格打了 apex 或 blast。</summary>
        Chosen,

        /// <summary>域里有 apex/blast，但基线打了别的。</summary>
        Missed,
    }

    // 一集的运行上下文。
    private sealed class SetPlan
    {
        /// <summary>集名。</summary>
        public required string Set { get; init; }

        /// <summary>参考序列（第一条）。</summary>
        public required FflogsReferenceSequence Parse { get; init; }

        /// <summary>尺子。</summary>
        public required ScenarioLandscape Scale { get; init; }

        /// <summary>尺子的溯源信息。</summary>
        public required LandscapeResolution Landscape { get; init; }

        /// <summary>基线读数。</summary>
        public required ApexBaselineRow Baseline { get; init; }

        /// <summary>基线前缀威力。</summary>
        public required double BaselinePrefix { get; init; }

        /// <summary>基线轨迹上的全部决策点。</summary>
        public required IReadOnlyList<DecisionRecord> Records { get; init; }

        /// <summary>基线轨迹上的 GCD 施放（已把逐帧记录折叠成施放级），按施放序号索引。</summary>
        public required IReadOnlyList<DecisionRecord> Casts { get; init; }
    }

    // 一个待搜的点。
    private sealed record PointContext(SetPlan Plan, int Cast, DecisionRecord Record, PointKind Kind);

    // 一条穷举到的序列。
    private sealed record Leaf(
        GreedyCandidate[] Sequence,
        long[] SlotAtMs,
        double PrefixPotency,
        double PolicyPotency);

    // 一次搜索重放的读数；失败时只填 Error。
    private readonly record struct Probe(
        double Prefix,
        double PolicyPotency,
        ulong DecisionHash,
        GreedyCandidate[]? CapturedDomain,
        long[] SlotAtMs,
        bool[] Applied,
        bool[] Approximated,
        bool[] Missed,
        string? Error)
    {
        /// <summary>构造一条失败读数。</summary>
        public static Probe Failed(string error) =>
            new(double.NaN, double.NaN, 0UL, null, [], [], [], [], error);
    }
}
