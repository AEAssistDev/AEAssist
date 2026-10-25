using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `ogcd-loss` 的报告面：控制台 markdown、`report.md`、`report.json` 三个出口共用同一份
/// <see cref="OgcdLossRow"/> 列表，所以打印的数与落盘的两个文件逐字一致。
///
/// 确定性：不写时间戳、不写墙钟、不依赖 `Dictionary` 遍历顺序；同一输入两次跑出逐位相同的文件。
/// 数值在 markdown 里按人能读的精度四舍五入，报告本身不做任何门判定。
/// </summary>
internal static class OgcdLossReport
{
    /// <summary>markdown 报告的文件名（`--out` 目录下）。</summary>
    internal const string MarkdownFileName = "report.md";

    /// <summary>JSON 报告的文件名（`--out` 目录下）。</summary>
    internal const string JsonFileName = "report.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>整份 markdown（控制台直接打印它，`report.md` 落盘同一份文本）。</summary>
    internal static string BuildMarkdown(
        IReadOnlyList<OgcdLossRow> rows, string commandLine, string weightsLabel, int targetCount)
    {
        var builder = new StringBuilder(4_096);
        builder.AppendLine("# oGCD second-shot loss (P4 measurement)");
        builder.AppendLine();
        builder.AppendLine($"- command: `{commandLine}`");
        builder.AppendLine($"- weights: `{weightsLabel}`");
        builder.AppendLine($"- arm: Model + Beam 8/8 + WindowPlan.Auto + SongPlan.Auto + opener 3g100 "
                           + "(same assembly as `eval --schedule=<boss>`)");
        builder.AppendLine($"- targets: {targetCount}");
        builder.AppendLine(
            "- counting: a GCD cycle is a rising edge of `BardState.GcdRemainingMs`; `planned` = a cycle "
            + "whose search decision carried `SecondOgcd`; `recovered` = that action was submitted in the "
            + "cycle; `replaced` = another oGCD was submitted first; `lost` = neither happened.");
        builder.AppendLine(
            "- read-only: the diagnostic never feeds back into the decision, score, RNG or search buffers.");
        builder.AppendLine(
            "- commitment counters: removed in S4 — the oGCD commitment channel was a redundant execution path "
            + "(planned/recovered/replaced/lost were bit-identical with it on and off), so set/honored/outbid "
            + "are no longer reported (see docs/ai-acr/negative-results.md section 4).");
        builder.AppendLine();

        builder.AppendLine("## Per boss (headline: damage oGCD only)");
        builder.AppendLine();
        builder.AppendLine(
            "| boss | cycles | damage planned | recovered | replaced | lost | recovered% | lost% | utility planned | utility lost |");
        builder.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var row in rows)
        {
            var damage = row.Report.Damage;
            var utility = row.Report.Utility;
            builder.AppendLine(
                $"| {row.Boss} | {row.Report.Cycles} | {damage.Planned} | {damage.Recovered} | {damage.Replaced} "
                + $"| {damage.Lost} | {Percent(damage.RecoveredRate)} | {Percent(damage.LostRate)} "
                + $"| {utility.Planned} | {utility.Lost} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Per boss (all oGCD, incl. utility)");
        builder.AppendLine();
        builder.AppendLine(
            "| boss | targets | duration | cycles | planned | recovered | replaced | lost | recovered% | replaced% | lost% |");
        builder.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var row in rows)
        {
            var stats = row.Report.Total;
            builder.AppendLine(
                $"| {row.Boss} | {row.TargetCount} | {row.DurationMs}ms | {row.Report.Cycles} | {stats.Planned} "
                + $"| {stats.Recovered} | {stats.Replaced} | {stats.Lost} "
                + $"| {Percent(stats.RecoveredRate)} | {Percent(stats.ReplacedRate)} | {Percent(stats.LostRate)} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Per boss by action bucket");
        builder.AppendLine();
        builder.AppendLine("| boss | bucket | planned | recovered | replaced | lost | lost% |");
        builder.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: |");
        foreach (var row in rows)
        {
            foreach (var bucket in row.Report.Buckets)
            {
                var stats = bucket.Stats;
                builder.AppendLine(
                    $"| {row.Boss} | {bucket.Key} | {stats.Planned} | {stats.Recovered} | {stats.Replaced} "
                    + $"| {stats.Lost} | {Percent(stats.LostRate)} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Physical weave slots after the first oGCD");
        builder.AppendLine();
        builder.AppendLine(
            "| boss | first-submit cycles | with second slot | without second slot | second slot% "
            + "| planned but no slot | rate | damage planned but no slot |");
        builder.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var row in rows)
        {
            var slots = row.Report.Slots;
            builder.AppendLine(
                $"| {row.Boss} | {slots.CyclesWithFirstSubmission} | {slots.WithSecondSlot} "
                + $"| {slots.WithoutSecondSlot} | {Percent(slots.SecondSlotRate)} "
                + $"| {slots.PlannedWithoutSecondSlot} | {Percent(slots.PlannedWithoutSecondSlotRate)} "
                + $"| {slots.DamagePlannedWithoutSecondSlot} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Per boss by planned second action");
        builder.AppendLine();
        builder.AppendLine("| boss | action | planned | recovered | replaced | lost | lost% |");
        builder.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: |");
        foreach (var row in rows)
        {
            if (row.Report.Actions.Count == 0)
            {
                builder.AppendLine($"| {row.Boss} | (none) | 0 | 0 | 0 | 0 | 0.0% |");
                continue;
            }

            foreach (var action in row.Report.Actions)
            {
                var stats = action.Stats;
                builder.AppendLine(
                    $"| {row.Boss} | {action.Key} | {stats.Planned} | {stats.Recovered} | {stats.Replaced} "
                    + $"| {stats.Lost} | {Percent(stats.LostRate)} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Largest loss per boss");
        builder.AppendLine();
        builder.AppendLine("| boss | max lost bucket | lost | max lost action | lost |");
        builder.AppendLine("| --- | --- | ---: | --- | ---: |");
        foreach (var row in rows)
        {
            var bucket = MaxLostBucket(row);
            var action = MaxLostAction(row);
            builder.AppendLine(
                $"| {row.Boss} | {bucket.Key} | {bucket.Stats.Lost} "
                + $"| {(action is { } item ? item.Key : "(none)")} | {action?.Stats.Lost ?? 0} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Context (not a gate)");
        builder.AppendLine();
        builder.AppendLine("| boss | objective | gcd | ogcd | in-flight plan at end |");
        builder.AppendLine("| --- | ---: | ---: | ---: | --- |");
        foreach (var row in rows)
        {
            builder.AppendLine(
                $"| {row.Boss} | {Format(row.ObjectiveValue)} | {row.GcdSubmissions} | {row.OgcdSubmissions} "
                + $"| {row.Report.InFlight} |");
        }

        return builder.ToString();
    }

    /// <summary>写 `report.md` + `report.json`（目录不存在就建；两个文件都覆盖写）。</summary>
    internal static void WriteFiles(
        IReadOnlyList<OgcdLossRow> rows, string directory, string commandLine, string weightsLabel, int targetCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var fullDirectory = Path.GetFullPath(directory);
        Directory.CreateDirectory(fullDirectory);
        File.WriteAllText(
            Path.Combine(fullDirectory, MarkdownFileName),
            BuildMarkdown(rows, commandLine, weightsLabel, targetCount));
        File.WriteAllText(
            Path.Combine(fullDirectory, JsonFileName),
            BuildJson(rows, commandLine, weightsLabel, targetCount));
    }

    /// <summary>整份 JSON：逐 boss 总计 + 桶 + 动作 + 最大丢失项（键序固定，重复运行逐位相同）。</summary>
    internal static string BuildJson(
        IReadOnlyList<OgcdLossRow> rows, string commandLine, string weightsLabel, int targetCount)
    {
        var payload = new Dictionary<string, object?>
        {
            ["command"] = commandLine,
            ["weights"] = weightsLabel,
            ["targets"] = targetCount,
            ["arm"] = "Model + Beam 8/8 + WindowPlan.Auto + SongPlan.Auto + opener 3g100",
            ["commitment"] = "counters removed in S4: the oGCD commitment channel was redundant "
                             + "(see docs/ai-acr/negative-results.md section 4)",
            ["counting"] = new Dictionary<string, object?>
            {
                ["cycleBoundary"] = "rising edge of BardState.GcdRemainingMs",
                ["planned"] = "search decision carried SecondOgcd in that GCD cycle",
                ["recovered"] = "the planned second oGCD was submitted in that cycle",
                ["replaced"] = "another oGCD was submitted before the planned second",
                ["lost"] = "neither the planned second nor another oGCD was submitted in that cycle",
                ["readOnly"] = true,
            },
            ["totals"] = DescribeStats(Sum(rows)),
            ["headlineDamage"] = DescribeStats(SumDamage(rows)),
            ["utility"] = DescribeStats(SumUtility(rows)),
            ["slots"] = new Dictionary<string, object?>
            {
                ["cyclesWithFirstSubmission"] = rows.Sum(row => row.Report.Slots.CyclesWithFirstSubmission),
                ["withSecondSlot"] = rows.Sum(row => row.Report.Slots.WithSecondSlot),
                ["withoutSecondSlot"] = rows.Sum(row => row.Report.Slots.WithoutSecondSlot),
                ["plannedWithoutSecondSlot"] = rows.Sum(row => row.Report.Slots.PlannedWithoutSecondSlot),
                ["damagePlannedWithoutSecondSlot"] = rows.Sum(row => row.Report.Slots.DamagePlannedWithoutSecondSlot),
            },
            ["bosses"] = rows.Select(DescribeRow).ToArray(),
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static Dictionary<string, object?> DescribeRow(OgcdLossRow row)
    {
        var maxBucket = MaxLostBucket(row);
        var maxAction = MaxLostAction(row);
        return new Dictionary<string, object?>
        {
            ["boss"] = row.Boss,
            ["targets"] = row.TargetCount,
            ["durationMs"] = row.DurationMs,
            ["cycles"] = row.Report.Cycles,
            ["inFlight"] = row.Report.InFlight,
            ["total"] = DescribeStats(row.Report.Total),
            ["headlineDamage"] = DescribeStats(row.Report.Damage),
            ["utility"] = DescribeStats(row.Report.Utility),
            ["slots"] = new Dictionary<string, object?>
            {
                ["cyclesWithFirstSubmission"] = row.Report.Slots.CyclesWithFirstSubmission,
                ["withSecondSlot"] = row.Report.Slots.WithSecondSlot,
                ["withoutSecondSlot"] = row.Report.Slots.WithoutSecondSlot,
                ["secondSlotRate"] = row.Report.Slots.SecondSlotRate,
                ["plannedWithoutSecondSlot"] = row.Report.Slots.PlannedWithoutSecondSlot,
                ["plannedWithoutSecondSlotRate"] = row.Report.Slots.PlannedWithoutSecondSlotRate,
                ["damagePlannedWithoutSecondSlot"] = row.Report.Slots.DamagePlannedWithoutSecondSlot,
            },
            ["maxLostBucket"] = maxBucket.Key,
            ["maxLostBucketLost"] = maxBucket.Stats.Lost,
            ["maxLostAction"] = maxAction?.Key,
            ["maxLostActionLost"] = maxAction?.Stats.Lost ?? 0,
            ["buckets"] = row.Report.Buckets
                .Select(bucket => new Dictionary<string, object?>
                {
                    ["bucket"] = bucket.Key,
                    ["stats"] = DescribeStats(bucket.Stats),
                })
                .ToArray(),
            ["actions"] = row.Report.Actions
                .Select(action => new Dictionary<string, object?>
                {
                    ["action"] = action.Key,
                    ["stats"] = DescribeStats(action.Stats),
                })
                .ToArray(),
            ["context"] = new Dictionary<string, object?>
            {
                ["objective"] = row.ObjectiveValue,
                ["gcdSubmissions"] = row.GcdSubmissions,
                ["ogcdSubmissions"] = row.OgcdSubmissions,
            },
        };
    }

    private static Dictionary<string, object?> DescribeStats(BardOgcdCommitStats stats) => new()
    {
        ["planned"] = stats.Planned,
        ["recovered"] = stats.Recovered,
        ["replaced"] = stats.Replaced,
        ["lost"] = stats.Lost,
        ["recoveredRate"] = stats.RecoveredRate,
        ["replacedRate"] = stats.ReplacedRate,
        ["lostRate"] = stats.LostRate,
    };

    // 全表汇总：报告头部要一个"这些 boss 加起来"的数（不是门，只防止有人只读单行）。
    private static BardOgcdCommitStats Sum(IReadOnlyList<OgcdLossRow> rows)
    {
        var planned = 0;
        var recovered = 0;
        var replaced = 0;
        var lost = 0;
        foreach (var row in rows)
        {
            planned += row.Report.Total.Planned;
            recovered += row.Report.Total.Recovered;
            replaced += row.Report.Total.Replaced;
            lost += row.Report.Total.Lost;
        }

        return new BardOgcdCommitStats(planned, recovered, replaced, lost);
    }

    // headline（伤害 oGCD）与 utility 的合计。
    private static BardOgcdCommitStats SumDamage(IReadOnlyList<OgcdLossRow> rows) =>
        SumStats(rows.Select(row => row.Report.Damage));

    private static BardOgcdCommitStats SumUtility(IReadOnlyList<OgcdLossRow> rows) =>
        SumStats(rows.Select(row => row.Report.Utility));

    private static BardOgcdCommitStats SumStats(IEnumerable<BardOgcdCommitStats> stats)
    {
        var planned = 0;
        var recovered = 0;
        var replaced = 0;
        var lost = 0;
        foreach (var item in stats)
        {
            planned += item.Planned;
            recovered += item.Recovered;
            replaced += item.Replaced;
            lost += item.Lost;
        }

        return new BardOgcdCommitStats(planned, recovered, replaced, lost);
    }

    // 最大丢失桶：按 Lost 降序，平手保留声明顺序里的第一个（桶的顺序是稳定的）。
    private static BardOgcdCommitBucketReport MaxLostBucket(OgcdLossRow row)
    {
        var best = row.Report.Buckets[0];
        foreach (var bucket in row.Report.Buckets)
        {
            if (bucket.Stats.Lost > best.Stats.Lost)
                best = bucket;
        }

        return best;
    }

    // 最大丢失动作：按 Lost 降序，平手保留动作枚举顺序里的第一个。
    private static BardOgcdCommitActionReport? MaxLostAction(OgcdLossRow row)
    {
        BardOgcdCommitActionReport? best = null;
        foreach (var action in row.Report.Actions)
        {
            if (best is null || action.Stats.Lost > best.Value.Stats.Lost)
                best = action;
        }

        return best;
    }

    private static string Percent(double value) => value.ToString("0.0%", CultureInfo.InvariantCulture);

    private static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
