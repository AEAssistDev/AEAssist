namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的单份 parse 评估：算参考整场威力（M 个种子均值），再在每个结构性状态上对 5 个候选（参考 + K = 4 邻域）
/// 各做 M 次整场续跑（共享 CRN 种子），取 regret = max_候选 均值 − 参考均值。
/// 同一 (parse, setIndex, baseSeed) 两次调用逐位一致。
/// </summary>
public static class LearnedCeilingParseEvaluator
{
    /// <summary>每个候选的 CRN 种子数 M。</summary>
    public const int SeedsPerCandidate = 16;

    /// <summary>默认基础种子（报告里以十六进制写出）。</summary>
    public const ulong DefaultBaseSeed = 0x5EED_CE11_2026_1106UL;

    // 除参考外的四类邻域候选（顺序即报告顺序）。
    private static readonly LearnedCeilingCandidateKind[] AlternativeKinds =
    [
        LearnedCeilingCandidateKind.None,
        LearnedCeilingCandidateKind.Delay,
        LearnedCeilingCandidateKind.Target,
        LearnedCeilingCandidateKind.Timing,
    ];

    /// <summary>评估一份参考 parse。</summary>
    public static LearnedCeilingParseResult Evaluate(
        FflogsReferenceSequence parse,
        string setName,
        int setIndex,
        ulong baseSeed = DefaultBaseSeed)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentException.ThrowIfNullOrEmpty(setName);

        var gcd = DecisionDatasetRunner.MedianGcd(parse.Actions);
        var secondTarget = DirectWorldReplay.NeedsSecondTarget(parse);
        var rows = PrefixReplay.SortedRows(parse);

        // 参考整场威力：parse 级种子（决策位 −1），作为百分比的分母。
        var reference = LearnedCeilingVariants.Build(parse, rows, -1, LearnedCeilingCandidateKind.Reference)!;
        var parseValues = new double[SeedsPerCandidate];
        for (var seedIndex = 0; seedIndex < SeedsPerCandidate; seedIndex++)
        {
            parseValues[seedIndex] = LearnedCeilingRollout.Value(
                reference, gcd, secondTarget,
                LearnedCeilingSeeds.For(baseSeed, setIndex, parse.Rank, -1, seedIndex));
        }

        var referencePower = LearnedCeilingStatistics.Mean(parseValues);
        var states = LearnedCeilingStateSelector.Select(parse, LearnedCeilingSeeds.For(baseSeed, setIndex, parse.Rank, -2, 0));
        var stateResults = new List<LearnedCeilingStateResult>(states.Count);
        foreach (var state in states)
        {
            // 候选：参考永远在第 0 位；不可用的邻域不进矩阵。
            var kinds = new List<LearnedCeilingCandidateKind> { LearnedCeilingCandidateKind.Reference };
            var variants = new List<FflogsReferenceSequence> { reference };
            var availableByKind = new bool[Enum.GetValues<LearnedCeilingCandidateKind>().Length];
            availableByKind[(int)LearnedCeilingCandidateKind.Reference] = true;
            foreach (var kind in AlternativeKinds)
            {
                var variant = LearnedCeilingVariants.Build(parse, rows, state.GcdIndex, kind);
                if (variant is null)
                    continue;
                availableByKind[(int)kind] = true;
                kinds.Add(kind);
                variants.Add(variant);
            }

            var valuesByCandidate = new List<double[]>(variants.Count);
            for (var candidate = 0; candidate < variants.Count; candidate++)
            {
                var values = new double[SeedsPerCandidate];
                for (var seedIndex = 0; seedIndex < SeedsPerCandidate; seedIndex++)
                {
                    values[seedIndex] = LearnedCeilingRollout.Value(
                        variants[candidate], gcd, secondTarget,
                        LearnedCeilingSeeds.For(baseSeed, setIndex, parse.Rank, state.GcdIndex, seedIndex));
                }

                valuesByCandidate.Add(values);
            }

            var regret = LearnedCeilingRegretCalculator.Compute(valuesByCandidate);
            var deltas = new List<LearnedCeilingDelta>(availableByKind.Length);
            foreach (var kind in Enum.GetValues<LearnedCeilingCandidateKind>())
            {
                if (!availableByKind[(int)kind])
                {
                    deltas.Add(new LearnedCeilingDelta(kind, false, 0d));
                    continue;
                }

                var candidate = kinds.IndexOf(kind);
                deltas.Add(new LearnedCeilingDelta(
                    kind,
                    true,
                    LearnedCeilingStatistics.Mean(valuesByCandidate[candidate]) - regret.ReferenceMean));
            }

            stateResults.Add(new LearnedCeilingStateResult(
                setName,
                parse.Rank,
                state.GcdIndex,
                state.TimeMs,
                state.ActionId,
                state.Moment,
                regret.ReferenceMean,
                kinds[regret.BestCandidateIndex],
                regret.Regret,
                regret.RegretStdError,
                referencePower > 0d ? regret.Regret / referencePower * 100d : 0d,
                deltas,
                LearnedCeilingCrossFit.HoldoutRegret(valuesByCandidate)));
        }

        return new LearnedCeilingParseResult(setName, parse.Rank, referencePower, gcd, secondTarget, stateResults);
    }
}
