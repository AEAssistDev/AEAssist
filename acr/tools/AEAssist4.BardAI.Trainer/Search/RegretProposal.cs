using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一条 regret 证据：某个动作在多少个决策点上「事后看更赚」，按动作归到可能的旋钮。
/// `MaxDeltaPercent` 是百分点（写成 `0.28` 就是 0.28%），不是比例。
/// </summary>
internal sealed record RegretHint(
    SearchKnob Knob,
    int PositivePoints,
    int Tests,
    double MaxDeltaPercent,
    IReadOnlyList<string> Actions)
{
    /// <summary>命中率：事后更赚的决策点占该旋钮相关决策点的比例。</summary>
    public double HitRate => Tests <= 0 ? 0d : (double)PositivePoints / Tests;

    /// <summary>一行读数，形如 `song-cut-lead-first 6/12 max=+0.51% [stormbite]`。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"{SearchKnobs.Name(Knob)} {PositivePoints}/{Tests} max={MaxDeltaPercent:+0.###;-0.###;0}% [{string.Join(',', Actions)}]");
}

/// <summary>
/// 提案器：把 `analyze deviation` 的逐点后悔值聚成「先试哪个旋钮」的顺序。
///
/// 它只排顺序：不否决任何旋钮、不给候选值、不参与接受判决。逐点后悔值的上界不可加，
/// 且「某个动作这一格更赚」并不等于「某个门槛该动多少」。所以它的输出只能当排队依据，
/// 真结论仍由拟合集显著 + 确认集不劣 + 第三轴核对三关给。
/// </summary>
internal sealed class RegretProposal
{
    /// <summary>认的报告 schema 前缀（`analyze deviation` 写的是 `m4-deviation…`）。</summary>
    public const string SchemaPrefix = "m4-deviation";

    /// <summary>动作 id → 能改它的旋钮。没在这张表里的动作就是"没有旋钮能改"，进 `Unexplained`。</summary>
    private static readonly Dictionary<int, SearchKnob[]> KnobsByActionId = new()
    {
        [3559] = [SearchKnob.SongCutLeadFirst],
        [114] = [SearchKnob.SongCutLeadSecond],
        [116] = [SearchKnob.SongCutLeadThird],
        [101] = [SearchKnob.BurstHeadOffsetRaging, SearchKnob.WeaveSlotRaging],
        [118] = [SearchKnob.BurstHeadOffsetBattleVoice, SearchKnob.WeaveSlotBattleVoice],
        [25785] = [SearchKnob.BurstHeadOffsetRadiantFinale, SearchKnob.WeaveSlotRadiantFinale],
        [107] = [SearchKnob.BurstHeadOffsetBarrage, SearchKnob.WeaveSlotBarrage],
        [16496] = [SearchKnob.ApexRagingRemainingMs, SearchKnob.ApexRagingCooldownMs],
    };

    private RegretProposal(
        string schema,
        IReadOnlyList<RegretHint> hints,
        IReadOnlyList<string> unexplained,
        IReadOnlyList<SearchKnob> priority)
    {
        Schema = schema;
        Hints = hints;
        Unexplained = unexplained;
        Priority = priority;
    }

    /// <summary>报告里声明的 schema。</summary>
    public string Schema { get; }

    /// <summary>按强度降序的证据。</summary>
    public IReadOnlyList<RegretHint> Hints { get; }

    /// <summary>有后悔值但没有旋钮能改的动作，形如 `dot-refresh×13`。</summary>
    public IReadOnlyList<string> Unexplained { get; }

    /// <summary>建议的尝试顺序；没被点到的旋钮不出现，调用方按原顺序接在后面。</summary>
    public IReadOnlyList<SearchKnob> Priority { get; }

    /// <summary>读一份 `analyze deviation` 报告。</summary>
    public static RegretProposal Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resolved = RepositoryPath.Resolve(path);
        if (!File.Exists(resolved))
            throw new InvalidDataException($"regret report not found: {RepositoryPath.Display(resolved)}");

        using var document = JsonDocument.Parse(File.ReadAllText(resolved));
        return Parse(document.RootElement, RepositoryPath.Display(resolved));
    }

    /// <summary>解析报告正文；判据只看 `Delta &gt; 0` 的逐点 Deviations。</summary>
    public static RegretProposal Parse(JsonElement root, string origin)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"regret report {origin} is not a JSON object.");

        var schema = root.TryGetProperty("Schema", out var schemaValue) && schemaValue.ValueKind == JsonValueKind.String
            ? schemaValue.GetString() ?? string.Empty
            : string.Empty;
        if (!schema.StartsWith(SchemaPrefix, StringComparison.Ordinal))
            throw new InvalidDataException($"regret report {origin} has schema '{schema}', expected '{SchemaPrefix}…'.");

        if (!root.TryGetProperty("Points", out var points) || points.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"regret report {origin} has no Points array.");

        var positives = new Dictionary<SearchKnob, int>();
        var tests = new Dictionary<SearchKnob, int>();
        var maxima = new Dictionary<SearchKnob, double>();
        var actions = new Dictionary<SearchKnob, SortedSet<string>>();
        var unexplained = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var point in points.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Object)
                continue;
            if (!point.TryGetProperty("Deviations", out var deviations) || deviations.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var deviation in deviations.EnumerateArray())
            {
                if (deviation.ValueKind != JsonValueKind.Object)
                    continue;

                var actionId = Int(deviation, "ActionId");
                var delta = Int(deviation, "Delta");
                var deltaPercent = Double(deviation, "DeltaPercent");
                var better = delta > 0;

                if (actionId is not { } id || !KnobsByActionId.TryGetValue(id, out var knobs))
                {
                    // 没有旋钮能改这一格：仍记下来，报告里说清"这不是搜索能修的"。
                    if (better)
                    {
                        var name = Str(deviation, "Action") ?? $"#{actionId?.ToString(CultureInfo.InvariantCulture) ?? "?"}";
                        var category = Str(point, "Category") ?? "unknown";
                        var key = string.Create(CultureInfo.InvariantCulture, $"{category}/{name}");
                        unexplained[key] = unexplained.TryGetValue(key, out var count) ? count + 1 : 1;
                    }

                    continue;
                }

                foreach (var knob in knobs)
                {
                    tests[knob] = tests.TryGetValue(knob, out var seen) ? seen + 1 : 1;
                    if (!better)
                        continue;

                    positives[knob] = positives.TryGetValue(knob, out var hit) ? hit + 1 : 1;
                    if (!maxima.TryGetValue(knob, out var best) || deltaPercent > best)
                        maxima[knob] = deltaPercent;
                    if (!actions.TryGetValue(knob, out var set))
                    {
                        set = new SortedSet<string>(StringComparer.Ordinal);
                        actions[knob] = set;
                    }

                    set.Add(Str(deviation, "Action") ?? $"#{id}");
                }
            }
        }

        var hints = positives
            .Select(pair => new RegretHint(
                pair.Key,
                pair.Value,
                tests[pair.Key],
                maxima.TryGetValue(pair.Key, out var max) ? max : 0d,
                actions.TryGetValue(pair.Key, out var set) ? [.. set] : []))
            .OrderByDescending(hint => hint.PositivePoints)
            .ThenByDescending(hint => hint.MaxDeltaPercent)
            .ThenBy(hint => hint.Knob)
            .ToArray();

        var priority = hints.Select(hint => hint.Knob).ToArray();
        var unexplainedRows = unexplained
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}×{pair.Value}"))
            .ToArray();

        return new RegretProposal(schema, hints, unexplainedRows, priority);
    }

    /// <summary>把空间里的旋钮按提案顺序重排；没被点到的保持声明顺序接在后面（稳定排序）。</summary>
    public static IReadOnlyList<SearchKnobRange> Order(
        IReadOnlyList<SearchKnobRange> ranges,
        IReadOnlyList<SearchKnob>? priority)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        if (priority is null || priority.Count == 0)
            return ranges;

        var rank = new Dictionary<SearchKnob, int>();
        for (var index = 0; index < priority.Count; index++)
            rank.TryAdd(priority[index], index);

        return ranges
            .Select((range, index) => (range, index, rank: rank.TryGetValue(range.Knob, out var value) ? value : int.MaxValue))
            .OrderBy(row => row.rank)
            .ThenBy(row => row.index)
            .Select(row => row.range)
            .ToArray();
    }

    /// <summary>一段可读摘要（命令行打出来，也是"这一轮为什么先试这些"的凭据）。</summary>
    public string Describe()
    {
        var builder = new StringBuilder();
        builder.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"schema={Schema} hints={Hints.Count} unexplained={Unexplained.Count}"));
        foreach (var hint in Hints)
            builder.Append("\n  ").Append(hint.Describe());
        if (Unexplained.Count > 0)
            builder.Append("\n  no-knob: ").Append(string.Join(' ', Unexplained));
        return builder.ToString();
    }

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Int(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    private static double Double(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : 0d;
}
