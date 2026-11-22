using System.Diagnostics;
using System.Globalization;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom` 的主体：一类的「普查（1 槽）→ 可达状态表（N 槽）→ 影子 → 单点采纳 → 同时采纳」。
///
/// <para>
/// 与 <see cref="ApexShadowExperiment"/> 同一套设施与同一把尺子（<see cref="ApexTableBuilder"/>、
/// <see cref="ApexTable"/>、<see cref="ApexTableAdoptPolicy"/>、<see cref="SequencePolicy"/>），
/// 差别只有三处，且都是"同一个问题的另一次提问"而不是另一套方法论：
/// </para>
/// <list type="number">
/// <item><description>**选点**按类别（<see cref="HeadroomCategory.Matches"/>）而不是按"域里有绝峰箭"；
/// 判据与 `analyze deviation` 的 <see cref="DeviationCategory.Classify"/> 逐条相同。</description></item>
/// <item><description>**普查**先用 1 槽把窗口内全部该类点扫一遍：只用它决定哪些点是"命中点"
/// （正替代超噪声线），并顺带报出这一类的点面规模——这是选点口径自证，不是第二套读数。</description></item>
/// <item><description>**表**只对命中点建，链长 <see cref="HeadroomOptions.Slots"/>（默认 2）：
/// 观测到的替代结构是"这一格改打填充、被挤掉的那一发挪到下一格"，1 槽表达不了，
/// 3 槽在这个点面上超出预算与观测结构；2 槽正好是"相邻两格换一次"。</description></item>
/// </list>
/// <para>
/// 判据在跑之前写死在 <see cref="Classify"/> 与 <see cref="HeadroomCriteriaRow"/> 里，数字出来之后不改。
/// </para>
/// </summary>
internal sealed class HeadroomExperiment
{
    private readonly HeadroomOptions _options;
    private readonly Action<string> _log;
    private readonly object _gate = new();

    /// <summary>构造。</summary>
    public HeadroomExperiment(HeadroomOptions options, Action<string>? log = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _log = log ?? (_ => { });
    }

    /// <summary>跑完整套对拍。</summary>
    public HeadroomReport Run()
    {
        var contexts = new List<SetContext>(_options.Sets.Length);
        var verification = new List<HeadroomVerificationRow>();
        foreach (var set in _options.Sets)
            contexts.Add(Prepare(set, verification));

        var baselineSum = contexts.Sum(static context => context.Baseline.Prefix);

        // ① 普查：窗口内全部该类点，1 槽穷举。命中点 = 正替代超噪声线。
        var censusWatch = Stopwatch.StartNew();
        var (censusPoints, censusRows) = Census(contexts, verification);
        censusWatch.Stop();

        var hits = censusPoints
            .Where(point => point.Outcome.Entry is not null && point.DeltaPercent > _options.NoiseLinePercent)
            .ToList();
        _log($"  census: {censusPoints.Count} points, {hits.Count} above the {_options.NoiseLinePercent:F2}% noise line "
            + $"({censusWatch.Elapsed.TotalSeconds:F0}s)");

        // ② 表：只对命中点建 N 槽链。
        var (table, tableRows, buildSeconds, replays) = BuildTable(contexts, hits, verification);
        var tablePath = RepositoryPath.Resolve(_options.TablePath, HeadroomCommand.DefaultTablePath(_options.Category));
        Directory.CreateDirectory(Path.GetDirectoryName(tablePath)!);
        File.WriteAllText(tablePath, table.Serialize());
        var reloaded = ApexTable.Load(File.ReadAllText(tablePath));
        verification.Add(new HeadroomVerificationRow
        {
            Name = "table:round-trip",
            Ok = string.Equals(reloaded.Hash, table.Hash, StringComparison.Ordinal)
                && reloaded.Entries.Count == table.Entries.Count,
            Detail = $"bytes {new FileInfo(tablePath).Length}; built {table.Hash}; reloaded {reloaded.Hash}",
        });
        tableRows.File = tablePath;
        tableRows.FileSchema = ApexTable.Schema;

        // ③ 影子（只记不选）→ 键表整场采纳 → 时刻锚定同时采纳。
        var shadow = new List<HeadroomAdoptRow>();
        var adopt = new List<HeadroomAdoptRow>();
        var oracle = new List<HeadroomAdoptRow>();
        foreach (var context in contexts)
        {
            var shadowPolicy = new ApexTableAdoptPolicy(new GreedyPolicy(), reloaded, context.Phase, adopt: false)
            {
                Set = context.Set,
            };
            var shadowRow = Run(context, shadowPolicy, "shadow");
            shadow.Add(shadowRow);
            verification.Add(new HeadroomVerificationRow
            {
                Name = $"shadow:{context.Set}:no-behavior-change",
                Ok = string.Equals(shadowRow.DecisionHash, FormatHash(context.Baseline.DecisionHash), StringComparison.Ordinal)
                    && Math.Abs(shadowRow.Prefix - context.Baseline.Prefix) < 1e-9,
                Detail = $"shadow {shadowRow.DecisionHash} / baseline {FormatHash(context.Baseline.DecisionHash)}",
            });

            var adoptPolicy = new ApexTableAdoptPolicy(new GreedyPolicy(), reloaded, context.Phase, adopt: true)
            {
                Set = context.Set,
            };
            var adoptRow = Run(context, adoptPolicy, "adopt");
            adopt.Add(adoptRow);
            _log($"  adopt {context.Set}: prefix {context.Baseline.Prefix:F1} -> {adoptRow.Prefix:F1} "
                + $"({adoptRow.Delta:+0.0;-0.0;0}) hits {adoptRow.Hits}/{adoptRow.Lookups} forced {adoptRow.Forced}");

            oracle.Add(RunOracle(context, reloaded));
        }

        // ④ 逐点提前采纳：在原轨迹上只改这一个点（后续点跟着重跑）。
        var early = new List<HeadroomEarlyRow>();
        foreach (var context in contexts)
        {
            var entries = reloaded.Entries
                .Where(entry => string.Equals(entry.Set, context.Set, StringComparison.Ordinal))
                .ToArray();
            var results = new HeadroomEarlyRow[entries.Length];
            Parallel.For(
                0,
                entries.Length,
                new ParallelOptions { MaxDegreeOfParallelism = _options.Threads },
                index =>
                {
                    var entry = entries[index];
                    var policy = new ApexTableAdoptPolicy(new GreedyPolicy(), reloaded, context.Phase, adopt: true, armCast: entry.Cast)
                    {
                        Set = context.Set,
                    };
                    var run = Run(context, policy, "early");
                    results[index] = new HeadroomEarlyRow
                    {
                        Set = context.Set,
                        Cast = entry.Cast,
                        Sequence = entry.SequenceToken,
                        TableDelta = entry.Delta,
                        RealizedDelta = run.Prefix - context.Baseline.Prefix,
                        Prefix = run.Prefix,
                        Applied = policy.ForcedStarts > 0,
                    };
                });
            early.AddRange(results);
        }

        return Assemble(
            contexts, baselineSum, censusPoints, censusRows, table, tableRows, buildSeconds, replays,
            shadow, adopt, oracle, early, verification, tablePath, censusWatch.Elapsed.TotalSeconds);
    }

    // 一集：装载解析 → 轴 → 相位表 → 基线两次逐位相同 + 截断跑与整场跑读数一致。
    private SetContext Prepare(string set, List<HeadroomVerificationRow> verification)
    {
        var parse = SetReplayContext.LoadParse(set);
        var resolution = SetReplayContext.Resolve(_options.Landscape, set, parse);
        var phase = BattlePhaseTable.FromTimeline(resolution.Scale.Schedule?.Timeline);

        var first = Measure(set, parse, resolution, phase, truncated: false);
        var second = Measure(set, parse, resolution, phase, truncated: false);
        var deterministic = first.DecisionHash == second.DecisionHash
            && Math.Abs(first.Prefix - second.Prefix) < 1e-9;
        if (!deterministic)
        {
            throw new InvalidOperationException(
                $"the baseline at {set} is not deterministic: {first.DecisionHash}/{first.Prefix:F4} "
                + $"vs {second.DecisionHash}/{second.Prefix:F4}.");
        }

        verification.Add(new HeadroomVerificationRow
        {
            Name = $"baseline:{set}:deterministic",
            Ok = true,
            Detail = $"{first.DecisionHash} twice, prefix {first.Prefix:F4}",
        });

        var truncated = Measure(set, parse, resolution, phase, truncated: true);
        var rulerAgrees = Math.Abs(truncated.Prefix - first.Prefix) < 1e-9;
        if (!rulerAgrees)
        {
            throw new InvalidOperationException(
                $"the truncated run at {set} reads {truncated.Prefix:F4} but the whole fight reads {first.Prefix:F4}; "
                + "the two rulers must agree.");
        }

        verification.Add(new HeadroomVerificationRow
        {
            Name = $"baseline:{set}:truncated-ruler-agrees",
            Ok = true,
            Detail = $"{first.Prefix:F4} both ways",
        });

        _log($"  baseline {set}: prefix {first.Prefix:F1} whole {first.Whole:F1} casts {first.Segments.Count}");
        return new SetContext
        {
            Set = set,
            Parse = parse,
            Resolution = resolution,
            Phase = phase,
            Baseline = first,
        };
    }

    private BaselineMeasure Measure(
        string set,
        FflogsReferenceSequence parse,
        LandscapeResolution resolution,
        BattlePhaseTable phase,
        bool truncated)
    {
        var recorder = new ApexKeyRecorder(new GreedyPolicy(), phase);
        var reading = ScenarioRunner.Run(
            parse,
            set,
            recorder,
            landscape: resolution.Scale,
            windowMs: DeviationPrefix.Window(_options.PrefixMs),
            advanceLimitMs: truncated ? AdvanceLimit() : null,
            includeReference: false);
        if (reading.Error is not null)
            throw new InvalidOperationException($"the baseline at {set} failed: {reading.Error}");

        // 相位表是我们自己从轴文件派生的，投影的 InBurstWindow 是宿主算的：两者必须同口径。
        var mismatches = 0;
        if (phase.Declared)
        {
            foreach (var record in recorder.Records)
            {
                if (!record.BurstWindowKnown)
                    continue;
                var bucket = phase.PhaseOf(record.NowMs);
                var inside = bucket is not BattlePhaseTable.OutsidePhase and not BattlePhaseTable.UndeclaredPhase;
                if (record.InBurstWindow != inside)
                    mismatches++;
            }
        }

        return new BaselineMeasure(
            DeviationPrefix.Of(reading),
            reading.DecisionHash,
            reading.PolicyPotency,
            ApexCastSegment.Fold(recorder.Records),
            mismatches);
    }

    // 普查：窗口内全部该类点，1 槽穷举（不做整场复核，普查只用来选命中点）。
    private (List<CensusPoint> Points, HeadroomCensusRow[] Rows) Census(
        IReadOnlyList<SetContext> contexts,
        List<HeadroomVerificationRow> verification)
    {
        var work = new List<(SetContext Context, ApexCastSegment Segment)>();
        var rows = new List<HeadroomCensusRow>();
        foreach (var context in contexts)
        {
            var points = new List<ApexCastSegment>();
            var outside = 0;
            foreach (var segment in context.Baseline.Segments)
            {
                if (!HeadroomCategory.Matches(_options.Category, segment))
                    continue;
                if (_options.PrefixMs > 0 && segment.FirstAtMs >= _options.PrefixMs)
                {
                    outside++;
                    continue;
                }

                points.Add(segment);
            }

            var limited = _options.MaxPointsPerSet > 0 && points.Count > _options.MaxPointsPerSet
                ? points.Take(_options.MaxPointsPerSet).ToList()
                : points;
            foreach (var segment in limited)
                work.Add((context, segment));
            rows.Add(new HeadroomCensusRow { Set = context.Set, OutsideWindow = outside, Points = limited.Count });
        }

        var outcomes = new ApexPointOutcome?[work.Count];
        Parallel.For(
            0,
            work.Count,
            new ParallelOptions { MaxDegreeOfParallelism = _options.Threads },
            index =>
            {
                var (context, segment) = work[index];
                outcomes[index] = ApexTableBuilder.Build(
                    context.Parse,
                    context.Set,
                    context.Resolution.Scale,
                    segment,
                    context.Baseline.Segments,
                    _options.PrefixMs,
                    _options.AdvanceSlackMs,
                    _options.MaxReplays,
                    verifyFullLength: false,
                    slots: 1,
                    log: null);
            });

        var points2 = new List<CensusPoint>(work.Count);
        var identityMismatches = 0;
        var bySet = new Dictionary<string, HeadroomCensusRow>(StringComparer.Ordinal);
        foreach (var row in rows)
            bySet[row.Set] = row;

        for (var index = 0; index < work.Count; index++)
        {
            var (context, segment) = work[index];
            var outcome = outcomes[index]!;
            var row = bySet[context.Set];
            if (outcome.Entry is null)
            {
                if (!outcome.OutsideWindow)
                    _log($"  census point failed: {outcome.Error}");
                continue;
            }

            var entry = outcome.Entry;
            if (Math.Abs(entry.BaselinePrefix - context.Baseline.Prefix) > 1e-6)
                identityMismatches++;

            var selected = segment.Selected!.Value;
            var best = entry.Steps[0].ToCandidate();
            var percent = context.Baseline.Prefix > 0 ? entry.Delta / context.Baseline.Prefix * 100 : 0;
            var aboveNoise = percent > _options.NoiseLinePercent;
            row.SumDelta += entry.Delta;
            if (entry.Delta > 0)
                row.Positive++;
            if (aboveNoise)
                row.AboveNoise++;

            points2.Add(new CensusPoint
            {
                Set = context.Set,
                SetBaselinePrefix = context.Baseline.Prefix,
                Segment = segment,
                Outcome = outcome,
                DeltaPercent = percent,
                AboveNoise = aboveNoise,
                Structure = HeadroomCategory.Structure(_options.Category, selected, best),
            });
        }

        foreach (var row in rows)
            row.SumDeltaPercent = bySet[row.Set].Points == 0 || FindBaseline(contexts, row.Set) <= 0
                ? 0
                : row.SumDelta / FindBaseline(contexts, row.Set) * 100;

        verification.Add(new HeadroomVerificationRow
        {
            Name = "census:identity",
            Ok = identityMismatches == 0,
            Detail = $"{identityMismatches} of {points2.Count} points replay to a prefix other than the set baseline",
        });

        return (points2, rows.ToArray());
    }

    private static double FindBaseline(IReadOnlyList<SetContext> contexts, string set) =>
        contexts.FirstOrDefault(context => string.Equals(context.Set, set, StringComparison.Ordinal))?.Baseline.Prefix ?? 0;

    // 表：只对命中点建 N 槽链（与 `analyze apex-shadow` 同一套 DFS，只是链长可变）。
    private (ApexTable Table, HeadroomTableRow Row, double Seconds, int Replays) BuildTable(
        IReadOnlyList<SetContext> contexts,
        List<CensusPoint> hits,
        List<HeadroomVerificationRow> verification)
    {
        var entries = new ApexTableEntry?[hits.Count];
        var failures = new string?[hits.Count];
        var replaysPerPoint = new int[hits.Count];
        var stopwatch = Stopwatch.StartNew();
        Parallel.For(
            0,
            hits.Count,
            new ParallelOptions { MaxDegreeOfParallelism = _options.Threads },
            index =>
            {
                var hit = hits[index];
                var context = contexts.First(item => string.Equals(item.Set, hit.Set, StringComparison.Ordinal));
                var outcome = ApexTableBuilder.Build(
                    context.Parse,
                    context.Set,
                    context.Resolution.Scale,
                    hit.Segment,
                    context.Baseline.Segments,
                    _options.PrefixMs,
                    _options.AdvanceSlackMs,
                    _options.MaxReplays,
                    _options.VerifyFullLength,
                    _options.Slots,
                    log: null);
                entries[index] = outcome.Entry;
                failures[index] = outcome.Error;
                replaysPerPoint[index] = outcome.Replays;
                if (outcome.Entry is not null)
                {
                    _log($"  table {hit.Set} cast#{hit.Segment.Index} leaves={outcome.Leaves} replays={outcome.Replays} "
                        + $"prefix {outcome.Entry.BaselinePrefix:F1} -> {outcome.Entry.BestPrefix:F1}");
                }
            });
        stopwatch.Stop();

        var kept = new List<ApexTableEntry>(hits.Count);
        var identityMismatches = 0;
        for (var index = 0; index < hits.Count; index++)
        {
            if (entries[index] is not { } entry)
            {
                _log($"  table point failed: {failures[index]}");
                continue;
            }

            var context = contexts.First(item => string.Equals(item.Set, hits[index].Set, StringComparison.Ordinal));
            if (Math.Abs(entry.BaselinePrefix - context.Baseline.Prefix) > 1e-6)
                identityMismatches++;
            kept.Add(entry);
        }

        verification.Add(new HeadroomVerificationRow
        {
            Name = "table:baseline-identity",
            Ok = identityMismatches == 0,
            Detail = $"{identityMismatches} of {kept.Count} points replay to a prefix other than the set baseline",
        });

        var table = ApexTable.Build(
            kept,
            contexts.Select(static context => context.Set).ToArray(),
            _options.PrefixMs,
            _options.AdvanceSlackMs,
            contexts.Select(context => new ApexTablePhaseRow
            {
                Set = context.Set,
                Windows = string.Join(';', context.Phase.Windows.Select(window => $"[{window.StartMs},{window.EndMs})")),
                Declared = context.Phase.Declared,
            }).ToArray());

        var row = new HeadroomTableRow
        {
            Entries = table.Entries.Count,
            DistinctKeys = table.DistinctKeys,
            DistinctCoarseKeys = table.DistinctCoarseKeys,
            Duplicates = table.DuplicateKeys,
            Conflicts = table.ConflictKeys.Count,
            ConflictSamples = table.ConflictKeys.Take(8).ToArray(),
            Hash = table.Hash,
            BuildSeconds = stopwatch.Elapsed.TotalSeconds,
            Replays = replaysPerPoint.Sum(),
        };
        return (table, row, stopwatch.Elapsed.TotalSeconds, row.Replays);
    }

    // 时刻锚定的同时采纳：把命中点的链按发生顺序套成一层层 SequencePolicy，每层只钉自己那两格。
    // 这是"如果精确解知道每个点在什么时候"的上界读数——键表做不到的它也可能做到。
    private HeadroomAdoptRow RunOracle(SetContext context, ApexTable table)
    {
        var entries = table.Entries
            .Where(entry => string.Equals(entry.Set, context.Set, StringComparison.Ordinal))
            .OrderBy(static entry => entry.Cast)
            .ToList();
        var layers = new List<(ApexTableEntry Entry, SequencePolicy Policy, long FirstAtMs)>(entries.Count);
        IPolicyProvider policy = new GreedyPolicy();
        for (var index = entries.Count - 1; index >= 0; index--)
        {
            var entry = entries[index];
            var firstAtMs = context.Baseline.Segments[entry.Cast].FirstAtMs;
            var layer = new SequencePolicy(policy, PlanActionKind.Gcd, firstAtMs, entry.ToCandidates(), -1);
            layers.Add((entry, layer, firstAtMs));
            policy = layer;
        }

        var reading = ScenarioRunner.Run(
            context.Parse,
            context.Set,
            policy,
            landscape: context.Resolution.Scale,
            windowMs: DeviationPrefix.Window(_options.PrefixMs),
            includeReference: false);
        if (reading.Error is not null)
            throw new InvalidOperationException($"the oracle run at {context.Set} failed: {reading.Error}");

        var misses = 0;
        foreach (var (_, layer, firstAtMs) in layers)
        {
            var at = layer.SlotAtMs[0];
            if (at <= 0 || Math.Abs(at - firstAtMs) > 1_000)
                misses++;
        }

        var prefix = DeviationPrefix.Of(reading);
        var delta = prefix - context.Baseline.Prefix;
        return new HeadroomAdoptRow
        {
            Set = context.Set,
            Mode = "oracle",
            Prefix = prefix,
            Whole = reading.PolicyPotency,
            DecisionHash = $"0x{reading.DecisionHash:X16}",
            Segments = context.Baseline.Segments.Count,
            Lookups = layers.Count,
            Hits = layers.Count - misses,
            Forced = layers.Count(layer => layer.Policy.SlotApplied[0]),
            Abandoned = 0,
            Diffs = layers.Count - misses,
            Delta = delta,
            DeltaPercent = context.Baseline.Prefix > 0 ? delta / context.Baseline.Prefix * 100 : 0,
            AnchorMisses = misses,
        };
    }

    // 整场跑（不截断），前缀窗口在整场里读。
    private HeadroomAdoptRow Run(SetContext context, IPolicyProvider policy, string mode)
    {
        var reading = ScenarioRunner.Run(
            context.Parse,
            context.Set,
            policy,
            landscape: context.Resolution.Scale,
            windowMs: DeviationPrefix.Window(_options.PrefixMs),
            includeReference: false);
        if (reading.Error is not null)
            throw new InvalidOperationException($"the {mode} run at {context.Set} failed: {reading.Error}");

        var adopt = policy as ApexTableAdoptPolicy;
        var prefix = DeviationPrefix.Of(reading);
        var delta = prefix - context.Baseline.Prefix;
        return new HeadroomAdoptRow
        {
            Set = context.Set,
            Mode = mode,
            Prefix = prefix,
            Whole = reading.PolicyPotency,
            DecisionHash = $"0x{reading.DecisionHash:X16}",
            Segments = adopt?.Segments ?? 0,
            Lookups = adopt?.LookupSegments ?? 0,
            Hits = adopt?.HitSegments ?? 0,
            Stale = adopt?.StaleSegments ?? 0,
            Forced = adopt?.ForcedStarts ?? 0,
            Abandoned = adopt?.AbandonedSequences ?? 0,
            Diffs = adopt?.Records.Count(static record => record.Differ) ?? 0,
            Delta = delta,
            DeltaPercent = context.Baseline.Prefix > 0 ? delta / context.Baseline.Prefix * 100 : 0,
        };
    }

    private long? AdvanceLimit() => _options.PrefixMs > 0 ? _options.PrefixMs + _options.AdvanceSlackMs : null;

    // 决策哈希的统一写法。
    private static string FormatHash(ulong hash) => $"0x{hash:X16}";

    // 判据：写死在跑之前，数字出来之后不改。
    private static string Classify(double percent) => percent switch
    {
        < 0.3 => "none",
        < 1.0 => "candidate",
        _ => "integrate",
    };

    private HeadroomReport Assemble(
        IReadOnlyList<SetContext> contexts,
        double baselineSum,
        List<CensusPoint> censusPoints,
        HeadroomCensusRow[] censusRows,
        ApexTable table,
        HeadroomTableRow tableRow,
        double buildSeconds,
        int replays,
        List<HeadroomAdoptRow> shadow,
        List<HeadroomAdoptRow> adopt,
        List<HeadroomAdoptRow> oracle,
        List<HeadroomEarlyRow> early,
        List<HeadroomVerificationRow> verification,
        string tablePath,
        double censusSeconds)
    {
        var offline = table.Entries.Sum(static entry => entry.Delta);
        var earlyDelta = early.Sum(static row => row.RealizedDelta);
        var realized = adopt.Sum(static row => row.Prefix) - baselineSum;
        var oracleDelta = oracle.Sum(static row => row.Prefix) - baselineSum;
        var offlinePercent = baselineSum > 0 ? offline / baselineSum * 100 : 0;
        var earlyPercent = baselineSum > 0 ? earlyDelta / baselineSum * 100 : 0;
        var realizedPercent = baselineSum > 0 ? realized / baselineSum * 100 : 0;
        var oraclePercent = baselineSum > 0 ? oracleDelta / baselineSum * 100 : 0;
        var verdict = Classify(realizedPercent);

        var rationale = verdict switch
        {
            "none" => $"整场同时采纳后实得 {realized:F1}（{realizedPercent:F3}%），低于 0.3% 效应量下限：上界不可兑现。",
            "candidate" => $"整场同时采纳后实得 {realized:F1}（{realizedPercent:F3}%），在 0.3%~1.0% 之间：可兑现但收益有限。",
            _ => $"整场同时采纳后实得 {realized:F1}（{realizedPercent:F3}%），高于 1.0%：值得接入。",
        };

        var points = table.Entries.Select(entry =>
        {
            var context = contexts.First(item => string.Equals(item.Set, entry.Set, StringComparison.Ordinal));
            var segment = context.Baseline.Segments[entry.Cast];
            var selected = segment.Selected!.Value;
            var best = entry.Steps[0].ToCandidate();
            var structure = HeadroomCategory.Structure(_options.Category, selected, best);
            return new HeadroomPointRow
            {
                Set = entry.Set,
                Cast = entry.Cast,
                AtMs = entry.AtMs,
                FirstAtMs = segment.FirstAtMs,
                Key = entry.Key,
                CoarseKey = entry.CoarseKey,
                Domain = entry.Domain,
                Baseline = entry.BaselinePrefix,
                Best = entry.BestPrefix,
                Delta = entry.Delta,
                DeltaPercent = context.Baseline.Prefix > 0 ? entry.Delta / context.Baseline.Prefix * 100 : 0,
                Leaves = entry.LeafCount,
                Sequence = entry.SequenceToken,
                Selected = DeviationExperiment.ActionToken(selected.Catalog),
                Structure = structure,
                StructureLabel = HeadroomCategory.StructureLabel(structure),
            };
        }).ToArray();

        var notes = new[]
        {
            "Delta 口径：前缀威力 = ScenarioReplicaReading.PolicyWindowPotency（DamageLog 里 AtMs < prefixMs 的 Potency 之和）；百分比分母是该集整场基线前缀。",
            "三档读数：Offline = 逐点差额相加（各点互斥，不可兑现）；Early = 原轨迹上只改一个点的整场实得；Realized = 键表整场同时采纳后重跑的前缀差；Oracle = 时刻锚定的整场同时采纳（上界参照）。",
            "普查（census）用 1 槽、不建表：只用来认定命中点（正替代超噪声线）并报出这一类的点面规模；表用 Slots 槽、只对命中点建。",
            "命中点判定用的是普查的 1 槽差额，与 `analyze deviation` 的逐点 delta 同一个动作集合与同一把尺子。",
            "影子运行不改变行为：它的决策哈希必须与基线逐位相同，否则装饰器已经改变了轨迹，读数作废。",
            "Oracle 是逐层 SequencePolicy 套出来的：每层只钉自己那两格，锚点落在别的段上就会错位一格——AnchorMisses 记的就是这个。",
            "本轮没有把表接进 IPolicyProvider：只加了只读装饰器（默认不启用），生产策略、估值、候选、门、排班一行未改。",
        };

        return new HeadroomReport
        {
            GeneratedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            Command = CommandLine(),
            Category = _options.Category,
            CategoryLabel = HeadroomCategory.Label(_options.Category),
            Sets = [.. _options.Sets],
            Landscape = _options.Landscape,
            PrefixMs = _options.PrefixMs,
            AdvanceSlackMs = _options.AdvanceSlackMs,
            Threads = _options.Threads,
            MaxReplays = _options.MaxReplays,
            Slots = _options.Slots,
            VerifyFullLength = _options.VerifyFullLength,
            NoiseLinePercent = _options.NoiseLinePercent,
            BaselinePrefix = baselineSum,
            Criteria = new HeadroomCriteriaRow { NoisePercent = _options.NoiseLinePercent },
            Baselines = contexts.Select(context => new HeadroomBaselineRow
            {
                Set = context.Set,
                Landscape = context.Resolution.Name,
                ScheduleFile = context.Resolution.ScheduleFile is null
                    ? null
                    : RepositoryPath.Display(context.Resolution.ScheduleFile),
                ScheduleHash = context.Resolution.ScheduleHash,
                Prefix = context.Baseline.Prefix,
                Whole = context.Baseline.Whole,
                DecisionHash = $"0x{context.Baseline.DecisionHash:X16}",
                Segments = context.Baseline.Segments.Count,
                CategoryPoints = censusRows.First(row => string.Equals(row.Set, context.Set, StringComparison.Ordinal)).Points,
                PhaseWindows = string.Join(';', context.Phase.Windows.Select(window => $"[{window.StartMs},{window.EndMs})")),
                PhaseDeclared = context.Phase.Declared,
                PhaseMismatches = context.Baseline.PhaseMismatches,
            }).ToArray(),
            Census = censusRows,
            CensusPoints = censusPoints.Select(point =>
            {
                var entry = point.Outcome.Entry!;
                return new HeadroomCensusPointRow
                {
                    Set = point.Set,
                    Cast = point.Segment.Index,
                    AtMs = point.Segment.LastAtMs,
                    InBurstWindow = point.Segment.InBurstWindow,
                    Selected = DeviationExperiment.ActionToken(point.Segment.Selected!.Value.Catalog),
                    Domain = point.Segment.Candidates.Length,
                    Best = DeviationExperiment.ActionToken(entry.Steps[0].Catalog),
                    Baseline = entry.BaselinePrefix,
                    BestPrefix = entry.BestPrefix,
                    Delta = entry.Delta,
                    DeltaPercent = point.DeltaPercent,
                    Structure = point.Structure,
                    AboveNoise = point.AboveNoise,
                };
            }).ToArray(),
            Table = tableRow,
            Points = points,
            Shadow = [.. shadow],
            Adopt = [.. adopt],
            Oracle = [.. oracle],
            Early = [.. early],
            Verdict = new HeadroomVerdictRow
            {
                OfflineDelta = offline,
                OfflinePercent = offlinePercent,
                EarlyDelta = earlyDelta,
                EarlyPercent = earlyPercent,
                RealizedDelta = realized,
                RealizedPercent = realizedPercent,
                OracleDelta = oracleDelta,
                OraclePercent = oraclePercent,
                Verdict = verdict,
                Rationale = rationale,
            },
            Verification = [.. verification],
            Notes = [.. notes, $"census build {censusSeconds:F0}s; table build {buildSeconds:F0}s; table replays {replays}; table {RepositoryPath.Display(tablePath)}"],
        };
    }

    // 等价命令行（供复现）。
    private string CommandLine()
    {
        var builder = new System.Text.StringBuilder("analyze headroom");
        if (_options.AllowResearch)
            builder.Append(" --allow-research");
        builder.Append(" --category=").Append(_options.Category);
        builder.Append(" --set=").Append(string.Join(',', _options.Sets));
        builder.Append(" --landscape=").Append(_options.Landscape);
        builder.Append(" --slots=").Append(_options.Slots.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --max-points=").Append(_options.MaxPointsPerSet.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --prefix-ms=").Append(_options.PrefixMs.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --advance-slack-ms=").Append(_options.AdvanceSlackMs.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --max-replays=").Append(_options.MaxReplays.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --threads=").Append(_options.Threads.ToString(CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    private sealed record BaselineMeasure(
        double Prefix,
        ulong DecisionHash,
        double Whole,
        IReadOnlyList<ApexCastSegment> Segments,
        int PhaseMismatches);

    /// <summary>普查里的一个点：段、读数、超噪声判定、替代结构。</summary>
    private sealed class CensusPoint
    {
        public required string Set { get; init; }

        public required double SetBaselinePrefix { get; init; }

        public required ApexCastSegment Segment { get; init; }

        public required ApexPointOutcome Outcome { get; init; }

        public required double DeltaPercent { get; init; }

        public required bool AboveNoise { get; init; }

        public required string Structure { get; init; }
    }

    private sealed class SetContext
    {
        public required string Set { get; init; }

        public required FflogsReferenceSequence Parse { get; init; }

        public required LandscapeResolution Resolution { get; init; }

        public required BattlePhaseTable Phase { get; init; }

        public required BaselineMeasure Baseline { get; init; }
    }
}
