using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Scoring;

/// <summary>清单里计分需要的那几列：身份、分组、划分、时长、环境哈希、数据面开关。</summary>
public sealed record Top20ScoreManifestRow(
    string ParseId,
    string ReportGroup,
    string Set,
    string Fight,
    string Split,
    long DurationMs,
    string EnvironmentHash);

/// <summary>
/// 读一份已发布的 `brd-top20-manifest`。只读 <c>--manifest</c> 指的那个文件：
/// 计分不重新扫语料、不猜身份——清单之外的 parse 直接报输入错误。
/// </summary>
public sealed record Top20ScoreManifest(
    string Schema,
    int Version,
    string DatasetHash,
    bool SealedAvailable,
    IReadOnlyList<Top20ScoreManifestRow> Rows)
{
    /// <summary>读清单；schema/version 不对就是输入错误（退出码 2），不是门禁失败。</summary>
    public static Top20ScoreManifest Read(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"manifest not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw new InvalidDataException($"{path} is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{path}: root must be an object.");

            var schema = root.TryGetProperty("schema", out var schemaElement) && schemaElement.ValueKind == JsonValueKind.String
                ? schemaElement.GetString() ?? string.Empty
                : string.Empty;
            var version = root.TryGetProperty("version", out var versionElement) && versionElement.TryGetInt32(out var parsedVersion)
                ? parsedVersion
                : 0;
            if (schema != Top20ScoreCalculator.ManifestSchema || version != Top20ScoreCalculator.ManifestVersion)
                throw new InvalidDataException($"{path}: unsupported manifest schema '{schema}' version {version}.");

            var datasetHash = root.TryGetProperty("datasetHash", out var hashElement) && hashElement.ValueKind == JsonValueKind.String
                ? hashElement.GetString() ?? string.Empty
                : string.Empty;

            var sealedAvailable = root.TryGetProperty("splits", out var splitsElement)
                && splitsElement.ValueKind == JsonValueKind.Object
                && splitsElement.TryGetProperty("sealedAvailable", out var sealedElement)
                && sealedElement.ValueKind == JsonValueKind.True;

            // set → fight：清单的 sets[] 是唯一映射来源，不从 set 名字猜。
            var fightBySet = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.TryGetProperty("sets", out var setsElement) && setsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var setElement in setsElement.EnumerateArray())
                {
                    if (setElement.ValueKind != JsonValueKind.Object)
                        continue;
                    var setName = ReadString(setElement, "set");
                    var fightName = ReadString(setElement, "fight");
                    if (setName is not null && fightName is not null)
                        fightBySet[setName] = fightName;
                }
            }

            var rows = new List<Top20ScoreManifestRow>();
            if (!root.TryGetProperty("rows", out var rowsElement) || rowsElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{path}: missing rows array.");

            foreach (var rowElement in rowsElement.EnumerateArray())
            {
                if (rowElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{path}: every row must be an object.");

                var identity = rowElement.TryGetProperty("identity", out var identityElement) && identityElement.ValueKind == JsonValueKind.Object
                    ? identityElement
                    : throw new InvalidDataException($"{path}: row has no identity.");
                var fight = rowElement.TryGetProperty("fight", out var fightElement) && fightElement.ValueKind == JsonValueKind.Object
                    ? fightElement
                    : throw new InvalidDataException($"{path}: row has no fight.");
                var environment = rowElement.TryGetProperty("environment", out var environmentElement) && environmentElement.ValueKind == JsonValueKind.Object
                    ? environmentElement
                    : throw new InvalidDataException($"{path}: row has no environment.");

                var parseId = ReadString(identity, "parseId");
                var reportGroup = ReadString(rowElement, "reportGroup");
                var split = ReadString(rowElement, "split");
                var setName = ReadString(identity, "set");
                var environmentHash = ReadString(environment, "hash");
                var durationMs = fight.TryGetProperty("durationMs", out var durationElement) && durationElement.TryGetInt64(out var parsedDuration)
                    ? parsedDuration
                    : -1;
                if (parseId is null || reportGroup is null || split is null || setName is null || environmentHash is null || durationMs < 0)
                    throw new InvalidDataException($"{path}: row '{parseId ?? "<unknown>"}' is missing identity/group/split/duration/environment columns.");

                if (!fightBySet.TryGetValue(setName, out var fightName))
                    throw new InvalidDataException($"{path}: row '{parseId}' names undeclared set '{setName}'.");

                rows.Add(new Top20ScoreManifestRow(parseId, reportGroup, setName, fightName, split, durationMs, environmentHash));
            }

            return new Top20ScoreManifest(schema, version, datasetHash, sealedAvailable, rows);
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
