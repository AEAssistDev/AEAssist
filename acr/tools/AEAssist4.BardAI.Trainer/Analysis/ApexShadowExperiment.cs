using System.Diagnostics;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex-shadow` 的主体：建可达状态表 → 影子运行 → 整场采纳 → 逐点提前采纳 → 判定。
///
/// <para>
/// 全部是只读对拍：生产策略、估值、候选、门、排班一行没改；装饰器默认不启用，只有本命令会装上它。
/// 分档（<c>&lt;0.3%</c> / <c>0.3%~1.5%</c> / <c>&gt;1.5%</c>）在跑之前就写死在
/// <see cref="Classify"/> 里，数字出来之后不再调整。
/// </para>
/// <para>
/// 三种读数各有各的问题，所以三种都报：<c>Offline</c> 是逐点差额相加的上界（各点互斥，兑现不了）；
/// <c>Early</c> 是在原轨迹上只改一个点的实得（后两个点仍按原轨迹算，也不是可叠加的收益）；
/// <c>Realized</c> 是整场采纳之后的前缀威力（后续决策点跟着变，这才是"真接进去会怎样"）。
/// </para>
/// </summary>
internal sealed class ApexShadowExperiment
{
    private readonly ApexShadowOptions _options;
    private readonly Action<string> _log;
    private readonly object _gate = new();

    /// <summary>构造。</summary>
    public ApexShadowExperiment(ApexShadowOptions options, Action<string>? log = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _log = log ?? (_ => { });
    }

    /// <summary>跑完整对拍。</summary>
    public ApexShadowReport Run()
    {
        var contexts = new List<SetContext>(_options.Sets.Length);
        foreach (var set in _options.Sets)
            contexts.Add(Prepare(set));

        var verification = new List<ApexShadowVerificationRow>();
        var (built, buildSeconds, replays, outcomes, perSet) = BuildTable(contexts);
        var tablePath = RepositoryPath.Resolve(_options.TablePath, ApexShadowCommand.DefaultTablePath);
        Directory.CreateDirectory(Path.GetDirectoryName(tablePath)!);
        File.WriteAllText(tablePath, built.Serialize());

        // 重读一遍再用：证明落盘的东西和内存里那份是同一张表（哈希 + 条目逐一对照）。
        var reloaded = ApexTable.Load(File.ReadAllText(tablePath));
        verification.Add(new ApexShadowVerificationRow
        {
            Name = "table:round-trip",
            Ok = string.Equals(reloaded.Hash, built.Hash, StringComparison.Ordinal)
                && reloaded.Entries.Count == built.Entries.Count
                && reloaded.Entries.Zip(built.Entries).All(pair =>
                    string.Equals(pair.First.SequenceToken, pair.Second.SequenceToken, StringComparison.Ordinal)),
            Detail = $"bytes {new FileInfo(tablePath).Length}; built {built.Hash}; reloaded {reloaded.Hash}",
        });

        var shadowRows = new List<ApexShadowRunRow>();
        var adoptionRows = new List<ApexShadowRunRow>();
        var diffs = new List<ApexShadowDiffRow>();
        var earlyRows = new List<ApexShadowEarlyRow>();

        foreach (var context in contexts)
        {
            var shadowPolicy = new ApexTableAdoptPolicy(new GreedyPolicy(), reloaded, context.Phase, adopt: false)
            {
                Set = context.Set,
            };
            var shadow = Run(context, shadowPolicy, "shadow");
            shadowRows.Add(shadow);
            verification.Add(new ApexShadowVerificationRow
            {
                Name = $"shadow:{context.Set}:no-behavior-change",
                Ok = string.Equals(shadow.DecisionHash, FormatHash(context.Baseline.DecisionHash), StringComparison.Ordinal)
                    && Math.Abs(shadow.Prefix - context.Baseline.Prefix) < 1e-9,
                Detail = $"shadow {shadow.DecisionHash} / baseline {FormatHash(context.Baseline.DecisionHash)}",
            });

            foreach (var record in shadowPolicy.Records.Where(static record => record.Differ))
                diffs.Add(DiffOf(context.Set, record));

            var adoptPolicy = new ApexTableAdoptPolicy(new GreedyPolicy(), reloaded, context.Phase, adopt: true)
            {
                Set = context.Set,
            };
            var adoption = Run(context, adoptPolicy, "adopt");
            adoptionRows.Add(adoption);
            foreach (var record in adoptPolicy.Records.Where(static record => record.Forced))
                diffs.Add(DiffOf(context.Set, record));

            verification.Add(new ApexShadowVerificationRow
            {
                Name = $"adopt:{context.Set}:sequences",
                Ok = adoption.Forced > 0 || adoption.Hits == 0,
                Detail = $"hits {adoption.Hits}/{adoption.Lookups}; forced {adoption.Forced}; abandoned {adoption.Abandoned}; stale {adoption.Stale}",
            });
            _log($"  adopt {context.Set}: prefix {context.Baseline.Prefix:F1} -> {adoption.Prefix:F1} "
                + $"({adoption.Delta:+0.0;-0.0;0}) hits {adoption.Hits}/{adoption.Lookups} forced {adoption.Forced}");
        }

        foreach (var context in contexts)
        {
            var entries = reloaded.Entries
                .Where(entry => string.Equals(entry.Set, context.Set, StringComparison.Ordinal))
                .ToArray();
            var results = new ApexShadowEarlyRow[entries.Length];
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
                    var forced = policy.Records.FirstOrDefault(static record => record.Forced);
                    results[index] = new ApexShadowEarlyRow
                    {
                        Set = context.Set,
                        Cast = entry.Cast,
                        Sequence = entry.SequenceToken,
                        Differ = forced?.Differ ?? false,
                        TableDelta = entry.Delta,
                        RealizedDelta = run.Prefix - context.Baseline.Prefix,
                        Prefix = run.Prefix,
                        Applied = policy.ForcedStarts > 0,
                    };
                });
            earlyRows.AddRange(results);
        }

        return Assemble(
            reloaded, contexts, outcomes, perSet, buildSeconds, replays,
            shadowRows, adoptionRows, earlyRows, diffs, verification, tablePath);
    }

    // 一集：装载解析 → 轴 → 相位表 → 基线（两次整场必须逐位相同）+ 截断跑一遍核对尺子。
    private SetContext Prepare(string set)
    {
        var parse = SetReplayContext.LoadParse(set);
        var resolution = SetReplayContext.Resolve(_options.Landscape, set, parse);
        var phase = BattlePhaseTable.FromTimeline(resolution.Scale.Schedule?.Timeline);

        var first = Measure(set, parse, resolution, phase, truncated: false);
        var second = Measure(set, parse, resolution, phase, truncated: false);
        if (first.DecisionHash != second.DecisionHash
            || Math.Abs(first.Prefix - second.Prefix) > 1e-9)
        {
            throw new InvalidOperationException(
                $"the baseline at {set} is not deterministic: {FormatHash(first.DecisionHash)}/{first.Prefix:F4} "
                + $"vs {FormatHash(second.DecisionHash)}/{second.Prefix:F4}.");
        }

        var truncated = Measure(set, parse, resolution, phase, truncated: true);
        if (Math.Abs(truncated.Prefix - first.Prefix) > 1e-9)
        {
            throw new InvalidOperationException(
                $"the truncated run at {set} reads {truncated.Prefix:F4} but the whole fight reads {first.Prefix:F4}; "
                + "the two rulers must agree.");
        }

        _log($"  baseline {set}: prefix {first.Prefix:F1} whole {first.Whole:F1} casts {first.Segments.Count} "
            + $"chosen {first.Chosen} missed {first.Missed} phase-mismatches {first.PhaseMismatches}");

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

        var segments = ApexCastSegment.Fold(recorder.Records);
        var chosen = 0;
        var missed = 0;
        foreach (var segment in segments)
        {
            if (!segment.TouchesApexOrBlast)
                continue;
            if (segment.Selected?.Catalog is BardAction.ApexArrow or BardAction.BlastArrow)
                chosen++;
            else
                missed++;
        }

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
            segments,
            chosen,
            missed,
            mismatches);
    }

    private (ApexTable Table, double Seconds, int Replays, List<ApexPointOutcome> Outcomes, List<ApexShadowSetCountRow> PerSet) BuildTable(
        IReadOnlyList<SetContext> contexts)
    {
        var work = new List<(SetContext Context, ApexCastSegment Segment)>();
        var perSet = new List<ApexShadowSetCountRow>();
        foreach (var context in contexts)
        {
            var chosen = new List<ApexCastSegment>();
            foreach (var segment in context.Baseline.Segments)
            {
                if (segment.TouchesApexOrBlast && segment.Selected?.Catalog is BardAction.ApexArrow or BardAction.BlastArrow)
                    chosen.Add(segment);
            }

            var limited = _options.MaxPointsPerSet > 0 && chosen.Count > _options.MaxPointsPerSet
                ? chosen.Take(_options.MaxPointsPerSet).ToList()
                : chosen;
            foreach (var segment in limited)
                work.Add((context, segment));
            perSet.Add(new ApexShadowSetCountRow
            {
                Set = context.Set,
                Chosen = chosen.Count,
                Entries = limited.Count,
                Failed = 0,
                Skipped = 0,
            });
        }

        var entries = new ApexTableEntry?[work.Count];
        var outcomes = new ApexPointOutcome[work.Count];
        var stopwatch = Stopwatch.StartNew();
        var done = 0;
        Parallel.For(
            0,
            work.Count,
            new ParallelOptions { MaxDegreeOfParallelism = _options.Threads },
            index =>
            {
                var (context, segment) = work[index];
                var outcome = ApexTableBuilder.Build(
                    context.Parse,
                    context.Set,
                    context.Resolution.Scale,
                    segment,
                    context.Baseline.Segments,
                    _options.PrefixMs,
                    _options.AdvanceSlackMs,
                    _options.MaxReplays,
                    _options.VerifyFullLength,
                    message =>
                    {
                        lock (_gate)
                        {
                            _log(message);
                        }
                    });
                outcomes[index] = outcome;
                entries[index] = outcome.Entry;
                var finished = Interlocked.Increment(ref done);
                if (finished % 8 == 0 || finished == work.Count)
                {
                    lock (_gate)
                    {
                        _log($"  table {finished}/{work.Count} points ({stopwatch.Elapsed.TotalSeconds:F0}s)");
                    }
                }
            });
        stopwatch.Stop();

        var failedBySet = new Dictionary<string, int>(StringComparer.Ordinal);
        var skippedBySet = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < work.Count; index++)
        {
            var outcome = outcomes[index];
            if (outcome.Entry is not null)
                continue;
            var set = work[index].Context.Set;
            if (outcome.OutsideWindow)
            {
                skippedBySet[set] = skippedBySet.GetValueOrDefault(set) + 1;
                continue;
            }

            failedBySet[set] = failedBySet.GetValueOrDefault(set) + 1;
            _log($"  point failed: {outcome.Error}");
        }

        var table = ApexTable.Build(
            entries.Where(static entry => entry is not null).Select(static entry => entry!),
            contexts.Select(static context => context.Set).ToArray(),
            _options.PrefixMs,
            _options.AdvanceSlackMs,
            contexts.Select(context => new ApexTablePhaseRow
            {
                Set = context.Set,
                Windows = string.Join(';', context.Phase.Windows.Select(window => $"[{window.StartMs},{window.EndMs})")),
                Declared = context.Phase.Declared,
            }).ToArray());

        return (
            table,
            stopwatch.Elapsed.TotalSeconds,
            outcomes.Sum(static outcome => outcome.Replays),
            outcomes.ToList(),
            perSet.Select(row => new ApexShadowSetCountRow
            {
                Set = row.Set,
                Chosen = row.Chosen,
                Entries = table.Entries.Count(entry => string.Equals(entry.Set, row.Set, StringComparison.Ordinal)),
                Failed = failedBySet.GetValueOrDefault(row.Set),
                Skipped = skippedBySet.GetValueOrDefault(row.Set),
            }).ToList());
    }

    // 整场跑（不截断），前缀窗口在整场里读：这是"真接进去会怎样"的读数。
    private ApexShadowRunRow Run(SetContext context, IPolicyProvider policy, string mode)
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
        return new ApexShadowRunRow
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

    private static ApexShadowDiffRow DiffOf(string set, ApexAdoptionRecord record) => new()
    {
        Set = set,
        Cast = record.Segment,
        AtMs = record.AtMs,
        Key = record.Key,
        EntrySet = record.EntrySet,
        EntryCast = record.EntryCast,
        TrainedPoint = record.AtTrainedPoint,
        Inner = record.InnerAction,
        Table = record.TableAction,
        Sequence = record.TableSequence,
        EntryDelta = record.EntryDelta,
        Differ = record.Differ,
        Forced = record.Forced,
        Abandoned = record.Abandoned,
    };

    // 判据：写死在跑之前，数字出来之后不改。
    private static string Classify(double percent) => percent switch
    {
        < 0.3 => "none",
        < 1.5 => "candidate",
        _ => "integrate",
    };

    private ApexShadowReport Assemble(
        ApexTable table,
        IReadOnlyList<SetContext> contexts,
        List<ApexPointOutcome> outcomes,
        List<ApexShadowSetCountRow> perSet,
        double buildSeconds,
        int replays,
        List<ApexShadowRunRow> shadowRows,
        List<ApexShadowRunRow> adoptionRows,
        List<ApexShadowEarlyRow> earlyRows,
        List<ApexShadowDiffRow> diffs,
        List<ApexShadowVerificationRow> verification,
        string tablePath)
    {
        var baselineSum = contexts.Sum(static context => context.Baseline.Prefix);
        var adoptedSum = adoptionRows.Sum(static row => row.Prefix);
        var realized = adoptedSum - baselineSum;
        var offline = table.Entries.Sum(static entry => entry.Delta);
        var early = earlyRows.Sum(static row => row.RealizedDelta);
        var realizedPercent = baselineSum > 0 ? realized / baselineSum * 100 : 0;
        var offlinePercent = baselineSum > 0 ? offline / baselineSum * 100 : 0;
        var earlyPercent = baselineSum > 0 ? early / baselineSum * 100 : 0;
        var verdict = Classify(realizedPercent);

        var rationale = verdict switch
        {
            "none" => $"整场采纳后实得 {realized:F1}（{realizedPercent:F3}%），低于 0.3% 效应量下限：上界不可兑现。",
            "candidate" => $"整场采纳后实得 {realized:F1}（{realizedPercent:F3}%），在 0.3%~1.5% 之间：可兑现但收益有限。",
            _ => $"整场采纳后实得 {realized:F1}（{realizedPercent:F3}%），高于 1.5%：值得接入。",
        };

        var notes = new[]
        {
            "Delta 口径：前缀威力 = ScenarioReplicaReading.PolicyWindowPotency（DamageLog 里 AtMs < prefixMs 的 Potency 之和）；百分比分母是该集整场基线前缀的三集之和。",
            "表里每一行的 Best 都是重放量出来的（把这三格按这一串打、其余交回贪心），不是离线相加的估计；Offline 那一栏才是逐点差额相加的上界。",
            "chosen 点 = 域里有绝峰箭/爆裂箭且当时真的选中了它；missed 点（域里有但选了别的）不进表。",
            "代差：apex-blast.md 的「18 点 / 9 条落 7 点」是旧产物；当前 HEAD 是 18 chosen + 6 missed，旧文 #N 是帧号、新文 #N 是施放号。",
            "影子运行不改变行为：它的决策哈希必须与基线逐位相同，否则装饰器已经改变了轨迹，读数作废。",
            "Realized 是整场采纳（命中就钉住三格、miss 回落贪心）后的前缀，后续决策点跟着变；Early 是在原轨迹上只改一个点的实得，两者不能相加。",
        };

        return new ApexShadowReport
        {
            Table = new ApexShadowTableRow
            {
                FileSchema = ApexTable.Schema,
                File = tablePath,
                Entries = table.Entries.Count,
                DistinctKeys = table.DistinctKeys,
                DistinctCoarseKeys = table.DistinctCoarseKeys,
                Duplicates = table.DuplicateKeys,
                Conflicts = table.ConflictKeys.Count,
                ConflictSamples = table.ConflictKeys.Take(8).ToArray(),
                Hash = table.Hash,
                BuildSeconds = buildSeconds,
                Replays = replays,
                PerSet = perSet.ToArray(),
                Dimensions = ApexTableKey.Dimensions.ToArray(),
            },
            Options = new ApexShadowOptionsRow
            {
                Sets = [.. _options.Sets],
                Landscape = _options.Landscape,
                PrefixMs = _options.PrefixMs,
                AdvanceSlackMs = _options.AdvanceSlackMs,
                Threads = _options.Threads,
                MaxReplays = _options.MaxReplays,
                MaxPointsPerSet = _options.MaxPointsPerSet,
                VerifyFullLength = _options.VerifyFullLength,
            },
            Baselines = contexts.Select(static context => new ApexShadowBaselineRow
            {
                Set = context.Set,
                Landscape = context.Resolution.Name,
                ScheduleFile = context.Resolution.ScheduleFile,
                ScheduleHash = context.Resolution.ScheduleHash,
                Prefix = context.Baseline.Prefix,
                Whole = context.Baseline.Whole,
                DecisionHash = $"0x{context.Baseline.DecisionHash:X16}",
                Segments = context.Baseline.Segments.Count,
                Chosen = context.Baseline.Chosen,
                Missed = context.Baseline.Missed,
                PhaseWindows = string.Join(';', context.Phase.Windows.Select(window => $"[{window.StartMs},{window.EndMs})")),
                PhaseDeclared = context.Phase.Declared,
                PhaseMismatches = context.Baseline.PhaseMismatches,
            }).ToArray(),
            Points = table.Entries.Select(entry => new ApexShadowPointRow
            {
                Set = entry.Set,
                Cast = entry.Cast,
                AtMs = entry.AtMs,
                Key = entry.Key,
                CoarseKey = entry.CoarseKey,
                Domain = entry.Domain,
                Baseline = entry.BaselinePrefix,
                Best = entry.BestPrefix,
                Delta = entry.Delta,
                Leaves = entry.LeafCount,
                Sequence = entry.SequenceToken,
                Slots = entry.SlotAtMs,
                MatchesBaseline = string.Equals(
                    entry.SequenceToken,
                    BaselineToken(contexts.First(context => string.Equals(context.Set, entry.Set, StringComparison.Ordinal)), entry.Cast),
                    StringComparison.Ordinal),
            }).ToArray(),
            Diffs = diffs.ToArray(),
            Shadow = shadowRows.ToArray(),
            Adoption = adoptionRows.ToArray(),
            Early = earlyRows.ToArray(),
            Verification = verification.ToArray(),
            Verdict = new ApexShadowVerdictRow
            {
                BaselinePrefix = baselineSum,
                AdoptedPrefix = adoptedSum,
                RealizedDelta = realized,
                RealizedPercent = realizedPercent,
                OfflineDelta = offline,
                OfflinePercent = offlinePercent,
                EarlyDelta = early,
                EarlyPercent = earlyPercent,
                Verdict = verdict,
                Rationale = rationale,
            },
            Notes = notes,
        };
    }

    // 基线在某一施放号起的连续三格令牌（与 ApexTableEntry.SequenceToken 同格式）。
    private static string BaselineToken(SetContext context, int cast)
    {
        if (cast + 2 >= context.Baseline.Segments.Count)
            return "";
        var parts = new string[3];
        for (var slot = 0; slot < 3; slot++)
        {
            var selected = context.Baseline.Segments[cast + slot].Selected;
            if (selected is null)
                return "";
            var action = selected.Value.Action;
            parts[slot] = $"{DeviationExperiment.ActionToken(selected.Value.Catalog)}@{DeviationExperiment.TargetToken(in action)}";
        }

        return string.Join(">", parts);
    }

    private sealed record BaselineMeasure(
        double Prefix,
        ulong DecisionHash,
        double Whole,
        IReadOnlyList<ApexCastSegment> Segments,
        int Chosen,
        int Missed,
        int PhaseMismatches);

    private sealed class SetContext
    {
        public required string Set { get; init; }

        public required FflogsReferenceSequence Parse { get; init; }

        public required LandscapeResolution Resolution { get; init; }

        public required BattlePhaseTable Phase { get; init; }

        public required BaselineMeasure Baseline { get; init; }
    }
}
