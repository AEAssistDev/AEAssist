using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-refresh` 的三个出口：控制台逐行账、`report.md`（摘要 + 表）、`report.json` / `report.csv`（机读）。
/// 三个出口渲染同一份 <see cref="DotRefreshReport"/>；倍率一律三位小数，威力与账一律一位小数。
/// </summary>
internal static class DotRefreshReportWriter
{
    /// <summary>JSON 报告文件名（`--out` 目录下）。</summary>
    internal const string JsonFileName = "report.json";

    /// <summary>CSV 报告文件名（`--out` 目录下）。</summary>
    internal const string CsvFileName = "report.csv";

    /// <summary>markdown 报告文件名（`--out` 目录下）。</summary>
    internal const string MarkdownFileName = "report.md";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static readonly string[] Legend =
    [
        "mods: R=raging-strikes(1.15) rf<N>=radiant-finale(1+0.02N) M=mages-ballad(1.01) pot=potion(1.10)",
        "      P=party-support(1.15)   V*=battle-voice   wm*=wanderers-minuet   ap*=armys-paeon",
        "      V*/wm*/ap* are RATE-ONLY: they never enter the DoT damage multiplier (BardDamageModel.cs:16-26).",
        "1  = N_ticks * tick * (m_new - m_old)                (owner term 1: the overwritten remainder)",
        "2a = ext_ticks * tick * (m_new - m_at_expiry)        (what RefreshSlotGain uses today)",
        "2b = ext_ticks * tick * (m_new - m_at_T_plus_45)     (if the next application lands at T+45s)",
        "3  = filler_potency * m_new                  (gross cost of the filler GCD; the '3' column stays gross)",
        "net3 = 3 - jaws_own                          (owner term 3: filler minus Iron Jaws' own direct damage)",
        "     jaws_own = IronJaws potency * m_new * e_new; the direct damage merely swaps in time, so it nets out.",
        "tA = sum(1) + sum(2a) - 3    tAnet = sum(1) + sum(2a) - net3    (tB/tBnet with 2b)",
    ];

    /// <summary>写 JSON / CSV / markdown 三份产物。</summary>
    internal static void WriteFiles(DotRefreshReport report, DotRefreshOptions options)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(options);

        var directory = Path.GetDirectoryName(options.OutputPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(options.OutputPath, JsonSerializer.Serialize(report, JsonOptions) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(options.CsvPath, BuildCsv(report), Encoding.UTF8);
        File.WriteAllText(options.MarkdownPath, BuildMarkdown(report, options.MaxRows), Encoding.UTF8);
    }

    /// <summary>控制台出口：口径、每场汇总、逐决策点一行（超过 <paramref name="maxRows"/> 截断并提示）。</summary>
    internal static void Print(DotRefreshReport report, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(report);

        Console.WriteLine("dot refresh ledger (READ-ONLY: this surfaces the book, it does not change any decision):");
        foreach (var line in Legend)
            Console.WriteLine("  " + line);
        Console.WriteLine();

        foreach (var scenario in report.Scenarios)
        {
            var stats = scenario.Stats;
            Console.WriteLine(
                $"=== {scenario.Name} duration={scenario.DurationMs}ms partyWindow={scenario.PartyWindowStartMs}ms "
                + $"schedule={(scenario.HasSchedule ? "axis" : "none")}");
            Console.WriteLine(
                $"  rows={stats.Rows} policy={stats.PolicyRows} forced={stats.ForcedRows} scheduled={stats.ScheduledRows} "
                + $"jaws={stats.JawsRows} jawsAbsent={stats.JawsAbsentRows} "
                + $"inWindow={stats.InWindowRows} (jaws={stats.InWindowJawsRows} jawsAbsent={stats.InWindowJawsAbsentRows} "
                + $"positiveA={stats.InWindowPositiveA} positiveB={stats.InWindowPositiveB} "
                + $"refreshed={stats.InWindowRefreshed}) unknown={stats.UnknownRows}");
            Console.WriteLine(
                $"  positive: A={stats.PositiveA} B={stats.PositiveB} ANet={stats.PositiveANet} BNet={stats.PositiveBNet} "
                + $"code={stats.PositiveCode}; refreshed={stats.Refreshed}");
            Console.WriteLine(
                $"  sums: 1={F(stats.SumFirst)} 2a={F(stats.SumSecondA)} 2b={F(stats.SumSecondB)} 3={F(stats.SumThird)} "
                + $"tA={F(stats.SumTotalA)} tB={F(stats.SumTotalB)} tAnet={F(stats.SumTotalANet)} "
                + $"tBnet={F(stats.SumTotalBNet)} code={F(stats.SumTotalCode)}");
            Console.WriteLine(
                $"  agreement(policy rows with jaws): A={stats.AgreeA}/{stats.PolicyJawsRows} B={stats.AgreeB}/{stats.PolicyJawsRows} "
                + $"ANet={stats.AgreeANet}/{stats.PolicyJawsRows} code={stats.AgreeCode}/{stats.PolicyJawsRows} "
                + $"missedA={stats.MissedRefreshA} surplusA={stats.SurplusRefreshA} "
                + $"missedAnet={stats.MissedRefreshANet} surplusAnet={stats.SurplusRefreshANet}");
            Console.WriteLine(
                $"  |2a-2b| mean={F(stats.MeanAbsSecondDelta)} max={F(stats.MaxAbsSecondDelta)} "
                + $"signflips(code vs owner)={stats.SignFlipCodeVsOwner}");
            Console.WriteLine();
            Console.WriteLine(
                "  t(ms) gate      j N_c  N_s mold_c mold_s m_new m_exp  mods     1_c     1_s     2a_c    2a_s    3       "
                + "tA      tB      tAnet   tBnet   code    pick");
            var printed = 0;
            foreach (var row in scenario.Rows)
            {
                if (printed >= maxRows)
                {
                    Console.WriteLine($"  ... ({scenario.Rows.Length - printed} more rows in report.csv)");
                    break;
                }

                Console.WriteLine("  " + FormatRow(row));
                printed++;
            }

            Console.WriteLine();
        }
    }

    /// <summary>把一条决策点折成一行的定宽文本（字段顺序与表头一致）。</summary>
    internal static string FormatRow(DotRefreshRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var caustic = row.Caustic;
        var storm = row.Storm;
        var builder = new StringBuilder(240);
        builder.Append(C(row.NowMs, 6)).Append(' ');
        builder.Append(row.Gate.PadRight(9)).Append(' ');
        builder.Append(row.JawsInDomain ? '+' : '-').Append(' ');
        builder.Append(S(caustic.RemainingSeconds, 5, 1)).Append(' ');
        builder.Append(S(storm.RemainingSeconds, 5, 1)).Append(' ');
        builder.Append(M(caustic.OldMultiplier)).Append(' ');
        builder.Append(M(storm.OldMultiplier)).Append(' ');
        builder.Append(M(row.MultiplierNow)).Append(' ');
        builder.Append(M(caustic.ExpiryMultiplier)).Append(' ');
        builder.Append(row.Modifiers.PadRight(8)).Append(' ');
        builder.Append(S(caustic.FirstTerm, 8, 1)).Append(' ');
        builder.Append(S(storm.FirstTerm, 8, 1)).Append(' ');
        builder.Append(S(caustic.SecondTermA, 8, 1)).Append(' ');
        builder.Append(S(storm.SecondTermA, 8, 1)).Append(' ');
        builder.Append(S(row.ThirdTerm, 8, 1)).Append(' ');
        builder.Append(S(row.TotalA, 8, 1)).Append(' ');
        builder.Append(S(row.TotalB, 8, 1)).Append(' ');
        builder.Append(S(row.TotalANet, 8, 1)).Append(' ');
        builder.Append(S(row.TotalBNet, 8, 1)).Append(' ');
        builder.Append(S(row.TotalCode, 8, 1)).Append(' ');
        builder.Append(row.Pick);
        return builder.ToString();
    }

    private static string BuildCsv(DotRefreshReport report)
    {
        var builder = new StringBuilder(64 * 1024);
        builder.AppendLine(
            "scenario,t_ms,gate,jaws_in_domain,in_window,in_burst,mods,m_new,m_at_45s,"
            + "caustic_present,caustic_known,caustic_expires_at,caustic_locked_at,caustic_remaining_s,"
            + "caustic_remaining_ticks,caustic_extension_ticks,caustic_m_old,caustic_m_expiry,caustic_m_45s,"
            + "caustic_term1,caustic_term2a,caustic_term2b,caustic_term1_code,caustic_term2a_code,caustic_code_gain,"
            + "storm_present,storm_known,storm_expires_at,storm_locked_at,storm_remaining_s,"
            + "storm_remaining_ticks,storm_extension_ticks,storm_m_old,storm_m_expiry,storm_m_45s,"
            + "storm_term1,storm_term2a,storm_term2b,storm_term1_code,storm_term2a_code,storm_code_gain,"
            + "filler,filler_source,filler_potency,filler_gain,jaws_own,term3,total_a,total_b,total_a_net,total_b_net,total_code,"
            + "code_marginal,jaws_candidate_gain,pick,refreshed");

        foreach (var scenario in report.Scenarios)
        {
            foreach (var row in scenario.Rows)
            {
                builder.Append(scenario.Name).Append(',');
                builder.Append(row.NowMs.ToString(CultureInfo.InvariantCulture)).Append(',');
                builder.Append(row.Gate).Append(',');
                builder.Append(row.JawsInDomain ? '1' : '0').Append(',');
                builder.Append(row.InPartyWindow ? '1' : '0').Append(',');
                builder.Append(row.InBurst ? '1' : '0').Append(',');
                builder.Append(row.Modifiers).Append(',');
                builder.Append(M(row.MultiplierNow)).Append(',');
                builder.Append(M(row.MultiplierFortyFive)).Append(',');
                AppendDot(builder, row.Caustic);
                AppendDot(builder, row.Storm);
                builder.Append(row.Filler).Append(',');
                builder.Append(row.FillerSource).Append(',');
                builder.Append(F(row.FillerPotency, 3)).Append(',');
                builder.Append(F(row.FillerGain, 3)).Append(',');
                builder.Append(F(row.JawsOwnPotency, 3)).Append(',');
                builder.Append(F(row.ThirdTerm, 3)).Append(',');
                builder.Append(F(row.TotalA, 3)).Append(',');
                builder.Append(F(row.TotalB, 3)).Append(',');
                builder.Append(F(row.TotalANet, 3)).Append(',');
                builder.Append(F(row.TotalBNet, 3)).Append(',');
                builder.Append(F(row.TotalCode, 3)).Append(',');
                builder.Append(F(row.CodeMarginal, 3)).Append(',');
                builder.Append(F(row.JawsCandidateGain, 3)).Append(',');
                builder.Append(row.Pick).Append(',');
                builder.AppendLine(row.Refreshed ? "1" : "0");
            }
        }

        return builder.ToString();
    }

    private static void AppendDot(StringBuilder builder, DotRefreshDotLine dot)
    {
        builder.Append(dot.Present ? '1' : '0').Append(',');
        builder.Append(dot.Known ? '1' : '0').Append(',');
        builder.Append(dot.ExpiresAtMs.ToString(CultureInfo.InvariantCulture)).Append(',');
        builder.Append(dot.LockedAtMs.ToString(CultureInfo.InvariantCulture)).Append(',');
        builder.Append(F(dot.RemainingSeconds, 3)).Append(',');
        builder.Append(dot.RemainingTicks.ToString(CultureInfo.InvariantCulture)).Append(',');
        builder.Append(dot.ExtensionTicks.ToString(CultureInfo.InvariantCulture)).Append(',');
        builder.Append(M(dot.OldMultiplier)).Append(',');
        builder.Append(M(dot.ExpiryMultiplier)).Append(',');
        builder.Append(M(dot.FortyFiveMultiplier)).Append(',');
        builder.Append(F(dot.FirstTerm, 3)).Append(',');
        builder.Append(F(dot.SecondTermA, 3)).Append(',');
        builder.Append(F(dot.SecondTermB, 3)).Append(',');
        builder.Append(F(dot.FirstTermCode, 3)).Append(',');
        builder.Append(F(dot.SecondTermACode, 3)).Append(',');
        builder.Append(F(dot.CodeRefreshGain, 3)).Append(',');
    }

    private static string BuildMarkdown(DotRefreshReport report, int maxRows)
    {
        var builder = new StringBuilder(96 * 1024);
        builder.AppendLine("# dot refresh ledger").AppendLine();
        builder.AppendLine("Read-only diagnostic: it surfaces the ledger behind `RefreshSlotGain`, it does not change any decision.")
            .AppendLine();
        foreach (var line in Legend)
            builder.Append("- `").Append(line.Trim()).AppendLine("`");
        builder.AppendLine();

        foreach (var scenario in report.Scenarios)
        {
            var stats = scenario.Stats;
            builder.Append("## ").Append(scenario.Name)
                .Append("  (duration ").Append(scenario.DurationMs.ToString(CultureInfo.InvariantCulture))
                .Append(" ms, party window ").Append(scenario.PartyWindowStartMs.ToString(CultureInfo.InvariantCulture))
                .Append(" ms, ").Append(scenario.HasSchedule ? "axis" : "no axis").AppendLine(")").AppendLine();

            builder.AppendLine("| metric | value |").AppendLine("| --- | --- |");
            AppendMetric(builder, "rows", stats.Rows);
            AppendMetric(builder, "policy rows", stats.PolicyRows);
            AppendMetric(builder, "forced rows (BardSafetyPolicy)", stats.ForcedRows);
            AppendMetric(builder, "scheduled rows (window tail)", stats.ScheduledRows);
            AppendMetric(builder, "rows with iron-jaws in domain", stats.JawsRows);
            AppendMetric(builder, "rows without iron-jaws in domain", stats.JawsAbsentRows);
            AppendMetric(builder, "rows inside party window", stats.InWindowRows);
            AppendMetric(builder, "in-window with iron-jaws in domain", stats.InWindowJawsRows);
            AppendMetric(builder, "in-window without iron-jaws", stats.InWindowJawsAbsentRows);
            AppendMetric(builder, "in-window, bookA positive", stats.InWindowPositiveA);
            AppendMetric(builder, "in-window, bookB positive", stats.InWindowPositiveB);
            AppendMetric(builder, "in-window, actually refreshed", stats.InWindowRefreshed);
            AppendMetric(builder, "bookA positive (whole run)", stats.PositiveA);
            AppendMetric(builder, "bookB positive (whole run)", stats.PositiveB);
            AppendMetric(builder, "bookA net (jaws own damage added) positive", stats.PositiveANet);
            AppendMetric(builder, "bookB net positive", stats.PositiveBNet);
            AppendMetric(builder, "in-window, bookA net positive", stats.InWindowPositiveANet);
            AppendMetric(builder, "code-form positive (whole run)", stats.PositiveCode);
            AppendMetric(builder, "actually refreshed", stats.Refreshed);
            AppendMetric(builder, "agreement A (policy rows with jaws)", $"{stats.AgreeA}/{stats.PolicyJawsRows}");
            AppendMetric(builder, "agreement B (policy rows with jaws)", $"{stats.AgreeB}/{stats.PolicyJawsRows}");
            AppendMetric(builder, "agreement A net (policy rows with jaws)", $"{stats.AgreeANet}/{stats.PolicyJawsRows}");
            AppendMetric(builder, "agreement code (policy rows with jaws)", $"{stats.AgreeCode}/{stats.PolicyJawsRows}");
            AppendMetric(builder, "bookA says refresh, did not", stats.MissedRefreshA);
            AppendMetric(builder, "bookA says skip, refreshed", stats.SurplusRefreshA);
            AppendMetric(builder, "unknown snapshot rows", stats.UnknownRows);
            AppendMetric(builder, "sum term 1", F(stats.SumFirst));
            AppendMetric(builder, "sum term 2a", F(stats.SumSecondA));
            AppendMetric(builder, "sum term 2b", F(stats.SumSecondB));
            AppendMetric(builder, "sum term 3", F(stats.SumThird));
            AppendMetric(builder, "sum bookA", F(stats.SumTotalA));
            AppendMetric(builder, "sum bookB", F(stats.SumTotalB));
            AppendMetric(builder, "sum booking A net", F(stats.SumTotalANet));
            AppendMetric(builder, "sum booking B net", F(stats.SumTotalBNet));
            AppendMetric(builder, "sum code", F(stats.SumTotalCode));
            AppendMetric(builder, "mean |2a-2b|", F(stats.MeanAbsSecondDelta));
            AppendMetric(builder, "max |2a-2b|", F(stats.MaxAbsSecondDelta));
            AppendMetric(builder, "sign flips (code vs owner)", stats.SignFlipCodeVsOwner);
            builder.AppendLine();

            builder.AppendLine(
                "| t(ms) | gate | jaws | N_c | N_s | m_old_c | m_old_s | m_new | m_exp_c | m_45 | mods | 1_c | 1_s | 2a_c | 2a_s | 2b_c | 2b_s | 3 | tA | tB | tA_net | tB_net | code | pick | refreshed |")
                .AppendLine(
                    "| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- | :---: |");

            var printed = 0;
            foreach (var row in scenario.Rows)
            {
                if (printed >= maxRows)
                {
                    builder.Append("| ... | ").Append(scenario.Rows.Length - printed)
                        .AppendLine(" more rows (see report.csv) | | | | | | | | | | | | | | | | | | | | | |");
                    break;
                }

                var caustic = row.Caustic;
                var storm = row.Storm;
                builder.Append("| ").Append(row.NowMs.ToString(CultureInfo.InvariantCulture))
                    .Append(" | ").Append(row.Gate)
                    .Append(" | ").Append(F(caustic.RemainingSeconds, 1))
                    .Append(" | ").Append(F(storm.RemainingSeconds, 1))
                    .Append(" | ").Append(M(caustic.OldMultiplier))
                    .Append(" | ").Append(M(storm.OldMultiplier))
                    .Append(" | ").Append(M(row.MultiplierNow))
                    .Append(" | ").Append(M(caustic.ExpiryMultiplier))
                    .Append(" | ").Append(M(row.MultiplierFortyFive))
                    .Append(" | ").Append(row.Modifiers)
                    .Append(" | ").Append(F(caustic.FirstTerm, 1))
                    .Append(" | ").Append(F(storm.FirstTerm, 1))
                    .Append(" | ").Append(F(caustic.SecondTermA, 1))
                    .Append(" | ").Append(F(storm.SecondTermA, 1))
                    .Append(" | ").Append(F(caustic.SecondTermB, 1))
                    .Append(" | ").Append(F(storm.SecondTermB, 1))
                    .Append(" | ").Append(F(row.ThirdTerm, 1))
                    .Append(" | ").Append(F(row.TotalA, 1))
                    .Append(" | ").Append(F(row.TotalB, 1))
                    .Append(" | ").Append(F(row.TotalANet, 1))
                    .Append(" | ").Append(F(row.TotalBNet, 1))
                    .Append(" | ").Append(F(row.TotalCode, 1))
                    .Append(" | ").Append(row.Pick)
                    .Append(" | ").Append(row.Refreshed ? "yes" : "-")
                    .AppendLine(" |");
                printed++;
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static void AppendMetric(StringBuilder builder, string name, object value) =>
        builder.Append("| ").Append(name).Append(" | ").Append(Convert.ToString(value, CultureInfo.InvariantCulture))
            .AppendLine(" |");

    private static string M(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);

    private static string S(double value, int width, int decimals) =>
        F(value, decimals).PadLeft(width);

    private static string F(double value, int decimals = 1) =>
        double.IsNaN(value) ? "nan" : value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string C(long value, int width) =>
        value.ToString(CultureInfo.InvariantCulture).PadLeft(width);
}
