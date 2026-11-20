using System.Globalization;
using System.Text;
using System.Text.Json;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `fflogs-v2-schedule`：从一份 v2 缓存数据集生成 boss 轴草稿（schema 2）。
/// 它只做单份 parse 的保守草稿：cast gap 找停手、damage 事件剔除“其实还在打”的 gap，
/// 目标表留空并在 `unresolved` 里写明 v2 actor 表没有 DataId。top-20 共识由调用方交叉多份草稿。
/// </summary>
public static class FflogsV2ScheduleDraft
{
    /// <summary>草稿默认落点（artifacts，不进版本控制）。</summary>
    public const string DefaultOutDir = "artifacts/fflogs/schedules";

    /// <summary>草稿参数。</summary>
    /// <param name="Id">轴 id（kebab-case）。</param>
    /// <param name="OutPath">落盘路径。</param>
    /// <param name="Title">人读标题；null = 自动拼。</param>
    /// <param name="Encounter">FFLogs encounterID（可空）。</param>
    /// <param name="Zone">FFLogs zoneID（可空）。</param>
    /// <param name="Patch">游戏版本（可空）。</param>
    /// <param name="LengthMs">战斗总长；0 = 用数据集的 duration。</param>
    /// <param name="GapThresholdMs">判定停手的最小 cast 间隔。</param>
    public sealed record Options(
        string Id,
        string OutPath,
        string? Title = null,
        int? Encounter = null,
        int? Zone = null,
        string? Patch = null,
        long LengthMs = 0,
        long GapThresholdMs = 4_000);

    /// <summary>从一份已缓存数据集生成草稿；落盘前先过 `FightScheduleFile.Parse`。</summary>
    public static FightScheduleFile Generate(FflogsCachedDataset dataset, Options options)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutPath);
        if (options.GapThresholdMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.GapThresholdMs), options.GapThresholdMs, "Gap threshold must be positive.");

        var import = FflogsV2Importer.Import(dataset);
        var sequence = import.Sequence;
        var lengthMs = options.LengthMs > 0 ? options.LengthMs : dataset.Meta.DurationMs;
        if (lengthMs <= 0)
            throw new InvalidDataException($"Dataset {dataset.Meta.ReportCode} f{dataset.Meta.FightId} has no positive duration.");

        var gaps = FindGaps(sequence.Actions, lengthMs, options.GapThresholdMs);
        var damageTimes = DamageTimes(dataset, sequence.BossActorId);
        gaps = gaps.Where(gap => !damageTimes.Any(time => time >= gap.StartMs && time < gap.EndMs)).ToList();
        if (gaps.Count == 0)
            throw new InvalidDataException(
                $"Dataset {dataset.Meta.ReportCode} f{dataset.Meta.FightId} has no cast gap >= {options.GapThresholdMs}ms that is not contradicted by bard damage.");

        var deaths = sequence.Deaths;
        var segments = new List<(long StartMs, long EndMs, string Window)>();
        foreach (var gap in gaps)
        {
            var startMs = Math.Max(0, gap.StartMs);
            var endMs = Math.Min(lengthMs, gap.EndMs);
            if (endMs - startMs < 1_500)
                continue;
            var window = deaths.Any(death => death.T >= startMs && death.T < endMs) ? "player-dead" : "untargetable";
            segments.Add((startMs, endMs, window));
        }

        if (segments.Count == 0)
            throw new InvalidDataException(
                $"Dataset {dataset.Meta.ReportCode} f{dataset.Meta.FightId} produced no usable segment (all gaps were too short after clamping).");

        var title = options.Title
                    ?? FormattableString.Invariant($"{options.Id} (v2 draft report {dataset.Meta.ReportCode} f{dataset.Meta.FightId})");
        var explicitLength = options.LengthMs > 0;

        var evidence = new List<MechanicsEvidence>
        {
            new("fflogs",
                FormattableString.Invariant($"v2 cache {dataset.Meta.ReportCode} f{dataset.Meta.FightId}"),
                FormattableString.Invariant(
                    $"{segments.Count} cast gap(s) >= {options.GapThresholdMs}ms; segments = {Describe(segments)}")),
            new("code",
                "tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2ScheduleDraft.cs",
                "single-dataset v2 draft: bard cast gaps define downtime, bard damage events inside a gap remove it; top-20 consensus and target DataIds are not applied."),
        };

        var unresolved = new List<MechanicsUnresolved>
        {
            new("window-type",
                "Is the phase untargetable, action-locked or invulnerable?",
                "conservative untargetable (player-dead only when a death event falls inside the gap); v2 damage events are checked for contradiction but do not distinguish untargetable from invulnerable",
                "enemy casts plus v2 damage amount/absorbed around the boundary"),
            new("top20-consensus",
                "Does this gap hold across the top-20 parses?",
                "not applied: this draft uses one cached dataset",
                "run multiple report/fight datasets and intersect their gaps"),
            new("target-data",
                "Which live actors do the timeline targets bind to?",
                "targets left empty: the v2 actor table has no game DataId; binding is a P0b concern",
                "join FFLogs actor ids to a world probe or a DataId-bearing source"),
        };

        if (!explicitLength)
        {
            unresolved.Add(new MechanicsUnresolved(
                "length-fallback",
                "How long is the fight?",
                FormattableString.Invariant($"lengthMs={lengthMs} taken from the cached dataset duration, not an explicit calibration"),
                "pass --length-ms from the fight combatTime"));
        }

        var json = BuildJson(options, title, lengthMs, segments, evidence, unresolved);
        var fullPath = Path.GetFullPath(options.OutPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return FightScheduleFile.Parse(json, fullPath);
    }

    private static List<(long StartMs, long EndMs)> FindGaps(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions, long lengthMs, long thresholdMs)
    {
        var times = actions.Select(static action => action.T)
            .Where(time => time >= 0 && time <= lengthMs)
            .Distinct()
            .Order()
            .ToArray();
        var gaps = new List<(long StartMs, long EndMs)>();
        for (var index = 1; index < times.Length; index++)
        {
            if (times[index] - times[index - 1] >= thresholdMs)
                gaps.Add((times[index - 1], times[index]));
        }

        if (lengthMs - (times.Length == 0 ? 0 : times[^1]) >= thresholdMs)
            gaps.Add((times.Length == 0 ? 0 : times[^1], lengthMs));
        return gaps;
    }

    private static List<long> DamageTimes(FflogsCachedDataset dataset, int bossActorId)
    {
        var start = dataset.Meta.StartTime;
        var bard = dataset.Meta.BardActorId;
        var times = new List<long>();
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Damage, StringComparison.Ordinal)
                && !string.Equals(item.Type, FflogsEventType.CalculatedDamage, StringComparison.Ordinal))
                continue;
            if (item.SourceId != bard || (bossActorId != 0 && item.TargetId != bossActorId))
                continue;
            times.Add(item.RelativeMs(start));
        }

        return times;
    }

    private static string Describe(IReadOnlyList<(long StartMs, long EndMs, string Window)> segments)
    {
        var parts = new string[segments.Count];
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            parts[index] = FormattableString.Invariant($"[{segment.StartMs},{segment.EndMs}) {segment.Window}");
        }

        return string.Join(", ", parts);
    }

    private static string BuildJson(
        Options options,
        string title,
        long lengthMs,
        IReadOnlyList<(long StartMs, long EndMs, string Window)> segments,
        IReadOnlyList<MechanicsEvidence> evidence,
        IReadOnlyList<MechanicsUnresolved> unresolved)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("id", options.Id);
            writer.WriteNumber("schemaVersion", FightScheduleFile.CurrentSchemaVersion);
            writer.WriteString("title", title);
            if (options.Encounter is { } encounter)
                writer.WriteNumber("encounter", encounter);
            if (options.Zone is { } zone)
                writer.WriteNumber("zone", zone);
            if (options.Patch is { } patch)
                writer.WriteString("patch", patch);

            writer.WriteStartObject("schedule");
            writer.WriteNumber("lengthMs", lengthMs);
            writer.WriteStartArray("segments");
            foreach (var segment in segments)
            {
                writer.WriteStartObject();
                writer.WriteNumber("startMs", segment.StartMs);
                writer.WriteNumber("endMs", segment.EndMs);
                writer.WriteString("window", segment.Window);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("dotBlacklist");
            writer.WriteEndArray();
            writer.WriteStartArray("targets");
            writer.WriteEndArray();
            // 爆发时段不在副本轴里（schema 3）：草稿只写 Boss 与怪物的事实，
            // 窗口由 `solve response` 解出来落到应对轴。
            writer.WriteEndObject();

            writer.WriteStartArray("evidence");
            foreach (var entry in evidence)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", entry.Kind);
                writer.WriteString("reference", entry.Reference);
                writer.WriteString("claim", entry.Claim);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("unresolved");
            foreach (var entry in unresolved)
            {
                writer.WriteStartObject();
                writer.WriteString("id", entry.Id);
                writer.WriteString("question", entry.Question);
                writer.WriteString("currentDefault", entry.CurrentDefault);
                writer.WriteString("probe", entry.Probe);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.Flush();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
