using System.Runtime.InteropServices;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval deviants`（训练方案 P1）：**反事实偏离找"真错"**。
///
/// <para>
/// 沿生产策略的轨迹采集决策点；在每个点上把**每一个**合法候选强制成首动作，之后用同一份
/// 生产单步前瞻、在**共同随机数**下续跑到视界。于是每个候选都有一个可复算的整段回报，
/// 三段拆账（direct / dot / party）逐段与内核自报的总数对账，<c>unattributed</c> 必须为 0。
/// </para>
/// <para>
/// 参照取**实测最强的候选**，而不是教师：教师（`PlanOracle`）在这台机器上永远撞预算
/// （`eval siblings` 记录过 <c>expanded=150 009 / OptimalityProven=false</c>），拿它当"真值"
/// 量到的是"模型 vs 一个更差的策略"。实测续跑是真最优的**下界**，而且是可复现的数。
/// </para>
/// <para>
/// 输出的是**错误清单**：闭式估值挑中的那一发与实测最强那一发不同的局面，差多少、差在哪一段。
/// 这是 P2 的靶子，也是 P3 的验证集。
/// </para>
/// <para>
/// <b>剔除两类局面</b>（计划 P1 的"剔除 repeat / signal 不达标的局面"）：
/// ① 同一个父状态（时刻 × 状态键）只算一次——重复的局面会把一个错误放大成十个；
/// ② 实测最强与次强之差不到最强 1% 的局面不算——那种局面上"选错"是噪声，不是错。
/// </para>
/// </summary>
internal static class DeviantsCommand
{
    /// <summary>内核终点的默认值（与 `eval siblings` / `eval reconcile` 同一个）。</summary>
    private const long KernelHorizonMs = 60_000;

    /// <summary>续跑与估值的默认视界：45 秒 ≈ 两个 120 秒团辅窗口的间隔。</summary>
    private const long DefaultHorizonMs = 45_000;

    /// <summary>每条轨迹最多采多少个决策点。</summary>
    private const int DefaultPoints = 40;

    /// <summary>
    /// 续跑的步数硬上限（只防死循环；真正的终点是视界）。
    ///
    /// <para>
    /// 预算用**时间**而不是步数：一个"步"既可能是 GCD 也可能是 oGCD，固定步数会让
    /// 先打 oGCD 的分支白赚一个 GCD。实测就是这么回事——早先按 6 步比较时，21/22 个局面
    /// 都是"barrage 赢、模型去打了某一发 GCD"，差额恒为 891.48（两发 refulgent 的量级）。
    /// 那是步数口径差，不是策略差。
    /// </para>
    /// <para>
    /// 终点还必须与**模型看到的视界相同**（45 秒）：模型比的是 <c>首步 + 45 秒的 V</c>，
    /// 若实测只算 15 秒，"这 15 秒里谁更值钱"与"模型该选谁"就不是同一个问题——
    /// 短窗里占优的动作完全可能长跑更差，那会把"模型没错"判成错。
    /// </para>
    /// </summary>
    private const int MaxRolloutSteps = 64;

    /// <summary>
    /// `--search-continuation` 下续跑用的三个生产常数，照抄 `BardPlannerBridge`：
    /// 视界 `PlanFeatures.LookAheadMs`（37 500 ms）、深度 `PlanMaxDepth`（2 × 15 × 3 = 90）、
    /// 节点预算 `PlanNodeBudget`（250）。**必须照抄而不是另取**：这条续跑的全部合法性
    /// 就来自"它与生产是同一份装配"，一旦这里的数字与生产不同，标签又变成另一个策略的读数。
    /// </summary>
    private const long ProductionLookAheadMs = 37_500;

    /// <summary>见 <see cref="ProductionLookAheadMs"/>：生产的搜索深度上限。</summary>
    private const int ProductionMaxDepth = 2 * 15 * 3;

    /// <summary>见 <see cref="ProductionLookAheadMs"/>：生产的单次搜索节点预算。</summary>
    private const int ProductionNodeBudget = 250;
    /// <summary>种子起点（与 `eval e2e` / `eval ratio` 同一档训练分区）。</summary>
    private const int DefaultFirstSeed = 10_000;

    /// <summary>种子的默认个数（每个种子 = 一条 proc / 相位不同的世界线）。</summary>
    private const int DefaultSeeds = 4;

    /// <summary>
    /// **信号门**：实测最强与次强之差低于"最强的这个比例"时，这个局面对"选没选对"没有分辨力。
    /// 取 1% 而不是某个绝对量：局面本身的量级从几十到上千，绝对阈值在两端都会判错。
    /// </summary>
    private const float SignalFraction = 0.01f;

    /// <summary>
    /// **汇总判据的相对容差**：汇总未归因 = 逐行 (Ear − Eef) 的单精度残差之和，
    /// 它的量级随行数增长（169 行时约 1.4e-6 × 行数 × 平均差额）。
    /// 逐条 ledger 的对账另有判据（每条自己的 <c>Unattributed</c>），这里只判定"汇总没走样"。
    /// </summary>
    private const float AggregateToleranceFraction = 1e-4f;

    /// <summary>未归因的容差（绝对量；总和的相对误差会随轨迹变长放大，所以不用相对量）。</summary>
    private const float UnattributedTolerance = 1e-2f;

    /// <summary>`--json` 里的字段名用 camelCase：与 `eval ratio` / `eval e2e` 的产物同一套读法。</summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>错误清单默认打多少条（全量进 `--json`）。</summary>
    private const int MaxReportedErrors = 20;

    internal static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var horizonMs = options.SiblingHorizonMs > 0 ? options.SiblingHorizonMs : DefaultHorizonMs;
        var firstSeed = options.SeedFrom ?? DefaultFirstSeed;
        var lastSeed = options.SeedTo ?? (firstSeed + DefaultSeeds);
        var pointsPerTrajectory = options.DeviantPoints > 0 ? options.DeviantPoints : DefaultPoints;
        if (lastSeed <= firstSeed)
            throw new ArgumentException("--seeds must describe a non-empty range (from < to).");

        var fixtures = new[] { "cold", "engaged" };
        var collectPairs = options.DeviantPairs;
        var searchContinuation = options.DeviantSearchContinuation;

        // 每条轨迹（夹具 × 种子）自成一体：自己的内核、自己的随机源、自己的估值器，
        // 轨迹之间没有共享可变状态。因此可以按轨迹并行，而**输出顺序必须固定**——
        // 读数会进 `--json`，顺序随线程调度变会让两次跑出两份不同的文件。
        var jobs = new List<(string Fixture, ulong Seed)>((lastSeed - firstSeed) * fixtures.Length);
        foreach (var fixture in fixtures)
        {
            for (var seed = firstSeed; seed < lastSeed; seed++)
                jobs.Add((fixture, (ulong)seed));
        }

        var collected = new TrajectoryReading[jobs.Count];
        var threads = options.Threads > 0 ? options.Threads : 1;
        if (threads > 1)
        {
            Parallel.For(
                0,
                jobs.Count,
                new ParallelOptions { MaxDegreeOfParallelism = threads },
                index => collected[index] = Measure(jobs[index].Fixture, jobs[index].Seed, horizonMs, pointsPerTrajectory, collectPairs, searchContinuation));
        }
        else
        {
            for (var index = 0; index < jobs.Count; index++)
                collected[index] = Measure(jobs[index].Fixture, jobs[index].Seed, horizonMs, pointsPerTrajectory, collectPairs, searchContinuation);
        }

        var readings = new List<TrajectoryReading>(collected);

        var points = readings.Sum(static reading => reading.Points);
        var evaluated = readings.Sum(static reading => reading.Evaluated);
        var repeats = readings.Sum(static reading => reading.SkippedRepeat);
        var signals = readings.Sum(static reading => reading.SkippedSignal);
        var errors = readings.SelectMany(static reading => reading.Errors).ToArray();
        var pairs = readings.SelectMany(static reading => reading.Point).ToArray();
        var candidateRows = pairs.Sum(static row => row.Candidates.Count);

        Console.WriteLine(
            $"deviants horizon={horizonMs}ms fixtures=cold,engaged seeds={firstSeed}:{lastSeed}"
            + $" points={points} evaluated={evaluated} skippedRepeat={repeats} skippedSignal={signals} errors={errors.Length}");
        if (collectPairs)
            Console.WriteLine($"deviants: pairs points={pairs.Length} candidates={candidateRows}");

        foreach (var reading in readings)
        {
            Console.WriteLine(
                $"  {reading.Fixture,-8} seed={reading.Seed} points={reading.Points,3}"
                + $" evaluated={reading.Evaluated,3} repeat={reading.SkippedRepeat,3} signal={reading.SkippedSignal,3}"
                + $" mismatch={reading.Mismatches,3} regret={reading.RegretTotal,10:0.###}");
        }

        if (errors.Length > 0)
        {
            Console.WriteLine("  error list (worst measured regret first):");
            Console.WriteLine("    t(ms)  fixture   seed  candidates  best                 model                regret     | direct      dot    party");
            foreach (var row in errors.OrderByDescending(static error => error.Regret).Take(MaxReportedErrors))
            {
                Console.WriteLine(
                    $"    {row.AtMs,6}  {row.Fixture,-8} {row.Seed,5} {row.Candidates,10}  {row.BestKey,-20} {row.ModelKey,-20}"
                    + $" {row.Regret,8:0.###}     | {row.Direct,8:0.###} {row.Dot,8:0.###} {row.Party,8:0.###}");
            }

            if (errors.Length > MaxReportedErrors)
                Console.WriteLine($"    ... ({errors.Length - MaxReportedErrors} more in --json)");
        }

        var regretTotal = errors.Sum(static error => (double)error.Regret);
        var directTotal = errors.Sum(static error => (double)error.Direct);
        var dotTotal = errors.Sum(static error => (double)error.Dot);
        var partyTotal = errors.Sum(static error => (double)error.Party);
        var unattributed = regretTotal - directTotal - dotTotal - partyTotal;
        // 汇总的未归因是**逐行相加**的残差，所以它按相对量判：169 行 × 每行约 1.4e3 的
        // 单精度累加误差本来就在 1e-6 量级，绝对 1e-2 会把这个量级的正常舍入判成"账对不上"。
        // 真正逐段对账的判据在上面（每一条 ledger 自己的 `Unattributed`）。
        var unattributedTolerance = Math.Max(UnattributedTolerance, AggregateToleranceFraction * Math.Abs(regretTotal));
        Console.WriteLine(
            $"  summary regret={regretTotal,10:0.###} direct={directTotal,9:0.###} dot={dotTotal,9:0.###}"
            + $" party={partyTotal,9:0.###} unattributed={unattributed,10:0.######}"
            + $" (tolerance {unattributedTolerance:0.#######})");

        if (options.JsonPath is { } jsonPath)
        {
            var payload = new
            {
                command = "eval-deviants",
                horizonMs,
                firstSeed,
                lastSeed,
                points,
                evaluated,
                skippedRepeat = repeats,
                skippedSignal = signals,
                totals = new { regret = regretTotal, direct = directTotal, dot = dotTotal, party = partyTotal, unattributed },
                trajectories = readings.Select(static reading => new
                {
                    reading.Fixture,
                    reading.Seed,
                    points = reading.Points,
                    reading.Evaluated,
                    reading.SkippedRepeat,
                    reading.SkippedSignal,
                    reading.Mismatches,
                    reading.RegretTotal,
                    reading.WorstUnattributed,
                }),
                errors = errors.Select(static error => new
                {
                    error.Fixture,
                    error.Seed,
                    error.AtMs,
                    best = error.BestKey,
                    model = error.ModelKey,
                    error.Regret,
                    error.Signal,
                    error.Direct,
                    error.Dot,
                    error.Party,
                    error.Unattributed,
                    error.Residual,
                    error.Candidates,
                    error.ModelMeasured,
                }),
                candidatePoints = collectPairs
                    ? pairs.Select(static row => new
                    {
                        row.Fixture,
                        row.Seed,
                        row.AtMs,
                        row.Features,
                        candidates = row.Candidates.Select(static candidate => new
                        {
                            candidate.Key,
                            candidate.Model,
                            candidate.Measured,
                            candidate.Direct,
                            candidate.Dot,
                            candidate.Party,
                        }),
                    })
                    : null,
            };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(payload, JsonOptions));
            Console.WriteLine($"deviants: out={jsonPath}");
        }

        // 判据两条，都是"读数能不能当读数"：
        // ① 每一段的拆账都必须与内核总数对上（否则三段之差不是"差在哪"，只是没算完）；
        // ② 至少有一个局面真的被评过（一个都没有 = 采集本身坏了，不是"模型完美"）。
        var worst = readings.Count == 0 ? 0f : readings.Max(static reading => reading.WorstUnattributed);
        if (worst > UnattributedTolerance)
        {
            Console.Error.WriteLine(
                $"deviants: at least one counterfactual ledger did not reconcile with the kernel (worst |unattributed| = {worst:0.######})"
                + " -- the three-segment regret would not mean what it says.");
            return 1;
        }

        if (evaluated == 0)
        {
            Console.Error.WriteLine("deviants: no decision point survived the repeat/signal filters -- nothing to learn from.");
            return 1;
        }

        return 0;
    }

    /// <summary>一个候选在某个决策点上的读数。</summary>
    private readonly record struct CandidateReading(int Index, string Key, float Model, float Measured, PlanRewardSplit Split);

    /// <summary>
    /// 落盘的一个候选行（`--pairs`）：同父状态下每个候选的"模型分"与"实测回报"。
    ///
    /// <para>
    /// 这是候选级训练标签的唯一来源——组内可比，且实测回报已经过三段对账
    /// （`unattributed ≈ 0`）。训练要回答的是"同一父状态里哪个候选更好"，
    /// 只有整组齐全时这个问题才有意义，所以错误清单里那些"只留一行"的数据不能当标签。
    /// </para>
    /// </summary>
    private readonly record struct CandidateRow(string Key, float Model, float Measured, float Direct, float Dot, float Party);

    /// <summary>
    /// 落盘的一个决策点：一条父状态 + 它的全部候选 + 该状态的**特征行**。
    ///
    /// <para>
    /// 特征行是生产口径（`PlanFeatures.Write`，跨度固定 37 500 ms），与 `eval leaf-log`
    /// 落的那一份同源；带它出来的目的是让候选级模型能看见上下文——只靠候选描述符的话，
    /// 同一父状态内的候选排序就退化成一张静态动作表。
    /// </para>
    /// </summary>
    private readonly record struct PointRow(
        string Fixture,
        ulong Seed,
        long AtMs,
        IReadOnlyList<float> Features,
        IReadOnlyList<CandidateRow> Candidates);

    /// <summary>一条世界线（副本 × 种子）的采集结果。</summary>
    private readonly record struct TrajectoryReading(
        string Fixture,
        ulong Seed,
        int Points,
        int Evaluated,
        int SkippedRepeat,
        int SkippedSignal,
        int Mismatches,
        float RegretTotal,
        float WorstUnattributed,
        IReadOnlyList<ErrorRow> Errors,
        IReadOnlyList<PointRow> Point);

    /// <summary>错误清单的一行：闭式估值挑中的那一发不是实测最强的那一发。</summary>
    private readonly record struct ErrorRow(
        string Fixture,
        ulong Seed,
        long AtMs,
        string BestKey,
        string ModelKey,
        float Regret,
        float Signal,
        float Direct,
        float Dot,
        float Party,
        float Unattributed,
        float Residual,
        int Candidates,
        float ModelMeasured);

    private static TrajectoryReading Measure(
        string fixture,
        ulong seed,
        long horizonMs,
        int maxPoints,
        bool collectPairs,
        bool searchContinuation)
    {
        var kernel = BardFixture.CreateKernel(KernelHorizonMs);
        var start = BardFixture.CreateStart(kernel);
        if (!string.Equals(fixture, "cold", StringComparison.Ordinal)
            && !BardFixture.Engage(kernel, ref start, out var reason))
        {
            Console.Error.WriteLine($"deviants: could not build the engaged fixture: {reason}");
            return new TrajectoryReading(fixture, seed, 0, 0, 0, 0, 0, 0f, 0f, [], []);
        }

        var horizon = start.NowMs + horizonMs;
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var continuation = new PlanAction[PlanCapacity.CandidateActions];
        var values = new BardValueEstimator(kernel, horizonMs, valueModel: null);
        var source = new ScenarioRandomSource(seed);

        var errors = new List<ErrorRow>();
        var pairs = new List<PointRow>();
        var seen = new HashSet<(long, long)>();
        var points = 0;
        var evaluated = 0;
        var repeats = 0;
        var signals = 0;
        var mismatches = 0;
        var regretTotal = 0f;
        var worstUnattributed = 0f;

        var state = start;
        // 迭代上限：零时长动作（同一个瞬间连打几发 oGCD）是合法的，所以不能靠"时间必须前进"
        // 来保证停机；这里给一个与采样点数成比例的硬上限。
        var budget = maxPoints * 8 + 16;
        while (points < maxPoints && state.NowMs < horizon && budget-- > 0)
        {
            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            if (!seen.Add((state.NowMs, state.ComputeCheapKey())))
            {
                repeats++;
            }
            else
            {
                var point = Evaluate(kernel, state, buffer.AsSpan(0, count), continuation, horizon, values, source, fixture, seed, collectPairs, searchContinuation);
                if (point is { } reading)
                {
                    evaluated++;
                    worstUnattributed = MathF.Max(worstUnattributed, reading.WorstUnattributed);
                    if (reading.Signal < SignalFraction * MathF.Abs(reading.Best) || reading.Signal <= 0f)
                    {
                        signals++;
                    }
                    else
                    {
                        points++;
                        // 成对表落在"有分辨力"的局面之后，与 points 同一口径：被信号门剔掉的局面
                        // 里"谁最强"本身就是噪声，拿它当标签会把噪声教给模型。
                        if (collectPairs)
                            pairs.Add(new PointRow(fixture, seed, reading.AtMs, reading.Features, reading.Rows));
                        if (reading.Error is { } error)
                        {
                            errors.Add(error);
                            mismatches++;
                            regretTotal += error.Regret;
                        }
                    }
                }
            }

            // 沿生产策略走一步（与正在被评的那份续跑同一口径：首步收益 + 后继估值）。
            if (!TryFollow(kernel, state, horizon, buffer.AsSpan(0, count), values, source, searchContinuation, out var step))
                break;

            state = step.Next;
        }

        return new TrajectoryReading(fixture, seed, points, evaluated, repeats, signals, mismatches, regretTotal, worstUnattributed, errors, pairs);
    }

    /// <summary>一个决策点的读数。</summary>
    private readonly record struct PointEvaluation(
        long AtMs,
        int Candidates,
        float Best,
        float Signal,
        float WorstUnattributed,
        IReadOnlyList<float> Features,
        IReadOnlyList<CandidateRow> Rows,
        ErrorRow? Error);

    /// <summary>
    /// 续跑一步：<paramref name="search"/> 为假时走单步贪心，为真时走与生产同一条装配。
    ///
    /// <para>
    /// 两条路返回同一个 <see cref="PlanGreedyRollout.Choice"/> 形状，调用方不必知道用的是哪条——
    /// 它们只读 <c>Action</c> / <c>Next</c> / <c>EffectiveAtMs</c>。<c>Immediate</c> 与 <c>Tail</c>
    /// 在搜索路径上**没有对应物**（搜索给的是整条轨迹的 ledger 分），因此留 0：
    /// 不要拿它当"这一步值多少"，它只在贪心路径上才是那个数。
    /// </para>
    /// </summary>
    private static bool TryFollow(
        BardPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        ReadOnlySpan<PlanAction> candidates,
        BardValueEstimator values,
        IPlanRandomSource source,
        bool search,
        out PlanGreedyRollout.Choice choice)
    {
        if (!search)
            return PlanGreedyRollout.TryChoose(kernel, state, horizonMs, candidates, values.EstimateReturnToGo, source, out choice);

        choice = default;
        // 缓冲必须与 `candidates` 分开：搜索会往自己的候选缓冲里写，而调用方还在读原数组。
        var searchBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var plan = PlanDeadlineSearch.Run(
            kernel,
            state,
            state.NowMs + ProductionLookAheadMs,
            PlanDeadline.Unbounded,
            ProductionMaxDepth,
            values.EstimateReturnToGo,
            searchBuffer,
            ProductionNodeBudget);
        if (!plan.HasPlan)
            return false;

        var first = plan.Steps[0];
        if (first.IsAdvance)
        {
            var advanced = kernel.AdvanceTo(state, first.AdvancedToMs, source, events: null);
            if (!advanced.IsValid)
                return false;

            choice = new PlanGreedyRollout.Choice(default, advanced.NextState, first.AdvancedToMs, 0f, 0f);
            return true;
        }

        if (!kernel.Apply(state, first.Action, source, out var next, out var effectiveAtMs))
            return false;

        choice = new PlanGreedyRollout.Choice(first.Action, next, effectiveAtMs, 0f, 0f);
        return true;
    }

    /// <summary>
    /// 在 <paramref name="parent"/> 上把每个候选强制成首动作，再按生产单步前瞻续跑到视界。
    ///
    /// <para>
    /// **每个候选都从同一个父状态、同一条世界线出发**（<paramref name="source"/> 是按随机键取值的，
    /// 不是游标）：这是共同随机数在这里的全部含义——候选之间的差因此是策略差，不是运气差。
    /// </para>
    /// </summary>
    private static PointEvaluation? Evaluate(
        BardPlanningKernel kernel,
        in PlannerState parent,
        ReadOnlySpan<PlanAction> candidates,
        PlanAction[] continuation,
        long horizonMs,
        BardValueEstimator values,
        IPlanRandomSource source,
        string fixture,
        ulong seed,
        bool collectPairs,
        bool searchContinuation)
    {
        var readings = new List<CandidateReading>(candidates.Length);
        var worstUnattributed = 0f;
        // 所有候选共用的比较窗终点 = **模型自己看到的那个视界**（不是"各跑 N 步"，
        // 也不是某个更短的窗）。模型比的是"首步 + 到视界的 V"，实测就必须算到同一个视界，
        // 否则"这 15 秒里谁更值钱"与"模型该选谁"不是同一个问题。
        var targetEndMs = horizonMs;

        for (var index = 0; index < candidates.Length; index++)
        {
            var candidate = candidates[index];
            PlannerState next;
            long effectiveAtMs;
            if (candidate.IsWait)
            {
                var waitUntil = Math.Min(candidate.WaitUntilMs, horizonMs);
                if (waitUntil <= parent.NowMs)
                    continue;

                var advanced = kernel.AdvanceTo(parent, waitUntil, source, events: null);
                if (!advanced.IsValid)
                    continue;

                next = advanced.NextState;
                effectiveAtMs = waitUntil;
            }
            else if (!kernel.Apply(parent, candidate, source, out next, out effectiveAtMs))
            {
                continue;
            }

            // 模型分 = 首步收益 + 后继的闭式估值。这就是生产那一帧真正比较的那个数。
            var tail = values.EstimateReturnToGo(next, horizonMs);
            if (float.IsNaN(tail))
                continue;

            var immediate = kernel.RewardOfTransition(parent, candidate, next, parent.NowMs, effectiveAtMs);
            if (float.IsNaN(immediate))
                continue;

            // 首步自己就落到比较窗之外（例如一个等 30 秒的候选）：它在这个窗口里没有可比性。
            // 硬把它截到窗口里会变成"另一个动作"，不截又会让它凭空多赚一段。
            if (effectiveAtMs > targetEndMs)
                continue;

            // 实测分：强制首动作 + 生产续跑，但**所有候选都补齐到同一个瞬时**（`targetEndMs`），
            // 整段账走 `PlanCumulativeLedger`（与 reconcile 同一份）。
            var steps = new List<PlanStep>(MaxRolloutSteps + 2) { PlanStep.FromAction(candidate) };
            var cursor = next;
            for (var step = 0; step < MaxRolloutSteps && cursor.NowMs < targetEndMs; step++)
            {
                var followCount = kernel.CandidateActions(cursor, continuation, out _);
                if (followCount <= 0)
                    break;

                if (!TryFollow(
                        kernel, cursor, horizonMs, continuation.AsSpan(0, followCount),
                        values, source, searchContinuation, out var follow))
                    break;

                // 越过窗口的那一步不要：续跑停在窗口边界，剩下的交给下面的 advance 段。
                if (follow.EffectiveAtMs > targetEndMs)
                    break;

                steps.Add(PlanStep.FromAction(follow.Action));
                cursor = follow.Next;
            }

            if (cursor.NowMs < targetEndMs)
                steps.Add(PlanStep.Advance(targetEndMs));

            var ledger = PlanCumulativeLedger.TryAccumulate(
                kernel, kernel.RewardSplitOfTransition, parent, CollectionsMarshal.AsSpan(steps), targetEndMs, source);
            if (!ledger.IsUsable || !ledger.StepsAligned)
                continue;

            worstUnattributed = MathF.Max(worstUnattributed, MathF.Abs(ledger.Unattributed));
            readings.Add(new CandidateReading(
                index,
                BardFixture.KeyOf(candidate.IsWait ? 0 : candidate.ActionId),
                immediate + tail,
                ledger.KernelTotal,
                new PlanRewardSplit(ledger.Direct, ledger.Dot, ledger.Party)));
        }

        // 只有一个候选能读数时，"最强"与"挑中"必然相同，这个局面没有分辨力。
        if (readings.Count < 2)
            return null;

        var bestIndex = 0;
        var modelIndex = 0;
        for (var index = 1; index < readings.Count; index++)
        {
            if (readings[index].Measured > readings[bestIndex].Measured)
                bestIndex = index;
            if (readings[index].Model > readings[modelIndex].Model)
                modelIndex = index;
        }

        var best = readings[bestIndex];
        var model = readings[modelIndex];

        // 次强：除掉"最强"以外的最高实测值。信号门要的是"最强比次强多出多少"。
        var second = float.NegativeInfinity;
        foreach (var reading in readings)
        {
            if (reading.Index != best.Index && reading.Measured > second)
                second = reading.Measured;
        }

        var gap = float.IsFinite(second) ? best.Measured - second : best.Measured;

        // 整组候选的读数（`--pairs` 才会被用到，构造代价是一次小循环）。
        var rows = new CandidateRow[readings.Count];
        for (var index = 0; index < readings.Count; index++)
        {
            var reading = readings[index];
            rows[index] = new CandidateRow(
                reading.Key,
                reading.Model,
                reading.Measured,
                reading.Split.Direct,
                reading.Split.Dot,
                reading.Split.Party);
        }

        // 特征行只在成对采集时才写：`PlanFeatures.Write` 要遍历目标与自身状态槽，
        // 默认路径（只出错误清单）没必要为一份不落盘的数组付这笔钱。
        float[] features = [];
        if (collectPairs)
        {
            features = new float[PlanFeatures.Count];
            var mask = new byte[PlanFeatures.MaskBytes];
            PlanFeatures.Write(in parent, PlanFeatures.LookAheadMs, features, mask);
        }

        if (best.Index == model.Index)
        {
            return new PointEvaluation(parent.NowMs, readings.Count, best.Measured, gap, worstUnattributed, features, rows, null);
        }

        // 错误清单：差多少、差在哪一段。
        // 差额用两个**整段回报**之差；三段之差是同样的两个 `PlanRewardSplit` 相减；
        // `unattributed` = 差额 − 三段之和，它必须约为 0——不为 0 说明两边的账不是同一把尺子。
        var delta = new PlanRewardSplit(
            best.Split.Direct - model.Split.Direct,
            best.Split.Dot - model.Split.Dot,
            best.Split.Party - model.Split.Party);
        var regret = best.Measured - model.Measured;
        var unattributed = regret - delta.Total;

        var error = new ErrorRow(
            fixture,
            seed,
            parent.NowMs,
            best.Key,
            model.Key,
            regret,
            gap,
            delta.Direct,
            delta.Dot,
            delta.Party,
            unattributed,
            worstUnattributed,
            readings.Count,
            model.Measured);

        return new PointEvaluation(parent.NowMs, readings.Count, best.Measured, gap, worstUnattributed, features, rows, error);
    }
}
