using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 fight 的 `brd-ceiling-v1` 读数。
///
/// **`d0Gain` / `d0bGain` 是顺序贪心臂的整条 episode 增益**（plan 的 D0 原文：取 argmax 作为
/// 这一帧的选择，然后推进），gate 只看它们；`sumOfAdvantages` 是"每帧独立与同一基线比再求和"的
/// 上界臂，只作对照、不进 gate（那些差不可相加）。
/// </summary>
internal sealed class CeilingFightReading
{
    internal required string Fight { get; init; }

    /// <summary>这一场的模拟时长（毫秒，来自场景；= `EpisodeResult.DurationMs`）。</summary>
    internal required long DurationMs { get; init; }

    /// <summary>这一场在 120 秒折算里的权重（Selection 的权重表）。</summary>
    internal required double Weight { get; init; }

    /// <summary>基线目标（`ExpectedDamage + PartyBuffDamage` 的收场值）。</summary>
    internal required double BaselineDamage { get; init; }

    internal required double BaselineExpectedDamage { get; init; }

    internal required double BaselinePartyBuffDamage { get; init; }

    internal required double BaselineDotUptime { get; init; }

    internal required int BaselineControlViolations { get; init; }

    /// <summary>参与测量的决策点数（基线轨迹；`--decisions` 之后）。</summary>
    internal required int Decisions { get; init; }

    internal required double CandidatesPerDecision { get; init; }

    internal required int CandidateCountMin { get; init; }

    internal required int CandidateCountMax { get; init; }

    /// <summary>上界臂（每帧独立与同一基线比再求和），明确不是 gate。</summary>
    internal required CeilingSumArm SumArm { get; init; }

    /// <summary>顺序贪心臂（8 槽续跑）= 计划里的 D0。</summary>
    internal required CeilingSequentialArm Sequential { get; init; }

    /// <summary>顺序贪心臂，子样帧用 16 槽续跑 = D0b。</summary>
    internal required CeilingSequentialArm SequentialStrengthened { get; init; }

    /// <summary>两个顺序臂的选择对照（解释 D0b − D0 来自哪些动作）。</summary>
    internal required IReadOnlyList<CeilingStepComparison> StepComparisons { get; init; }

    internal required long WallClockMs { get; init; }

    /// <summary>顺序贪心 D0 的整条 episode 增益（gate 用）。</summary>
    internal double D0Gain => Sequential.Gain;

    /// <summary>顺序贪心 D0b（子样 16 槽）的整条 episode 增益。</summary>
    internal double D0bGain => SequentialStrengthened.Gain;

    /// <summary>`D0b − D0`：两条整条 episode 的收场差 / 基线（不是两次对基线比）。</summary>
    internal double D0bMinusD0OnSubsample =>
        (SequentialStrengthened.Objective - Sequential.Objective) / BaselineDamage;

    /// <summary>顺序贪心 episode 的 DoT 覆盖率。</summary>
    internal double DotUptime => Sequential.DotUptime;

    /// <summary>顺序贪心 episode 的违规提交数。</summary>
    internal int ControlViolations => Sequential.ControlViolations;

    /// <summary>两条顺序臂里最大的违规数（gate 也看强化臂）。</summary>
    internal int MaxControlViolations => Math.Max(
        Sequential.ControlViolations, SequentialStrengthened.ControlViolations);

    internal double D0Absolute => Sequential.Objective - BaselineDamage;

    internal double D0bAbsolute => SequentialStrengthened.Objective - BaselineDamage;

    internal Dictionary<string, object?> ToJson() => new()
    {
        ["fight"] = Fight,
        ["baselineDamage"] = Round(BaselineDamage, 4),
        ["d0Gain"] = Round(D0Gain, 8),
        ["d0bGain"] = Round(D0bGain, 8),
        ["d0bMinusD0OnSubsample"] = Round(D0bMinusD0OnSubsample, 8),
        ["dotUptime"] = Round(DotUptime, 6),
        ["controlViolations"] = ControlViolations,
        ["decisions"] = Decisions,
        ["candidatesPerDecision"] = Round(CandidatesPerDecision, 3),
        ["wallClockMs"] = WallClockMs,
        // ---- 诊断 / 可审计字段 ----
        ["durationMs"] = DurationMs,
        ["weight"] = Weight,
        ["baselineExpectedDamage"] = Round(BaselineExpectedDamage, 4),
        ["baselinePartyBuffDamage"] = Round(BaselinePartyBuffDamage, 4),
        ["baselineDotUptime"] = Round(BaselineDotUptime, 6),
        ["baselineControlViolations"] = BaselineControlViolations,
        ["d0GainAbsolute"] = Round(D0Absolute, 4),
        ["d0bGainAbsolute"] = Round(D0bAbsolute, 4),
        ["maxControlViolations"] = MaxControlViolations,
        ["candidateCountMin"] = CandidateCountMin,
        ["candidateCountMax"] = CandidateCountMax,
        ["sumOfAdvantages"] = SumArm.ToJson(),
        ["sequential"] = Sequential.ToJson(),
        ["sequentialStrengthened"] = SequentialStrengthened.ToJson(),
        ["d0bStepComparison"] = StepComparisons.Select(static comparison => comparison.ToJson()).ToArray()
    };

    internal static double Round(double value, int digits) =>
        double.IsFinite(value) ? Math.Round(value, digits, MidpointRounding.AwayFromZero) : value;

    /// <summary>控制台一行（顺序 D0 / 上界 D0 并列）。</summary>
    internal string Describe() =>
        string.Create(CultureInfo.InvariantCulture,
            $"{Fight,-10} baseline={BaselineDamage,9:0} decisions={Decisions,3} cand/dec={CandidatesPerDecision,4:0.0} "
            + $"D0seq={D0Gain,+7:+0.000%;-0.000%;0.000%} D0bseq={D0bGain,+7:+0.000%;-0.000%;0.000%} "
            + $"D0sum={SumArm.D0Gain,+8:+0.000%;-0.000%;0.000%} dot={DotUptime,6:P1} viol={ControlViolations} "
            + $"null={SumArm.NullMaxAbsDelta:0.####e+0}/{Sequential.NullMaxAbsDelta:0.####e+0} "
            + $"{WallClockMs / 1000.0:0.0}s");
}

/// <summary>上界臂：每帧独立与同一基线比再求和。**这些差不可相加**，只作对照。</summary>
internal sealed class CeilingSumArm
{
    internal required int Decisions { get; init; }

    internal required int CandidateRollouts { get; init; }

    internal required double D0GainAbsolute { get; init; }

    internal required double D0bGainAbsolute { get; init; }

    internal required double D0OnSubsampleAbsolute { get; init; }

    internal required double D0Gain { get; init; }

    internal required double D0bGain { get; init; }

    internal required double D0bMinusD0 { get; init; }

    internal required int NullChecked { get; init; }

    internal required double NullMaxAbsDelta { get; init; }

    internal required double NullMeanAbsDelta { get; init; }

    internal required int NullStateMismatches { get; init; }

    internal required int NullTraceMismatches { get; init; }

    internal required int NullDecisionMismatches { get; init; }

    internal required long ForcedApplied { get; init; }

    internal required long ForcedMisses { get; init; }

    internal required int SubsampleDecisions { get; init; }

    /// <summary>强制 GCD 之后 oGCD 提交总数与基线不同的决策点数（判断"换 GCD 会不会挤掉 oGCD"）。</summary>
    internal required int OgcdCountChanged { get; init; }

    internal required CeilingGainDistribution Distribution { get; init; }

    internal required IReadOnlyList<CeilingDecisionDetail> DecisionDetails { get; init; }

    internal required IReadOnlyList<CeilingDecisionDetail> TopGains { get; init; }

    internal required IReadOnlyList<CeilingD0bDifference> D0bDifferences { get; init; }

    internal Dictionary<string, object?> ToJson() => new()
    {
        ["upperBound"] = true,
        ["note"] = "sum of per-decision advantages against the same baseline; NOT additive, NOT the gate",
        ["decisions"] = Decisions,
        ["candidateRollouts"] = CandidateRollouts,
        ["subsampleDecisions"] = SubsampleDecisions,
        ["ogcdCountChangedDecisions"] = OgcdCountChanged,
        ["d0Gain"] = CeilingFightReading.Round(D0Gain, 8),
        ["d0bGain"] = CeilingFightReading.Round(D0bGain, 8),
        ["d0bMinusD0"] = CeilingFightReading.Round(D0bMinusD0, 8),
        ["d0GainAbsolute"] = CeilingFightReading.Round(D0GainAbsolute, 4),
        ["d0bGainAbsolute"] = CeilingFightReading.Round(D0bGainAbsolute, 4),
        ["d0OnSubsampleAbsolute"] = CeilingFightReading.Round(D0OnSubsampleAbsolute, 4),
        ["forcedApplied"] = ForcedApplied,
        ["forcedMisses"] = ForcedMisses,
        ["nullTest"] = new Dictionary<string, object?>
        {
            ["checked"] = NullChecked,
            ["maxAbsDelta"] = CeilingFightReading.Round(NullMaxAbsDelta, 8),
            ["meanAbsDelta"] = CeilingFightReading.Round(NullMeanAbsDelta, 8),
            ["stateMismatches"] = NullStateMismatches,
            ["traceMismatches"] = NullTraceMismatches,
            ["decisionMismatches"] = NullDecisionMismatches
        },
        ["gainDistribution"] = Distribution.ToJson(),
        ["topGains"] = TopGains.Select(static detail => detail.ToJson()).ToArray(),
        ["d0bTopDifferences"] = D0bDifferences.Select(static difference => difference.ToJson()).ToArray(),
        ["decisionDetails"] = DecisionDetails.Select(static detail => detail.ToJson()).ToArray()
    };
}

/// <summary>逐决策点增益的分布：正/负/零、分位点与集中度（top-k 占总正增益的比例）。</summary>
internal sealed class CeilingGainDistribution
{
    internal required int Count { get; init; }

    internal required int Positive { get; init; }

    internal required int Negative { get; init; }

    internal required int Zero { get; init; }

    internal required double Mean { get; init; }

    internal required double P50 { get; init; }

    internal required double P90 { get; init; }

    internal required double Max { get; init; }

    internal required double Sum { get; init; }

    internal required double PositiveSum { get; init; }

    internal required int BaselineChoiceBestCount { get; init; }

    internal required double? Top1Share { get; init; }

    internal required double? Top5Share { get; init; }

    internal required double? Top10Share { get; init; }

    internal Dictionary<string, object?> ToJson() => new()
    {
        ["count"] = Count,
        ["positive"] = Positive,
        ["negative"] = Negative,
        ["zero"] = Zero,
        ["mean"] = CeilingFightReading.Round(Mean, 4),
        ["p50"] = CeilingFightReading.Round(P50, 4),
        ["p90"] = CeilingFightReading.Round(P90, 4),
        ["max"] = CeilingFightReading.Round(Max, 4),
        ["sum"] = CeilingFightReading.Round(Sum, 4),
        ["positiveSum"] = CeilingFightReading.Round(PositiveSum, 4),
        ["baselineChoiceBestCount"] = BaselineChoiceBestCount,
        ["top1ShareOfPositive"] = Top1Share is { } top1 ? CeilingFightReading.Round(top1, 6) : null,
        ["top5ShareOfPositive"] = Top5Share is { } top5 ? CeilingFightReading.Round(top5, 6) : null,
        ["top10ShareOfPositive"] = Top10Share is { } top10 ? CeilingFightReading.Round(top10, 6) : null
    };
}

/// <summary>上界臂一个决策点的增益明细。</summary>
internal sealed record CeilingDecisionDetail(
    long AtMs,
    string Chosen,
    string Best,
    int BestRank,
    int CandidateCount,
    double Delta,
    double NullDelta,
    int BaselineOgcdAfter,
    int BestOgcdAfter)
{
    internal Dictionary<string, object?> ToJson() => new()
    {
        ["frameMs"] = AtMs,
        ["chosen"] = Chosen,
        ["best"] = Best,
        ["bestRank"] = BestRank,
        ["candidateCount"] = CandidateCount,
        ["delta"] = CeilingFightReading.Round(Delta, 4),
        ["nullDelta"] = CeilingFightReading.Round(NullDelta, 8),
        ["baselineOgcdAfter"] = BaselineOgcdAfter,
        ["bestOgcdAfter"] = BestOgcdAfter
    };
}

/// <summary>上界臂子样上一个决策点的 `D0b − D0`，含两次续跑 s 之后的前几个动作。</summary>
internal sealed record CeilingD0bDifference(
    long AtMs,
    string BestUnder8,
    string BestUnder16,
    double Delta8,
    double Delta16,
    double Difference,
    IReadOnlyList<string> ActionsAfterUnder8,
    IReadOnlyList<string> ActionsAfterUnder16)
{
    internal Dictionary<string, object?> ToJson() => new()
    {
        ["frameMs"] = AtMs,
        ["bestUnder8"] = BestUnder8,
        ["bestUnder16"] = BestUnder16,
        ["delta8"] = CeilingFightReading.Round(Delta8, 4),
        ["delta16"] = CeilingFightReading.Round(Delta16, 4),
        ["difference"] = CeilingFightReading.Round(Difference, 4),
        ["actionsAfterUnder8"] = ActionsAfterUnder8,
        ["actionsAfterUnder16"] = ActionsAfterUnder16
    };
}

/// <summary>
/// `brd-ceiling-v1` 的一次完整测量：逐 fight 读数 + 120 秒折算后的 combined + 门。
/// `generatedOn` 由 `--generated-on` 原样落盘（不读墙钟）。
/// </summary>
internal sealed class CeilingReport
{
    internal const string Schema = "brd-ceiling-v1";

    internal required string GeneratedOn { get; init; }

    internal required IReadOnlyList<CeilingFightReading> Fights { get; init; }

    internal required CeilingGate Gate { get; init; }

    internal required double CombinedD0Gain { get; init; }

    internal required double CombinedD0bGain { get; init; }

    internal required double CombinedD0GainAbsolute { get; init; }

    internal required double CombinedD0bGainAbsolute { get; init; }

    internal required double CombinedBaselineDamage { get; init; }

    internal required double CombinedSumD0Gain { get; init; }

    internal required double CombinedSumD0bGain { get; init; }

    internal required double CombinedSumD0bMinusD0 { get; init; }

    internal required double CombinedSumD0GainAbsolute { get; init; }

    internal required double CombinedSumD0bGainAbsolute { get; init; }

    internal required double MinDotUptime { get; init; }

    internal required int MaxControlViolations { get; init; }

    internal required int NullTestChecked { get; init; }

    internal required double NullTestMaxAbsDelta { get; init; }

    internal required int NullMismatches { get; init; }

    internal required long WallClockMs { get; init; }

    internal required IReadOnlyList<CeilingNormalisationTerm> Terms { get; init; }

    internal Dictionary<string, object?> ToJson() => new()
    {
        ["schema"] = Schema,
        ["command"] = "eval ceiling",
        ["generatedOn"] = GeneratedOn,
        ["model"] = new Dictionary<string, object?>
        {
            ["objective"] = "ExpectedDamage + PartyBuffDamage (EpisodeResult.ObjectiveValue)",
            ["policy"] = "production policy (BardPolicy.Create + EpisodeOptions.ToPolicyOptions + opener)",
            ["d0"] =
                "sequential greedy policy: at each decision frame of the CURRENT trajectory, evaluate every "
                + "candidate by continuing with the production policy to fight end, apply argmax, advance, "
                + "recompute. D0 gain compares the whole greedy episode with the baseline episode.",
            ["d0b"] =
                "the same sequential greedy arm, but every stride-th decision frame uses a 16-wide beam "
                + "continuation for the evaluation (and thus for the trajectory after that frame); D0b - D0 "
                + "compares the two whole episodes.",
            ["sumOfAdvantages"] =
                "NOT D0: each decision point is compared with the SAME baseline episode and the differences "
                + "are summed. Those differences are not additive, so this is an upper bound only.",
            ["candidateSet"] =
                "the policy's own GCD candidate surface at the decision frame "
                + "(GcdCandidateSnapshot.Candidates: ready, control-allowed, DoT-blacklist-masked), "
                + "capped at 20, ordered by score desc then action enum asc",
            ["ogcd"] =
                "oGCDs are not candidate actions: the production policy decides them in the continuation. "
                + "The scheduler submits at most one action per frame, so a forced GCD takes that frame's "
                + "submission; oGCD lane decisions on later frames are unchanged policy decisions. A forced "
                + "GCD can still change how many oGCDs fit (it changes the GCD cycle), which is part of the "
                + "counterfactual, not a harness bias.",
            ["noise"] = "no perturbation, no proc script by default",
            ["normalisation"] =
                "sum(w_i * v_i * (120000 / duration_i)) / sum(w_i), the EpisodeSuite.Aggregate formula, "
                + "Selection weights (free 2.0, lindwurm 1.5)",
            ["nullTest"] =
                "at every decision point the baseline's own chosen GCD is forced through the same prefix seam; "
                + "Q(s,a_baseline) must equal the baseline (damage, full trace, decisions, cumulative expected "
                + "damage / potency at s). The sequential arm repeats this at every step against its current "
                + "trajectory.",
            ["gate"] = CeilingGate.Criterion
        },
        ["fights"] = Fights.Select(static fight => fight.ToJson()).ToArray(),
        ["combined"] = new Dictionary<string, object?>
        {
            ["d0Gain"] = CeilingFightReading.Round(CombinedD0Gain, 8),
            ["d0bGain"] = CeilingFightReading.Round(CombinedD0bGain, 8),
            ["d0bMinusD0OnSubsample"] = CeilingFightReading.Round(
                CombinedD0bGain - CombinedD0Gain, 8),
            ["d0GainAbsolute"] = CeilingFightReading.Round(CombinedD0GainAbsolute, 4),
            ["d0bGainAbsolute"] = CeilingFightReading.Round(CombinedD0bGainAbsolute, 4),
            ["baselineDamage"] = CeilingFightReading.Round(CombinedBaselineDamage, 4),
            ["dotUptime"] = CeilingFightReading.Round(MinDotUptime, 6),
            ["controlViolations"] = MaxControlViolations,
            ["sumOfAdvantages"] = new Dictionary<string, object?>
            {
                ["upperBound"] = true,
                ["note"] = "sum of per-decision advantages against the same baseline; NOT additive, NOT the gate",
                ["d0Gain"] = CeilingFightReading.Round(CombinedSumD0Gain, 8),
                ["d0bGain"] = CeilingFightReading.Round(CombinedSumD0bGain, 8),
                ["d0bMinusD0"] = CeilingFightReading.Round(CombinedSumD0bMinusD0, 8),
                ["d0GainAbsolute"] = CeilingFightReading.Round(CombinedSumD0GainAbsolute, 4),
                ["d0bGainAbsolute"] = CeilingFightReading.Round(CombinedSumD0bGainAbsolute, 4)
            },
            ["gate"] = new Dictionary<string, object?>
            {
                ["pass"] = Gate.Pass,
                ["criterion"] = CeilingGate.Criterion,
                ["d0GainPass"] = Gate.GainPass,
                ["dotUptimePass"] = Gate.DotUptimePass,
                ["controlViolationsPass"] = Gate.ControlViolationsPass,
                ["detail"] = Gate.Describe()
            },
            ["nullTest"] = new Dictionary<string, object?>
            {
                ["checked"] = NullTestChecked,
                ["maxAbsDelta"] = CeilingFightReading.Round(NullTestMaxAbsDelta, 8),
                ["mismatches"] = NullMismatches
            },
            ["terms"] = Terms.Select(static term => term.ToJson()).ToArray()
        },
        ["wallClockMs"] = WallClockMs
    };

    /// <summary>Markdown 报告（人读；与 JSON 同源）。</summary>
    internal string ToMarkdown()
    {
        var lines = new List<string>
        {
            "# D0 one-step improvement (`brd-ceiling-v1`)",
            string.Empty,
            $"- generatedOn: {GeneratedOn}",
            "- objective: `ExpectedDamage + PartyBuffDamage`.",
            "- **D0 (gate)**: sequential greedy policy over the current trajectory; each frame's argmax is applied "
            + "and the next frame is re-evaluated. Gain = whole greedy episode vs baseline episode.",
            "- **D0b**: the same arm, but every stride-th decision frame uses a 16-wide beam continuation for the "
            + "evaluation; `D0b − D0` compares the two whole episodes.",
            "- **D0SumOfAdvantages**: each decision point vs the SAME baseline, then summed. Not additive; an "
            + "upper bound only, not the gate.",
            "- candidates: the policy's own ready GCD surface at each decision frame (capped at 20); oGCDs stay "
            + "with the production policy in the continuation (not candidate actions).",
            string.Empty,
            "| fight | baseline | decisions | cand/dec | D0 seq | D0b seq | D0b-D0 | D0 sum (upper) | DoT | violations | wall |",
            "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|",
        };
        foreach (var fight in Fights)
        {
            lines.Add(
                string.Create(CultureInfo.InvariantCulture,
                    $"| {fight.Fight} | {fight.BaselineDamage:0} | {fight.Decisions} | {fight.CandidatesPerDecision:0.0} | "
                    + $"{fight.D0Gain:+0.000%;-0.000%;0.000%} | {fight.D0bGain:+0.000%;-0.000%;0.000%} | "
                    + $"{fight.D0bMinusD0OnSubsample:+0.000%;-0.000%;0.000%} | {fight.SumArm.D0Gain:+0.000%;-0.000%;0.000%} | "
                    + $"{fight.DotUptime:P1} | {fight.ControlViolations} | {fight.WallClockMs / 1000.0:0.0}s |"));
        }

        lines.Add(string.Empty);
        lines.Add("## Null test (forced baseline action, same prefix seam)");
        lines.Add(
            string.Create(CultureInfo.InvariantCulture,
                $"- upper-bound arm: checked {NullTestChecked} decision points; max |Q(s,a_baseline) − baseline| = "
                + $"{NullTestMaxAbsDelta:0.####e+0}; state/trace/decision mismatches = {NullMismatches}."));
        foreach (var fight in Fights)
        {
            lines.Add(
                string.Create(CultureInfo.InvariantCulture,
                    $"- {fight.Fight}: sum checked={fight.SumArm.NullChecked}, maxAbsDelta={fight.SumArm.NullMaxAbsDelta:0.####e+0}, "
                    + $"meanAbsDelta={fight.SumArm.NullMeanAbsDelta:0.####e+0}, stateMismatches={fight.SumArm.NullStateMismatches}, "
                    + $"traceMismatches={fight.SumArm.NullTraceMismatches}, decisionMismatches={fight.SumArm.NullDecisionMismatches}; "
                    + $"sequential per-step checked={fight.Sequential.NullChecked}, maxAbsDelta={fight.Sequential.NullMaxAbsDelta:0.####e+0}, "
                    + $"mismatches={fight.Sequential.NullMismatches}; d0b per-step checked={fight.SequentialStrengthened.NullChecked}, "
                    + $"maxAbsDelta={fight.SequentialStrengthened.NullMaxAbsDelta:0.####e+0}, mismatches={fight.SequentialStrengthened.NullMismatches}"));
        }

        lines.Add(string.Empty);
        lines.Add("## Sequential arm (real D0)");
        lines.Add("| fight | D0 objective | D0 gain | D0b objective | D0b gain | D0b-D0 | changed steps D0/D0b | D0/D0b DoT | D0/D0b violations |");
        lines.Add("|---|---:|---:|---:|---:|---:|---|---|---|");
        foreach (var fight in Fights)
        {
            lines.Add(
                string.Create(CultureInfo.InvariantCulture,
                    $"| {fight.Fight} | {fight.Sequential.Objective:0.##} | {fight.D0Gain:+0.000%;-0.000%;0.000%} | "
                    + $"{fight.SequentialStrengthened.Objective:0.##} | {fight.D0bGain:+0.000%;-0.000%;0.000%} | "
                    + $"{fight.D0bMinusD0OnSubsample:+0.000%;-0.000%;0.000%} | "
                    + $"{fight.Sequential.ChangedSteps}/{fight.Sequential.Steps} vs "
                    + $"{fight.SequentialStrengthened.ChangedSteps}/{fight.SequentialStrengthened.Steps} | "
                    + $"{fight.Sequential.DotUptime:P1}/{fight.SequentialStrengthened.DotUptime:P1} | "
                    + $"{fight.Sequential.ControlViolations}/{fight.SequentialStrengthened.ControlViolations} |"));
        }

        lines.Add(string.Empty);
        lines.Add("Local-delta telescoping check (D0): "
                  + string.Join("; ", Fights.Select(static fight =>
                      string.Create(CultureInfo.InvariantCulture,
                          $"{fight.Fight}: ΣlocalDelta={fight.Sequential.LocalDeltaSum:0.##} vs "
                          + $"objective−baseline={fight.Sequential.Objective - fight.BaselineDamage:0.##}"))));

        lines.Add(string.Empty);
        lines.Add("### Top changed frames (sequential D0)");
        lines.Add("| fight | frame ms | trajectory choice | chosen | rank | local delta | actions after |");
        lines.Add("|---|---:|---|---|---:|---:|---|");
        foreach (var fight in Fights)
        {
            foreach (var step in fight.Sequential.StepDetails
                         .Where(static step => step.Changed)
                         .OrderByDescending(static step => step.LocalDelta)
                         .ThenBy(static step => step.Index)
                         .Take(10))
            {
                lines.Add(
                    string.Create(CultureInfo.InvariantCulture,
                        $"| {fight.Fight} | {step.AtMs} | {step.TrajectoryChoice} | {step.Chosen} | {step.ChosenRank} | "
                        + $"{step.LocalDelta:0.##} | {string.Join(',', step.ActionsAfter)} |"));
            }
        }

        lines.Add(string.Empty);
        lines.Add("### D0b vs D0 (whole-episode difference, first differing choices)");
        lines.Add("| fight | step | frame@8 | frame@16 | chosen@8 | chosen@16 | actions after @8 | actions after @16 |");
        lines.Add("|---|---:|---:|---:|---|---|---|---|");
        foreach (var fight in Fights)
        {
            foreach (var comparison in fight.StepComparisons)
            {
                lines.Add(
                    string.Create(CultureInfo.InvariantCulture,
                        $"| {fight.Fight} | {comparison.Step} | {comparison.AtMs8} | {comparison.AtMs16} | "
                        + $"{comparison.Chosen8} | {comparison.Chosen16} | {string.Join(',', comparison.ActionsAfter8)} | "
                        + $"{string.Join(',', comparison.ActionsAfter16)} |"));
            }
        }

        lines.Add(string.Empty);
        lines.Add("## Sum-of-advantages (upper bound, NOT the gate)");
        lines.Add("| fight | n | + | 0 | - | p50 | p90 | max | sum | top1 | top5 | top10 | chosen=best |");
        lines.Add("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var fight in Fights)
        {
            var distribution = fight.SumArm.Distribution;
            lines.Add(
                string.Create(CultureInfo.InvariantCulture,
                    $"| {fight.Fight} | {distribution.Count} | {distribution.Positive} | {distribution.Zero} | "
                    + $"{distribution.Negative} | {distribution.P50:0.##} | {distribution.P90:0.##} | "
                    + $"{distribution.Max:0.##} | {distribution.Sum:0.##} | {Share(distribution.Top1Share)} | "
                    + $"{Share(distribution.Top5Share)} | {Share(distribution.Top10Share)} | "
                    + $"{distribution.BaselineChoiceBestCount} |"));
        }

        foreach (var fight in Fights)
        {
            lines.Add(
                string.Create(CultureInfo.InvariantCulture,
                    $"- {fight.Fight}: oGCD submissions after s differ from the baseline in {fight.SumArm.OgcdCountChanged}/{fight.SumArm.Decisions} decisions (the forced GCD does not consume an oGCD slot itself; it can change the GCD cycle)."));
        }

        lines.Add(string.Empty);
        lines.Add("### Top 10 per-decision advantages (upper bound)");
        lines.Add("| fight | frame ms | chosen | best | rank | delta | null delta | oGCDs (base/best) |");
        lines.Add("|---|---:|---|---|---:|---:|---:|---:|");
        foreach (var fight in Fights)
        {
            foreach (var detail in fight.SumArm.TopGains)
            {
                lines.Add(
                    string.Create(CultureInfo.InvariantCulture,
                        $"| {fight.Fight} | {detail.AtMs} | {detail.Chosen} | {detail.Best} | {detail.BestRank} | "
                        + $"{detail.Delta:0.##} | {detail.NullDelta:0.####e+0} | "
                        + $"{detail.BaselineOgcdAfter}/{detail.BestOgcdAfter} |"));
            }
        }

        lines.Add(string.Empty);
        lines.Add("## 120 s normalisation");
        foreach (var term in Terms)
        {
            lines.Add(
                string.Create(CultureInfo.InvariantCulture,
                    $"- {term.Fight}: w={term.Weight:0.###}, duration={term.DurationMs}ms, h=120000/{term.DurationMs}={term.Horizon:0.######}, "
                    + $"baseline={term.BaselineDamage:0.##}, d0Seq={term.D0GainAbsolute:0.##}, d0bSeq={term.D0bGainAbsolute:0.##}, "
                    + $"d0Sum={term.SumD0GainAbsolute:0.##}"));
        }

        lines.Add(
            string.Create(CultureInfo.InvariantCulture,
                $"- combined baseline = Σ w·baseline·h / Σ w = {CombinedBaselineDamage:0.####}"));
        lines.Add(
            string.Create(CultureInfo.InvariantCulture,
                $"- combined D0 (sequential) = {CombinedD0GainAbsolute:0.####} / {CombinedBaselineDamage:0.####} = "
                + $"{CombinedD0Gain:+0.000%;-0.000%;0.000%}"));
        lines.Add(
            string.Create(CultureInfo.InvariantCulture,
                $"- combined D0b (sequential) = {CombinedD0bGainAbsolute:0.####} / {CombinedBaselineDamage:0.####} = "
                + $"{CombinedD0bGain:+0.000%;-0.000%;0.000%}"));
        lines.Add(
            string.Create(CultureInfo.InvariantCulture,
                $"- combined D0SumOfAdvantages (upper bound) = {CombinedSumD0GainAbsolute:0.####} / {CombinedBaselineDamage:0.####} = "
                + $"{CombinedSumD0Gain:+0.000%;-0.000%;0.000%}"));
        lines.Add(string.Empty);
        lines.Add($"**gate on sequential D0** ({CeilingGate.Criterion}): {Gate.Describe()}");
        lines.Add(string.Empty);
        return string.Join('\n', lines);
    }

    private static string Share(double? value) =>
        value is { } share ? share.ToString("0.0%", CultureInfo.InvariantCulture) : "-";
}

/// <summary>120 秒折算的一项（审计用：权重、时长、折算系数、逐场绝对量）。</summary>
internal readonly record struct CeilingNormalisationTerm(
    string Fight,
    double Weight,
    long DurationMs,
    double Horizon,
    double BaselineDamage,
    double D0GainAbsolute,
    double D0bGainAbsolute,
    double SumD0GainAbsolute,
    double SumD0bGainAbsolute,
    double SumD0OnSubsampleAbsolute)
{
    internal Dictionary<string, object?> ToJson() => new()
    {
        ["fight"] = Fight,
        ["weight"] = Weight,
        ["durationMs"] = DurationMs,
        ["horizon"] = CeilingFightReading.Round(Horizon, 8),
        ["baselineDamage"] = CeilingFightReading.Round(BaselineDamage, 4),
        ["d0GainAbsolute"] = CeilingFightReading.Round(D0GainAbsolute, 4),
        ["d0bGainAbsolute"] = CeilingFightReading.Round(D0bGainAbsolute, 4),
        ["sumD0GainAbsolute"] = CeilingFightReading.Round(SumD0GainAbsolute, 4),
        ["sumD0bGainAbsolute"] = CeilingFightReading.Round(SumD0bGainAbsolute, 4),
        ["sumD0OnSubsampleAbsolute"] = CeilingFightReading.Round(SumD0OnSubsampleAbsolute, 4)
    };
}

/// <summary>一个决策点（基线轨迹上）：帧时刻、策略选择、当时的全部候选（确定性顺序）。</summary>
internal readonly record struct CeilingDecision(
    long AtMs,
    AEAssist.ACR.BardAI.Ai.BardAction Chosen,
    IReadOnlyList<AEAssist.ACR.BardAI.Ai.BardAction> Candidates);
