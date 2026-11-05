namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的汇总：把所有 parse 的状态读数合成 <see cref="LearnedCeilingReport"/>，并给出路线停判定（只标注，不终止计划）。
/// </summary>
public static class LearnedCeilingAggregator
{
    /// <summary>路线停阈值（%）：总 regret 占参考总威力低于此值时建议停（由主代理裁定）。</summary>
    public const double ThresholdPct = 0.3;

    // K 与 M 的取值理由（写入报告，便于后续复核）。
    private const string KRationaleText =
        "K=4：四类手写邻域（NONE / 延后一槽 / 换 DoT 目标 / 时机后移）+ 参考 = 5 个候选。"
        + "没有学习策略可提供 top-K；这四类是离散邻域的全集，再加候选只会重复同一类改动。";

    private const string MRationaleText =
        "M=16：每个候选在同一状态上跑 16 个 CRN 种子（每状态 5 候选 × 16 = 80 次整场续跑）。"
        + "M=4 时交叉拟合两半各 2 个种子，选择噪声过大，in-sample 0.508% 与交叉拟合 −0.294% 分歧不可判；"
        + "故提到 16（超出计划 M≈4–8 的范围，理由即此）。交叉拟合两半各 8 个种子。全量耗时约 19 s × 4 ≈ 80 s。";

    // 方法与偏差清单（逐条写入报告；任何口径差异都在这里显式列出，不静默省略）。
    private static readonly string[] DeviationTexts =
    [
        "续跑口径：每个候选从 t=0 重放到战斗结束，不是计划的'下一窗结束 + 尾段'同步点；因此没有截断，D7 单通道残值未实现（残值偏差为 0，但每次续跑成本更高）。",
        "价值 = TotalExpectedDamage + PartyBuffDamage（期望口径，与训练评分一致），不是 TotalDamageDealt 的实际判定账。",
        "候选不是学习策略的 top-K，而是手写四类邻域；参考之外的候选数上限是 4。",
        "续跑后段按参考序列直接重放（参考作为后续策略）；regret 是'单步偏离 + 参考续接'的增益，不是最优多步策略的严格上界。",
        "结构性时刻由动作 id 代理（101 窗起点、114/116/3559 歌切换、3560 IJ 前、AppliesDot 施加、目标切换），不读资源阈值或真实 DoT 剩余时间。",
        "总和口径不对同一 parse 内的多个状态去重（按计划相加）；分母为 60 份参考各自整场威力（M 种子均值）之和。",
        "选择用候选在 M 种子上的均值（max_候选 均值），不做逐种子取 max（后者会把噪声当成可学增益）。",
        "第二 boss 路由 secondTarget 按 DirectWorldReplay.NeedsSecondTarget(parse) 打开；add 目标路由未启用（addTarget=false），party 行仍落主目标，与 P0-④ 默认口径一致。",
        "种子数 M=4 较少：单状态读数的标准误较大，结论依赖状态总量，不应当作单状态的精确读数。",
    ];

    /// <summary>汇总。<paramref name="sets"/> 只用于报告显示。</summary>
    public static LearnedCeilingReport Build(
        IReadOnlyList<LearnedCeilingParseResult> parses,
        ulong baseSeed,
        IReadOnlyList<string> sets)
    {
        ArgumentNullException.ThrowIfNull(parses);
        var states = parses.SelectMany(parse => parse.States).ToList();
        var powerTotal = parses.Sum(parse => parse.ReferencePower);
        var regretSum = states.Sum(state => state.Regret);
        var regretSumPct = powerTotal > 0d ? regretSum / powerTotal * 100d : 0d;
        var holdoutSum = states.Sum(state => state.HoldoutRegret);
        var holdoutSumPct = powerTotal > 0d ? holdoutSum / powerTotal * 100d : 0d;

        var relative = states.Select(state => state.RegretPctOfParse).ToList();
        var distribution = new LearnedCeilingReport.Distribution(
            relative.Count,
            LearnedCeilingStatistics.Quantile(relative, 0.5),
            LearnedCeilingStatistics.Quantile(relative, 0.9),
            LearnedCeilingStatistics.Mean(relative));

        var groups = new List<LearnedCeilingReport.Group>();
        foreach (var moment in Enum.GetValues<LearnedCeilingMomentKind>())
        {
            var group = states.Where(state => state.Moment == moment).ToList();
            if (group.Count == 0)
                continue;
            var groupRelative = group.Select(state => state.RegretPctOfParse).ToList();
            groups.Add(new LearnedCeilingReport.Group(
                moment.ToString(),
                group.Count,
                LearnedCeilingStatistics.Quantile(groupRelative, 0.5),
                LearnedCeilingStatistics.Quantile(groupRelative, 0.9),
                powerTotal > 0d ? group.Sum(state => state.Regret) / powerTotal * 100d : 0d));
        }

        var bestCounts = Enum.GetValues<LearnedCeilingCandidateKind>()
            .Select(kind => new LearnedCeilingReport.Count(kind.ToString(), states.Count(state => state.BestKind == kind)))
            .ToList();
        var availableCounts = Enum.GetValues<LearnedCeilingCandidateKind>()
            .Select(kind => new LearnedCeilingReport.Count(
                kind.ToString(),
                states.Count(state => state.Deltas.Any(delta => delta.Kind == kind && delta.Available))))
            .ToList();

        // 判定以交叉拟合（held-out）总和为准；同场的 in-sample 总和带向上偏置，只作上界参考。
        var verdict = holdoutSumPct < ThresholdPct
            ? $"交叉拟合总 regret {holdoutSumPct:0.###}% < {ThresholdPct}%：触发'路线停'建议（由主代理裁定，本报告不终止计划）。in-sample 上界 {regretSumPct:0.###}%。"
            : $"交叉拟合总 regret {holdoutSumPct:0.###}% ≥ {ThresholdPct}%：未触发路线停；in-sample 上界 {regretSumPct:0.###}%，记录增益上界与分布如上。";

        return new LearnedCeilingReport(
            Method: "P0.5 天花板：结构性 GCD 决策位上，5 候选（参考 + 4 邻域）× M 个 CRN 种子各做整场续跑；"
                    + "regret = max_候选 均值 − 参考均值；总和占参考整场威力之和。",
            CandidateKinds: Enum.GetValues<LearnedCeilingCandidateKind>().Length,
            AlternativeKinds: Enum.GetValues<LearnedCeilingCandidateKind>().Length - 1,
            SeedsPerCandidate: LearnedCeilingParseEvaluator.SeedsPerCandidate,
            BaseSeedHex: "0x" + baseSeed.ToString("X16"),
            ThresholdPct: ThresholdPct,
            Sets: sets.ToList(),
            Parses: parses.Count,
            States: states.Count,
            ReferencePowerTotal: powerTotal,
            RegretSum: regretSum,
            RegretSumPct: regretSumPct,
            HoldoutRegretSum: holdoutSum,
            HoldoutRegretSumPct: holdoutSumPct,
            PerStateRelativePct: distribution,
            ByMoment: groups,
            BestKindCounts: bestCounts,
            AvailableKindCounts: availableCounts,
            Verdict: verdict,
            KRationale: KRationaleText,
            MRationale: MRationaleText,
            Deviations: DeviationTexts,
            PerParse: parses.ToList());
    }
}
