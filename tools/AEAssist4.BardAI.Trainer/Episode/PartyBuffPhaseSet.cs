using System.Globalization;
using System.Text.Json;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **训练侧**的 C3 相位源（`train --party-buffs=&lt;path&gt;`）：装载一份 `brd-party-buffs-v1` 报告，
/// 把「队友 buff 第一次挂到诗人」的逐 parse 分布折成一个**固定分位**，供本场改写世界的队友支援窗起点
/// （`SimulatedPartySpec.SupportStartMs`）。
///
/// 口径（与 `docs/contracts/brd-party-buffs-v1.md` 的「训练读分布，评测读固定分位」一致）：
/// * 只读 `teammateBuffs[]`（`ownBuffs[]` / `unknownSources[]` 不参与——世界的支援窗描述的是**队友给玩家**）；
/// * 只采信 `firstStarts.n >= minSamples`（报告里的 10）的 status，`n &lt; 10` 不是分布证据；
/// * 每份 parse 一个样本 = 该 parse 里**最早**一次合格队友 buff 的 `firstApplyMs`；缺这个 status 的
///   parse 不补 0，只让它由别的 status 贡献样本；
/// * nearest-rank（整数算术：`rank = ceil(percent × n / 100)`），不插值——分位永远落在真实观测毫秒上；
/// * 结果钳在 `[0, CycleMs − SupportDurationMs]`（支援窗不能跨过 120 秒周期边界）。
///
/// **不读墙钟、不用随机数、不读文化相关格式**：同一份文件 + 同一分位，任何机器、任何一次运行都得到
/// 同一组毫秒；训练路径之外的命令在 CLI 层就被拒绝（`Program.Main`，退出码 2），
/// 所以 `trajectory-v1` 的评测确定性口径不受影响。
/// </summary>
public sealed class PartyBuffPhaseSet
{
    /// <summary>这份输入必须是这个 schema id；summary 报告（`brd-party-buffs-summary-v1`）不收。</summary>
    public const string Schema = "brd-party-buffs-v1";

    /// <summary>报告缺 `minSamples` 时退回的样本下限（与 `data buffs` 的常量同值）。</summary>
    public const int DefaultMinSamples = 10;

    // 世界的支援窗是 120 秒周期里的一段；起点必须落在 [0, CycleMs - SupportDurationMs]。
    private static readonly long LatestSupportStartMs =
        Math.Max(0, SimulatedPartySpec.Default.CycleMs - SimulatedPartySpec.Default.SupportDurationMs);

    private readonly SortedDictionary<string, PartyBuffPhase> _fights;

    private PartyBuffPhaseSet(
        string path,
        PartyBuffQuantile quantile,
        int minSamples,
        int parseCount,
        SortedDictionary<string, PartyBuffPhase> fights)
    {
        Path = path;
        Quantile = quantile;
        MinSamples = minSamples;
        ParseCount = parseCount;
        _fights = fights;
    }

    /// <summary>装载时的源路径（日志回显用；不参与任何判定）。</summary>
    public string Path { get; }

    /// <summary>这份相位源取的分位。</summary>
    public PartyBuffQuantile Quantile { get; }

    /// <summary>报告声明的样本下限（`n >= minSamples` 才采信）；缺字段时是 <see cref="DefaultMinSamples"/>。</summary>
    public int MinSamples { get; }

    /// <summary>报告里的 parse 份数（`parses.n`）。</summary>
    public int ParseCount { get; }

    /// <summary>这份报告覆盖的副本 id（升序 ordinal；同一次运行内顺序固定）。</summary>
    public IReadOnlyDictionary<string, PartyBuffPhase> Fights => _fights;

    /// <summary>没有命中副本、也没有样本时写进世界的起点：`SimulatedPartySpec.Default.SupportStartMs`（5 000ms）。</summary>
    public static long DefaultSupportStartMs => SimulatedPartySpec.Default.SupportStartMs;

    /// <summary>
    /// 装载并折算一份报告。任何形状问题都是 `InvalidDataException`（CLI 侧转成退出码 2）：
    /// JSON 坏了、schema 不对、`parses.ids` 为空、`firstStarts.n` 缺失、`firstApplyMs` 为负——
    /// 一律不猜、不静默退回默认。
    /// </summary>
    /// <param name="path">一份 `brd-party-buffs-v1` 的 `<fight>.json`（不是 summary）。</param>
    /// <param name="quantile">要取的固定分位。</param>
    public static PartyBuffPhaseSet Load(string path, PartyBuffQuantile quantile)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("--party-buffs needs a report path.", nameof(path));

        var fullPath = System.IO.Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new InvalidDataException($"party-buffs report not found: {path}");

        JsonDocument document;
        try
        {
            using var stream = File.OpenRead(fullPath);
            document = JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"party-buffs report '{path}' is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"party-buffs report '{path}' must be a JSON object.");

            var schema = RequiredString(root, "schema", path);
            if (!string.Equals(schema, Schema, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"party-buffs report '{path}' has schema '{schema}', expected '{Schema}'"
                    + " (pass the per-fight <fight>.json, not summary.json).");
            }

            var fight = RequiredString(root, "fight", path);
            if (fight.Length == 0)
                throw new InvalidDataException($"party-buffs report '{path}' has an empty 'fight'.");

            var minSamples = ReadMinSamples(root);
            var parseIds = ReadParseIds(root, path);
            var parseCount = ReadParseCount(root, parseIds.Count, path);

            var samplesByParse = CollectFirstStarts(root, parseIds, minSamples, fight, path, out var statuses);
            var samples = new long[samplesByParse.Count];
            samplesByParse.Values.CopyTo(samples, 0);
            Array.Sort(samples);

            var startMs = samples.Length == 0
                ? DefaultSupportStartMs
                : NearestRank(samples, quantile);
            var phase = new PartyBuffPhase(
                fight, quantile, Math.Clamp(startMs, 0, LatestSupportStartMs), samples.Length, statuses);
            return new PartyBuffPhaseSet(path, quantile, minSamples, parseCount,
                new SortedDictionary<string, PartyBuffPhase>(StringComparer.Ordinal) { [fight] = phase });
        }
    }

    /// <summary>
    /// 解析一个场景名：先按**全名**命中副本（`lindwurm` / `m1s` / `m2s`），再按**击杀截短变体**命中
    /// （`&lt;fight&gt;-&lt;整数&gt;`，例如 `lindwurm-93`）；都不命中时返回写明的默认值。
    /// 遍历的是有序字典，命中顺序与文件里的副本顺序无关。
    /// </summary>
    public PartyBuffResolution Resolve(string scenarioName)
    {
        ArgumentException.ThrowIfNullOrEmpty(scenarioName);
        if (_fights.TryGetValue(scenarioName, out var exact))
            return Matched(exact, scenarioName);

        foreach (var pair in _fights)
        {
            if (IsKillScaleVariant(scenarioName, pair.Key))
                return Matched(pair.Value, scenarioName);
        }

        return new PartyBuffResolution(
            scenarioName, null, Quantile, DefaultSupportStartMs, 0, 0, "no-matching-fight");
    }

    /// <summary>
    /// 训练日志的一行：命中的副本给出分位与样本数；没命中写明退回的默认起点。
    /// 单一文化（`InvariantCulture`），只有整数与固定标签。
    /// </summary>
    public string Describe(string scenarioName)
    {
        var resolution = Resolve(scenarioName);
        if (!resolution.Matched)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{scenarioName}: no matching fight -> fallback supportStart={resolution.SupportStartMs}ms (default)");
        }

        var suffix = resolution.Applied
            ? string.Empty
            : string.Create(
                CultureInfo.InvariantCulture,
                $" (no n>={MinSamples} distribution; default kept)");
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{scenarioName}: fight={resolution.Fight} quantile=p{(int)resolution.Quantile} "
            + $"supportStart={resolution.SupportStartMs}ms samples={resolution.Samples} "
            + $"statuses={resolution.Statuses}{suffix}");
    }

    /// <summary>装载后的一行摘要（`train` 打印一次）：分位、样本下限、副本清单。</summary>
    public string DescribeLoad() => string.Create(
        CultureInfo.InvariantCulture,
        $"party-buffs: quantile=p{(int)Quantile} minSamples={MinSamples} parses={ParseCount} "
        + $"fights=[{string.Join(',', _fights.Keys)}] path={Path}");

    /// <summary>`--party-buffs-quantile=p25|p50|p75`（大小写不敏感）；其它值当场抛（CLI 退出码 2）。</summary>
    public static PartyBuffQuantile ParseQuantile(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Trim().ToLowerInvariant() switch
        {
            "p25" => PartyBuffQuantile.P25,
            "p50" => PartyBuffQuantile.P50,
            "p75" => PartyBuffQuantile.P75,
            _ => throw new ArgumentException(
                $"Unknown --party-buffs-quantile '{value}' (expected p25|p50|p75)."),
        };
    }

    // 命中副本：样本为空就是「有这场、但没有合格分布」，退回默认并在 FallbackReason 里写明。
    private static PartyBuffResolution Matched(in PartyBuffPhase phase, string scenarioName) => phase.Samples == 0
        ? new PartyBuffResolution(
            scenarioName, phase.Fight, phase.Quantile, DefaultSupportStartMs, 0, phase.Statuses,
            "no-qualifying-samples")
        : new PartyBuffResolution(
            scenarioName, phase.Fight, phase.Quantile, phase.SupportStartMs, phase.Samples, phase.Statuses, null);

    // 击杀截短变体：`<fight>-<digits>`（`EpisodeScenarios.Training` 的 `lindwurm-93` / `lindwurm-88`）。
    // 这是**同一场战斗的另一个终局**，不是另一份副本，所以相位可以共用；其它后缀一律不猜。
    private static bool IsKillScaleVariant(string scenarioName, string fight)
    {
        if (!scenarioName.StartsWith(fight, StringComparison.Ordinal)
            || scenarioName.Length <= fight.Length + 1
            || scenarioName[fight.Length] != '-')
        {
            return false;
        }

        for (var index = fight.Length + 1; index < scenarioName.Length; index++)
        {
            if (!char.IsAsciiDigit(scenarioName[index]))
                return false;
        }

        return true;
    }

    // 每份 parse 一个样本：合格 status 里**最早**的那次 firstApplyMs。缺某个 status 的 parse 不补 0。
    private static Dictionary<string, long> CollectFirstStarts(
        JsonElement root,
        IReadOnlyList<string> parseIds,
        int minSamples,
        string fight,
        string path,
        out int statuses)
    {
        statuses = 0;
        var known = new HashSet<string>(parseIds, StringComparer.Ordinal);
        var samplesByParse = new Dictionary<string, long>(parseIds.Count, StringComparer.Ordinal);
        if (!root.TryGetProperty("teammateBuffs", out var buffs) || buffs.ValueKind != JsonValueKind.Array)
            return samplesByParse;

        foreach (var buff in buffs.EnumerateArray())
        {
            if (buff.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"party-buffs report '{path}' has a non-object teammateBuffs entry.");

            var firstStarts = RequiredObject(buff, "firstStarts", path);
            var firstStartsN = RequiredInt(firstStarts, "n", path);
            if (firstStartsN < minSamples)
                continue;

            statuses++;
            if (!buff.TryGetProperty("perParse", out var rows) || rows.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"party-buffs report '{path}' has a non-object perParse entry.");

                var id = RequiredString(row, "id", path);
                if (!known.Contains(id))
                    continue;
                if (!row.TryGetProperty("firstApplyMs", out var first) || first.ValueKind == JsonValueKind.Null)
                    continue;
                if (first.ValueKind != JsonValueKind.Number || !first.TryGetInt64(out var firstApplyMs))
                {
                    throw new InvalidDataException(
                        $"party-buffs report '{path}' has a non-integer firstApplyMs for parse '{id}' in {fight}.");
                }

                if (firstApplyMs < 0)
                {
                    throw new InvalidDataException(
                        $"party-buffs report '{path}' has a negative firstApplyMs ({firstApplyMs}) for parse '{id}'.");
                }

                if (!samplesByParse.TryGetValue(id, out var earliest) || firstApplyMs < earliest)
                    samplesByParse[id] = firstApplyMs;
            }
        }

        return samplesByParse;
    }

    // nearest-rank 的整数算术：rank = ceil(percent × n / 100) = (percent × n + 99) / 100（1 起）。
    private static long NearestRank(IReadOnlyList<long> ordered, PartyBuffQuantile quantile)
    {
        var rank = (((int)quantile * ordered.Count) + 99) / 100;
        return ordered[Math.Clamp(rank - 1, 0, ordered.Count - 1)];
    }

    private static List<string> ReadParseIds(JsonElement root, string path)
    {
        if (!root.TryGetProperty("parses", out var parses) || parses.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"party-buffs report '{path}' is missing 'parses'.");
        if (!parses.TryGetProperty("ids", out var ids) || ids.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"party-buffs report '{path}' is missing 'parses.ids'.");

        var result = new List<string>();
        foreach (var id in ids.EnumerateArray())
        {
            if (id.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(id.GetString()))
                throw new InvalidDataException($"party-buffs report '{path}' has an invalid parse id.");
            result.Add(id.GetString()!);
        }

        if (result.Count == 0)
            throw new InvalidDataException($"party-buffs report '{path}' has no parses.");
        return result;
    }

    private static int ReadParseCount(JsonElement root, int idCount, string path)
    {
        if (!root.TryGetProperty("parses", out var parses) || parses.ValueKind != JsonValueKind.Object)
            return idCount;
        if (!parses.TryGetProperty("n", out var n) || n.ValueKind != JsonValueKind.Number)
            return idCount;
        if (!n.TryGetInt32(out var count) || count != idCount)
        {
            throw new InvalidDataException(
                $"party-buffs report '{path}' declares parses.n={n.GetRawText()} but lists {idCount} parse ids.");
        }

        return count;
    }

    private static int ReadMinSamples(JsonElement root)
    {
        if (!root.TryGetProperty("minSamples", out var min) || min.ValueKind != JsonValueKind.Number)
            return DefaultMinSamples;
        if (!min.TryGetInt32(out var value) || value <= 0)
            throw new InvalidDataException("party-buffs report has an invalid 'minSamples'.");
        return value;
    }

    private static JsonElement RequiredObject(JsonElement parent, string name, string path)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"party-buffs report '{path}' is missing '{name}'.");
        return value;
    }

    private static string RequiredString(JsonElement parent, string name, string path)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"party-buffs report '{path}' is missing '{name}'.");
        return value.GetString() ?? string.Empty;
    }

    private static int RequiredInt(JsonElement parent, string name, string path)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var result))
        {
            throw new InvalidDataException($"party-buffs report '{path}' is missing integer '{name}'.");
        }

        return result;
    }
}
