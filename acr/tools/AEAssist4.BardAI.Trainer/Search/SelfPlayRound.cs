using System.Globalization;

using AEAssist.ACR.BardAI.Decision;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>自对弈一轮的参数（产物目录也放 `matches.jsonl` / `report.md`）。</summary>
internal sealed record SelfPlayOptions(
    string Directory,
    int Matches,
    string? HardSetPath,
    string? ReportPath);

/// <summary>一轮自对弈的结果：是否提升、提升后的冠军（被拒时是起点）、逐场判决、hard set 逐点读数与结论。</summary>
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
/// 候选是搜索循环刚跑出来的冠军，对手是联赛里的祖先。被拒时回退到起点而不是保留候选：
/// 一个打得过 FFLogs 参考、却打不过自己祖先的冠军不该进下一代——这正是「自己和自己对抗」的意义。
/// </summary>
internal static class SelfPlayRound
{
    /// <summary>跑一轮；<paramref name="start"/> 是被拒时的回退目标。</summary>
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
