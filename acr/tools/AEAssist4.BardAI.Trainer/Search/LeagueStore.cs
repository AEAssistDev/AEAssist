using System.Globalization;
using System.Text;
using System.Text.Json;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 联赛快照的**读写**：一个只增不改的目录，文件名就是装配指纹。
///
/// <para>
/// 三条纪律：<br/>
/// ① 按指纹去重——同一指纹重复追加是幂等的，内容不同则报错（同一指纹必须描述同一个装配，
///    否则联赛里会出现两个"同一个自己"）；<br/>
/// ② 不读时钟——`generatedOn` 来自命令行，同一批数据跑两次写出的字节相同；<br/>
/// ③ 坏文件报错不吞——联赛是判据的输入，跳过一份坏文件等于悄悄换掉对手集合。
/// </para>
/// </summary>
internal static class LeagueStore
{
    /// <summary>把一个快照写进联赛目录，返回写到的绝对路径；已存在且内容相同则不重写。</summary>
    /// <param name="directory">联赛目录（相对路径按仓库根解析）。</param>
    /// <param name="snapshot">要写的快照。</param>
    public static string Append(string directory, LeagueSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Validate();

        var root = RepositoryPath.Resolve(directory);
        Directory.CreateDirectory(root);

        var path = Path.Combine(root, FileNameFor(snapshot.Fingerprint));
        var text = Serialize(snapshot);
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (!string.Equals(existing, text, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"league snapshot '{path}' already exists with different content; "
                    + "the same fingerprint must describe the same policy.");
            }

            return path;
        }

        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>读一个联赛目录的全部快照（按指纹排序）；目录不存在时返回空表。</summary>
    /// <param name="directory">联赛目录（相对路径按仓库根解析）。</param>
    public static IReadOnlyList<LeagueSnapshot> LoadAll(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var root = RepositoryPath.Resolve(directory);
        if (!Directory.Exists(root))
            return [];

        var snapshots = new List<LeagueSnapshot>();
        foreach (var path in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
        {
            snapshots.Add(Parse(File.ReadAllText(path), path));
        }

        return snapshots;
    }

    /// <summary>快照文件名：`&lt;指纹&gt;.json`。</summary>
    /// <param name="fingerprint">装配指纹。</param>
    public static string FileNameFor(string fingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        return fingerprint + ".json";
    }

    /// <summary>序列化一份快照（缩进、`\n` 行尾、末尾一个换行）。</summary>
    /// <param name="snapshot">快照。</param>
    public static string Serialize(LeagueSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Validate();

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("schema", snapshot.Schema);
            writer.WriteString("generatedOn", snapshot.GeneratedOn);
            writer.WriteString("tag", snapshot.Tag);
            writer.WriteString("fingerprint", snapshot.Fingerprint);

            writer.WriteStartArray("knobs");
            foreach (var knob in snapshot.Knobs)
            {
                writer.WriteStartObject();
                writer.WriteString("knob", SearchKnobs.Name(knob.Knob));
                writer.WriteNumber("value", knob.Value);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("readings");
            foreach (var row in snapshot.Readings)
            {
                writer.WriteStartObject();
                writer.WriteString("set", row.Set);
                writer.WriteNumber("copies", row.Copies);
                writer.WriteNumber("decisionChanges", row.DecisionChanges);
                WriteFinite(writer, "deltaRatioMedian", row.DeltaRatioMedian);
                writer.WriteNumber("ratioPositive", row.RatioPositive);
                writer.WriteNumber("ratioNegative", row.RatioNegative);
                writer.WriteNumber("ratioPValue", row.RatioPValue);
                WriteFinite(writer, "deltaPotencyMedian", row.DeltaPotencyMedian);
                if (row.DeltaDamageMedian is { } damage)
                    WriteFinite(writer, "deltaDamageMedian", damage);
                else
                    writer.WriteNull("deltaDamageMedian");
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            // 装配正文原样嵌入：读回冠军只走 PolicySnapshot 一个解析器。
            writer.WritePropertyName("policy");
            using (var policy = JsonDocument.Parse(PolicySnapshot.Serialize(snapshot.Assembly)))
                policy.RootElement.WriteTo(writer);

            writer.WriteEndObject();
        }

        var text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
        return text.EndsWith('\n') ? text : text + "\n";
    }

    /// <summary>解析一份快照文本。</summary>
    /// <param name="json">JSON 文本。</param>
    /// <param name="origin">出错信息里的来源名。</param>
    public static LeagueSnapshot Parse(string json, string origin)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"'{origin}' is not valid JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"'{origin}': expected a JSON object at the root.");

            var schema = RequireString(root, "schema", origin);
            if (!string.Equals(schema, LeagueSnapshot.SchemaVersion, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"'{origin}': league schema '{schema}' is not '{LeagueSnapshot.SchemaVersion}'.");
            }

            var knobs = new List<LeagueKnob>();
            foreach (var item in RequireArray(root, "knobs", origin))
            {
                var name = RequireString(item, "knob", origin);
                if (!SearchKnobs.TryParse(name, out var knob))
                    throw new InvalidDataException($"'{origin}': unknown knob '{name}'.");
                knobs.Add(new LeagueKnob(knob, RequireInt64(item, "value", origin)));
            }

            var readings = new List<LeagueReading>();
            foreach (var item in RequireArray(root, "readings", origin))
            {
                readings.Add(new LeagueReading(
                    RequireString(item, "set", origin),
                    (int)RequireInt64(item, "copies", origin),
                    (int)RequireInt64(item, "decisionChanges", origin),
                    RequireDouble(item, "deltaRatioMedian", origin),
                    (int)RequireInt64(item, "ratioPositive", origin),
                    (int)RequireInt64(item, "ratioNegative", origin),
                    RequireDouble(item, "ratioPValue", origin),
                    RequireDouble(item, "deltaPotencyMedian", origin),
                    OptionalDouble(item, "deltaDamageMedian", origin)));
            }

            var policy = RequireProperty(root, "policy", origin);
            var assembly = PolicySnapshot.Parse(policy.GetRawText(), origin + "#policy");

            var snapshot = new LeagueSnapshot(
                schema,
                RequireString(root, "generatedOn", origin),
                RequireString(root, "tag", origin),
                RequireString(root, "fingerprint", origin),
                assembly,
                knobs,
                readings);
            snapshot.Validate();
            return snapshot;
        }
    }

    private static void WriteFinite(Utf8JsonWriter writer, string name, double value)
    {
        if (!double.IsFinite(value))
            throw new InvalidDataException($"league reading '{name}' is not a finite number.");
        writer.WriteNumber(name, value);
    }

    private static JsonElement RequireProperty(JsonElement element, string name, string origin) =>
        element.TryGetProperty(name, out var value)
            ? value
            : throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"'{origin}': missing property '{name}'."));

    private static string RequireString(JsonElement element, string name, string origin)
    {
        var value = RequireProperty(element, name, origin);
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new InvalidDataException($"'{origin}': '{name}' must be a string.");
    }

    private static JsonElement.ArrayEnumerator RequireArray(JsonElement element, string name, string origin)
    {
        var value = RequireProperty(element, name, origin);
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : throw new InvalidDataException($"'{origin}': '{name}' must be an array.");
    }

    private static long RequireInt64(JsonElement element, string name, string origin)
    {
        var value = RequireProperty(element, name, origin);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : throw new InvalidDataException($"'{origin}': '{name}' must be an integer.");
    }

    private static double RequireDouble(JsonElement element, string name, string origin)
    {
        var value = RequireProperty(element, name, origin);
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : throw new InvalidDataException($"'{origin}': '{name}' must be a number.");
    }

    private static double? OptionalDouble(JsonElement element, string name, string origin)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : throw new InvalidDataException($"'{origin}': '{name}' must be a number or null.");
    }
}
