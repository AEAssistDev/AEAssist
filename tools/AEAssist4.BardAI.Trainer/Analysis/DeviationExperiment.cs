using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// M4 单点偏离实验：用「基线轨迹 + 逐点强制替代 + 重放读前缀威力」回答
/// 「单步贪心在每一类决策上是不是已经最优，差多少」。
///
/// <para>
/// 流程固定为四步：① 默认策略跑一遍并录制每一格；② 同一条轨迹再跑一遍，证明基线逐位相同、
/// 录制包装不改行为；③ 从 <c>[0, prefixMs)</c> 的轨迹里按类别等距抽样，每点按 Gain 取前若干个替代；
/// ④ 逐点强制重放<b>副本原长</b>，用 <c>[0, prefixMs)</c> 的前缀威力做差——前缀读的是
/// <see cref="ScenarioRunner"/> 的 <c>PolicyWindowPotency</c>，与 `eval scenario --window` 同一个字段。
/// </para>
/// <para>
/// 前缀而不是整场，是因为初期只验证前 170 秒；但绝不能把重放在 170 秒处截断——
/// 那会让「战斗快结束了」的判据在末尾提前触发，量到的偏差就成了截断的产物。
/// </para>
/// </summary>
internal sealed class DeviationExperiment
{
    // 仓库噪声线：正 delta 超过这个百分比才算「显著」；与判定规则共用同一常量。
    private const double NoiseLinePercent = DeviationRules.NoiseLinePercent;

    private readonly DeviationOptions _options;
    private readonly Dictionary<string, SetPlan> _plans = new(StringComparer.Ordinal);

    /// <summary>构造。</summary>
    public DeviationExperiment(DeviationOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>跑完整套测量并写出 JSON 与 Markdown 报告。</summary>
    public DeviationReport Run()
    {
        var watch = Stopwatch.StartNew();
        var prefixMs = _options.PrefixMs;
        var profileHash = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);

        var baselines = new List<BaselineRow>();
        foreach (var set in DistinctSets())
        {
            var plan = MeasureBaseline(set, prefixMs);
            _plans[set] = plan;
            baselines.Add(plan.Baseline);
        }

        AllocateBudget();
        var items = _plans.Values.SelectMany(plan => plan.Items).ToList();
        var outcomes = Execute(items, prefixMs);
        var verification = SpotCheck(items, prefixMs);
        var identity = IdentityCheck(items, prefixMs);
        var failed = identity.FirstOrDefault(row => !row.Identical);
        if (failed is not null)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"forcing the baseline choice at {failed.Set} {failed.Lane}#{failed.LaneIndex} did not reproduce the baseline: "
                + $"prefix {failed.FirstPotency:0.##} vs {failed.SecondPotency:0.##}, hash {failed.FirstHash} vs {failed.SecondHash}."));
        }

        verification = verification with
        {
            BaselineTwiceIdentical = baselines.All(row => row.Deterministic),
            WrapperMatchesDefault = baselines.All(row => row.WrapperMatchesDefault),
            IdentityChecks = identity.Count,
            IdentityChecksExact = identity.All(row => row.Identical),
            IdentityRows = identity,
            ForceExact = outcomes.Count(outcome => outcome.ForceApplied && !outcome.ForceApproximated && !outcome.ForceMissed),
            ForceApproximated = outcomes.Count(outcome => outcome.ForceApproximated),
            ForceMissed = outcomes.Count(outcome => outcome.ForceMissed),
        };
        watch.Stop();

        var report = Build(
            baselines,
            outcomes,
            verification,
            profileHash,
            prefixMs,
            items.Count,
            watch.Elapsed.TotalSeconds);
        return report;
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

    // 基线：默认策略一遍 + 录制包装两遍；三者的决策哈希与威力必须完全一致。
    private SetPlan MeasureBaseline(string set, long prefixMs)
    {
        var parse = LoadParse(set);
        var landscape = ResolveLandscape(set, parse);
        var scale = landscape.Scale;

        // 前缀威力不再由本工具自己求和：把 `--prefix-ms` 原样交给 `ScenarioRunner`，读它为
        // `eval scenario --window` 算出的那个字段——同一场、同一副本、同一个数。
        var windowMs = DeviationPrefix.Window(prefixMs);
        var defaultReading = ScenarioRunner.Run(parse, set, landscape: scale, windowMs: windowMs);
        var defaultPrefix = DeviationPrefix.Of(defaultReading);

        var recorder = new RecordingPolicy(new GreedyPolicy());
        var recordedReading = ScenarioRunner.Run(
            parse,
            set,
            policy: recorder,
            landscape: scale,
            windowMs: windowMs);
        var recordedPrefix = DeviationPrefix.Of(recordedReading);

        var repeatReading = ScenarioRunner.Run(
            parse,
            set,
            policy: new RecordingPolicy(new GreedyPolicy()),
            landscape: scale,
            windowMs: windowMs);
        var repeatPrefix = DeviationPrefix.Of(repeatReading);

        var error = defaultReading.Error ?? recordedReading.Error ?? repeatReading.Error;
        if (error is not null)
            throw new InvalidDataException($"baseline replay failed for set '{set}': {error}");

        var deterministic = SameReading(recordedReading, recordedPrefix, repeatReading, repeatPrefix);
        var wrapperMatchesDefault = SameReading(recordedReading, recordedPrefix, defaultReading, defaultPrefix);
        if (!deterministic)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline is not deterministic for set '{set}': hash {recordedReading.DecisionHash:X16} vs {repeatReading.DecisionHash:X16}, "
                + $"potency {recordedReading.PolicyPotency:0.##} vs {repeatReading.PolicyPotency:0.##}."));
        }

        if (!wrapperMatchesDefault)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"recording wrapper changes behaviour for set '{set}': default hash {defaultReading.DecisionHash:X16}, "
                + $"recorded hash {recordedReading.DecisionHash:X16}; default potency {defaultReading.PolicyPotency:0.##}, "
                + $"recorded potency {recordedReading.PolicyPotency:0.##}."));
        }

        var items = DeviationSampling.Plan(
            set,
            parse.Rank,
            recorder.Records,
            _options.MaxPoints,
            _options.MaxCandidates,
            prefixMs);

        var baseline = new BaselineRow
        {
            Set = set,
            Rank = parse.Rank,
            DurationMs = parse.DurationMs,
            PolicyPotency = recordedReading.PolicyPotency,
            PrefixPotency = recordedPrefix,
            ReferencePotency = recordedReading.ReferencePotency,
            Ratio = recordedReading.Ratio,
            DecisionHash = Hash(recordedReading.DecisionHash),
            GcdSubmissions = recordedReading.GcdSubmissions,
            OgcdSubmissions = recordedReading.OgcdSubmissions,
            NoneChoices = recordedReading.NoneChoices,
            RecordedDecisions = recorder.Records.Count,
            Deterministic = deterministic,
            WrapperMatchesDefault = wrapperMatchesDefault,
            DefaultDecisionHash = Hash(defaultReading.DecisionHash),
            DefaultPolicyPotency = defaultReading.PolicyPotency,
        };

        return new SetPlan
        {
            Set = set,
            Parse = parse,
            Scale = scale,
            Landscape = landscape,
            Baseline = baseline,
            BaselinePrefix = recordedPrefix,
            Items = items,
        };
    }

    // 两次重放的「同一性」：决策哈希 + 整场威力 + 前缀威力都必须逐位相同。
    private static bool SameReading(
        ScenarioReplicaReading left,
        double leftPrefix,
        ScenarioReplicaReading right,
        double rightPrefix) =>
        left.DecisionHash == right.DecisionHash
        && Math.Abs(left.PolicyPotency - right.PolicyPotency) < 1e-9
        && Math.Abs(leftPrefix - rightPrefix) < 1e-9;

    // 预算按各集待测条数比例分配，余数逐集补齐；每集至少留一条。
    private void AllocateBudget()
    {
        var plans = _plans.Values.ToList();
        var total = plans.Sum(plan => plan.Items.Count);
        if (total == 0)
            return;

        var budget = Math.Min(Math.Max(_options.MaxReplays, 1), total);
        var shares = plans.Select(plan => (int)((long)budget * plan.Items.Count / total)).ToArray();
        for (var index = 0; index < plans.Count; index++)
        {
            if (shares[index] == 0 && plans[index].Items.Count > 0)
                shares[index] = 1;
        }

        var assigned = shares.Sum();
        var cursor = 0;
        while (assigned < budget && cursor < plans.Count * total)
        {
            var index = cursor % plans.Count;
            if (shares[index] < plans[index].Items.Count)
            {
                shares[index]++;
                assigned++;
            }

            cursor++;
        }

        for (var index = 0; index < plans.Count; index++)
            plans[index].Items = plans[index].Items.Take(shares[index]).ToList();
    }

    // 全部强制重放一次，结果按计划顺序落数组（与线程调度无关）。
    private DeviationOutcome[] Execute(List<DeviationWorkItem> items, long prefixMs)
    {
        var outcomes = new DeviationOutcome[items.Count];
        var parallelism = Math.Clamp(_options.Threads, 1, Math.Max(1, Environment.ProcessorCount));
        Parallel.For(
            0,
            items.Count,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism },
            index => outcomes[index] = Replay(_plans[items[index].Set], items[index], prefixMs));
        return outcomes;
    }

    // 单次强制重放：只改一格，其余照默认策略。
    private static DeviationOutcome Replay(SetPlan plan, DeviationWorkItem item, long prefixMs)
    {
        var forced = new ForcedPolicy(new GreedyPolicy(), item.Point.Lane, item.Point.LaneIndex, item.Forced);
        var watch = Stopwatch.StartNew();
        try
        {
            var reading = ScenarioRunner.Run(
                plan.Parse,
                plan.Set,
                policy: forced,
                landscape: plan.Scale,
                windowMs: DeviationPrefix.Window(prefixMs));

            if (reading.Error is not null)
            {
                return new DeviationOutcome(
                    item, plan.BaselinePrefix, double.NaN, double.NaN, reading, reading.Error,
                    forced.Applied, forced.Approximated, forced.Missed, watch.Elapsed.TotalSeconds);
            }

            return new DeviationOutcome(
                item, plan.BaselinePrefix, DeviationPrefix.Of(reading), reading.PolicyPotency, reading, null,
                forced.Applied, forced.Approximated, forced.Missed, watch.Elapsed.TotalSeconds);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new DeviationOutcome(
                item, plan.BaselinePrefix, double.NaN, double.NaN, null, exception.Message,
                forced.Applied, forced.Approximated, forced.Missed, watch.Elapsed.TotalSeconds);
        }
    }

    // 「强制回原选择」对照：把被选中的那个候选当作偏离目标再跑一遍，结果必须与基线逐位相同。
    // 这是整条测量链的自证：命中判据、重放、前缀口径三者只要有一处偏移，这里就会非零。
    private List<SpotCheckRow> IdentityCheck(List<DeviationWorkItem> items, long prefixMs)
    {
        var rows = new List<SpotCheckRow>();
        var picks = items
            .Where(item => item.Point.HasSelection)
            .GroupBy(item => item.Set, StringComparer.Ordinal)
            .Select(group => group.First())
            .Take(2);

        foreach (var item in picks)
        {
            var plan = _plans[item.Set];
            var identityItem = item with { Forced = item.Point.Selected };
            var outcome = Replay(plan, identityItem, prefixMs);
            var hash = outcome.Reading is null ? string.Empty : Hash(outcome.Reading.DecisionHash);
            var identical = outcome.Reading is not null
                && Math.Abs(outcome.DeviatedPrefixPotency - plan.BaselinePrefix) < 1e-9
                && string.Equals(hash, plan.Baseline.DecisionHash, StringComparison.Ordinal);
            rows.Add(new SpotCheckRow
            {
                Set = item.Set,
                Lane = LaneToken(item.Point.Lane),
                LaneIndex = item.Point.LaneIndex,
                AtMs = item.Point.NowMs,
                Action = ActionToken(item.Point.Selected.Catalog),
                FirstPotency = outcome.DeviatedPrefixPotency,
                SecondPotency = plan.BaselinePrefix,
                FirstHash = hash,
                SecondHash = plan.Baseline.DecisionHash,
                Identical = identical,
            });
        }

        return rows;
    }

    // 偏离可复现性抽查：取计划里的首尾两条，各再跑一遍，比较前缀威力与决策哈希。
    private VerificationRow SpotCheck(List<DeviationWorkItem> items, long prefixMs)
    {
        var rows = new List<SpotCheckRow>();
        var picks = new List<DeviationWorkItem>();
        if (items.Count > 0)
            picks.Add(items[0]);
        if (items.Count > 1)
            picks.Add(items[^1]);

        foreach (var item in picks)
        {
            var plan = _plans[item.Set];
            var first = Replay(plan, item, prefixMs);
            var second = Replay(plan, item, prefixMs);
            var identical = first.Reading is not null
                && second.Reading is not null
                && first.Reading.DecisionHash == second.Reading.DecisionHash
                && Math.Abs(first.DeviatedPrefixPotency - second.DeviatedPrefixPotency) < 1e-9;
            rows.Add(new SpotCheckRow
            {
                Set = item.Set,
                Lane = LaneToken(item.Point.Lane),
                LaneIndex = item.Point.LaneIndex,
                AtMs = item.Point.NowMs,
                Action = ActionToken(item.Forced.Catalog),
                FirstPotency = first.DeviatedPrefixPotency,
                SecondPotency = second.DeviatedPrefixPotency,
                FirstHash = first.Reading is null ? string.Empty : Hash(first.Reading.DecisionHash),
                SecondHash = second.Reading is null ? string.Empty : Hash(second.Reading.DecisionHash),
                Identical = identical,
            });
        }

        return new VerificationRow
        {
            SpotChecks = rows.Count,
            SpotChecksIdentical = rows.All(row => row.Identical),
            Rows = rows,
        };
    }

    // 汇总成报告：逐集分类表、跨集分类表、逐点明细。
    private DeviationReport Build(
        List<BaselineRow> baselines,
        DeviationOutcome[] outcomes,
        VerificationRow verification,
        string profileHash,
        long prefixMs,
        int plannedReplays,
        double elapsedSeconds)
    {
        var planList = _plans.Values.ToList();
        var perSetCategories = new List<CategoryRow>();
        foreach (var plan in planList)
        {
            foreach (var category in DeviationCategory.Order)
            {
                perSetCategories.Add(BuildCategoryRow(
                    plan.Set, category, outcomes.Where(outcome => outcome.Item.Set == plan.Set).ToList()));
            }
        }

        var overallCategories = DeviationCategory.Order
            .Select(category => BuildCategoryRow("all", category, outcomes.ToList()))
            .ToList();

        var points = outcomes
            .GroupBy(outcome => (outcome.Item.Set, outcome.Item.Point.Lane, outcome.Item.Point.LaneIndex))
            .OrderBy(group => group.Key.Set, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Lane)
            .ThenBy(group => group.Key.LaneIndex)
            .Select(group => BuildPointRow(group.ToList()))
            .ToList();

        var songSwitchPoints = points.Count(point => point.Category == DeviationCategory.SongSwitch);
        var notes = new List<string>
        {
            "前缀威力的口径 = `Scope=DamageLog` 的威力（`DiagnosticDamageEvent.Potency`，世界的原始威力；快照乘算与暴击/直击不在这个字段里），与 `eval scenario` 的 `WindowRatio` 同源——读的是同一个 `PolicyWindowPotency` 字段。",
            "前缀只累计 `AtMs < prefixMs` 的伤害事件；重放本身始终跑副本原长。",
            "判定规则：① 超噪声条数 ≥ 该类偏离次数的 5%；② 跨集同向（至少两集最大 delta 同号且都超噪声）；③ 样本量 ≥ 3 个决策点；三条同时满足才判「需要精确解」。逐集行只报读数，不单独判定。",
            "逐类重放次数与墙钟只统计偏离重放（含失败），不含 3 集 × 3 遍基线、抽查与身份对照；18 线程并行下逐类墙钟之和大于整次墙钟。",
            "schema 为 m4-deviation-v3：前缀威力改读 `ScenarioRunner` 的 `PolicyWindowPotency`（与 `eval scenario --window` 同一字段），工具内自带的那份 `DamageLog` 求和已删除。v2 与 v3 的读数逐位相同——这是口径统一的证据，不是「什么也没改」：v3 之后两个工具不可能再各自演化。",
            "偏离候选按即时 Gain 从高到低取前 N 个非选中项；并列时按目录序号、再按域内下标定序。",
            songSwitchPoints == 0
                ? "歌曲切换全部由 BardScheduleArbiter.TryForce 在策略被问之前直接交出：该类为 0 是架构事实，不是缺测。"
                : string.Create(CultureInfo.InvariantCulture, $"歌曲切换大多由 BardScheduleArbiter.TryForce 在策略之前直接交出；只有开场首曲等少数由策略选择，所以 song-switch 类共 {songSwitchPoints} 个点（每集 1 个）。"),
            "正 delta = 基线在该点局部最优但全局不优；负或零 = 该点已经最优。",
            "copies=1：每集取按 Rank 升序的第一条 parse，与 eval scenario --copies=1 一致。",
            "proc 时点来自 DeclareProcScript(parse.Actions)：偏离歌或 oGCD 顺序不会像真机那样移动 proc 流，歌相关 delta 是模型读数、不是对真机循环的裁定。",
        };
        if (points.Count > 0 && points.All(point => !point.BurstWindowKnown))
        {
            notes.Add("所有采样点的 BurstWindowKnown 都是 false：世界没有报爆发窗，planner 按窗开着处理，因此全部 GCD 都归入 burst-gcd，filler-gcd 结构性为 0。");
        }

        return new DeviationReport
        {
            GeneratedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            Command = CommandLine(),
            AllowResearch = _options.AllowResearch,
            Set = string.Join(',', planList.Select(plan => plan.Set)),
            Sets = planList.Select(plan => plan.Set).ToList(),
            LandscapeRequest = _options.Landscape,
            Landscapes = planList.Select(plan => new LandscapeRow
            {
                Set = plan.Set,
                Landscape = plan.Landscape.Name,
                ScheduleFile = plan.Landscape.ScheduleFile is null ? null : RepositoryPath.Display(plan.Landscape.ScheduleFile),
                ScheduleHash = plan.Landscape.ScheduleHash,
                ScheduleLengthMs = plan.Scale.Schedule.LengthMs,
                DurationMs = plan.Parse.DurationMs,
                DotPhaseMs = plan.Scale.DotPhaseMs,
            }).ToList(),
            Copies = 1,
            ProfileId = TrainingWorld.Profile.Id,
            ProfileHash = profileHash,
            PrefixMs = prefixMs,
            PrefixDefinition = prefixMs > 0
                ? "ScenarioReplicaReading.PolicyWindowPotency: DamageLog event potency summed over AtMs < prefixMs "
                  + "(same field eval scenario --window reports); replay length is the full parse duration"
                : "ScenarioReplicaReading.PolicyPotency: whole-fight DamageLog potency sum",
            NoiseLinePercent = NoiseLinePercent,
            MaxPointsPerCategory = _options.MaxPoints,
            MaxCandidatesPerPoint = _options.MaxCandidates,
            MaxReplays = _options.MaxReplays,
            PlannedReplays = plannedReplays,
            TotalReplays = planList.Count * 3 + plannedReplays + verification.SpotChecks * 2 + verification.IdentityChecks,
            ElapsedSeconds = elapsedSeconds,
            Threads = _options.Threads,
            Baselines = baselines,
            OverallCategories = overallCategories,
            Categories = perSetCategories,
            Points = points,
            Verification = verification,
            Notes = notes,
        };
    }

    // 一个类别的读数；同一套计算既用于逐集行，也用于跨集合并行。
    private CategoryRow BuildCategoryRow(
        string set,
        string category,
        IReadOnlyList<DeviationOutcome> outcomes)
    {
        var categoryOutcomes = outcomes
            .Where(outcome => outcome.Item.Category == category)
            .ToList();
        // 重放失败的点 Reading 非空但 Delta 是 NaN，统计时必须剔除，否则会污染最大值与中位数。
        var relevant = categoryOutcomes.Where(outcome => !double.IsNaN(outcome.Delta)).ToList();
        var deltas = relevant.Select(outcome => outcome.Delta).ToList();
        var percents = relevant.Select(outcome => outcome.DeltaPercent).ToList();
        var points = relevant
            .Select(outcome => (outcome.Item.Point.Lane, outcome.Item.Point.LaneIndex))
            .Distinct()
            .Count();
        var positive = relevant.Count(outcome => outcome.Delta > 0d);
        var aboveNoise = relevant.Count(outcome => outcome.DeltaPercent > DeviationRules.NoiseLinePercent);

        // 规则②的逐集证据：每集取自己的最大 delta；只有跨集行才可能凑出「至少两集」。
        var setMaxima = categoryOutcomes
            .Where(outcome => !double.IsNaN(outcome.Delta))
            .GroupBy(outcome => outcome.Item.Set, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.MaxBy(outcome => outcome.Delta)!)
            .Select(outcome => new CategorySetMaxRow
            {
                Set = outcome.Item.Set,
                MaxDelta = outcome.Delta,
                MaxDeltaPercent = outcome.DeltaPercent,
                AboveNoise = outcome.DeltaPercent > DeviationRules.NoiseLinePercent,
            })
            .ToList();
        var crossSetSameSign = DeviationRules.SameSignAcrossSets(setMaxima);
        var ruleOne = DeviationRules.PassesAboveNoiseShare(aboveNoise, relevant.Count);
        var ruleThree = points >= DeviationRules.MinimumPoints;

        string? note = null;
        if (points == 0 && category == DeviationCategory.SongSwitch)
            note = "no policy decision to deviate: due songs are forced by the scheduler";

        return new CategoryRow
        {
            Set = set,
            Category = category,
            Label = DeviationCategory.Label(category),
            PointsTested = points,
            DeviationTests = relevant.Count,
            PositiveDeltas = positive,
            AboveNoise = aboveNoise,
            AboveNoisePercent = DeviationRules.AboveNoiseShare(aboveNoise, relevant.Count),
            SetMaxima = setMaxima,
            CrossSetSameSign = crossSetSameSign,
            RuleAboveNoiseShare = ruleOne,
            RuleCrossSetSameSign = crossSetSameSign,
            RuleEnoughPoints = ruleThree,
            Replays = categoryOutcomes.Count,
            WallClockSeconds = categoryOutcomes.Sum(outcome => outcome.ElapsedSeconds),
            MaxDelta = deltas.Count == 0 ? double.NaN : deltas.Max(),
            MaxDeltaPercent = percents.Count == 0 ? double.NaN : percents.Max(),
            MedianDelta = Median(deltas),
            MedianDeltaPercent = Median(percents),
            MeanDelta = deltas.Count == 0 ? double.NaN : deltas.Average(),
            MinDelta = deltas.Count == 0 ? double.NaN : deltas.Min(),
            NeedsSearch = DeviationRules.NeedsSearch(points, aboveNoise, relevant.Count, crossSetSameSign),
            Note = note,
        };
    }

    // 一个决策点的明细：候选全表 + 本点被测的偏离。
    private static PointRow BuildPointRow(IReadOnlyList<DeviationOutcome> outcomes)
    {
        var first = outcomes[0];
        var point = first.Item.Point;
        var selected = point.HasSelection ? point.Selected : default;
        var candidates = new List<CandidateRow>(point.Candidates.Length);
        for (var index = 0; index < point.Candidates.Length; index++)
        {
            var candidate = point.Candidates[index];
            candidates.Add(new CandidateRow
            {
                Action = ActionToken(candidate.Catalog),
                ActionId = candidate.Action.ActionId,
                Target = TargetToken(candidate.Action),
                Gain = candidate.Gain,
                Coverage = candidate.Coverage,
                Selected = index == point.SelectedIndex,
            });
        }

        var deviations = outcomes
            .OrderBy(outcome => outcome.Item.Depth)
            .Select(outcome => new DeviationRow
            {
                Action = ActionToken(outcome.Item.Forced.Catalog),
                ActionId = outcome.Item.Forced.Action.ActionId,
                Target = TargetToken(outcome.Item.Forced.Action),
                Gain = outcome.Item.Forced.Gain,
                GainDelta = point.HasSelection ? outcome.Item.Forced.Gain - selected.Gain : float.NaN,
                DeviatedPrefixPotency = outcome.DeviatedPrefixPotency,
                DeviatedFullPotency = outcome.DeviatedFullPotency,
                Delta = outcome.Delta,
                DeltaPercent = outcome.DeltaPercent,
                ForceApplied = outcome.ForceApplied,
                ForceApproximated = outcome.ForceApproximated,
                ForceMissed = outcome.ForceMissed,
                Error = outcome.Error,
            })
            .ToList();

        return new PointRow
        {
            Set = first.Item.Set,
            Rank = first.Item.Rank,
            Category = first.Item.Category,
            Lane = LaneToken(point.Lane),
            LaneIndex = point.LaneIndex,
            AtMs = point.NowMs,
            InBurstWindow = point.InBurstWindow,
            BurstWindowKnown = point.BurstWindowKnown,
            CandidateCount = point.Candidates.Length,
            Selected = point.HasSelection
                ? new CandidateRow
                {
                    Action = ActionToken(selected.Catalog),
                    ActionId = selected.Action.ActionId,
                    Target = TargetToken(selected.Action),
                    Gain = selected.Gain,
                    Coverage = selected.Coverage,
                    Selected = true,
                }
                : null,
            Candidates = candidates,
            Deviations = deviations,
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

    // 读取某集的第一条 parse（按 rank 升序），与 eval scenario --copies=1 同口径。
    private static FflogsReferenceSequence LoadParse(string set)
    {
        var root = RepositoryPath.Resolve(ScenarioConstants.DataRoot);
        var path = Path.Combine(root, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            throw new ArgumentException($"no sequences file for set '{set}' under {path}.");

        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        if (sequences.Count == 0)
            throw new InvalidDataException($"set '{set}' has no parses under {path}.");
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences[0];
    }

    // 尺子解析：free / auto（按集名映射）/ 显式 boss id；读不到轴一律报错，不静默退回 free。
    private LandscapeResolution ResolveLandscape(string set, FflogsReferenceSequence parse)
    {
        var request = _options.Landscape;
        if (string.Equals(request, "free", StringComparison.Ordinal))
            return new LandscapeResolution(ScenarioLandscape.Free(), "free", null, null);

        var bossId = string.Equals(request, "auto", StringComparison.Ordinal) ? RequireMapping(set) : request;
        var path = Path.Combine(TrainingWorld.SchedulesDirectory, bossId + ".json");
        if (!File.Exists(path))
            throw new ArgumentException($"fight schedule '{bossId}.json' not found under {TrainingWorld.SchedulesDirectory}.");

        var bytes = File.ReadAllBytes(path);
        var file = FightScheduleFile.Parse(Encoding.UTF8.GetString(bytes), path);
        if (!string.Equals(file.Id, bossId, StringComparison.Ordinal))
            throw new InvalidDataException($"fight schedule {path} declares id '{file.Id}', not '{bossId}'.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var scale = ScenarioLandscape.Bind(parse, bossId, file.Schedule, path, hash);
        return new LandscapeResolution(scale, bossId, path, hash);
    }

    // 集名到 boss id 的映射与场景链路同一张表。
    private static string RequireMapping(string set)
    {
        if (!BardThresholdsCalculator.DefaultFightMap.TryGetValue(set, out var bossId) || string.IsNullOrWhiteSpace(bossId))
        {
            throw new ArgumentException(
                $"--landscape=auto has no fight mapping for set '{set}'; pass --landscape=<boss-id> or --landscape=free explicitly.");
        }

        return bossId;
    }

    // 目录动作名转 kebab-case（报告口径与既有产物一致）。
    internal static string ActionToken(BardAction action)
    {
        var name = action.ToString();
        var builder = new StringBuilder(name.Length + 4);
        for (var index = 0; index < name.Length; index++)
        {
            var current = name[index];
            if (index > 0 && char.IsUpper(current) && char.IsLower(name[index - 1]))
                builder.Append('-');
            builder.Append(char.ToLowerInvariant(current));
        }

        return builder.ToString();
    }

    // 目标形状的可读标识（敌人身份带 ObjectId 与生命周期序号）。
    internal static string TargetToken(in PlanAction action)
    {
        var target = action.Target;
        if (target.IsEnemy)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"enemy:0x{target.Enemy.ObjectId:X}:{target.Enemy.LifecycleOrdinal}");
        }

        return target.Kind.ToString().ToLowerInvariant();
    }

    // 车道代号。
    internal static string LaneToken(PlanActionKind lane) =>
        lane == PlanActionKind.Gcd ? "gcd" : "ogcd";

    // 决策哈希的固定十六进制写法。
    private static string Hash(ulong hash) => string.Create(CultureInfo.InvariantCulture, $"0x{hash:X16}");

    // 等价命令行，写进报告供复现。
    private string CommandLine()
    {
        var builder = new StringBuilder("analyze deviation");
        if (_options.AllowResearch)
            builder.Append(" --allow-research");
        builder.Append(" --set=").Append(string.Join(',', DistinctSets()));
        builder.Append(" --landscape=").Append(_options.Landscape);
        builder.Append(" --max-points=").Append(_options.MaxPoints.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --max-candidates=").Append(_options.MaxCandidates.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --max-replays=").Append(_options.MaxReplays.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --prefix-ms=").Append(_options.PrefixMs.ToString(CultureInfo.InvariantCulture));
        builder.Append(" --threads=").Append(_options.Threads.ToString(CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    // 一集的运行上下文：解析结果、尺子、基线与待测列表。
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
        public required BaselineRow Baseline { get; init; }

        /// <summary>基线前缀威力。</summary>
        public required double BaselinePrefix { get; init; }

        /// <summary>按预算截断后的待测列表。</summary>
        public required List<DeviationWorkItem> Items { get; set; }
    }

    // 尺子的溯源三元组。
    private sealed record LandscapeResolution(
        ScenarioLandscape Scale,
        string Name,
        string? ScheduleFile,
        string? ScheduleHash);
}
