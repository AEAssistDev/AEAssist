using System.Globalization;
using System.Text;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一轮自对弈的 `report.md`：联赛曲线、这一代的接受项、逐场判决、困难样本清单。
///
/// <para>只用显式传入的日期，不读墙钟；同样输入写出逐字相同的报告（便于对比两轮）。</para>
/// </summary>
internal static class SelfPlayReport
{
    /// <summary>文件名。</summary>
    public const string FileName = "report.md";

    /// <summary>写报告；父目录不存在就建。</summary>
    public static void Write(
        string path,
        string generatedOn,
        string tag,
        PolicyAssembly start,
        PolicyAssembly candidate,
        IReadOnlyList<LeagueSnapshot> league,
        IReadOnlyList<SearchTrial> trials,
        IReadOnlyList<SelfPlayMatch> matches,
        HardSet? hardSet,
        IReadOnlyList<HardSetObservation> hardRows,
        SelfPlayRoundResult result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(result);

        var builder = new StringBuilder();
        builder.Append("# 自对弈报告 ").Append(tag).Append(" (").Append(generatedOn).AppendLine(")");
        builder.AppendLine();
        builder.Append("- 起点 `").Append(start.Hash).AppendLine("`");
        builder.Append("- 候选 `").Append(candidate.Hash).AppendLine("`");
        builder.Append("- 判决 **").Append(result.Promoted ? "promoted" : "rejected").Append("**：").AppendLine(result.Reason);
        builder.Append("- 账本 `").Append(Slashes(result.LedgerPath)).AppendLine("`");
        builder.Append("- 报告 `").Append(Slashes(result.ReportPath)).AppendLine("`");
        builder.AppendLine();

        builder.AppendLine("## 联赛");
        builder.AppendLine();
        if (league.Count == 0)
        {
            builder.AppendLine("（空）");
        }
        else
        {
            builder.AppendLine("| member | set | n | ΔR median | ΔPotency median | ΔDamage median |");
            builder.AppendLine("|---|---|---|---|---|---|");
            foreach (var member in league.OrderBy(item => item.Fingerprint, StringComparer.Ordinal))
            {
                foreach (var reading in member.Readings)
                {
                    builder.Append(CultureInfo.InvariantCulture, $"| `{Short(member.Fingerprint)}` | {reading.Set} | {reading.Copies} | ");
                    builder.Append(CultureInfo.InvariantCulture, $"{reading.DeltaRatioMedian:P3} | {reading.DeltaPotencyMedian:0.###} | ");
                    builder.Append(CultureInfo.InvariantCulture, $"{(reading.DeltaDamageMedian is { } damage ? damage.ToString("0.###", CultureInfo.InvariantCulture) : "-")} |");
                    builder.AppendLine();
                }
            }
        }

        builder.AppendLine();
        builder.AppendLine("## 这一代被接受的项");
        builder.AppendLine();
        var accepted = trials.Where(trial => trial.Decision == "accepted").ToList();
        if (accepted.Count == 0)
        {
            builder.AppendLine("（没有接受项）");
        }
        else
        {
            foreach (var trial in accepted)
            {
                builder.Append(CultureInfo.InvariantCulture, $"- `{trial.Knob}={trial.Value}`：fit median {trial.FitMedian:P3}（p={trial.FitPValue:0.####}），");
                builder.Append(CultureInfo.InvariantCulture, $"select median {(trial.SelectMedian is { } select ? select.ToString("P3", CultureInfo.InvariantCulture) : "-")}；{trial.Reason}");
                builder.AppendLine();
            }
        }

        builder.AppendLine();
        builder.AppendLine("## 对阵");
        builder.AppendLine();
        builder.AppendLine("| opponent | set | n | g1 | g2 | g3 | g4 | verdict |");
        builder.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var match in matches)
        {
            builder.Append(CultureInfo.InvariantCulture, $"| `{Short(match.Opponent)}` | {match.Eval.Set} | {match.Eval.Copies} | ");
            builder.Append(Passed(match.Potency)).Append(" | ").Append(Passed(match.Damage)).Append(" | ");
            builder.Append(Passed(match.Principles)).Append(" | ");
            builder.Append(match.HardSet is null ? "-" : Passed(match.HardSet)).Append(" | ");
            builder.Append(match.Accepted ? "accept" : "reject").AppendLine(" |");
        }

        builder.AppendLine();
        builder.AppendLine("## 困难样本");
        builder.AppendLine();
        if (hardSet is null)
        {
            builder.AppendLine("（这一轮没跑 G4）");
        }
        else if (hardSet.Entries.Count == 0)
        {
            builder.AppendLine("（报告里没有超过噪声线的偏离）");
        }
        else
        {
            builder.AppendLine("| point | category | lane[index] | at | Δ% | action |");
            builder.AppendLine("|---|---|---|---|---|---|");
            foreach (var entry in hardSet.Entries)
            {
                builder.Append(CultureInfo.InvariantCulture, $"| {entry.Set}#{entry.Rank} | {entry.Category} | {entry.Lane}[{entry.LaneIndex}] | ");
                builder.Append(CultureInfo.InvariantCulture, $"{entry.AtMs} | {entry.DeltaPercent:0.####} | {entry.Action} |");
                builder.AppendLine();
            }

            if (hardRows.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("| point | ΔPotency |");
                builder.AppendLine("|---|---|");
                foreach (var row in hardRows)
                {
                    builder.Append(CultureInfo.InvariantCulture, $"| {row.Entry.Set}#{row.Entry.Rank} | {row.DeltaPotency:0.###} |");
                    builder.AppendLine();
                }
            }
        }

        var full = RepositoryPath.Resolve(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(full, builder.ToString(), new UTF8Encoding(false));
    }

    private static string Short(string fingerprint) => fingerprint[..Math.Min(12, fingerprint.Length)];

    private static string Slashes(string path) => path.Replace('\\', '/');

    private static string Passed(GateVerdict verdict) => verdict.Passed ? "pass" : "fail";
}
