using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// E2（`docs/plans/2026-10-23-window-order-and-dot-timing.md` §6）：**窗内顺序束搜索**。
///
/// 对每条参考 parse、对我们自己的前 N 个猛者窗（§2：窗起点 = trace 里 id 101 的 oGCD，窗长 20 000 ms）：
///
/// * `a` = 基线（`opener=none`、这条 parse 自己的时长）的 `ObjectiveValue`；
/// * `N` = 基线在该窗**真的提交出去**的 GCD 数（§6.1：用我们的发数，比较才公平；解析发数另记 `M`）；
/// * **束搜索**：根 = 基线 rollout；第 k 层拿 rollout 里第 k+1 个窗内提交的 `AtMs` 去查同一时刻的
///   <see cref="GcdCandidateSnapshot"/>（按 `AtMs` 去重、取第一条），取"策略 top-C ∪ 当时可用的
///   Maintain 动作"展开（§6.1 要求候选集**必须允许 DoT 动作**，E1 已证明窗内 DoT 刷新值 +0.5 %/窗，
///   而策略的 top-C 很可能把 Iron Jaws 排在很后面，只取 top-C 会搜不到这条改进 → 假阴）。
///   每个子 = 跑一次**完整** episode（`ForcedGcdPlan` 只约束前 k+1 槽，其余交回策略；§6.1 不做截断），
///   有效判据 `Shortfall == 0 && ForcedApplied == k+1`，否则丢弃并记原因；
///   束宽 `B`，按 `ObjectiveValue` 降序、平手按动作序列字典序（确定性）；
/// * `c` = 完整顺序里最大的 `ObjectiveValue`；没有完整顺序 = `no-full-order`（不当 0）；
/// * `b` = **解析臂**（§6.2）：解析在该窗里的 GCD（`kind == "gcd"`，canonical id → `BardAction`）
///   按序号强制；映射失败 = `unusable`，`M > N` 截断到 N 并单列 `parse-truncated`；
/// * 指标：`r_window = (c − a) / 窗内期望伤害`、`r_episode = (c − a) / obj_A`、`c − b`；
/// * 判定（§6.4 写死）：有效窗上 `median(r_window) ≥ 5 %` **且** `c − a > 0` 的窗 ≥ 70 % ⇒ `lever`；
///   0 有效窗 ⇒ `no-object`；否则 `not-lever`。分母为 0 的窗不可评估、被排除（单列）。
/// * 校准（§6.3）：`N ≤ 3` 的窗做穷举（每槽用**基线**该槽的 top-C 候选，`C^N ≤ 64`），报束搜索与
///   穷举的差。`c` 是下界：正结论可信，负结论只能说"束搜索没找到"。
///
/// 这个文件只加读数与实验驱动：不改策略、权重、世界机制。观测面（`onGcdCandidates`）是只读的，
/// 基线带观察窗/带候选回调的跑必须与裸基线逐位相同（`RequireSameRun`）。
/// </summary>
internal static class WindowOrderExperiment
{
    /// <summary>猛者窗长度（与 `BardEpisodeRunner.BurstWindowMs`、`IntentMatch`、E1 同口径）。</summary>
    internal const int WindowMs = 20_000;

    /// <summary>束宽默认值（§6.1：`B`、`C` 由 §6.3 校准过；首轮 16 / 4）。</summary>
    internal const int DefaultBeamWidth = 16;

    /// <summary>每槽候选数默认值（§6.1）。</summary>
    internal const int DefaultCandidateCount = 4;

    /// <summary>判定门限：`median(r_window)` 下界（5 %，§6.4）。</summary>
    internal const double LeverMedian = 0.05;

    /// <summary>判定门限：`c − a > 0` 的窗占比下界（70 %，§6.4）。</summary>
    internal const double LeverPositiveShare = 0.70;

    /// <summary>校准只对 `N ≤ 3` 的窗做穷举（§6.3）。</summary>
    internal const int CalibrationMaxSlots = 3;

    /// <summary>穷举组合数上限（§6.3：`C^N ≤ 64`）。</summary>
    internal const int CalibrationMaxCombinations = 64;

    /// <summary>`BardIntentClass` 的 Maintain 三条；动作 id 从包内技能表推，不另抄一份。</summary>
    private static readonly BardAction[] MaintainActions =
        [BardAction.Stormbite, BardAction.CausticBite, BardAction.IronJaws];

    private static readonly uint RagingStrikesId = BardActions.Of(BardAction.RagingStrikes).CanonicalId;

    private const string VerdictMetric = "median((c - a) / windowExpectedDamage)";

    private const string Gate =
        "lever iff median(r_window) >= 5% and share(c - a > 0) >= 70%; 0 valid windows => no-object; "
        + "a valid window needs a full order and a nonzero window denominator";

    /// <summary>
    /// 跑 E2 并写 `<outputDirectory>/e2-<axis>.json`。**不覆盖已有文件**：同名文件存在时当场抛
    /// （静默覆盖会毁掉上一轮的可比读数；与 E1 同一出口，CLI 退 2）。
    /// </summary>
    /// <param name="axis">boss 轴 id（`--axis`）。</param>
    /// <param name="weightsPath">报告里记的权重来源。</param>
    /// <param name="parses">参考 parse（`--parses` 已截取）。</param>
    /// <param name="weights">这一轮使用的权重。</param>
    /// <param name="schedule">这一轮的时间轴。</param>
    /// <param name="windowsPerParse">每条 parse 取前几个我们自己的窗（`--windows`）。</param>
    /// <param name="beamWidth">束宽 `B`（`--beam`）。</param>
    /// <param name="candidateCount">每槽 top-C（`--candidates`）。</param>
    /// <param name="outputDirectory">JSON 的落点目录（`--out`）。</param>
    internal static void Run(
        string axis,
        string? weightsPath,
        IReadOnlyList<FflogsReferenceSequence> parses,
        float[] weights,
        FightSchedule schedule,
        int windowsPerParse,
        int beamWidth,
        int candidateCount,
        string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axis);
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        if (parses.Count == 0)
            throw new ArgumentException("window-order needs at least one reference parse.", nameof(parses));
        if (windowsPerParse < 1)
            throw new ArgumentException("--windows must be at least 1.", nameof(windowsPerParse));
        if (beamWidth < 1)
            throw new ArgumentException("--beam must be at least 1.", nameof(beamWidth));
        if (candidateCount < 1)
            throw new ArgumentException("--candidates must be at least 1.", nameof(candidateCount));

        var outputPath = Path.Combine(outputDirectory, $"e2-{axis}.json");
        if (File.Exists(outputPath))
        {
            throw new ArgumentException(
                $"'{outputPath}' already exists; window-order never overwrites a report. "
                + "Pass a different --out or remove the old file first.");
        }

        var clock = Stopwatch.StartNew();
        var budget = new BudgetCounter();
        var rows = new List<WindowOrderRow>();
        var parseReports = new List<Dictionary<string, object?>>();
        var calibration = new List<CalibrationEntry>();
        var skipped = new SortedDictionary<string, int>(StringComparer.Ordinal);

        Console.WriteLine(
            $"window-order axis={axis} parses={parses.Count} windows={windowsPerParse} "
            + $"beam={beamWidth} candidates={candidateCount} weights={weightsPath ?? "(embedded)"}");

        for (var parseIndex = 0; parseIndex < parses.Count; parseIndex++)
        {
            var parse = parses[parseIndex];
            var durationMs = checked((int)parse.DurationMs);
            var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
            var episode = new EpisodeOptions(DurationMs: durationMs, Schedule: schedule, OpenerPlanKey: null);
            var episodesAtParseStart = budget.Episodes;

            // 裸基线（`a`、`N`、窗起点的来源）：与 E1 同一条跑道，`opener=none` + 这条 parse 自己的时长。
            var baseline = RunBaseline(weights, episode, scenario);
            budget.CountEpisode();
            var ownStarts = OwnWindowStarts(baseline.Trace);
            var selected = ownStarts.Take(windowsPerParse).ToArray();
            var objectiveA = baseline.ObjectiveValue;

            // 根 rollout = 带只读观察面的基线：同一场 + `WatchWindows` + 候选观测。它必须与裸基线
            // 逐位相同（`RequireSameRun`），否则窗内期望伤害的分母与候选快照都不属于这一场。
            var rootSnapshots = new SnapshotLog();
            EpisodeResult? rootResult = null;
            if (selected.Length > 0)
            {
                var watchWindows = new (long StartMs, long EndMs)[selected.Length];
                for (var index = 0; index < selected.Length; index++)
                    watchWindows[index] = (selected[index], selected[index] + WindowMs);
                var (watched, snapshots) = budget.RunObserved(weights, episode, scenario, watchWindows, null);
                RequireSameRun(parse.Rank, baseline, watched, watchWindows.Length);
                rootResult = watched;
                rootSnapshots = snapshots;
            }

            var windowsWithSlots = 0;
            for (var windowIndex = 0; rootResult is { } root && windowIndex < selected.Length; windowIndex++)
            {
                var startMs = selected[windowIndex];
                var (slotCount, _) = GcdsInWindow(baseline.Trace, startMs);
                if (slotCount == 0)
                {
                    skipped["empty-window"] = skipped.GetValueOrDefault("empty-window") + 1;
                    continue;
                }

                // 分母：基线该窗的期望伤害（`WatchWindows` 的差分）。窗越界/未走到时 runner 记 0，
                // 那就是"不可评估"（r_window 留 null），不是 Δ=0。
                var windowExpected = windowIndex < root.WindowExpectedDamage.Count
                    ? root.WindowExpectedDamage[windowIndex]
                    : 0d;

                var rootNode = new SearchNode(
                    null, [], root, rootSnapshots, dotInjected: false, rank: -1, slotAtMs: -1, maintainRanks: []);

                var searchEpisodesBefore = budget.Episodes;
                var search = SearchWindow(
                    weights, episode, scenario, startMs, slotCount, beamWidth, candidateCount, rootNode, budget);
                var searchEpisodes = budget.Episodes - searchEpisodesBefore;

                var parseArmEpisodesBefore = budget.Episodes;
                var parseArm = EvaluateParseArm(
                    weights, episode, scenario, parse, startMs, slotCount, candidateCount, budget);
                var parseArmEpisodes = budget.Episodes - parseArmEpisodesBefore;

                var calibrationEpisodesBefore = budget.Episodes;
                IReadOnlyList<CalibrationEntry> entries = slotCount <= CalibrationMaxSlots
                    ? EvaluateCalibration(
                        weights, episode, scenario, parseIndex, parse.Rank, windowIndex, startMs, slotCount,
                        search.BestObjective, baseline.Trace, rootSnapshots, candidateCount, budget)
                    : [];
                calibration.AddRange(entries);
                var calibrationEpisodes = budget.Episodes - calibrationEpisodesBefore;

                var invalidReason = search.BestNode is null
                    ? "no-full-order"
                    : windowExpected <= 0
                        ? "zero-window-damage"
                        : null;
                var row = new WindowOrderRow(
                    ParseIndex: parseIndex,
                    Rank: parse.Rank,
                    WindowIndex: windowIndex,
                    StartMs: startMs,
                    N: slotCount,
                    M: parseArm.M,
                    ObjectiveA: objectiveA,
                    ObjectiveB: parseArm.Objective,
                    ObjectiveC: search.BestObjective,
                    WindowExpectedDamage: windowExpected,
                    ParseArm: parseArm,
                    BestOrder: BestOrder(search.BestNode),
                    Episodes: searchEpisodes + parseArmEpisodes + calibrationEpisodes,
                    Drops: search.Drops,
                    InvalidReason: invalidReason);
                rows.Add(row);
                windowsWithSlots++;
            }

            parseReports.Add(new Dictionary<string, object?>
            {
                ["parse"] = parseIndex + 1,
                ["rank"] = parse.Rank,
                ["durationMs"] = durationMs,
                ["ownWindows"] = ownStarts.Count,
                ["selectedWindows"] = selected.Length,
                ["windowsWithSlots"] = windowsWithSlots,
                ["objectiveA"] = Round(objectiveA, 2),
                ["episodes"] = budget.Episodes - episodesAtParseStart,
            });
            Console.WriteLine(
                $"  parse rank={parse.Rank} duration={durationMs}ms ownWindows={ownStarts.Count} "
                + $"selected={selected.Length} withGcds={windowsWithSlots} episodes={budget.Episodes - episodesAtParseStart}");
        }

        clock.Stop();
        var payload = BuildJson(
            axis, weightsPath, parses, schedule, windowsPerParse, beamWidth, candidateCount, rows,
            parseReports, calibration, skipped, budget, clock.Elapsed);
        WriteJson(outputPath, payload);
        PrintReport(rows, calibration, skipped, budget, clock.Elapsed);
        Console.WriteLine($"-> {outputPath}");
    }

    // ---------------------------------------------------------------- 实验的纯逻辑面（测试直接用）

    /// <summary>
    /// 一条窗内强制计划的槽数组：长度 = 本窗要数的提交槽数 `slotCount`，前 `prefix.Count` 槽 =
    /// 前缀动作，其余 `null`（= 不约束）。§4.1 的 `BardAction?[]` 就是为了表达"只强制前 j 槽"。
    /// </summary>
    internal static BardAction?[] BuildPrefixSlots(int slotCount, IReadOnlyList<BardAction> prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (slotCount < 0)
            throw new ArgumentOutOfRangeException(nameof(slotCount));
        if (prefix.Count > slotCount)
        {
            throw new ArgumentException(
                $"A prefix of {prefix.Count} actions does not fit in {slotCount} slots.", nameof(prefix));
        }

        var slots = new BardAction?[slotCount];
        for (var index = 0; index < prefix.Count; index++)
            slots[index] = prefix[index];
        return slots;
    }

    /// <summary>
    /// 一个槽的候选集（§6.1 + E2 补充口径）：**策略 top-C ∪ 当时可用的 Maintain 动作**（去重，最多
    /// `C + 3` 个）。`Rank` 是该动作在快照候选表里的原始位次（0 起）；`DotInjected` = 这一发是被
    /// "硬塞"进来的 DoT（原本排在 top-C 之外）——E1 已证明窗内 DoT 刷新值 +0.5 %/窗，只取 top-C
    /// 很可能搜不到它，报告要能把这条读出来。
    ///
    /// 入参 <paramref name="candidates"/> 必须是 <see cref="GcdCandidateSnapshot"/> 里那份已排序的表
    /// （分数降序、平手按动作序号升序）。
    /// </summary>
    internal static IReadOnlyList<SlotCandidate> BuildSlotCandidates(
        IReadOnlyList<BardCandidateScore> candidates, int topC)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (topC < 1)
            throw new ArgumentOutOfRangeException(nameof(topC), topC, "topC must be at least 1.");

        var choices = new List<SlotCandidate>(Math.Min(topC + MaintainActions.Length, candidates.Count) + 1);
        for (var rank = 0; rank < candidates.Count && choices.Count < topC; rank++)
            choices.Add(new SlotCandidate(candidates[rank].Action, false, rank));

        // DoT 只能从**当时真的在候选集里**的动作里塞：不在表里 = 此刻不 ready / 被手动控制挡掉，
        // 硬塞进去只会让 `TryForceGcd` 记一次 miss，读数里变成"打不出来"。
        for (var rank = 0; rank < candidates.Count; rank++)
        {
            var action = candidates[rank].Action;
            if (!IsMaintain(action))
                continue;
            if (Contains(choices, action))
                continue;
            choices.Add(new SlotCandidate(action, true, rank));
        }

        return choices;
    }

    /// <summary>快照里 Maintain 三条各自的原始位次（0 起；不在候选集里 = 此刻不可用，不列）。</summary>
    internal static IReadOnlyList<MaintainRank> MaintainRanks(IReadOnlyList<BardCandidateScore> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var ranks = new List<MaintainRank>(MaintainActions.Length);
        for (var rank = 0; rank < candidates.Count; rank++)
            if (IsMaintain(candidates[rank].Action))
                ranks.Add(new MaintainRank(candidates[rank].Action, rank));
        return ranks;
    }

    /// <summary>
    /// 束剪枝：按 <paramref name="objective"/> 降序保留前 `beamWidth` 个，平手按动作序列字典序
    /// （动作枚举序号逐位比较，前缀短者在前）——总序严格，所以同一批输入的保留结果确定。
    /// 返回**已排好序**的列表（调用方可以直接取 `[0]` 当最佳）。
    /// </summary>
    internal static IReadOnlyList<T> PruneBeam<T>(
        IReadOnlyList<T> nodes,
        Func<T, double> objective,
        Func<T, IReadOnlyList<BardAction>> order,
        int beamWidth)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(objective);
        ArgumentNullException.ThrowIfNull(order);
        if (beamWidth < 1)
            throw new ArgumentOutOfRangeException(nameof(beamWidth), beamWidth, "beamWidth must be at least 1.");

        var sorted = new List<T>(nodes);
        sorted.Sort((left, right) =>
        {
            var byObjective = objective(right).CompareTo(objective(left));
            return byObjective != 0 ? byObjective : CompareOrders(order(left), order(right));
        });
        if (sorted.Count > beamWidth)
            sorted.RemoveRange(beamWidth, sorted.Count - beamWidth);
        return sorted;
    }

    /// <summary>动作序列字典序：逐位比动作枚举序号，前缀短者在前。</summary>
    internal static int CompareOrders(IReadOnlyList<BardAction> left, IReadOnlyList<BardAction> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var shared = Math.Min(left.Count, right.Count);
        for (var index = 0; index < shared; index++)
        {
            var comparison = ((int)left[index]).CompareTo((int)right[index]);
            if (comparison != 0)
                return comparison;
        }

        return left.Count.CompareTo(right.Count);
    }

    /// <summary>
    /// §6.4 判定（写死）：有效窗 = `r_window` 可评估（有完整顺序、窗内期望伤害 &gt; 0）的窗。
    /// 0 个有效窗 ⇒ `no-object`；`median(r_window) ≥ 5 %` **且** `c − a > 0` 的窗 ≥ 70 % ⇒ `lever`；
    /// 其余 ⇒ `not-lever`。分母 0 的窗由调用方以 `RWindow = null` 传进来，直接排除。
    /// </summary>
    internal static WindowOrderVerdict Decide(IReadOnlyList<WindowOrderSample> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var ratios = new List<double>(windows.Count);
        var episodeRatios = new List<double>(windows.Count);
        var parsers = new HashSet<int>();
        var positive = 0;
        foreach (var window in windows)
        {
            if (window.RWindow is not { } ratio)
                continue;
            ratios.Add(ratio);
            if (window.Delta > 0)
                positive++;
            if (window.REpisode is { } episodeRatio)
                episodeRatios.Add(episodeRatio);
            parsers.Add(window.ParseIndex);
        }

        if (ratios.Count == 0)
            return new WindowOrderVerdict(VerdictMetric, 0d, 0d, null, 0, 0, "no-object");

        var median = Median(ratios);
        var share = (double)positive / ratios.Count;
        var lever = median >= LeverMedian && share >= LeverPositiveShare;
        return new WindowOrderVerdict(
            VerdictMetric,
            median,
            share,
            episodeRatios.Count == 0 ? null : Median(episodeRatios),
            ratios.Count,
            parsers.Count,
            lever ? "lever" : "not-lever");
    }

    // ---------------------------------------------------------------- 束搜索

    /// <summary>
    /// 一个窗的束搜索。返回最佳完整顺序（`c`）与被丢弃/无效的计数。**只跑完整 episode**（§6.1 不做截断）。
    /// </summary>
    private static SearchOutcome SearchWindow(
        float[] weights,
        EpisodeOptions episode,
        EpisodeScenario scenario,
        long startMs,
        int slotCount,
        int beamWidth,
        int candidateCount,
        SearchNode root,
        BudgetCounter budget)
    {
        var drops = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var beam = new List<SearchNode> { root };

        for (var slot = 0; slot < slotCount; slot++)
        {
            var children = new List<SearchNode>();
            foreach (var node in beam)
            {
                // 第 k+1 个**窗内提交**的时刻：由这一条 rollout 自己的 trace 决定（换了前面几发，
                // 后面的发起时刻就变了；不能用基线那一份）。
                if (SubmissionAt(node.Result.Trace, startMs, slot) is not { } atMs)
                {
                    Count(drops, "short-submission");
                    continue;
                }

                // 候选快照按同一 `AtMs` 查（同一帧两次求值只留第一条）。没有快照 = 这个节点不能扩展。
                if (!node.Snapshots.TryGet(atMs, out var snapshot))
                {
                    Count(drops, "no-candidate-snapshot");
                    continue;
                }

                var choices = BuildSlotCandidates(snapshot.Candidates, candidateCount);
                if (choices.Count == 0)
                {
                    Count(drops, "empty-candidates");
                    continue;
                }

                var maintainRanks = MaintainRanks(snapshot.Candidates);
                foreach (var choice in choices)
                {
                    var order = new List<BardAction>(node.Order) { choice.Action };
                    var slots = BuildPrefixSlots(slotCount, order);
                    var plan = new ForcedGcdPlan(startMs, startMs + WindowMs, slots);
                    var interventions = new GcdInterventions([plan]);
                    var (result, snapshots) = budget.RunObserved(weights, episode, scenario, null, interventions);

                    // 有效判据（§6.1 / §4.1）：计划没有短表，且世界回执里前 k+1 发**就是**这一串。
                    // 不满足就丢掉这个子，原因单列——不能把它当成一个 Δ=0 的读数。
                    if (plan.Shortfall > 0)
                    {
                        Count(drops, "shortfall");
                        continue;
                    }

                    if (plan.ForcedApplied != order.Count)
                    {
                        Count(drops, "forced-not-applied");
                        continue;
                    }

                    children.Add(new SearchNode(
                        node, order, result, snapshots, choice.DotInjected, choice.Rank, atMs, maintainRanks));
                }
            }

            beam = [.. PruneBeam(
                children,
                static node => node.Objective,
                static node => node.Order,
                beamWidth)];
        }

        var best = beam.Count > 0 && beam[0].Order.Count == slotCount ? beam[0] : null;
        return new SearchOutcome(best?.Objective, best, drops);
    }

    /// <summary>
    /// 解析臂（§6.2）：把解析在 `[start, start+20s)` 的 GCD 按序号强制进我们的窗。
    /// `M > N` 截断到 N 并记 `Truncated`；映射失败 = `unusable-catalog`；计划没覆盖到声明槽数 =
    /// `shortfall` / `forced-not-applied`。**不可用原因单列，不当 0**。
    ///
    /// 逐槽诊断（<c>Diagnostics</c>）由 <see cref="ScanParseArmSlots"/> 单独扫一遍：先固定前 k 槽的
    /// 强制决定、让策略自己打第 k 发，读那一帧的候选表。这样能区分"解析动作在这一帧根本不可用
    /// （状态分叉）"与"在表里、只是不在 `top-C ∪ Maintain` 的槽候选集里"。扫描只读，不改变 `b`。
    /// </summary>
    private static ParseArmReading EvaluateParseArm(
        float[] weights,
        EpisodeOptions episode,
        EpisodeScenario scenario,
        FflogsReferenceSequence parse,
        long startMs,
        int slotCount,
        int candidateCount,
        BudgetCounter budget)
    {
        var endMs = startMs + WindowMs;
        var recorded = new List<FflogsReferenceSequence.ActionRow>(slotCount + 2);
        foreach (var row in parse.Actions)
            if (row.Kind == "gcd" && row.T >= startMs && row.T < endMs)
                recorded.Add(row);
        recorded.Sort(static (left, right) => left.T.CompareTo(right.T));

        var m = recorded.Count;
        if (m == 0)
            return new ParseArmReading(0, slotCount, 0, 0, 0, false, "no-parse-gcds", null, []);

        var used = Math.Min(m, slotCount);
        var actions = new List<BardAction>(used);
        for (var index = 0; index < used; index++)
        {
            var id = recorded[index].Id;
            if (id <= 0 || id > uint.MaxValue || !BardActions.TryFindByCanonicalId((uint)id, out var action))
                return new ParseArmReading(m, slotCount, 0, 0, 0, m > slotCount, "unusable-catalog", null, []);
            actions.Add(action);
        }

        var diagnostics = ScanParseArmSlots(
            weights, episode, scenario, startMs, slotCount, actions, candidateCount, budget);

        var plan = new ForcedGcdPlan(startMs, startMs + WindowMs, BuildPrefixSlots(slotCount, actions));
        var interventions = new GcdInterventions([plan]);
        var (result, _) = budget.RunObserved(weights, episode, scenario, null, interventions);
        // 原因优先级：短表 > 状态分叉（逐槽诊断确认不在候选表里）> miss > 没打出来。
        // 逐槽诊断已经把"解析那一发此刻在我们这里根本不存在"与"在表里但没强制成功"分开；
        // 前者退回策略原决策后序号照样前进，读数不能当 0。
        var reason = ParseArmReason(plan.Shortfall, plan.ForcedMisses, plan.ForcedApplied, used, diagnostics);
        return new ParseArmReading(
            m,
            slotCount,
            plan.ForcedApplied,
            plan.Shortfall,
            plan.ForcedMisses,
            m > slotCount,
            reason,
            reason is null ? result.ObjectiveValue : null,
            diagnostics);
    }

    /// <summary>
    /// 解析臂的逐槽扫描（只读诊断）：第 k 槽先只固定前 k 槽的强制决定（前面判为 `unready` 的槽留
    /// `null` = 交给策略），让策略自己打第 k 发，取那一帧的候选快照，判定解析的第 k 发：
    ///
    /// * 在**全部候选表**里、也在 `top-C ∪ Maintain` 的槽候选集里 ⇒ `ready`；
    /// * 在全部候选表里、但不在槽候选集里 ⇒ `injected`（§5 的注入：它此刻确实 ready，只是 top-C 没排到）；
    /// * 不在全部候选表里 ⇒ `unready`（此刻不 ready / 被手动控制挡掉；**不伪造候选**）。
    ///
    /// 扫描只用于读数与后续的强制决定，不改变 `b` 的目标值口径；每一槽一次 episode。
    /// </summary>
    private static IReadOnlyList<ParseArmSlotDiagnostic> ScanParseArmSlots(
        float[] weights,
        EpisodeOptions episode,
        EpisodeScenario scenario,
        long startMs,
        int slotCount,
        IReadOnlyList<BardAction> parseActions,
        int candidateCount,
        BudgetCounter budget)
    {
        var decisions = new BardAction?[slotCount];
        var forcedDecisions = 0;
        var diagnostics = new List<ParseArmSlotDiagnostic>(parseActions.Count);
        for (var slot = 0; slot < parseActions.Count; slot++)
        {
            var plan = new ForcedGcdPlan(startMs, startMs + WindowMs, (BardAction?[])decisions.Clone());
            var (result, snapshots) = budget.RunObserved(
                weights, episode, scenario, null, new GcdInterventions([plan]));
            // 前 k 槽里判为 ready / injected 的那些必须真的被世界接受；否则这个前缀不是我们以为的状态，
            // 后面的逐槽读数也没有意义。
            if (plan.ForcedApplied != forcedDecisions)
            {
                diagnostics.Add(ParseArmSlotDiagnostic.Missing(slot, parseActions[slot], "prefix-not-applied"));
                break;
            }

            if (SubmissionEntryAt(result.Trace, startMs, slot) is not { } entry)
            {
                diagnostics.Add(ParseArmSlotDiagnostic.Missing(slot, parseActions[slot], "no-submission"));
                break;
            }

            if (!snapshots.TryGet(entry.AtMs, out var snapshot))
            {
                diagnostics.Add(ParseArmSlotDiagnostic.Missing(slot, parseActions[slot], "no-candidate-snapshot"));
                break;
            }

            var actual = BardActions.TryFindByCanonicalId(entry.ActionId, out var actualAction)
                ? actualAction
                : (BardAction?)null;
            var diagnostic = ClassifyParseArmSlot(
                slot, parseActions[slot], entry.AtMs, snapshot.Candidates, snapshot.Chosen, actual, candidateCount);
            diagnostics.Add(diagnostic);

            // ready / injected 都意味着"这一发此刻真的可选"：后续槽要在它被强制之后的状态上扫。
            // unready 不强制（那一槽交给策略），所以 decisions 留 null。
            if (diagnostic.Rank >= 0)
            {
                decisions[slot] = parseActions[slot];
                forcedDecisions++;
            }
        }

        return diagnostics;
    }

    /// <summary>
    /// 解析臂一槽的判定（纯函数，不建世界）：给定那一帧策略的**全部**候选表与槽候选数 `C`，判定解析
    /// 这一发在不在表里（`Rank`，0 起；`-1` = 不在）、在不在 `top-C ∪ Maintain` 的槽候选集里。
    ///
    /// 在表里但不在槽候选集里 = `injected`（§5：这一发此刻确实可选，只是 top-C 没排到它）；
    /// 不在表里 = `unready`（此刻不 ready / 被手动控制挡掉，**不能伪造候选**）。
    /// `BuildSlotCandidates` 是纯函数，判定不会改策略自己的候选集。
    /// </summary>
    internal static ParseArmSlotDiagnostic ClassifyParseArmSlot(
        int slot,
        BardAction parseAction,
        long atMs,
        IReadOnlyList<BardCandidateScore> candidates,
        BardAction? chosen,
        BardAction? actual,
        int candidateCount)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var rank = -1;
        for (var index = 0; index < candidates.Count; index++)
        {
            if (candidates[index].Action != parseAction)
                continue;
            rank = index;
            break;
        }

        var inSlotCandidateSet = rank >= 0
            && Contains(BuildSlotCandidates(candidates, candidateCount), parseAction);
        return new ParseArmSlotDiagnostic(
            slot, parseAction, actual, atMs, rank, inSlotCandidateSet, chosen, candidates.Count, null);
    }

    /// <summary>
    /// 解析臂的不可用原因（纯函数）：先看计划有没有短表，再看逐槽诊断。任一槽 `unready` = 这一发在
    /// 我们这一帧的全部候选表里都不存在，属于**状态分叉**（解析的那个 proc / 量谱 / 歌相位我们没有），
    /// 不是候选集截断；它不是 0，也不是"这一发不值得打"。宿主侧的 miss 与它是同一件事（`TryForceGcd`
    /// 查的就是那张全表），所以一并记 <c>state-divergence</c>，不再用 `miss` 顶。
    /// </summary>
    internal static string? ParseArmReason(
        int shortfall,
        int forcedMisses,
        int forcedApplied,
        int expectedApplied,
        IReadOnlyList<ParseArmSlotDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (shortfall > 0)
            return "shortfall";
        foreach (var slot in diagnostics)
            if (slot.Status == "unready")
                return "state-divergence";
        // 诊断没扫到（提前中止）但宿主确实 miss 过：同样是这一帧的全表里没有它。
        if (forcedMisses > 0)
            return "state-divergence";
        if (forcedApplied != expectedApplied)
            return "forced-not-applied";
        return null;
    }

    /// <summary>
    /// §6.3 校准：`N ≤ 3` 的窗做穷举——每槽用**基线**该槽的 top-C 候选（不塞 DoT），
    /// `C^N ≤ 64` 个组合各跑一次完整 episode，取有效组合里最大的 `ObjectiveValue`。
    /// 返回空列表 = 这个窗不需要校准（`N &gt; 3`）。
    /// </summary>
    private static IReadOnlyList<CalibrationEntry> EvaluateCalibration(
        float[] weights,
        EpisodeOptions episode,
        EpisodeScenario scenario,
        int parseIndex,
        int rank,
        int windowIndex,
        long startMs,
        int slotCount,
        double? beamObjective,
        IReadOnlyList<EpisodeTrace> baselineTrace,
        SnapshotLog baselineSnapshots,
        int candidateCount,
        BudgetCounter budget)
    {
        var perSlot = new List<IReadOnlyList<BardCandidateScore>>(slotCount);
        for (var slot = 0; slot < slotCount; slot++)
        {
            if (SubmissionAt(baselineTrace, startMs, slot) is not { } atMs)
                return [CalibrationEntry.Unavailable(parseIndex, rank, windowIndex, startMs, slotCount, "no-submission")];
            if (!baselineSnapshots.TryGet(atMs, out var snapshot))
                return [CalibrationEntry.Unavailable(parseIndex, rank, windowIndex, startMs, slotCount, "no-candidate-snapshot")];
            var top = TopCandidates(snapshot.Candidates, candidateCount);
            if (top.Count == 0)
                return [CalibrationEntry.Unavailable(parseIndex, rank, windowIndex, startMs, slotCount, "no-candidates")];
            perSlot.Add(top);
        }

        var combinations = 1;
        foreach (var candidates in perSlot)
            combinations *= candidates.Count;
        if (combinations > CalibrationMaxCombinations)
        {
            return
            [
                CalibrationEntry.Unavailable(
                    parseIndex, rank, windowIndex, startMs, slotCount, "over-budget")
            ];
        }

        var indices = new int[slotCount];
        var episodes = 0;
        var valid = 0;
        double? best = null;
        while (true)
        {
            var order = new BardAction[slotCount];
            for (var slot = 0; slot < slotCount; slot++)
                order[slot] = perSlot[slot][indices[slot]].Action;
            var plan = new ForcedGcdPlan(startMs, startMs + WindowMs, BuildPrefixSlots(slotCount, order));
            var interventions = new GcdInterventions([plan]);
            var (result, _) = budget.RunObserved(weights, episode, scenario, null, interventions);
            episodes++;
            if (plan.Shortfall == 0 && plan.ForcedApplied == slotCount)
            {
                valid++;
                if (best is null || result.ObjectiveValue > best.Value)
                    best = result.ObjectiveValue;
            }

            var cursor = slotCount - 1;
            while (cursor >= 0)
            {
                indices[cursor]++;
                if (indices[cursor] < perSlot[cursor].Count)
                    break;
                indices[cursor] = 0;
                cursor--;
            }

            if (cursor < 0)
                break;
        }

        var difference = best is { } exhaustive && beamObjective is { } beam
            ? beam - exhaustive
            : (double?)null;
        return
        [
            new CalibrationEntry(
                parseIndex, rank, windowIndex, startMs, slotCount, combinations, episodes, valid,
                best, beamObjective, difference, null)
        ];
    }

    // ---------------------------------------------------------------- 轨道的读数

    /// <summary>基线在 `[start, start+20s)` 的 GCD 提交数与最后一次的时刻（没有时 −1）。</summary>
    internal static (int Count, long LastAtMs) GcdsInWindow(IReadOnlyList<EpisodeTrace> trace, long startMs)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var endMs = startMs + WindowMs;
        var count = 0;
        var lastAtMs = -1L;
        foreach (var entry in trace)
        {
            if (!entry.IsGcd || entry.AtMs < startMs || entry.AtMs >= endMs)
                continue;
            count++;
            if (entry.AtMs > lastAtMs)
                lastAtMs = entry.AtMs;
        }

        return (count, lastAtMs);
    }

    /// <summary>窗内第 `index` 个（0 起）GCD 提交的时刻；不足这么多发时 null。</summary>
    internal static long? SubmissionAt(IReadOnlyList<EpisodeTrace> trace, long startMs, int index) =>
        SubmissionEntryAt(trace, startMs, index)?.AtMs;

    /// <summary>
    /// 窗内第 `index` 个（0 起）GCD 提交的那条 trace（时刻 / 动作 id）；不足这么多发时 null。
    /// 诊断要动作 id 才能分清"解析那一发被强制了"与"退回了策略原决策"。
    /// </summary>
    internal static EpisodeTrace? SubmissionEntryAt(IReadOnlyList<EpisodeTrace> trace, long startMs, int index)
    {
        ArgumentNullException.ThrowIfNull(trace);
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        var endMs = startMs + WindowMs;
        var seen = 0;
        foreach (var entry in trace)
        {
            if (!entry.IsGcd || entry.AtMs < startMs || entry.AtMs >= endMs)
                continue;
            if (seen == index)
                return entry;
            seen++;
        }

        return null;
    }

    /// <summary>我们自己的猛者窗起点（trace 里 id 101 的 oGCD，按时间升序；与 E1 同一口径）。</summary>
    internal static IReadOnlyList<long> OwnWindowStarts(IReadOnlyList<EpisodeTrace> trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var starts = new List<long>(4);
        foreach (var entry in trace)
        {
            if (entry.IsGcd || entry.ActionId != RagingStrikesId)
                continue;
            if (starts.Count > 0 && entry.AtMs <= starts[^1])
                continue;
            starts.Add(entry.AtMs);
        }

        return starts;
    }

    // ---------------------------------------------------------------- 实验驱动

    private static EpisodeResult RunBaseline(float[] weights, EpisodeOptions episode, EpisodeScenario scenario) =>
        new BardEpisodeRunner(
                BardPolicy.Create(weights), openerPlanKey: null, pullReady: true)
            .Run(episode, scenario);

    // 带只读观测面的跑：`WatchWindows`（E1 的分母）+ 候选回调（E2 的 top-C）。显式建 host 只是为了
    // 挂回调——它与 runner 自己装配出的 host 是同一份（openerPlanKey 为 null 时两者都不登记 plan lane）；
    // 差距由 `RequireSameRun` 当场证明为零。
    private static (EpisodeResult Result, SnapshotLog Snapshots) RunObserved(
        float[] weights,
        EpisodeOptions episode,
        EpisodeScenario scenario,
        IReadOnlyList<(long StartMs, long EndMs)>? watchWindows,
        GcdInterventions? interventions)
    {
        var snapshots = new SnapshotLog();
        var policy = BardPolicy.Create(weights);
        var host = new PolicyRotationHost(
            policy, plans: null, openerPlanKey: null,
            interventions: interventions, onGcdCandidates: snapshots.Add);
        var options = watchWindows is null ? episode : episode with { WatchWindows = watchWindows };
        var result = new BardEpisodeRunner(policy, host, pullReady: true, interventions: interventions)
            .Run(options, scenario);
        return (result, snapshots);
    }

    // `WatchWindows` 与候选回调都是**只读观测面**：带观测的基线必须与裸基线逐位相同。不是容差比较——
    // 一旦不等，窗内期望伤害的分母与候选快照就不属于这一场（与 E1 的 `RequireSameRun` 同一条判据）。
    private static void RequireSameRun(int rank, EpisodeResult baseline, EpisodeResult watch, int expectedWindows)
    {
        if (baseline.ObjectiveValue == watch.ObjectiveValue
            && baseline.ExpectedDamage == watch.ExpectedDamage
            && baseline.PartyBuffDamage == watch.PartyBuffDamage
            && baseline.GcdSubmissions == watch.GcdSubmissions
            && watch.WindowExpectedDamage.Count == expectedWindows)
        {
            return;
        }

        throw new InvalidDataException(
            $"parse rank {rank}: the observed baseline is not bit-identical to its plain baseline; "
            + "the window readout would be invalid (WatchWindows/onGcdCandidates must be read-only). "
            + $"plain: objective={baseline.ObjectiveValue:R} expected={baseline.ExpectedDamage:R} "
            + $"partyBuff={baseline.PartyBuffDamage:R} gcd={baseline.GcdSubmissions} "
            + $"trace={baseline.Trace.Count} windows={baseline.WindowExpectedDamage.Count}; "
            + $"observed: objective={watch.ObjectiveValue:R} expected={watch.ExpectedDamage:R} "
            + $"partyBuff={watch.PartyBuffDamage:R} gcd={watch.GcdSubmissions} "
            + $"trace={watch.Trace.Count} windows={watch.WindowExpectedDamage.Count}/{expectedWindows}.");
    }

    // ---------------------------------------------------------------- 报告

    private static IReadOnlyList<SlotDecision> BestOrder(SearchNode? node)
    {
        if (node is null)
            return [];
        var chain = new List<SearchNode>(node.Order.Count);
        for (var cursor = node; cursor is not null; cursor = cursor.Parent)
            chain.Add(cursor);
        chain.Reverse();
        var order = new List<SlotDecision>(chain.Count);
        foreach (var step in chain)
        {
            if (step.Order.Count == 0)
                continue;
            order.Add(new SlotDecision(
                step.Order.Count - 1,
                step.SlotAtMs,
                step.Order[^1],
                step.DotInjected,
                step.Rank,
                step.MaintainRanks));
        }

        return order;
    }

    private static Dictionary<string, object?> BuildJson(
        string axis,
        string? weightsPath,
        IReadOnlyList<FflogsReferenceSequence> parses,
        FightSchedule schedule,
        int windowsPerParse,
        int beamWidth,
        int candidateCount,
        IReadOnlyList<WindowOrderRow> rows,
        IReadOnlyList<Dictionary<string, object?>> parseReports,
        IReadOnlyList<CalibrationEntry> calibration,
        IReadOnlyDictionary<string, int> skipped,
        BudgetCounter budget,
        TimeSpan wall)
    {
        var samples = rows.Select(ToSample).ToArray();
        var verdict = Decide(samples);
        return new Dictionary<string, object?>
        {
            ["command"] = "window-order",
            ["axis"] = axis,
            ["weights"] = weightsPath ?? "(embedded prior)",
            ["parses"] = parseReports,
            ["model"] = new Dictionary<string, object?>
            {
                ["opener"] = "none",
                ["beam"] = beamWidth,
                ["candidates"] = candidateCount,
                ["windowMs"] = WindowMs,
                ["schedule"] = schedule.Describe(),
                ["referenceParses"] = parses.Count,
                ["windowsPerParse"] = windowsPerParse,
                ["duration"] = "per parse: each episode uses that parse's recorded duration",
                ["candidateSet"] =
                    "policy top-C union the Maintain actions available at that frame "
                    + "(stormbite/caustic-bite/iron-jaws), deduplicated, at most C+3",
                ["validity"] =
                    "a child is valid iff ForcedGcdPlan.Shortfall == 0 and ForcedApplied == prefix length; "
                    + "the parse arm is valid iff Shortfall == 0, no slot is unready, and ForcedApplied == min(N, M)",
                ["notes"] = new object?[]
                {
                    "a = plain baseline (opener=none, that parse's duration). N = the baseline's in-window GCD submissions; M = the parse's in-window GCD casts.",
                    "Beam: node's k+1-th in-window GCD submission gives the AtMs; the candidate snapshot is looked up by the same AtMs (first one wins: a frame is evaluated twice). No snapshot => the node cannot expand (no-candidate-snapshot).",
                    "Every child is a full episode: ForcedGcdPlan constrains only the first k+1 slots, the rest goes back to the policy. No truncation.",
                    "Beam keeps B by ObjectiveValue descending, ties by action-sequence lexicographic order (deterministic).",
                    "The candidate set injects the available Maintain actions outside the top-C (dotInjected). rank is the 0-based position in the policy's sorted candidate list.",
                    "r_window denominator = the baseline's expected damage for that window (end-start snapshot difference). A zero denominator makes the window not evaluable and it is excluded from the verdict.",
                    "Parse arm: M > N is truncated to N and reported as truncated; a canonical id that our catalog cannot map makes the arm unusable (reason=unusable-catalog).",
                    "Parse arm diagnostics (missDetail): each slot is scanned with the earlier slots fixed, so the readout is the policy's full candidate table at the frame where that slot is submitted. injected = the parse action is in the table but outside the top-C union Maintain slot candidate set (ready, just not in the beam's slot set); unready = the parse action is absent from the full table (not ready / blocked by manual control at that frame).",
                    "The parse arm stays unusable when any slot is unready (reason=state-divergence): that is our state (proc / gauge / song phase) diverging from the parse, not a zero delta, and no candidate is fabricated for it.",
                    "c is a lower bound: the calibration section exhaustively covers windows with N<=3 when the combinations fit.",
                },
            },
            ["windows"] = rows.Select(RowJson).ToArray(),
            ["verdict"] = VerdictJson(verdict, rows, skipped),
            ["calibration"] = CalibrationJson(calibration),
            ["budget"] = new Dictionary<string, object?>
            {
                ["episodes"] = budget.Episodes,
                ["wallSeconds"] = Round(wall.TotalSeconds, 1),
                ["episodesPerWindow"] = rows.Count == 0
                    ? null
                    : Round(rows.Average(static row => (double)row.Episodes), 1),
            },
        };
    }

    private static WindowOrderSample ToSample(WindowOrderRow row) => new(
        row.ParseIndex,
        row.ObjectiveC is { } objective ? objective - row.ObjectiveA : 0d,
        row.RWindow,
        row.REpisode);

    private static Dictionary<string, object?> VerdictJson(
        WindowOrderVerdict verdict, IReadOnlyList<WindowOrderRow> rows, IReadOnlyDictionary<string, int> skipped)
    {
        var validRows = rows.Where(static row => row.Valid).ToArray();
        var cMinusB = validRows
            .Where(static row => row.CMinusB is not null)
            .Select(static row => row.CMinusB!.Value)
            .ToArray();
        var invalid = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in rows.Where(static row => !row.Valid).GroupBy(static row => row.InvalidReason ?? "invalid"))
            invalid[group.Key] = group.Count();
        foreach (var (reason, count) in skipped)
            invalid[reason] = invalid.GetValueOrDefault(reason) + count;

        return new Dictionary<string, object?>
        {
            ["metric"] = verdict.Metric,
            ["medianRWindow"] = verdict.ValidWindows == 0 ? null : Round(verdict.Median, 6),
            ["positiveShare"] = verdict.ValidWindows == 0 ? null : Round(verdict.PositiveShare, 6),
            ["medianREpisode"] = verdict.MedianREpisode is { } episode ? Round(episode, 6) : null,
            ["medianCMinusB"] = cMinusB.Length == 0 ? null : Round(Median(cMinusB), 2),
            ["cMinusBCount"] = cMinusB.Length,
            ["validWindows"] = verdict.ValidWindows,
            ["totalWindows"] = rows.Count,
            ["parsesWithValidWindows"] = verdict.ParsesWithValidWindows,
            ["invalid"] = invalid.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
            ["verdict"] = verdict.Value,
            ["gate"] = Gate,
        };
    }

    private static Dictionary<string, object?> CalibrationJson(IReadOnlyList<CalibrationEntry> calibration)
    {
        var differences = calibration
            .Where(static entry => entry.Difference is not null)
            .Select(static entry => entry.Difference!.Value)
            .ToArray();
        return new Dictionary<string, object?>
        {
            ["windows"] = calibration.Count,
            ["maxCombinations"] = CalibrationMaxCombinations,
            ["maxSlots"] = CalibrationMaxSlots,
            ["candidateSet"] = "the baseline's top-C candidates per slot (no Maintain injection)",
            ["note"] = calibration.Count == 0
                ? "none (no window with N<=3)"
                : $"exhaustive over the baseline's top-C candidates per slot (C^N <= {CalibrationMaxCombinations}); "
                  + "c is a lower bound",
            ["medianDifference"] = differences.Length == 0 ? null : Round(Median(differences), 2),
            ["maxDifference"] = differences.Length == 0 ? null : Round(differences.Max(), 2),
            ["entries"] = calibration.Select(static entry => entry.ToJson()).ToArray(),
        };
    }

    private static Dictionary<string, object?> RowJson(WindowOrderRow row) => new()
    {
        ["parse"] = row.ParseIndex + 1,
        ["rank"] = row.Rank,
        ["window"] = row.WindowIndex,
        ["startMs"] = row.StartMs,
        ["endMs"] = row.StartMs + WindowMs,
        ["n"] = row.N,
        ["m"] = row.M,
        ["a"] = Round(row.ObjectiveA, 2),
        ["b"] = row.ObjectiveB is { } b ? Round(b, 2) : null,
        ["c"] = row.ObjectiveC is { } c ? Round(c, 2) : null,
        ["cMinusA"] = row.Delta is { } delta ? Round(delta, 2) : null,
        ["cMinusB"] = row.CMinusB is { } cMinusB ? Round(cMinusB, 2) : null,
        ["windowExpectedDamage"] = Round(row.WindowExpectedDamage, 2),
        ["rWindow"] = row.RWindow is { } rWindow ? Round(rWindow, 6) : null,
        ["rEpisode"] = row.REpisode is { } rEpisode ? Round(rEpisode, 6) : null,
        ["episodes"] = row.Episodes,
        ["valid"] = row.Valid,
        ["invalidReason"] = row.InvalidReason,
        ["dotInjectedSlots"] = row.BestOrder.Count(static slot => slot.DotInjected),
        ["parseArm"] = new Dictionary<string, object?>
        {
            ["m"] = row.ParseArm.M,
            ["slots"] = row.ParseArm.Slots,
            ["applied"] = row.ParseArm.Applied,
            ["shortfall"] = row.ParseArm.Shortfall,
            ["misses"] = row.ParseArm.Misses,
            ["truncated"] = row.ParseArm.Truncated,
            ["usable"] = row.ParseArm.Usable,
            ["reason"] = row.ParseArm.Reason,
            ["objective"] = row.ParseArm.Objective is { } objective ? Round(objective, 2) : null,
            ["injected"] = ParseArmCount(row.ParseArm, "injected"),
            ["unready"] = ParseArmCount(row.ParseArm, "unready"),
            ["missDetail"] = row.ParseArm.Diagnostics.Select(ParseArmSlotJson).ToArray(),
        },
        ["bestOrder"] = row.BestOrder.Select(SlotJson).ToArray(),
        ["drops"] = row.Drops.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
    };

    private static Dictionary<string, object?> SlotJson(SlotDecision slot) => new()
    {
        ["slot"] = slot.Slot,
        ["atMs"] = slot.AtMs,
        ["action"] = ActionName(slot.Action),
        ["dotInjected"] = slot.DotInjected,
        ["rank"] = slot.Rank,
        ["maintainRanks"] = slot.MaintainRanks
            .Select(static entry => new Dictionary<string, object?>
            {
                ["action"] = ActionName(entry.Action),
                ["rank"] = entry.Rank,
            })
            .ToArray(),
    };

    private static int ParseArmCount(ParseArmReading reading, string status) =>
        reading.Diagnostics.Count(diagnostic => diagnostic.Status == status);

    private static Dictionary<string, object?> ParseArmSlotJson(ParseArmSlotDiagnostic slot) => new()
    {
        ["slot"] = slot.Slot,
        ["action"] = ActionName(slot.ParseAction),
        ["atMs"] = slot.AtMs < 0 ? null : slot.AtMs,
        ["actual"] = slot.Actual is { } actual ? ActionName(actual) : null,
        ["status"] = slot.Status,
        ["note"] = slot.Note,
        ["rank"] = slot.Rank < 0 ? null : slot.Rank,
        ["inSlotCandidateSet"] = slot.InSlotCandidateSet,
        ["chosen"] = slot.PolicyChosen is { } chosen ? ActionName(chosen) : null,
        ["candidateCount"] = slot.CandidateCount,
    };

    private static void WriteJson(string path, Dictionary<string, object?> payload)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        File.WriteAllText(fullPath, JsonSerializer.Serialize(payload, options));
    }

    private static void PrintReport(
        IReadOnlyList<WindowOrderRow> rows,
        IReadOnlyList<CalibrationEntry> calibration,
        IReadOnlyDictionary<string, int> skipped,
        BudgetCounter budget,
        TimeSpan wall)
    {
        Console.WriteLine();
        Console.WriteLine("== E2 window-order ==");
        Console.WriteLine(
            "  parse rank  startMs    n   m        a        b        c   r_window  r_episode  episodes valid dot  note");
        foreach (var row in rows)
        {
            Console.WriteLine(DescribeRow(row));
            PrintParseArmDiagnostics(row);
        }

        var verdict = Decide(rows.Select(ToSample).ToArray());
        var cMinusB = rows
            .Where(static row => row.Valid && row.CMinusB is not null)
            .Select(static row => row.CMinusB!.Value)
            .ToArray();
        Console.WriteLine(
            $"verdict: metric={verdict.Metric} "
            + $"medianRWindow={(verdict.ValidWindows == 0 ? "n/a" : verdict.Median.ToString("P3", CultureInfo.InvariantCulture))} "
            + $"positiveShare={(verdict.ValidWindows == 0 ? "n/a" : verdict.PositiveShare.ToString("P1", CultureInfo.InvariantCulture))} "
            + $"validWindows={verdict.ValidWindows}/{rows.Count} "
            + $"parsesWithValidWindows={verdict.ParsesWithValidWindows} -> {verdict.Value}");
        Console.WriteLine(
            $"  r_episode median={(verdict.MedianREpisode is { } episode ? episode.ToString("P3", CultureInfo.InvariantCulture) : "n/a")} "
            + $"c-b median={(cMinusB.Length == 0 ? "n/a" : Median(cMinusB).ToString("0.0", CultureInfo.InvariantCulture))} "
            + $"(n={cMinusB.Length})");
        Console.WriteLine($"  invalid/skipped: {DescribeCounts(skipped)}");
        if (calibration.Count == 0)
        {
            Console.WriteLine("calibration: none (no window with N<=3)");
        }
        else
        {
            Console.WriteLine(
                $"calibration: windows={calibration.Count} maxCombinations={CalibrationMaxCombinations} "
                + "(baseline top-C per slot; c is a lower bound)");
            foreach (var entry in calibration)
            {
                Console.WriteLine(
                    $"  parse={entry.ParseIndex + 1} rank={entry.Rank} window={entry.WindowIndex} "
                    + $"start={entry.StartMs} n={entry.N} combinations={entry.Combinations} episodes={entry.Episodes} "
                    + $"valid={entry.Valid} beam={(entry.BeamObjective is { } beam ? beam.ToString("0.0", CultureInfo.InvariantCulture) : "n/a")} "
                    + $"exhaustive={(entry.ExhaustiveObjective is { } exhaustive ? exhaustive.ToString("0.0", CultureInfo.InvariantCulture) : "n/a")} "
                    + $"diff={(entry.Difference is { } difference ? difference.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) : "n/a")}"
                    + (entry.Note is { } note ? $" note={note}" : string.Empty));
            }
        }

        Console.WriteLine($"budget: episodes={budget.Episodes} wall={wall.TotalSeconds:0.0}s");
    }

    private static string DescribeRow(WindowOrderRow row)
    {
        static string Number(double? value, string format) =>
            value is { } actual ? actual.ToString(format, CultureInfo.InvariantCulture) : "-";

        var notes = new List<string>(2);
        if (row.InvalidReason is { } reason)
            notes.Add(reason);
        if (row.ParseArm.Truncated)
            notes.Add("parse-truncated");
        if (row.ParseArm.Reason is { } parseArmReason)
            notes.Add($"parse-arm:{parseArmReason}");
        var injected = ParseArmCount(row.ParseArm, "injected");
        var unready = ParseArmCount(row.ParseArm, "unready");
        if (injected > 0)
            notes.Add($"injected={injected}");
        if (unready > 0)
            notes.Add($"unready={unready}");
        var dot = row.BestOrder.Count(static slot => slot.DotInjected);
        return string.Format(
            CultureInfo.InvariantCulture,
            "  {0,5} {1,4} {2,8} {3,3} {4,3} {5,8} {6,8} {7,8} {8,9} {9,9} {10,9} {11,-5} {12,3}  {13}",
            row.ParseIndex + 1,
            row.Rank,
            row.StartMs,
            row.N,
            row.M,
            row.ObjectiveA.ToString("0.0", CultureInfo.InvariantCulture),
            Number(row.ObjectiveB, "0.0"),
            Number(row.ObjectiveC, "0.0"),
            Number(row.RWindow, "+0.000%;-0.000%;0.000%"),
            Number(row.REpisode, "+0.000%;-0.000%;0.000%"),
            row.Episodes,
            row.Valid ? "yes" : "no",
            dot,
            string.Join(" ", notes));
    }

    private static string DescribeCounts(IReadOnlyDictionary<string, int> counts) =>
        counts.Count == 0 ? "-" : string.Join(" ", counts.Select(pair => $"{pair.Key}={pair.Value}"));

    // 非 `ready` 的槽逐条打出来：注入/不可用的动作名与那一帧策略的选择放在一起，
    // "解析打的是这一发、我们此刻只有这些候选"当场可读。
    private static void PrintParseArmDiagnostics(WindowOrderRow row)
    {
        foreach (var slot in row.ParseArm.Diagnostics)
        {
            if (slot.Status == "ready")
                continue;
            var at = slot.AtMs < 0 ? "-" : slot.AtMs.ToString(CultureInfo.InvariantCulture);
            var actual = slot.Actual is { } action ? ActionName(action) : "-";
            var chosen = slot.PolicyChosen is { } policyChoice ? ActionName(policyChoice) : "-";
            Console.WriteLine(
                $"        parse-arm slot={slot.Slot} action={ActionName(slot.ParseAction)} status={slot.Status} "
                + $"atMs={at} rank={slot.Rank} chosen={chosen} actual={actual} candidates={slot.CandidateCount}");
        }
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return 0;
        var sorted = values.OrderBy(static value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2d;
    }

    private static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);

    private static string ActionName(BardAction action) => BardActions.Of(action).Key.Value;

    private static bool IsMaintain(BardAction action)
    {
        foreach (var maintain in MaintainActions)
            if (action == maintain)
                return true;
        return false;
    }

    private static bool Contains(IReadOnlyList<SlotCandidate> choices, BardAction action)
    {
        for (var index = 0; index < choices.Count; index++)
            if (choices[index].Action == action)
                return true;
        return false;
    }

    private static IReadOnlyList<BardCandidateScore> TopCandidates(
        IReadOnlyList<BardCandidateScore> candidates, int count)
    {
        var take = Math.Min(count, candidates.Count);
        var top = new BardCandidateScore[take];
        for (var index = 0; index < take; index++)
            top[index] = candidates[index];
        return top;
    }

    private static void Count(SortedDictionary<string, int> counts, string key) =>
        counts[key] = counts.GetValueOrDefault(key) + 1;

    // ---------------------------------------------------------------- 束搜索的节点与读数

    /// <summary>
    /// 束里的一个节点：`Order` = 已完成的前缀（长度 = 已固定的槽数），`Result` = 用这份前缀跑出来的
    /// 完整 episode，`Snapshots` = 同一场里每个"策略本来就要交 GCD"的候选面（按 `AtMs` 去重取第一条）。
    ///
    /// `Parent` 只用于把最优完整顺序还原成逐槽读数（前缀树的一支），不参与剪枝。
    /// </summary>
    private sealed class SearchNode
    {
        public SearchNode(
            SearchNode? parent,
            IReadOnlyList<BardAction> order,
            EpisodeResult result,
            SnapshotLog snapshots,
            bool dotInjected,
            int rank,
            long slotAtMs,
            IReadOnlyList<MaintainRank> maintainRanks)
        {
            Parent = parent;
            Order = order;
            Result = result;
            Snapshots = snapshots;
            DotInjected = dotInjected;
            Rank = rank;
            SlotAtMs = slotAtMs;
            MaintainRanks = maintainRanks;
        }

        public SearchNode? Parent { get; }

        public IReadOnlyList<BardAction> Order { get; }

        public EpisodeResult Result { get; }

        public SnapshotLog Snapshots { get; }

        /// <summary>这一槽是不是把 top-C 之外的 DoT 硬塞进候选后才被选中的。</summary>
        public bool DotInjected { get; }

        /// <summary>这一槽的动作在候选快照里的原始位次（0 起；根为 −1）。</summary>
        public int Rank { get; }

        /// <summary>展开这一槽时用的提交时刻（父 rollout 里第 k+1 个窗内 GCD 的 `AtMs`；根为 −1）。</summary>
        public long SlotAtMs { get; }

        /// <summary>展开这一槽时候选快照里 Maintain 三条的原始位次。</summary>
        public IReadOnlyList<MaintainRank> MaintainRanks { get; }

        public double Objective => Result.ObjectiveValue;
    }

    /// <summary>一场 episode 的候选快照，按 `AtMs` 去重（同一帧两次求值只留第一条）。</summary>
    private sealed class SnapshotLog
    {
        private readonly List<GcdCandidateSnapshot> _snapshots = new(256);

        public void Add(GcdCandidateSnapshot snapshot) => _snapshots.Add(snapshot);

        public bool TryGet(long atMs, out GcdCandidateSnapshot snapshot)
        {
            foreach (var candidate in _snapshots)
            {
                if (candidate.AtMs != atMs)
                    continue;
                snapshot = candidate;
                return true;
            }

            snapshot = default;
            return false;
        }
    }

    /// <summary>episode 预算读数：这一轮一共跑了多少场。</summary>
    private sealed class BudgetCounter
    {
        public int Episodes { get; private set; }

        /// <summary>跑一场**已经有结果**的 episode（基线）也要计入预算。</summary>
        public void CountEpisode() => Episodes++;

        public (EpisodeResult Result, SnapshotLog Snapshots) RunObserved(
            float[] weights,
            EpisodeOptions episode,
            EpisodeScenario scenario,
            IReadOnlyList<(long StartMs, long EndMs)>? watchWindows,
            GcdInterventions? interventions)
        {
            Episodes++;
            return WindowOrderExperiment.RunObserved(weights, episode, scenario, watchWindows, interventions);
        }
    }

    /// <summary>一个窗的束搜索结果（`BestObjective` = `c`；`BestNode` 为 null = 没有完整顺序）。</summary>
    private sealed record SearchOutcome(
        double? BestObjective,
        SearchNode? BestNode,
        IReadOnlyDictionary<string, int> Drops);

    /// <summary>一个槽的候选（`Rank` = 在快照候选表里的原始位次，0 起；`DotInjected` = 硬塞的 DoT）。</summary>
    internal readonly record struct SlotCandidate(BardAction Action, bool DotInjected, int Rank);

    /// <summary>快照里一条 Maintain 的原始位次。</summary>
    internal readonly record struct MaintainRank(BardAction Action, int Rank);

    /// <summary>最优完整顺序里的一槽（`Rank` = 该动作在候选表里的位次；`-1` = 根/未记录）。</summary>
    internal readonly record struct SlotDecision(
        int Slot,
        long AtMs,
        BardAction Action,
        bool DotInjected,
        int Rank,
        IReadOnlyList<MaintainRank> MaintainRanks);

    /// <summary>
    /// 解析臂（§6.2）的一条读数；`Reason` 非 null = 不可用，`Objective` 为 null。
    /// `Diagnostics` 是逐槽的只读诊断（见 <see cref="ParseArmSlotDiagnostic"/>），不参与可用性判定。
    /// </summary>
    internal readonly record struct ParseArmReading(
        int M,
        int Slots,
        int Applied,
        int Shortfall,
        int Misses,
        bool Truncated,
        string? Reason,
        double? Objective,
        IReadOnlyList<ParseArmSlotDiagnostic> Diagnostics)
    {
        /// <summary>这一臂能不能给 `b`：原因非 null = 不可用，`c − b` 没有值（不当 0）。</summary>
        public bool Usable => Reason is null;
    }

    /// <summary>
    /// 解析臂一槽的诊断（只读）：解析要什么、那一帧策略的全部候选表（`GcdCandidateSnapshot.Candidates`）
    /// 里有没有它、它在不在槽候选集（`top-C ∪ Maintain`）里、实际交出去的是什么。
    ///
    /// `Status`：`ready`（在槽候选集里）、`injected`（在全表里、不在槽候选集里 = §5 的注入）、
    /// `unready`（不在全表里：此刻不 ready / 被手动控制挡掉）、`no-*`（这一槽没有可读的帧，见 `Note`）。
    /// `Rank` 是它在全表里的位次（0 起；`-1` = 不在表里）。**`unready` 不伪造候选、不当 0**。
    /// </summary>
    internal readonly record struct ParseArmSlotDiagnostic(
        int Slot,
        BardAction ParseAction,
        BardAction? Actual,
        long AtMs,
        int Rank,
        bool InSlotCandidateSet,
        BardAction? PolicyChosen,
        int CandidateCount,
        string? Note)
    {
        public string Status => Note ?? (Rank < 0 ? "unready" : InSlotCandidateSet ? "ready" : "injected");

        public static ParseArmSlotDiagnostic Missing(int slot, BardAction action, string note) =>
            new(slot, action, null, -1, -1, false, null, 0, note);
    }

    /// <summary>
    /// 一个窗的读数。`Valid` = 有完整顺序（`ObjectiveC` 非 null）**且**窗内期望伤害 &gt; 0
    /// （分母可评估）；`InvalidReason` 单列，不当 0。
    /// </summary>
    internal sealed record WindowOrderRow(
        int ParseIndex,
        int Rank,
        int WindowIndex,
        long StartMs,
        int N,
        int M,
        double ObjectiveA,
        double? ObjectiveB,
        double? ObjectiveC,
        double WindowExpectedDamage,
        ParseArmReading ParseArm,
        IReadOnlyList<SlotDecision> BestOrder,
        int Episodes,
        IReadOnlyDictionary<string, int> Drops,
        string? InvalidReason)
    {
        public bool Valid => InvalidReason is null;

        public double? Delta => ObjectiveC is { } objective ? objective - ObjectiveA : null;

        public double? RWindow => Delta is { } delta && WindowExpectedDamage > 0 ? delta / WindowExpectedDamage : null;

        public double? REpisode => Delta is { } delta && ObjectiveA > 0 ? delta / ObjectiveA : null;

        public double? CMinusB => ObjectiveC is { } objective && ObjectiveB is { } parseArm
            ? objective - parseArm
            : null;
    }

    /// <summary>判定用的逐窗样本：`RWindow` 为 null = 不可评估（没有完整顺序或分母 0），被排除。</summary>
    internal readonly record struct WindowOrderSample(
        int ParseIndex,
        double Delta,
        double? RWindow,
        double? REpisode);

    /// <summary>§6.4 的判定结果（`Value` 是 `lever` / `not-lever` / `no-object`）。</summary>
    internal readonly record struct WindowOrderVerdict(
        string Metric,
        double Median,
        double PositiveShare,
        double? MedianREpisode,
        int ValidWindows,
        int ParsesWithValidWindows,
        string Value);

    /// <summary>§6.3 校准的一窗：穷举的 `ObjectiveValue` 与束搜索的差（`diff = c − exhaustive`，应 ≤ 0）。</summary>
    private sealed record CalibrationEntry(
        int ParseIndex,
        int Rank,
        int WindowIndex,
        long StartMs,
        int N,
        int Combinations,
        int Episodes,
        int Valid,
        double? ExhaustiveObjective,
        double? BeamObjective,
        double? Difference,
        string? Note)
    {
        public static CalibrationEntry Unavailable(
            int parseIndex, int rank, int windowIndex, long startMs, int n, string note) =>
            new(parseIndex, rank, windowIndex, startMs, n, 0, 0, 0, null, null, null, note);

        public Dictionary<string, object?> ToJson() => new()
        {
            ["parse"] = ParseIndex + 1,
            ["rank"] = Rank,
            ["window"] = WindowIndex,
            ["startMs"] = StartMs,
            ["n"] = N,
            ["combinations"] = Combinations,
            ["episodes"] = Episodes,
            ["valid"] = Valid,
            ["beam"] = BeamObjective is { } beam ? Round(beam, 2) : null,
            ["exhaustive"] = ExhaustiveObjective is { } exhaustive ? Round(exhaustive, 2) : null,
            ["difference"] = Difference is { } difference ? Round(difference, 2) : null,
            ["note"] = Note,
        };
    }
}
