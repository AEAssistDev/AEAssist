using System.Globalization;

using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze gene-miner` 的流程：ledger 回放 → 模式挖掘与终态分类 → 候选分类 → 逐候选配对验证 →
/// 包装器等价性对照 → 诊断档（强制 weave-order）→ 视野对照 → 汇总读数。
///
/// <para>
/// ledger 来自 <see cref="PriorityModelExperiment"/> 的同一条链（车道 `Gcd+Ogcd`，也就是
/// `analyze priority-model --rollout-lanes=Gcd+Ogcd` 的主 ledger），所以"模式是从哪来的"只有一处答案；
/// 本类不重跑世界、不重算期望，只做聚合与配对。唯一的例外是视野对照：它必须换 horizon 再回放一遍 ledger，
/// 那是"这批模式是不是视野伪影"的唯一判据。
/// </para>
/// <para>
/// 配对覆盖 `EpisodeScenarios.Selection()` 五场（木桩 + 关爆发 + 关 DoT + 禁用 + 窗口 lindwurm），
/// 外加 ledger 自己那条轴（ledger 跑的是某个副本时）：ledger 里的先后之争只在那条轴的时间结构里出现。
/// </para>
/// </summary>
internal sealed class GeneMinerExperiment
{
    // 配对用的 episode 口径：与 `eval` 的默认一致（150 秒、100 ms 步长、每步两次求值、不起手 plan）。
    private const int EpisodeDurationMs = 150_000;
    private const int EpisodeStepMs = 100;
    private const int EpisodeEvaluationsPerStep = 2;

    // 诊断档的上限：放宽支持度后能翻出的候选远多于验收档，取够证明"包装器会改口"就停。
    private const int DiagnosticPool = 64;

    private readonly GeneMinerOptions _options;
    private readonly Action<string> _log;

    /// <summary>按参数面造一次实验。</summary>
    /// <param name="options">参数。</param>
    /// <param name="log">进度输出（默认丢弃）。</param>
    public GeneMinerExperiment(GeneMinerOptions options, Action<string>? log = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _log = log ?? (_ => { });
    }

    /// <summary>跑完整条流程。</summary>
    public GeneMinerReport Run()
    {
        var main = Replay(GeneMinerOptions.MainHorizon);
        var ledger = main.Ledger;
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"ledger entries={ledger.Count} scored={ledger.ScoredCount} unscored={ledger.UnscoredCount} "
            + $"negatives={ledger.Negatives} lanes={main.LedgerReport.Rollout.Lanes}"));

        var fates = Fates(main.Patterns, _options.MinSupport);
        var gated = new List<GenePattern>(fates.Count);
        foreach (var fate in fates)
        {
            // 过门 = 可执行的（Passing）与过门但没机制的（NotExecutable）两类：两者都要交给
            // 候选分类器，后者才会在报告第三节单独列出。
            if (fate.Status is GenePatternStatus.Passing or GenePatternStatus.NotExecutable)
                gated.Add(fate.Pattern);
        }

        var executable = 0;
        foreach (var fate in fates)
        {
            if (fate.Status == GenePatternStatus.Passing)
                executable++;
        }

        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"patterns raw={fates.Count} gated={gated.Count} passing={executable} "
            + $"minSupport={_options.MinSupport} minMeanRegret={_options.MinMeanRegret:0.###}"));

        var set = GeneCandidateBuilder.Build(gated, _options.MaxCandidates);
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"candidates={set.Candidates.Count} needsMechanism={set.Mechanisms.Count} "
            + $"noDifference={set.NoDifference} dropped={set.Dropped}"));

        var scenes = PairingScenes(main.LedgerReport.Landscape, out var axisScene);
        var pairing = new GenePairing(new EpisodeOptions(
            EpisodeDurationMs,
            EpisodeStepMs,
            EpisodeEvaluationsPerStep,
            PerturbSeed: _options.PerturbSeed),
            axisScene);

        var baselines = new EpisodeResult[scenes.Length];
        for (var index = 0; index < scenes.Length; index++)
        {
            baselines[index] = pairing.RunBaseline(scenes[index]);
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline scene={scenes[index].Name} objective={baselines[index].ObjectiveValue:0.##}"));
        }

        // 包装器等价性对照：装上包装器、参数为空，六场读数应与无基因臂逐位相同。
        var control = pairing.RunControl(scenes, baselines);
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"control scenes={control.Scenes} differences={control.Differences} applied={control.Applied} "
            + $"equivalent={control.Equivalent}"));

        var reports = new List<GeneCandidateReport>(set.Candidates.Count);
        foreach (var candidate in set.Candidates)
        {
            var pair = pairing.Run(candidate, scenes, baselines);
            reports.Add(new GeneCandidateReport(candidate.Id, candidate, pair));
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"candidate={candidate.Id} kind={candidate.KindName} accepted={pair.Accepted} "
                + $"inert={pair.Inert} applied={pair.Applied} "
                + $"aggregate={pair.AggregatePercent:+0.000%;-0.000%;0.000%} worst={pair.WorstDelta:0.#}"));
        }

        var diagnostics = Diagnostics(main.Patterns, pairing, scenes, baselines);
        var horizons = Horizons(main.Patterns, set.Mechanisms);

        return new GeneMinerReport(
            _options.Set,
            main.LedgerReport.Rank,
            main.LedgerReport.Landscape,
            main.LedgerReport.DurationMs,
            _options.MinSupport,
            _options.MinMeanRegret,
            _options.TopPatterns,
            _options.MaxCandidates,
            _options.Horizons,
            _options.DiagnosticCandidates,
            _options.PerturbSeed,
            ledger.Count,
            ledger.ScoredCount,
            ledger.UnscoredCount,
            CountLane(ledger, "gcd"),
            CountLane(ledger, "ogcd"),
            ledger.TotalRegret,
            ledger.Negatives,
            fates,
            reports,
            set.Mechanisms,
            diagnostics,
            horizons,
            control,
            set.Dropped,
            axisScene,
            scenes.Select(static scene => scene.Name).ToArray());
    }

    // 一次 ledger 回放 + 挖模式：视野对照要换 horizon 再跑，所以这条链做成可重入的一档。
    private (PriorityModelReport LedgerReport, PriorityRegretLedger Ledger, IReadOnlyList<GenePattern> Patterns) Replay(
        int horizon)
    {
        var report = new PriorityModelExperiment(_options.ToPriorityModelOptions(horizon)).Run();
        return (report, report.Rollout.Ledger, GenePatternMiner.Mine(report.Rollout.Ledger));
    }

    // 每条模式的终态。顺序就是判据顺序：零差异 → 不可评 → 平均悔值 → 支持度 → 不可执行 → 过门。
    // 一条模式只落一个终态，所以各终态的条数相加必须等于模式总数（报告的漏斗就是这条恒等式）。
    private IReadOnlyList<GenePatternFate> Fates(IReadOnlyList<GenePattern> patterns, int minSupport)
    {
        var fates = new List<GenePatternFate>(patterns.Count);
        foreach (var pattern in patterns)
        {
            var draft = GeneCandidateBuilder.Classify(pattern);
            var status = FateOf(pattern, draft, minSupport);
            fates.Add(new GenePatternFate(pattern, status, draft));
        }

        return fates;
    }

    private GenePatternStatus FateOf(GenePattern pattern, GeneDraft? draft, int minSupport)
    {
        if (string.Equals(pattern.GreedyKey, pattern.BestKey, StringComparison.Ordinal))
            return GenePatternStatus.NoDifference;
        if (pattern.ScoredCount == 0)
            return GenePatternStatus.Unscored;
        if (!(pattern.MeanRegret > _options.MinMeanRegret))
            return GenePatternStatus.Mean;
        if (pattern.ScoredCount < minSupport)
            return GenePatternStatus.Support;
        return draft is null ? GenePatternStatus.NotExecutable : GenePatternStatus.Passing;
    }

    // 诊断档：把支持度门放到 1，只取 weave-order 候选，强行让包装器改口。
    // 验收档在默认门槛下可能一个 weave-order 候选都没有（ledger 里能到 5 条的模式集中在 GCD 车道），
    // 那样包装器路径一次都不会执行——"没测到"会被读成"没用"。这一档就是补这条证据。
    private IReadOnlyList<GeneCandidateReport> Diagnostics(
        IReadOnlyList<GenePattern> patterns,
        GenePairing pairing,
        IReadOnlyList<EpisodeScenario> scenes,
        IReadOnlyList<EpisodeResult> baselines)
    {
        if (_options.DiagnosticCandidates <= 0)
            return [];

        var relaxed = new List<GenePattern>(patterns.Count);
        foreach (var fate in Fates(patterns, minSupport: 1))
        {
            if (fate.Status == GenePatternStatus.Passing)
                relaxed.Add(fate.Pattern);
        }

        var pool = GeneCandidateBuilder.Build(relaxed, Math.Max(DiagnosticPool, relaxed.Count));
        var weave = new List<GeneCandidate>(_options.DiagnosticCandidates);
        foreach (var candidate in pool.Candidates)
        {
            if (candidate.Kind != GeneCandidateKind.WeaveOrder)
                continue;
            weave.Add(candidate);
            if (weave.Count >= _options.DiagnosticCandidates)
                break;
        }

        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"diagnostics pool={pool.Candidates.Count} weaveOrder={weave.Count} "
            + $"minSupport=1 candidates={_options.DiagnosticCandidates}"));

        var reports = new List<GeneCandidateReport>(weave.Count);
        for (var index = 0; index < weave.Count; index++)
        {
            var id = string.Create(CultureInfo.InvariantCulture, $"D{index + 1:00}");
            var pair = pairing.Run(weave[index], scenes, baselines);
            reports.Add(new GeneCandidateReport(id, weave[index], pair));
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"diagnostic={id} parameter={weave[index].Parameter} applied={pair.Applied} "
                + $"inert={pair.Inert} accepted={pair.Accepted} "
                + $"aggregate={pair.AggregatePercent:+0.000%;-0.000%;0.000%} worst={pair.WorstDelta:0.#}"));
        }

        return reports;
    }

    // 视野对照：等机制的模式在各档 horizon 上还在不在、悔值还剩多少。
    // 行 = 每条等机制模式的模式键 + 一行 "gcd dot>*" 合计（那是这批模式占大头的族对）。
    private IReadOnlyList<GeneHorizonRow> Horizons(
        IReadOnlyList<GenePattern> mainPatterns,
        IReadOnlyList<GeneCandidate> mechanisms)
    {
        var horizons = _options.Horizons;
        if (horizons.Count <= 1)
            return [];

        var byHorizon = new Dictionary<int, IReadOnlyList<GenePattern>>(horizons.Count) { [horizons[0]] = mainPatterns };
        for (var index = 1; index < horizons.Count; index++)
        {
            var replay = Replay(horizons[index]);
            byHorizon[horizons[index]] = replay.Patterns;
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"horizon-check horizon={horizons[index]} entries={replay.Ledger.Count} "
                + $"scored={replay.Ledger.ScoredCount} patterns={replay.Patterns.Count}"));
        }

        var keys = new List<string>(mechanisms.Count);
        foreach (var mechanism in mechanisms)
        {
            var key = mechanism.Evidence[0].Key;
            if (!keys.Contains(key, StringComparer.Ordinal))
                keys.Add(key);
        }

        var rows = new List<GeneHorizonRow>(keys.Count + 1);
        foreach (var key in keys)
            rows.Add(new GeneHorizonRow(key, Points(byHorizon, horizons, key)));

        rows.Add(new GeneHorizonRow(BuildDotSummaryKey(), Points(byHorizon, horizons, dotSummary: true)));
        return rows;
    }

    /// <summary>合计行的键：GCD 车道上"贪心打的是 DoT 族"这一整类模式。</summary>
    public static string BuildDotSummaryKey() => "gcd dot>*";

    // 一条键在各档 horizon 上的读数；合计行按"车道 gcd + 贪心族 dot"汇总。
    private static IReadOnlyList<GeneHorizonPoint> Points(
        Dictionary<int, IReadOnlyList<GenePattern>> byHorizon,
        IReadOnlyList<int> horizons,
        string? key = null,
        bool dotSummary = false)
    {
        var points = new List<GeneHorizonPoint>(horizons.Count);
        foreach (var horizon in horizons)
        {
            var patterns = byHorizon[horizon];
            var support = 0;
            var total = 0d;
            var matched = false;
            foreach (var pattern in patterns)
            {
                var hit = dotSummary
                    ? string.Equals(pattern.Lane, "gcd", StringComparison.Ordinal)
                      && pattern.GreedyFamily == GeneFamily.Dot
                    : string.Equals(pattern.Key, key, StringComparison.Ordinal);
                if (!hit)
                    continue;
                matched = true;
                support += pattern.ScoredCount;
                if (!double.IsNaN(pattern.TotalRegret))
                    total += pattern.TotalRegret;
            }

            points.Add(new GeneHorizonPoint(horizon, support, matched ? total : double.NaN));
        }

        return points;
    }

    // 配对场景 = Selection 五场 + ledger 自己跑的那条轴（ledger 是某个副本时）。
    // 为什么必须加这一场：ledger 里"同一 GCD 内两发同时可用"的先后之争只在那个轴的时间结构里出现，
    // 五场都不含它时，weave-order 类基因会一次都不触发，配对读数只能记「无效」——那是覆盖问题，
    // 不是基因问题，混在一起会把"没测到"读成"没用"。
    private static EpisodeScenario[] PairingScenes(string landscape, out string? axisScene)
    {
        axisScene = null;
        var selection = EpisodeScenarios.Selection();
        foreach (var reference in EpisodeScenarios.Reference())
        {
            if (!string.Equals(reference.Name, landscape, StringComparison.Ordinal))
                continue;
            foreach (var scene in selection)
            {
                if (string.Equals(scene.Name, reference.Name, StringComparison.Ordinal))
                    return selection;
            }

            axisScene = reference.Name;
            return [.. selection, reference];
        }

        return selection;
    }

    private static int CountLane(PriorityRegretLedger ledger, string lane)
    {
        var count = 0;
        foreach (var entry in ledger.Entries)
        {
            if (string.Equals(entry.Lane, lane, StringComparison.Ordinal))
                count++;
        }

        return count;
    }
}
