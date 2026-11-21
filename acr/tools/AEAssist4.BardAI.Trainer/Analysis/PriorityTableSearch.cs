using System.Globalization;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条 dev 副本在某个表下的读数（表为 null 就是贪心基线）。</summary>
/// <param name="Replica">哪一条副本。</param>
/// <param name="Reading">回放读数。</param>
internal sealed record PriorityDevReading(PriorityDevReplica Replica, ScenarioReplicaReading Reading)
{
    /// <summary>这条副本的坐标文字。</summary>
    public string Copy => FormattableString.Invariant($"{Replica.Set}#{Replica.Rank}");
}

/// <summary>坐标上升的一次提议：换了哪个桶的哪条车道、换前换后、dev 副本 的 Δ 与是否被接受。</summary>
/// <param name="Round">第几轮。</param>
/// <param name="Bucket">桶键。</param>
/// <param name="IsGcd">是否 GCD 车道。</param>
/// <param name="Before">换前该车道的有序列表（空桶时是"当帧实际选中"的那一条）。</param>
/// <param name="After">换后该车道的有序列表。</param>
/// <param name="Deltas">dev 副本 上相对"当前表"的 Δ期望伤害绝对值（按 dev 顺序）。</param>
/// <param name="DeltasPercent">dev 副本 上相对"当前表"的 Δ期望伤害百分比（按 dev 顺序）。</param>
/// <param name="ChangedCopies">
/// dev 副本 里决策哈希真的变了几条。它是"这条交换到底改了行为没有"的**测量**，
/// 不是从 Δ 里猜的：Δ 全 0 也可能是决策变了但期望伤害恰好相同。
/// </param>
/// <param name="Accepted">是否被接受。</param>
/// <param name="Reason">接受/拒绝理由（英文短句，报告里按出现次数聚合）。</param>
internal sealed record PriorityTableStep(
    int Round,
    string Bucket,
    bool IsGcd,
    IReadOnlyList<uint> Before,
    IReadOnlyList<uint> After,
    IReadOnlyList<double> Deltas,
    IReadOnlyList<double> DeltasPercent,
    int ChangedCopies,
    bool Accepted,
    string Reason)
{
    /// <summary>dev 副本 的 Δ 中位（旁证，不再是接受门槛）。</summary>
    public double MedianPercent => PriorityTableSearch.Median(DeltasPercent);

    /// <summary>dev 副本 的 Δ 合并均值——v2 判据的门槛就落在这个数上。</summary>
    public double MeanPercent => DeltasPercent.Count == 0 ? double.NaN : DeltasPercent.Average();

    /// <summary>dev 副本 里 Δ 不为 0 的条数（报告里与 <see cref="ChangedCopies"/> 并列）。</summary>
    public int NonZeroCopies => Deltas.Count(delta => delta != 0d);
}

/// <summary>一轮的汇总：提议数、接受数、拒绝数、这一轮接受项的增益。</summary>
/// <param name="Round">轮次。</param>
/// <param name="Proposals">提议数（含被便宜拒绝的）。</param>
/// <param name="Accepted">接受数。</param>
/// <param name="Rejected">拒绝数。</param>
/// <param name="MedianGainPercent">本轮接受项 Δ中位的中位；没有接受项时是 null。</param>
/// <param name="MeanGainPercent">本轮接受项 Δ合并均值的中位；没有接受项时是 null。</param>
internal sealed record PriorityTableRound(
    int Round,
    int Proposals,
    int Accepted,
    int Rejected,
    double? MedianGainPercent,
    double? MeanGainPercent);

/// <summary>学习结果：表 + 每一步的账 + 基线与最终读数 + 预算消耗。</summary>
/// <param name="Table">学出来的表。</param>
/// <param name="Steps">全部提议（含被拒），按发生顺序。</param>
/// <param name="Rounds">每轮汇总。</param>
/// <param name="Baseline">贪心基线在 dev 副本上的读数（表为 null）。</param>
/// <param name="Start">起点表在 dev 副本上的读数（空表时与 <paramref name="Baseline"/> 逐位相同）。</param>
/// <param name="Final">最终表在 dev 副本上的读数。</param>
/// <param name="Evaluations">实际跑掉的单次重放数（预算口径）。</param>
/// <param name="Budget">预算上限。</param>
/// <param name="Truncated">是否因为预算提前停下（剩下的提议没试）。</param>
/// <param name="LearningStats">最后一轮记录时 dev 副本上表策略的命中账（没有轮次时为空账）。</param>
/// <param name="GcdDecisions">最后一轮记录到的 GCD 决策数（诊断用）。</param>
/// <param name="ApexOffered">其中候选域里含绝峰箭的决策数（诊断用：上游把多少绝峰箭报价挡在域外）。</param>
/// <param name="DistanceTierOccurrences">
/// 学习期每个窗距离档被走过的决策次数（下标即档位，长度 <see cref="PriorityBucket.BurstDistanceTierCount"/>）。
/// 它是"新维度有没有真的被用到"的正面证据：全落在 4 档（不可知）就说明投影没喂进来。
/// </param>
internal sealed record PriorityTableSearchOutcome(
    PriorityTable Table,
    IReadOnlyList<PriorityTableStep> Steps,
    IReadOnlyList<PriorityTableRound> Rounds,
    IReadOnlyList<PriorityDevReading> Baseline,
    IReadOnlyList<PriorityDevReading> Start,
    IReadOnlyList<PriorityDevReading> Final,
    int Evaluations,
    int Budget,
    bool Truncated,
    PriorityReplayStats LearningStats,
    int GcdDecisions,
    int ApexOffered,
    IReadOnlyList<int> DistanceTierOccurrences,
    string Judge)
{
    /// <summary>接受项。</summary>
    public IReadOnlyList<PriorityTableStep> Accepted => [.. Steps.Where(step => step.Accepted)];

    /// <summary>拒绝项。</summary>
    public IReadOnlyList<PriorityTableStep> Rejected => [.. Steps.Where(step => !step.Accepted)];

    /// <summary>Δ 不为 0 的提议数（含被拒）。</summary>
    public int NonZeroSteps => Steps.Count(step => step.NonZeroCopies > 0);

    /// <summary>真的改变了决策的提议数（决策哈希有变化；含被拒）。</summary>
    public int DecisionChangingSteps => Steps.Count(step => step.ChangedCopies > 0);

    /// <summary>绝峰箭出现在 GCD 候选域里的比例（0–1；没有 GCD 决策时为 NaN）。</summary>
    public double ApexOfferRate => GcdDecisions == 0 ? double.NaN : (double)ApexOffered / GcdDecisions;

    /// <summary>最终表按窗距离档分桶的行数（下标即档位）——回答"表里真的长出按距离分开的桶没有"。</summary>
    public IReadOnlyList<int> DistanceTierBuckets
    {
        get
        {
            var counts = new int[PriorityBucket.BurstDistanceTierCount];
            foreach (var key in Table.Keys)
            {
                var tier = PriorityBucket.BurstDistanceTierOfKey(key);
                if (tier >= 0 && tier < counts.Length)
                    counts[tier]++;
            }

            return counts;
        }
    }
}

/// <summary>
/// 坐标上升学表：每一轮先回放 dev 找出"这一帧落在哪个桶、域里有哪些候选、当前选了谁"，
/// 再把热点桶里第 2/3 名提到第 1 名，用**完整配对重放**读出 Δ期望伤害。
///
/// <para>
/// **v2 判据**（第 1 版用中位，n=3 时它等价于"至少两条各自涨 &gt; 0.10 %"，会把"三条都不亏、
/// 一条严格为正"的局部改进整批判死）：dev 副本 **逐条 Δ ≥ 0** 且**合并均值 &gt; +0.10 %** 才接受；
/// 中位照报，但只当旁证。防过拟合由"逐条 ≥ 0"承担（一份赚两份亏直接被拒），
/// 防噪声由"合并均值"承担（一条小涨抵不过两条不动）。
/// </para>
/// <para>
/// **dev 样本量**：判据里"逐条 Δ ≥ 0"的对象是 `--dev-copies` 展开后的**全部** dev 副本
/// （默认 3 条；`--dev-copies=5` 是 3 集 × 5 副本 = 15 条），不是每集的中位。上一轮（A 方案）
/// 每集只取单副本时，噪声大于效应量，一次净负交换会被当成改进；扩大副本数让"每一条都不亏"
/// 真正有约束力。代价是每条提议要重放一遍全部 dev 副本（15 条 ⇒ 15 次重放），
/// 另加每轮开始时两侧基线各记 15 次。
/// </para>
/// <para>
/// 每条提议都记**决策哈希差分**：dev 副本 里决策哈希真的变了几条（<see cref="PriorityTableStep.ChangedCopies"/>）。
/// 于是"no behavioural change"这种含糊标签被换成有测量的 "same decisions"——Δ 全 0 且哈希没变才是同一件事。
/// 接受之后当前读数换成这一次的候选读数，下一提议就在新表上试；这是单调的坐标上升，不吃回头草。
/// </para>
/// <para>
/// 确定性来自四处：dev 顺序是命令行给的、热点排序是"频次降序 → 桶键序数 → 车道"、候选提到前面的次序
/// 是域内出现次序、热点窗口是热点列表的连续切片而游标只由"这一轮有没有接受"决定。没有随机数、没有墙钟、
/// 没有并行（学习期 <see cref="PriorityTableEvaluator"/> 串行跑）。
/// </para>
/// </summary>
internal sealed class PriorityTableSearch
{
    /// <summary>接受门槛：dev 副本 的 Δ 合并均值必须严格大于它（0.10 %）。</summary>
    public const double AcceptMeanGainPercent = 0.001d;

    // 绝峰箭（`BardActionTable` 的 16496）：只用它算一个诊断比例——它的报价有多少被上游资格门挡在候选域外。
    private const uint ApexArrowActionId = 16496;

    private readonly PriorityTableEvaluator _evaluator;
    private readonly IReadOnlyList<PriorityDevReplica> _dev;
    private readonly int _budget;
    private readonly int _maxRounds;
    private readonly int _hot;
    private readonly int _hotPerTier;
    private readonly int _promoteDepth;
    private readonly bool _holdMoves;
    private readonly bool _judgeDamage;
    private readonly Action<string> _log;

    private int _evaluations;
    private bool _truncated;
    // 分层热点模式下每档各自的游标（关掉时不用）。
    private readonly int[] _tierCursors = new int[PriorityBucket.BurstDistanceTierCount];

    /// <summary>构造。</summary>
    /// <param name="evaluator">配对重放器（学习期内部串行调用它）。</param>
    /// <param name="dev">dev 副本（顺序即报告顺序）。</param>
    /// <param name="budget">单次重放预算。</param>
    /// <param name="maxRounds">最多几轮。</param>
    /// <param name="hot">每轮最多试几个热点。</param>
    /// <param name="hotPerTier">每轮给每个窗距离档保底几个热点；0 = 关。</param>
    /// <param name="promoteDepth">换序深度：候选里第 2..(depth+1) 名都可以提到第 1（2 = 以前的行为）。</param>
    /// <param name="holdMoves">是否生成「扣住」提议（只对 oGCD 车道；GCD 空闲等于少打一拍）。</param>
    /// <param name="judgeDamage">
    /// 判据口径：true = 世界结算伤害（`PolicyDamageDealt`，含队伍支援窗/增伤/暴击/直击）；
    /// false = 确定性期望伤害（`PolicyExpectedDamage`，默认，与历史读数逐位可比）。
    /// </param>
    /// <param name="log">逐行日志落点（控制台）。</param>
    public PriorityTableSearch(
        PriorityTableEvaluator evaluator,
        IReadOnlyList<PriorityDevReplica> dev,
        int budget,
        int maxRounds,
        int hot,
        int hotPerTier,
        int promoteDepth,
        bool holdMoves,
        bool judgeDamage,
        Action<string> log)
    {
        _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
        _dev = dev ?? throw new ArgumentNullException(nameof(dev));
        _budget = budget;
        _maxRounds = maxRounds;
        _hot = hot;
        _hotPerTier = hotPerTier;
        _promoteDepth = promoteDepth;
        _holdMoves = holdMoves;
        _judgeDamage = judgeDamage;
        _log = log ?? throw new ArgumentNullException(nameof(log));

        if (_dev.Count == 0)
            throw new ArgumentException("at least one dev copy is required.", nameof(dev));
        if (budget < 1)
            throw new ArgumentException("budget must be at least 1.", nameof(budget));
        if (maxRounds < 1)
            throw new ArgumentException("maxRounds must be at least 1.", nameof(maxRounds));
        if (hot < 1)
            throw new ArgumentException("hot must be at least 1.", nameof(hot));
        if (hotPerTier < 0)
            throw new ArgumentException("hotPerTier must not be negative.", nameof(hotPerTier));
    }

    /// <summary>跑完整个坐标上升。</summary>
    /// <param name="start">起点表；null = 空表（= 贪心）。给一张已学过的表就从它接着爬（`--resume`）。</param>
    public PriorityTableSearchOutcome Run(PriorityTable? start = null)
    {
        var table = start?.Clone() ?? new PriorityTable();

        // 基线永远是"空表 = 贪心"：报告里的 dev Δ 相对它，与验收期"表 vs 贪心"同一口径。
        var baseline = new List<PriorityDevReading>(_dev.Count);
        foreach (var replica in _dev)
            baseline.Add(new PriorityDevReading(replica, Replay(replica, null)));

        Log("baseline", $"{JudgeLabel()}=[{string.Join(", ", baseline.Select(row => Value(row.Reading).ToString("0.#", CultureInfo.InvariantCulture)))}]");

        // 起点表自己的读数：空表时与基线逐位相同（不许差一位，差一位就说明空表没退化成贪心）。
        var current = new List<PriorityDevReading>(_dev.Count);
        foreach (var replica in _dev)
            current.Add(new PriorityDevReading(replica, Replay(replica, table)));

        var startReadings = new List<PriorityDevReading>(current);
        if (table.BucketCount > 0)
        {
            for (var index = 0; index < _dev.Count; index++)
            {
                var startValue = Value(current[index].Reading);
                var baseValue = Value(baseline[index].Reading);
                var resumePercent = baseValue > 0 ? (startValue - baseValue) / baseValue : double.NaN;
                Log("resume", $"copy={current[index].Copy} baseline={baseValue:0.#} start={startValue:0.#} delta={Percent(resumePercent)}");
            }

            Log("resume", $"buckets={table.BucketCount} entries={table.EntryCount}");
        }

        var steps = new List<PriorityTableStep>();
        var rounds = new List<PriorityTableRound>();
        var learningStats = PriorityReplayStats.Empty;
        var gcdDecisions = 0;
        var apexOffered = 0;
        // 窗距离档的命中分布：只在"记录轮"里数（每轮每条 dev 副本的每个决策各一次）。
        var distanceOccurrences = new int[PriorityBucket.BurstDistanceTierCount];
        // 热点游标：一轮里没接受任何交换，下一轮就从下一个热点开始，而不是把同样的桶再试一遍。
        var cursor = 0;
        for (var round = 1; round <= _maxRounds; round++)
        {
            if (_truncated || _evaluations >= _budget)
                break;

            var decisions = new List<PriorityDecision>();
            var recorded = new List<PriorityDevReading>(_dev.Count);
            var roundStats = PriorityReplayStats.Empty;
            foreach (var replica in _dev)
            {
                var reading = _evaluator.Replay(replica, table, decisions, out var stats);
                roundStats += stats;
                recorded.Add(new PriorityDevReading(replica, reading));
            }

            _evaluations += _dev.Count;
            learningStats = roundStats;
            gcdDecisions = decisions.Count(decision => decision.IsGcd);
            apexOffered = decisions.Count(decision => decision.IsGcd && decision.Candidates.Contains(ApexArrowActionId));
            Array.Clear(distanceOccurrences);
            foreach (var decision in decisions)
            {
                var distanceTier = decision.Bucket.BurstDistanceTier;
                if (distanceTier >= 0 && distanceTier < distanceOccurrences.Length)
                    distanceOccurrences[distanceTier]++;
            }

            // 记录是透传的，读数必须与"不记录时"逐位相同；不同就说明装饰器改变了决策，后面每个 Δ 都不能信。
            for (var index = 0; index < _dev.Count; index++)
            {
                if (recorded[index].Reading.PolicyExpectedDamage != current[index].Reading.PolicyExpectedDamage)
                {
                    throw new InvalidOperationException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"the recording decorator changed {recorded[index].Copy}: "
                        + $"{current[index].Reading.PolicyExpectedDamage:0.###} -> {recorded[index].Reading.PolicyExpectedDamage:0.###}."));
                }
            }

            current = recorded;

            var before = current.Select(row => Value(row.Reading)).ToArray();
            var beforeHashes = current.Select(row => row.Reading.DecisionHash).ToArray();
            var hot = HotGroups(decisions, _promoteDepth);
            List<PriorityHotGroup> window;
            if (_hotPerTier > 0)
            {
                window = TierWindow(hot, _hotPerTier, _hot);
                Log("tiers", string.Join(
                    ",",
                    window
                        .GroupBy(group => PriorityBucket.BurstDistanceTierOfKey(group.Bucket.Key))
                        .OrderBy(group => group.Key)
                        .Select(group => $"{PriorityBucket.BurstDistanceTierLabel(group.Key)}={group.Count()}")));
            }
            else
            {
                window = hot.Skip(cursor).Take(_hot).ToList();
                cursor += window.Count;
            }

            if (window.Count == 0)
                break;

            var proposals = 0;
            var accepted = 0;
            var rejected = 0;

            foreach (var group in window)
            {
                table.TryGet(group.Bucket, group.IsGcd, out var existing, out var existingHeld);
                var laneBefore = new List<uint>();
                if (existing.Count > 0)
                    laneBefore.AddRange(existing);
                else if (!existingHeld && group.SelectedActionId != 0)
                    laneBefore.Add(group.SelectedActionId);

                foreach (var promoted in group.Promotions)
                {
                    if (laneBefore.Count > 0 && laneBefore[0] == promoted)
                        continue;

                    var laneAfter = new List<uint> { promoted };
                    laneAfter.AddRange(laneBefore.Where(actionId => actionId != promoted));
                    if (laneAfter.Count == 1 && group.SelectedActionId != 0 && group.SelectedActionId != promoted)
                        laneAfter.Add(group.SelectedActionId);

                    Propose(laneBefore, laneAfter);
                    if (_truncated)
                        break;
                }

                // 扣住：这一格 weave 空着。只对 oGCD 车道生成——GCD 空闲等于白丢一拍，
                // 那不是"攒资源"而是"少打"，安全门直接不让它进提议集。
                if (!_truncated && _holdMoves && !group.IsGcd && !existingHeld && laneBefore.Count > 0)
                    Propose(laneBefore, []);

                if (_truncated)
                    break;

                // 局部函数：一次提议的完整流程（建副本、配对重放、判据、记账）。捕获 group/table/before，
                // 所以把"提议什么"与"怎么判"分开，加 move 种类时只改上面的生成段。
                void Propose(List<uint> laneBefore, List<uint> laneAfter)
                {
                    if (_evaluations + _dev.Count > _budget)
                    {
                        _truncated = true;
                        return;
                    }

                    var candidate = table.Clone();
                    candidate.Set(group.Bucket, group.IsGcd, laneAfter);

                    var candidateReadings = new List<PriorityDevReading>(_dev.Count);
                    foreach (var replica in _dev)
                        candidateReadings.Add(new PriorityDevReading(replica, Replay(replica, candidate)));

                    var deltas = new double[_dev.Count];
                    var percents = new double[_dev.Count];
                    var changed = 0;
                    for (var index = 0; index < _dev.Count; index++)
                    {
                        deltas[index] = Value(candidateReadings[index].Reading) - before[index];
                        percents[index] = before[index] > 0 ? deltas[index] / before[index] : double.NaN;
                        if (candidateReadings[index].Reading.DecisionHash != beforeHashes[index])
                            changed++;
                    }

                    var acceptedThis = Judge(deltas, percents, changed, out var reason);
                    proposals++;
                    steps.Add(new PriorityTableStep(
                        round,
                        group.Bucket.Key,
                        group.IsGcd,
                        laneBefore,
                        laneAfter,
                        deltas,
                        percents,
                        changed,
                        acceptedThis,
                        reason));

                    if (acceptedThis)
                    {
                        table = candidate;
                        current = candidateReadings;
                        before = current.Select(row => Value(row.Reading)).ToArray();
                        beforeHashes = current.Select(row => row.Reading.DecisionHash).ToArray();
                        accepted++;
                    }
                    else
                    {
                        rejected++;
                    }
                }
            }

            var roundSteps = steps.Where(step => step.Accepted && step.Round == round).ToList();
            double? roundMedian = roundSteps.Count > 0 ? Median([.. roundSteps.Select(step => step.MedianPercent)]) : null;
            double? roundMean = roundSteps.Count > 0 ? Median([.. roundSteps.Select(step => step.MeanPercent)]) : null;
            rounds.Add(new PriorityTableRound(round, proposals, accepted, rejected, roundMedian, roundMean));
            Log(
                "round",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{round}  hot={window.Count}/{hot.Count} proposals={proposals} accepted={accepted} rejected={rejected} "
                    + $"buckets={table.BucketCount} entries={table.EntryCount} used={_evaluations}/{_budget}"));

            // 有过接受就把游标归零：表变了，之前被拒的桶可能重新值得试；一条都没接受就往下扫，
            // 免得把同样的热点再试一遍、白烧预算。
            if (accepted > 0)
            {
                cursor = 0;
                Array.Clear(_tierCursors, 0, _tierCursors.Length);
            }
        }

        return new PriorityTableSearchOutcome(
            table,
            steps,
            rounds,
            baseline,
            startReadings,
            [.. current],
            _evaluations,
            _budget,
            _truncated,
            learningStats,
            gcdDecisions,
            apexOffered,
            distanceOccurrences,
            _judgeDamage ? "damage" : "expected");
    }

    /// <summary>判据读哪个数：世界结算伤害（含队伍窗）或确定性期望伤害。</summary>
    private double Value(ScenarioReplicaReading reading) =>
        _judgeDamage ? reading.PolicyDamageDealt : reading.PolicyExpectedDamage;

    /// <summary>日志里的口径标签。</summary>
    private string JudgeLabel() => _judgeDamage ? "damage" : "expected";

    // v2 判据：全部 dev 副本逐条 Δ ≥ 0，且合并均值（按副本平均）> +0.10 %。
    // 理由、拒因与"决策有没有真的变"的测量见类型注释。
    private bool Judge(
        IReadOnlyList<double> deltas,
        IReadOnlyList<double> percents,
        int changedCopies,
        out string reason)
    {
        var noun = _judgeDamage ? "damage" : "expected damage";
        if (deltas.Any(delta => delta < 0d))
        {
            reason = $"a dev copy loses {noun}";
            return false;
        }

        // 决策逐位相同：这是一次"没改行为"的提议，不是"改了但没赚"——两者要分开报。
        if (changedCopies == 0)
        {
            reason = "same decisions";
            return false;
        }

        if (deltas.All(delta => delta == 0d))
        {
            reason = $"decisions changed, {noun} flat";
            return false;
        }

        var mean = percents.Average();
        if (!(mean > AcceptMeanGainPercent))
        {
            reason = "mean gain below +0.10 %";
            return false;
        }

        reason = "accepted";
        return true;
    }

    // 热点：(桶, 车道) 组合按出现次数降序、桶键序数、车道；每个组合给出候选里第 2/3 名。
    // internal 是为了让测试钉住"同一份决策账 → 同一份提议次序"这条确定性。
    internal static IReadOnlyList<PriorityHotGroup> HotGroups(IReadOnlyList<PriorityDecision> decisions, int promoteDepth = 2)
    {
        var groups = new Dictionary<string, PriorityHotGroup>(StringComparer.Ordinal);
        foreach (var decision in decisions)
        {
            var key = string.Create(
                CultureInfo.InvariantCulture,
                $"{decision.Bucket.Key}|{(decision.IsGcd ? "gcd" : "ogcd")}");
            if (!groups.TryGetValue(key, out var group))
            {
                group = new PriorityHotGroup(decision.Bucket, decision.IsGcd, decision.SelectedActionId);
                groups[key] = group;
            }

            group.Count++;
            group.SelectedActionId = decision.SelectedActionId;
            foreach (var actionId in decision.Candidates)
            {
                if (!group.Candidates.Contains(actionId))
                    group.Candidates.Add(actionId);
            }
        }

        foreach (var group in groups.Values)
        {
            // 只试"第 2/3 名提到第 1"：第 1 名已经是答案，第 4 名往后收益太小、也不在题目范围内。
            for (var index = 1; index < group.Candidates.Count && index <= promoteDepth; index++)
                group.Promotions.Add(group.Candidates[index]);
        }

        return
        [
            .. groups.Values
                .Where(group => group.Promotions.Count > 0)
                .OrderByDescending(group => group.Count)
                .ThenBy(group => group.Bucket.Key, StringComparer.Ordinal)
                .ThenBy(group => group.IsGcd)
        ];
    }

    // 分层窗口：每档先各取 perTier 个（各档自己的游标），剩余名额再按全局次序补。
    // 这样 `gt3gcd` 独占 80 % 决策时，窗前两档仍能进每轮的候选。
    private List<PriorityHotGroup> TierWindow(IReadOnlyList<PriorityHotGroup> hot, int perTier, int total)
    {
        var byTier = new List<PriorityHotGroup>[PriorityBucket.BurstDistanceTierCount];
        for (var tier = 0; tier < byTier.Length; tier++)
            byTier[tier] = [];

        foreach (var group in hot)
        {
            var tier = PriorityBucket.BurstDistanceTierOfKey(group.Bucket.Key);
            if (tier >= 0 && tier < byTier.Length)
                byTier[tier].Add(group);
        }

        var window = new List<PriorityHotGroup>(total);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var tier = 0; tier < byTier.Length && window.Count < total; tier++)
        {
            var taken = 0;
            while (taken < perTier
                && _tierCursors[tier] < byTier[tier].Count
                && window.Count < total)
            {
                var group = byTier[tier][_tierCursors[tier]++];
                if (seen.Add(GroupKey(group)))
                {
                    window.Add(group);
                    taken++;
                }
            }
        }

        foreach (var group in hot)
        {
            if (window.Count >= total)
                break;
            if (seen.Add(GroupKey(group)))
                window.Add(group);
        }

        return window;
    }

    private static string GroupKey(PriorityHotGroup group) =>
        string.Create(CultureInfo.InvariantCulture, $"{group.Bucket.Key}|{(group.IsGcd ? "gcd" : "ogcd")}");


    /// <summary>dev 副本的 Δ中位（取排序后中间那一条；奇数条数时即正中间那条）。</summary>
    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return double.NaN;

        var sorted = values.OrderBy(value => value).ToArray();
        return sorted[sorted.Length / 2];
    }

    private ScenarioReplicaReading Replay(
        PriorityDevReplica replica,
        PriorityTable? table,
        List<PriorityDecision>? decisions = null)
    {
        _evaluations++;
        return _evaluator.Replay(replica, table, decisions);
    }

    private static string Percent(double value) =>
        double.IsNaN(value) ? "n/a" : string.Create(CultureInfo.InvariantCulture, $"{value:+0.0000%;-0.0000%;0.0000%}");

    private void Log(string stage, string detail) =>
        _log(string.Create(CultureInfo.InvariantCulture, $"table {stage} {detail}"));

    // 一个热点组合的可变累加器。
    internal sealed class PriorityHotGroup(PriorityBucket bucket, bool isGcd, uint selectedActionId)
    {
        public PriorityBucket Bucket { get; } = bucket;

        public bool IsGcd { get; } = isGcd;

        public int Count { get; set; }

        public uint SelectedActionId { get; set; } = selectedActionId;

        public List<uint> Candidates { get; } = [];

        public List<uint> Promotions { get; } = [];
    }
}
