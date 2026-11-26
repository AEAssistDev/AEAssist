using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze opportunity`：纯算术的结构性机会探索器（研究工具，不建世界、不跑模拟、不读日志）。
/// <para>
/// 对每个 oGCD 算：一周期发数、窗内均匀基线、最好相位的窗内发数、相位是否稳定、Δ/周期与结构威力上界，
/// 再按「这笔钱能不能被三集 20 副本的聚合读数看见」标 <c>needsTargetedReading</c>。
/// 输出一张按 <c>grossPotencyPerCycle</c> 降序的控制台表，以及一份不含时间戳、可逐字节复现的 JSON。
/// </para>
/// <para>
/// 用法：<c>analyze opportunity [--cycle-potency=N] [--out=path]</c>；退出码：参数错/数据错 → 2，跑通 → 0。
/// </para>
/// </summary>
internal static class OpportunityCommand
{
    private const string DefaultReportPath = "artifacts/reports/opportunity/opportunity-report.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>入口（args[0] = "analyze"，args[1] = "opportunity"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        decimal? cyclePotency = null;
        string? outputPath = null;

        try
        {
            for (var index = 2; index < args.Length; index++)
            {
                if (TryTakeValue(args, ref index, "--cycle-potency", out var potencyValue))
                {
                    cyclePotency = ParsePositiveDecimal(potencyValue, "--cycle-potency");
                    continue;
                }

                if (TryTakeValue(args, ref index, "--out", out var outValue))
                {
                    outputPath = outValue;
                    continue;
                }

                throw new ArgumentException($"Unknown argument '{args[index]}'.");
            }
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        OpportunityReport report;
        try
        {
            report = OpportunityAnalyzer.Build(cyclePotency);
        }
        catch (Exception exception) when (exception is
            ArgumentOutOfRangeException or InvalidOperationException or OverflowException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var estimate = OpportunityAnalyzer.DefaultCycleEstimate(report.CycleMs);
        Print(report, estimate, cyclePotency is not null);

        try
        {
            var resolvedPath = RepositoryPath.Resolve(outputPath, DefaultReportPath);
            var directory = Path.GetDirectoryName(resolvedPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(resolvedPath, Serialize(report));
            Console.WriteLine($"out={RepositoryPath.Display(resolvedPath)}");
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        return 0;
    }

    /// <summary>序列化报告：测试直接拿这个方法断言两次构造逐字节相同。</summary>
    internal static string Serialize(OpportunityReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, JsonOptions);
    }

    private static void Print(OpportunityReport report, OpportunityCycleEstimate estimate, bool overridden)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"opportunity cycleMs={report.CycleMs} windowMs={report.WindowMs} "
            + $"cyclePotency={report.CyclePotency} source={(overridden ? "override" : "default")} "
            + $"measurementFloorPermille={report.MeasurementFloorPermille} rows={report.Rows.Count}"));

        // 分母必须连同推导一起打印：读者才知道千分比是拿什么除出来的。
        // 默认值是实测中位数；纯表推导的上界紧跟着打印，用来说明它为什么不在实测量级里。
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"defaultCyclePotency={estimate.Potency} basis={estimate.Basis} "
            + $"samples={string.Join('/', estimate.Samples.Select(static value => value.ToString(CultureInfo.InvariantCulture)))}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"defaultCycleTableUpper={estimate.TableUpperPotency} (level100GcdForms={estimate.GcdForms} "
            + $"gcdFormPotencySum={estimate.GcdPotencySum} gcdFormPotencyAvg={estimate.GcdPotencyAverage} "
            + $"gcdSlots={estimate.GcdSlots} gcdSlotMs={estimate.GcdSlotMs}) "
            + $"ratio={decimal.Round(estimate.TableUpperPotency / estimate.Potency, 2)}x"));

        // 池聚合账：行数 = 池数，merged = 成员多于一个的池数。
        var mergedPools = 0;
        foreach (var row in report.Rows)
        {
            if (row.Members.Count > 1)
                mergedPools++;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"pools={report.Rows.Count} merged={mergedPools} basis={report.PoolBasis}"));

        Console.WriteLine(
            "note charge pools come from the declared facts RecastGroup (9 = bloodletter family: "
            + "bloodletter, rain-of-death, heartbreak-shot); a pool merges into one row only when all members share "
            + "(recastMs, charges) and exactly one member is Aoe.");

        Console.WriteLine(
            "note grossPotencyPerCycle = deltaPerCycle * own potency (highest in the pool); it is a structural upper "
            + "bound, not expected gain. The party-buff multiplier is deliberately excluded, so realized gain is "
            + "lower by (multiplier - 1).");
        Console.WriteLine(
            "note zero-potency rows (buffs, songs, defensive cooldowns) carry no own damage; what they are worth "
            + "is the effect they grant, which this arithmetic does not price.");
        Console.WriteLine(
            "note needsTargetedReading = grossPermille < measurementFloorPermille; an aggregate delta below the "
            + "floor is invisible, so only a targeted reading can accept it.");

        PrintColumns(
            "resource",
            "kind",
            "recastMs".PadLeft(10),
            "charges".PadLeft(9),
            "phaseStable",
            "casts/cycle".PadLeft(13),
            "baseline/window".PadLeft(17),
            "best/window".PadLeft(13),
            "delta/cycle".PadLeft(13),
            "gross/cycle".PadLeft(14),
            "permille".PadLeft(10),
            "needs-targeted-reading",
            "why");

        foreach (var row in report.Rows)
        {
            PrintColumns(
                row.Resource,
                row.Kind,
                row.RecastMs.ToString(CultureInfo.InvariantCulture),
                row.Charges.ToString(CultureInfo.InvariantCulture),
                row.PhaseStable ? "true" : "false",
                row.CastsPerCycle.ToString("F2", CultureInfo.InvariantCulture),
                row.BaselineInWindow.ToString("F4", CultureInfo.InvariantCulture),
                row.BestInWindow.ToString(CultureInfo.InvariantCulture),
                row.DeltaPerCycle.ToString("F4", CultureInfo.InvariantCulture),
                row.GrossPotencyPerCycle.ToString("F2", CultureInfo.InvariantCulture),
                row.GrossPermille.ToString("F4", CultureInfo.InvariantCulture),
                row.NeedsTargetedReading ? "true" : "false",
                row.Why);
        }

        // 注记单独成行：表里放不下整句，且「数字不变、只解释读法」这件事要看得见。
        foreach (var row in report.Rows)
        {
            if (row.Note is not null)
                Console.WriteLine($"note {row.Resource}: {row.Note}");
        }

        var discrepancies = OpportunityAnalyzer.CrossCheckFacts();
        if (discrepancies.Count == 0)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"factCrossCheck=ok ({OpportunityAnalyzer.OgcdActionCount} ogcd defs match BardActionTable recast/charges/potency)"));
        }
        else
        {
            Console.WriteLine("factCrossCheck=mismatch");
            foreach (var note in discrepancies)
                Console.WriteLine($"  {note}");
        }

        var factTableOnly = OpportunityAnalyzer.FactTableOnlyOgcdKeys();
        if (factTableOnly.Count > 0)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"factTableOnlyOgcds={string.Join(',', factTableOnly)} (not in BardActions.Defs; not reported)"));
        }

        Console.WriteLine(
            "note the default denominator is the measured 120s cycle potency (median of the three eval scenario "
            + "policyPer120s readings), not a table derivation: summing every level-100 gcd form and multiplying by "
            + "every gcd slot gives 6.3x too much, while the per-form average is 1.75x too little. "
            + "Pass --cycle-potency=<n> to override with your own measured cycle potency.");
    }

    private static void PrintColumns(
        string resource,
        string kind,
        string recastMs,
        string charges,
        string phaseStable,
        string castsPerCycle,
        string baselineInWindow,
        string bestInWindow,
        string deltaPerCycle,
        string grossPotencyPerCycle,
        string permille,
        string needsTargetedReading,
        string why)
    {
        // 资源列按最长的池名留宽（heartbreak-shot|rain-of-death = 28 字符），否则汇总行会把后面的列推歪。
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{resource,-30} {kind,-4} {recastMs,10} {charges,9} {phaseStable,-11} {castsPerCycle,13} "
            + $"{baselineInWindow,17} {bestInWindow,13} {deltaPerCycle,13} {grossPotencyPerCycle,14} "
            + $"{permille,10} {needsTargetedReading,-24} {why}"));
    }

    private static bool TryTakeValue(string[] args, ref int index, string name, out string value)
    {
        var arg = args[index];
        if (arg.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = arg[(name.Length + 1)..];
            return true;
        }

        if (string.Equals(arg, name, StringComparison.Ordinal))
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"'{name}' needs a value.");
            index++;
            value = args[index];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static decimal ParsePositiveDecimal(string value, string name)
    {
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            throw new ArgumentException($"'{name}' needs a positive number, got '{value}'.");
        return parsed;
    }
}
