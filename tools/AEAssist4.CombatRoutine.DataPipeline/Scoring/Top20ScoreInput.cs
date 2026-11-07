using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Scoring;

/// <summary>
/// 计分输入的一行：一份 parse 在某一侧（AI 多 seed 之一 / 人类观测轨迹）的冻结模型读数。
/// 只承认已声明的字段；缺字段、类型不对、数值非有限都直接抛，不做默认值补全——
/// 缺项进 <see cref="Top20Score"/> 的排除清单，而不是悄悄当 0。
/// <para>
/// <see cref="PartyDelta"/> 可空，而且是故意可空的：`dPartyDelta: 0` 是"这一场团辅贡献确实是 0"，
/// 字段缺席是"没测"。两者在 `--party-weight≠0` 时的结论不同（前者可比，后者不可比），
/// 用一个 `0d` 把缺席填平就再也分不出来。
/// </para>
/// </summary>
public sealed record Top20ScoreInputRow(
    string ParseId,
    string Side,
    int Seed,
    string EnvironmentHash,
    string ModelHash,
    double Personal,
    double? PartyDelta,
    IReadOnlyDictionary<string, double> Metrics);

/// <summary>计分输入的两侧名字。</summary>
public static class Top20ScoreSides
{
    /// <summary>AI 侧（同一环境多 seed 重复）。</summary>
    public const string Ai = "ai";

    /// <summary>人类观测轨迹侧（确定性，一份 parse 只有一行）。</summary>
    public const string Reference = "reference";
}

/// <summary>
/// 计分输入的 JSONL 读取器。行格式见 <c>docs/contracts/brd-top20-score-v1.md</c>；
/// 读失败是输入错误（退出码 2），不是样本排除——排除只针对结构合法但缺另一侧的行。
/// </summary>
public static class Top20ScoreInput
{
    /// <summary>读整份 JSONL；空行跳过，其余行必须合法。</summary>
    public static IReadOnlyList<Top20ScoreInputRow> Read(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"score results not found: {path}");

        var rows = new List<Top20ScoreInputRow>();
        var lineNumber = 0;
        foreach (var line in File.ReadLines(path))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var origin = $"{path} line {lineNumber}";
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                throw new InvalidDataException($"{origin} is not valid JSON.");
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{origin}: row must be an object.");

                var parseId = RequiredString(root, "parseId", origin);
                var side = RequiredString(root, "side", origin);
                if (side is not (Top20ScoreSides.Ai or Top20ScoreSides.Reference))
                    throw new InvalidDataException($"{origin}: side must be '{Top20ScoreSides.Ai}' or '{Top20ScoreSides.Reference}'.");

                var seed = side == Top20ScoreSides.Reference ? 0 : RequiredInt(root, "seed", origin);
                if (seed < 0)
                    throw new InvalidDataException($"{origin}: seed must be non-negative.");

                var environmentHash = RequiredString(root, "environmentHash", origin);
                var modelHash = RequiredString(root, "modelHash", origin);
                var personal = RequiredFinite(root, "dPersonal", origin);
                // 缺席必须是 null，不是 0：`--party-weight≠0` 时前者排除、后者可比，混同会静默改变样本集。
                var partyDelta = root.TryGetProperty("dPartyDelta", out _)
                    ? RequiredFinite(root, "dPartyDelta", origin)
                    : (double?)null;

                var metrics = new SortedDictionary<string, double>(StringComparer.Ordinal);
                if (root.TryGetProperty("metrics", out var metricsElement) && metricsElement.ValueKind != JsonValueKind.Null)
                {
                    if (metricsElement.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException($"{origin}: metrics must be an object.");

                    foreach (var property in metricsElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetDouble(out var value) || !double.IsFinite(value))
                            throw new InvalidDataException($"{origin}: metric '{property.Name}' must be a finite number.");
                        metrics[property.Name] = value;
                    }
                }

                rows.Add(new Top20ScoreInputRow(parseId, side, seed, environmentHash, modelHash, personal, partyDelta, metrics));
            }
        }

        return rows;
    }

    private static string RequiredString(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"{origin}: missing string '{name}'.");

        var value = element.GetString();
        if (string.IsNullOrEmpty(value))
            throw new InvalidDataException($"{origin}: '{name}' must not be empty.");

        return value;
    }

    private static int RequiredInt(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
            throw new InvalidDataException($"{origin}: missing integer '{name}'.");

        return value;
    }

    private static double RequiredFinite(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number
            || !element.TryGetDouble(out var value) || !double.IsFinite(value))
            throw new InvalidDataException($"{origin}: missing finite number '{name}'.");

        return value;
    }
}
