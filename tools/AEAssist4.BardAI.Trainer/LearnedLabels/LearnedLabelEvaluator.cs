using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 标签评估（计划 §5 第 1–5 步）：对一份 parse 采样切点，在每个切点上对 参考 + 四类邻域候选各做 M 个 CRN 续跑到同步点，
/// 得到两种估值下的候选均值、最优候选、regret 向量与括号判定。
/// 同一 (parse, setIndex, seeds, states) 两次调用逐位一致（种子全部由 <see cref="LearnedLabelConstants.BaseSeed"/> 派生）。
/// </summary>
public static class LearnedLabelEvaluator
{
    // 除参考外的四类邻域（与 P0.5 同一套手写 K = 4）。
    private static readonly LearnedCeilingCandidateKind[] AlternativeKinds =
    [
        LearnedCeilingCandidateKind.None,
        LearnedCeilingCandidateKind.Delay,
        LearnedCeilingCandidateKind.Target,
        LearnedCeilingCandidateKind.Timing,
    ];

    // 切点采样的种子键（与 P0.5 的 −1 / −2 不重叠）。
    private const int CutSeedGcdIndex = -3;

    /// <summary>评估一份 parse，返回通过切点采样的全部行（括号丢弃的行也保留，由 <see cref="LearnedLabelRow.Bracket"/> 标记）。</summary>
    public static IReadOnlyList<LearnedLabelRow> Evaluate(
        FflogsReferenceSequence parse,
        string setName,
        int setIndex,
        int statesPerParse,
        int seeds)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentException.ThrowIfNullOrEmpty(setName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(statesPerParse);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seeds);

        var cutSeed = LearnedCeilingSeeds.For(LearnedLabelConstants.BaseSeed, setIndex, parse.Rank, CutSeedGcdIndex, 0);
        var cuts = LearnedLabelCutSampler.Select(parse, statesPerParse, cutSeed);
        return EvaluateCuts(parse, setName, setIndex, cuts, seeds, LearnedLabelConstants.BaseSeed);
    }

    /// <summary>
    /// 对给定切点逐个评估（P2-d DAgger 用：切点来自探索轨迹而非参考序列）。<paramref name="baseSeed"/> 决定全部 CRN 种子家族；
    /// 与 <see cref="Evaluate"/> 共用同一段评估代码，<see cref="Evaluate"/> 传 <see cref="LearnedLabelConstants.BaseSeed"/>。
    /// </summary>
    internal static IReadOnlyList<LearnedLabelRow> EvaluateCuts(
        FflogsReferenceSequence parse,
        string setName,
        int setIndex,
        IReadOnlyList<LearnedLabelCut> cuts,
        int seeds,
        ulong baseSeed)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(cuts);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seeds);

        var gcd = DecisionDatasetRunner.MedianGcd(parse.Actions);
        var gcdMs = gcd ?? 2_500L;
        var secondTarget = DirectWorldReplay.NeedsSecondTarget(parse);
        var rows = PrefixReplay.SortedRows(parse);
        var result = new List<LearnedLabelRow>(cuts.Count);
        foreach (var cut in cuts)
        {
            var row = EvaluateCut(parse, rows, setName, setIndex, cut, gcd, gcdMs, secondTarget, seeds, baseSeed);
            if (row is not null)
                result.Add(row);
        }

        return result;
    }

    // 单个切点：快照 → 候选 → 同步点续跑（CRN）→ 括号 → regret。快照读不到时返回 null。
    private static LearnedLabelRow? EvaluateCut(
        FflogsReferenceSequence parse,
        IReadOnlyList<FflogsReferenceSequence.ActionRow> rows,
        string setName,
        int setIndex,
        LearnedLabelCut cut,
        long? gcd,
        long gcdMs,
        bool secondTarget,
        int seeds,
        ulong baseSeed)
    {
        var window = LearnedLabelSyncPoint.WindowAt(rows, cut.TimeMs, parse.DurationMs);
        var syncMs = LearnedLabelSyncPoint.SyncMs(window, cut.TimeMs, parse.DurationMs);
        var context = new LearnedLabelCutContext(window, parse.DurationMs, CountGcdsInWindow(rows, cut.TimeMs, window));

        // 快照所用种子与切点行对应的 CRN 种子家族一致（快照本身不依赖随机）。
        var snapshotSeed = LearnedCeilingSeeds.For(baseSeed, setIndex, parse.Rank, cut.RowIndex, 0);
        var snapshot = LearnedLabelSnapshotReader.Capture(parse, cut, context, gcd, secondTarget, snapshotSeed);
        if (snapshot is null)
            return null;

        var candidates = new List<LearnedLabelCandidate>();
        var variants = new List<FflogsReferenceSequence>();
        var reference = LearnedCeilingVariants.Build(parse, rows, cut.RowIndex, LearnedCeilingCandidateKind.Reference)!;
        candidates.Add(new LearnedLabelCandidate(LearnedCeilingCandidateKind.Reference, cut.ActionId, null, 0));
        variants.Add(reference);
        foreach (var kind in AlternativeKinds)
        {
            var variant = LearnedCeilingVariants.Build(parse, rows, cut.RowIndex, kind);
            if (variant is null)
                continue;
            candidates.Add(Describe(kind, rows, cut.RowIndex, parse.DurationMs));
            variants.Add(variant);
        }

        // 续跑：每个候选在同一组 M 个 CRN 种子上，截到同步点后重放；同时保留遗留 SV / Repertoire。
        var outcomes = new LearnedLabelRolloutOutcome[variants.Count][];
        for (var candidate = 0; candidate < variants.Count; candidate++)
        {
            var truncated = LearnedLabelSyncPoint.Truncate(variants[candidate], syncMs);
            outcomes[candidate] = new LearnedLabelRolloutOutcome[seeds];
            for (var seedIndex = 0; seedIndex < seeds; seedIndex++)
            {
                var seed = LearnedCeilingSeeds.For(baseSeed, setIndex, parse.Rank, cut.RowIndex, seedIndex);
                outcomes[candidate][seedIndex] = LearnedLabelRollout.Run(truncated, gcd, secondTarget, seed);
            }
        }

        var gcdCount = Math.Max(1d, (syncMs - cut.TimeMs) / (double)gcdMs);
        var bracket = LearnedLabelBracketJudge.Evaluate(outcomes, gcdCount);

        // regret 向量与最优下标按 0 估值（纯伤害）计算；括号只决定是否入训练集。
        var damage = new double[outcomes.Length][];
        for (var candidate = 0; candidate < outcomes.Length; candidate++)
            damage[candidate] = outcomes[candidate].Select(outcome => outcome.Damage).ToArray();
        var best = LearnedCeilingRegretCalculator.Compute(damage).BestCandidateIndex;
        var regret = LearnedLabelRegretVector.Of(damage);

        var sample = new LearnedLabelStateSample(
            setName,
            parse.Rank,
            cut.RowIndex,
            cut.TimeMs,
            cut.Moment,
            LearnedFeatureVector.Build(snapshot));

        return new LearnedLabelRow(sample, candidates, bracket.Value0, bracket.Value1, best, regret, bracket.Status, snapshot.UnreadFields);
    }

    // 候选的可读描述：NONE 的动作 id 为 0；延后用下一行的动作；换目标翻转 boss/boss2；时机用实际后移量。
    private static LearnedLabelCandidate Describe(
        LearnedCeilingCandidateKind kind,
        IReadOnlyList<FflogsReferenceSequence.ActionRow> rows,
        int rowIndex,
        long durationMs)
    {
        var current = rows[rowIndex];
        return kind switch
        {
            LearnedCeilingCandidateKind.None => new LearnedLabelCandidate(kind, 0, null, 0),
            LearnedCeilingCandidateKind.Delay => new LearnedLabelCandidate(kind, rows[rowIndex + 1].Id, null, 0),
            LearnedCeilingCandidateKind.Target => new LearnedLabelCandidate(
                kind, current.Id, current.Target == "boss" ? "boss2" : "boss", 0),
            _ => new LearnedLabelCandidate(kind, current.Id, null, TimingShift(rows, rowIndex, durationMs)),
        };
    }

    // 时机候选的实际后移量：与 LearnedCeilingVariants 同一公式。
    private static long TimingShift(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, int rowIndex, long durationMs)
    {
        var nextT = rowIndex + 1 < rows.Count ? rows[rowIndex + 1].T : durationMs;
        return Math.Min(LearnedCeilingVariants.MaxTimingShiftMs, nextT - rows[rowIndex].T - 1);
    }

    // 窗口内 GCD 决策位数（从切点起算，到窗口结束为止）；无窗口为 0。
    private static int CountGcdsInWindow(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, long fromMs, LearnedLabelWindow window)
    {
        if (!window.Found)
            return 0;
        var count = 0;
        foreach (var row in rows)
        {
            if (row.T >= fromMs && row.T < window.EndMs && LearnedCeilingStateSelector.IsDecision(row))
                count++;
        }

        return count;
    }

}
