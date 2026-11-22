using System.Globalization;

using AEAssist.ACR.BardAI.Decision;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>自对弈一轮的参数。</summary>
/// <param name="Directory">产物目录（`matches.jsonl` / `report.md` 落这里）。</param>
/// <param name="Matches">这一轮最多打几场（预算按场计）。</param>
/// <param name="HardSetPath">hard set 路径；null = 不跑 G4。</param>
/// <param name="ReportPath">报告路径；null = 目录下的 `report.md`。</param>
internal sealed record SelfPlayOptions(
    string Directory,
    int Matches,
    string? HardSetPath,
    string? ReportPath);

/// <summary>一轮自对弈的结果。</summary>
/// <param name="Promoted">候选是否被提升为这一代冠军。</param>
/// <param name="Champion">提升后的冠军（被拒时是起点）。</param>
/// <param name="Matches">逐场判决（按对手选择顺序）。</param>
/// <param name="HardRows">hard set 的逐点读数；没跑 G4 时为空。</param>
/// <param name="Opponents">这一轮抽到的对手指纹。</param>
/// <param name="LedgerPath">ledger 路径。</param>
/// <param name="ReportPath">报告路径。</param>
/// <param name="Reason">一句话结论（终端与报告共用）。</param>
internal sealed record SelfPlayRoundResult(
    bool Promoted,
    PolicyAssembly Champion,
    IReadOnlyList<SelfPlayMatch> Matches,
    IReadOnlyList<HardSetObservation> HardRows,
    IReadOnlyList<string> Opponents,
    string LedgerPath,
    string ReportPath,
    string Reason);

/// <summary>
/// 自对弈的一轮：PFSP 抽对手 → 逐个配对（G1–G3，给 hard set 时加 G4）→ 全过才提升。
///
/// <para>
/// 候选是搜索循环刚跑出来的冠军，对手是联赛里的祖先。被拒时**回退到起点**而不是保留候选：
/// 一个打得过 FFLogs 参考、却打不过自己祖先的冠军不该进下一代——这正是"自己和自己对抗"的意义。
/// </para>
/// </summary>
internal static class SelfPlayRound
{
    /// <summary>跑一轮。</summary>
    /// <param name="dataRoot">参考序列数据根（绝对路径）。</param>
    /// <param name="options">这一轮的参数。</param>
    /// <param name="generatedOn">批次日期。</param>
    /// <param name="tag">联赛标签。</param>
    /// <param name="candidate">搜索循环产出的冠军。</param>
    /// <param name="start">这一代的起点（被拒时回退到它）。</param>
    /// <param name="league">联赛成员。</param>
    /// <param name="hardSet">hard set；null = 不跑 G4。</param>
    /// <param name="trials">搜索循环的尝试记录（报告里的"接受项"段）。</param>
    /// <param name="set">用哪个集配对。</param>
    /// <param name="copies">副本数。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    /// <param name="profile">约束档。</param>
    /// <param name="threads">并行度。</param>
    public static SelfPlayRoundResult Run(
        string dataRoot,
        SelfPlayOptions options,
        string generatedOn,
        string tag,
        PolicyAssembly candidate,
        PolicyAssembly start,
        IReadOnlyList<LeagueSnapshot> league,
        HardSet? hardSet,
        IReadOnlyList<SearchTrial> trials,
        string set,
        int copies,
        string landscape,
        BardConstraintProfile profile,
        int threads)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(league);

        if (league.Count == 0)
            throw new InvalidDataException("self-play needs at least one league member; run with --league after a search.");

        var history = MatchLedger.Read(options.Directory);
        var round = history.Count / Math.Max(1, options.Matches) + 1;
        var winRates = MatchLedger.WinRates(history);
        var picks = PfspSampler.Pick(
            league,
            winRates,
            Math.Min(options.Matches, league.Count),
            new Random(PfspSampler.SeedFor(tag, round)));

        var matches = new List<SelfPlayMatch>();
        var hardRows = new List<HardSetObservation>();
        foreach (var opponent in picks)
        {
            var match = SelfPlayJudge.Evaluate(
                dataRoot, set, copies, landscape, candidate, opponent.Assembly, profile, threads);

            if (hardSet is not null)
            {
                var rows = SelfPlayJudge.EvaluateHardSet(
                    dataRoot, hardSet, landscape, candidate, opponent.Assembly, profile, threads);
                hardRows.AddRange(rows);
                match = match with { HardSet = SelfPlayJudge.JudgeHardSet(rows) };
            }

            matches.Add(match);
            MatchLedger.Append(options.Directory, new MatchRecord(
                generatedOn,
                tag,
                round,
                match.Challenger,
                match.Opponent,
                match.Eval.Set,
                match.Eval.Copies,
                match.Eval.DecisionChanges,
                match.Accepted,
                match.Potency.Passed,
                match.Damage.Passed,
                match.Principles.Passed,
                match.HardSet?.Passed,
                string.Join(" | ", new[]
                {
                    match.Potency.Detail,
                    match.Damage.Detail,
                    match.Principles.Detail,
                    match.HardSet?.Detail,
                }.Where(detail => detail is not null))));
        }

        var promoted = matches.All(match => match.Accepted);
        var reason = promoted
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"promoted: {matches.Count}/{matches.Count} matches accepted")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"rejected: {matches.Count(match => !match.Accepted)}/{matches.Count} matches lost; champion reverts to the start");

        var ledgerPath = Path.Combine(options.Directory, MatchLedger.FileName);
        var reportPath = options.ReportPath ?? Path.Combine(options.Directory, SelfPlayReport.FileName);

        var result = new SelfPlayRoundResult(
            promoted,
            promoted ? candidate : start,
            matches,
            hardRows,
            picks.Select(pick => pick.Fingerprint).ToList(),
            ledgerPath,
            reportPath,
            reason);

        SelfPlayReport.Write(
            reportPath,
            generatedOn,
            tag,
            start,
            candidate,
            league,
            trials,
            matches,
            hardSet,
            hardRows,
            result);

        return result;
    }
}
