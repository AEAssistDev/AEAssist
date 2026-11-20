using System.Globalization;

using AEAssist.ACR.BardAI.Decision;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一次尝试的账：改了哪个旋钮、在哪一集上读了多少、判它什么、为什么。
///
/// <para>
/// 每一条都必须能回答"这次接受是不是在第 N 次尝试里挑出来的"。所以它同时记**拟合集**与**确认集**两侧的
/// 中位 Δ、符号检验 p、负向副本数——只记"接受了"的日志，事后无法分辨"真收益"与"挑到了噪声"。
/// </para>
/// </summary>
/// <param name="Round">第几轮。每一步都基于本轮开始时的冠军。</param>
/// <param name="Phase">`fit` / `select` / `skip`：这条账在哪一阶段被记下。</param>
/// <param name="Knob">旋钮名。</param>
/// <param name="Value">这一条试的值（跳过类为 null）。</param>
/// <param name="FitMedian">拟合集 ΔRatio 中位。</param>
/// <param name="FitPValue">拟合集符号检验 p。</param>
/// <param name="FitNegative">拟合集 Δ &lt; 0 的副本数。</param>
/// <param name="FitCount">拟合集参与配对的副本数。</param>
/// <param name="SelectMedian">确认集 ΔRatio 中位（未跑到确认集为 null）。</param>
/// <param name="SelectPValue">确认集符号检验 p。</param>
/// <param name="SelectNegative">确认集 Δ &lt; 0 的副本数。</param>
/// <param name="Decision">`accepted` / `rejected` / `skipped` / `budget`。</param>
/// <param name="Reason">一句话原因（机器可读的短句，进 JSONL）。</param>
/// <param name="CandidateHash">候选装配指纹。</param>
/// <param name="ChampionHash">本轮冠军指纹。</param>
internal sealed record SearchTrial(
    int Round,
    string Phase,
    string Knob,
    long? Value,
    double FitMedian,
    double FitPValue,
    int FitNegative,
    int FitCount,
    double? SelectMedian,
    double? SelectPValue,
    int? SelectNegative,
    string Decision,
    string Reason,
    string CandidateHash,
    string ChampionHash);

/// <summary>
/// 搜索的结果：冠军装配、对应的点、全部账目、花了多少次配对评估。
/// </summary>
/// <param name="Champion">冠军装配。</param>
/// <param name="ChampionPoint">冠军的点（旋钮 → 值）。</param>
/// <param name="Trials">按发生顺序的账目。</param>
/// <param name="Evaluations">消耗的配对评估次数。</param>
/// <param name="Converged">是否因为"一整轮没有任何旋钮能改进"而停下（false = 撞到预算或轮数上限）。</param>
/// <param name="SkippedKnobs">装配里没有对应项、因而不参与搜索的旋钮。</param>
internal sealed record SearchOutcome(
    PolicyAssembly Champion,
    SearchPoint ChampionPoint,
    IReadOnlyList<SearchTrial> Trials,
    int Evaluations,
    bool Converged,
    IReadOnlyList<string> SkippedKnobs);

/// <summary>
/// 冠军-挑战者循环：坐标下降 + 两道闸，自己和自己比。
///
/// <para>
/// **为什么要两道闸**：拟合集上"中位为正且符号检验显著"只说明这一项在这 20 个副本上不是噪声；
/// 但一批"挑出来的"改进天然偏向拟合集。第二道闸在**另一批副本**（确认集）上要求不劣，
/// 于是在拟合集上靠运气赢的项会在确认集上掉回去。两道闸都过才换冠军——这就是"自己和自己比"里
/// 唯一诚实的那部分：比较对象是上一轮的自己，不是 FFLogs。
/// </para>
/// <para>
/// **为什么是坐标下降而不是联合搜索**：一个旋钮一次，逐个收敛，代价是 `Σ 值域` 次评估而不是乘积。
/// 它找不到"两个旋钮必须一起动"的收益（那是 L2 全周期求解的事），但它每一步的账都能被人复核，
/// 而联合搜索的每一步都答不出"这 0.4% 是哪一项带来的"。
/// </para>
/// <para>
/// **接受判据**（与 <c>docs/ai-acr/tuning.md</c> 的配对口径同源）：
/// 拟合集 `median ΔRatio &gt; 0` 且精确双侧符号检验 `p ≤ 0.05`；确认集 `median ΔRatio ≥ 0`
/// 且负向副本数不超过正向副本数。没有"至少 0.3%"这一条：0.3% 低于 20 副本中位半宽，
/// 拿它当闸门会同时挡掉真收益。
/// </para>
/// </summary>
internal static class ChampionLoop
{
    /// <summary>符号检验的显著性门槛（双侧）。</summary>
    public const double Alpha = 0.05;

    /// <summary>跑搜索。</summary>
    /// <param name="dataRoot">参考序列数据根（绝对路径）。</param>
    /// <param name="space">搜索空间。</param>
    /// <param name="start">起始装配（通常是出厂装配或上一次的冠军）。</param>
    /// <param name="fitSet">拟合集。</param>
    /// <param name="selectSet">确认集。</param>
    /// <param name="copies">每集取前几个副本。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    /// <param name="profile">约束档。</param>
    /// <param name="threads">并行度。</param>
    /// <param name="budget">配对评估次数上限。</param>
    /// <param name="log">进度输出（每接受一项打一行）。</param>
    /// <param name="priority">L1 提案给的尝试顺序；`null` 表示按空间声明顺序。它只排顺序，不否决旋钮。</param>
    public static SearchOutcome Run(
        string dataRoot,
        SearchSpace space,
        PolicyAssembly start,
        string fitSet,
        string selectSet,
        int copies,
        string landscape,
        BardConstraintProfile profile,
        int threads,
        int budget,
        Action<string> log,
        IReadOnlyList<SearchKnob>? priority = null,
        string? axisFile = null,
        int fitOffset = 0,
        int selectOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(log);

        var ranges = RegretProposal.Order(space.Knobs, priority);
        var point = SearchPoint.From(start, space.Knobs.Select(range => range.Knob).ToList(), out var skipped);
        var champion = start;
        var trials = new List<SearchTrial>();
        var evaluations = 0;
        var converged = false;

        for (var round = 1; round <= space.MaxRounds; round++)
        {
            var improved = false;

            foreach (var range in ranges)
            {
                if (!point.TryGet(range.Knob, out var current))
                    continue;

                PolicyAssembly? bestAssembly = null;
                SearchPoint? bestPoint = null;
                var bestMedian = double.NegativeInfinity;

                foreach (var value in range.Values)
                {
                    if (value == current)
                        continue;

                    // 候选先建出来：即使这一条立刻撞到预算，账里记的也是真实的候选指纹，
                    // 而不是一个"看起来没换过"的假指纹。
                    var candidatePoint = point.With(range.Knob, value);
                    var candidate = candidatePoint.Apply(champion, Label(start, candidatePoint));

                    if (evaluations >= budget)
                    {
                        trials.Add(Trial(round, "fit", range.Knob, value, "budget", "budget-exhausted", champion, candidate));
                        return new SearchOutcome(champion, point, trials, evaluations, converged, skipped);
                    }

                    if (string.Equals(candidate.Hash, champion.Hash, StringComparison.Ordinal))
                    {
                        // 值不同但装配相同（例如两个门槛写进同一格）：不算一次评估，也不当成"没收益"。
                        trials.Add(Trial(round, "skip", range.Knob, value, "skipped", "assembly-unchanged", champion, candidate));
                        continue;
                    }

                    // 两份读数互不重叠：一道闸看 fit 切片，另一道闸看接着的 select 切片。
                    var fit = PairedEvaluator.Evaluate(
                        dataRoot, fitSet, copies, landscape, champion, candidate, profile, threads,
                        axisFile: axisFile, offset: fitOffset);
                    evaluations++;

                    if (fit.RatioDelta.Count == 0)
                    {
                        trials.Add(Rejected(round, range.Knob, value, fit, null, "fit-empty", champion, candidate));
                        continue;
                    }

                    var fitPass = fit.RatioDelta.Median > 0d && fit.RatioDelta.SignTestPValue <= Alpha;
                    if (!fitPass)
                    {
                        trials.Add(Rejected(round, range.Knob, value, fit, null, "fit-not-significant", champion, candidate));
                        continue;
                    }

                    if (evaluations >= budget)
                    {
                        trials.Add(Trial(round, "fit", range.Knob, value, "budget", "budget-exhausted", champion, candidate));
                        return new SearchOutcome(champion, point, trials, evaluations, converged, skipped);
                    }

                    var select = PairedEvaluator.Evaluate(
                        dataRoot, selectSet, copies, landscape, champion, candidate, profile, threads,
                        axisFile: axisFile, offset: selectOffset);
                    evaluations++;

                    var selectPass = select.RatioDelta.Count > 0
                        && select.RatioDelta.Median >= 0d
                        && select.RatioDelta.Negative <= select.RatioDelta.Positive;
                    if (!selectPass)
                    {
                        trials.Add(Rejected(round, range.Knob, value, fit, select, "select-negative", champion, candidate));
                        continue;
                    }

                    trials.Add(Trial(
                        round, "select", range.Knob, value, "accepted", "both-gates-passed", champion, candidate,
                        fit, select));

                    // 同一个旋钮里挑中位 Δ 最大的那个值；相同时保留先出现的（声明顺序 = 偏好顺序）。
                    if (fit.RatioDelta.Median > bestMedian)
                    {
                        bestMedian = fit.RatioDelta.Median;
                        bestAssembly = candidate;
                        bestPoint = candidatePoint;
                    }
                }

                if (bestAssembly is not null && bestPoint is not null)
                {
                    champion = bestAssembly;
                    point = bestPoint;
                    improved = true;
                    log(string.Create(
                        CultureInfo.InvariantCulture,
                        $"search accept round={round} knob={SearchKnobs.Name(range.Knob)} "
                        + $"value={point.Values[range.Knob]} median={bestMedian:P3} hash={champion.Hash}"));
                }
            }

            if (!improved)
            {
                converged = true;
                break;
            }
        }

        return new SearchOutcome(champion, point, trials, evaluations, converged, skipped);
    }

    /// <summary>冠军的标签：带上旋钮描述，便于在 `paired` 报告里认出来。</summary>
    private static string Label(PolicyAssembly start, SearchPoint point)
    {
        var text = point.Describe();
        return text.Length > 120 ? $"search-{point.Values.Count}knobs" : $"{start.Label}+search[{text}]";
    }

    private static SearchTrial Trial(
        int round,
        string phase,
        SearchKnob knob,
        long? value,
        string decision,
        string reason,
        PolicyAssembly champion,
        PolicyAssembly candidate,
        SearchEval? fit = null,
        SearchEval? select = null) =>
        new(
            round,
            phase,
            SearchKnobs.Name(knob),
            value,
            fit?.RatioDelta.Median ?? double.NaN,
            fit?.RatioDelta.SignTestPValue ?? double.NaN,
            fit?.RatioDelta.Negative ?? 0,
            fit?.RatioDelta.Count ?? 0,
            select?.RatioDelta.Median,
            select?.RatioDelta.SignTestPValue,
            select?.RatioDelta.Negative,
            decision,
            reason,
            candidate.Hash,
            champion.Hash);

    private static SearchTrial Rejected(
        int round,
        SearchKnob knob,
        long value,
        SearchEval fit,
        SearchEval? select,
        string reason,
        PolicyAssembly champion,
        PolicyAssembly candidate) =>
        Trial(round, select is null ? "fit" : "select", knob, value, "rejected", reason, champion, candidate, fit, select);
}
