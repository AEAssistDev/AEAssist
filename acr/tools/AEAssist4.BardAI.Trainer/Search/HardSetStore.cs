using System.Text;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>hard set 的读写（JSON 落盘，UTF-8 无 BOM，`\n` 归一）。</summary>
internal static class HardSetStore
{
    /// <summary>写一份 hard set；父目录不存在就建。</summary>
    public static void Write(string path, HardSet hardSet)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(hardSet);
        hardSet.Validate();

        var full = RepositoryPath.Resolve(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(full, Serialize(hardSet), new UTF8Encoding(false));
    }

    /// <summary>读一份 hard set；文件不存在抛 <see cref="FileNotFoundException"/>。</summary>
    public static HardSet Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = RepositoryPath.Resolve(path);
        if (!File.Exists(full))
            throw new FileNotFoundException($"no hard set at {RepositoryPath.Display(path)}.", full);

        return Parse(File.ReadAllText(full), RepositoryPath.Display(path));
    }

    /// <summary>序列化成稳定的 JSON 文本。</summary>
    public static string Serialize(HardSet hardSet)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("schema", HardSet.SchemaVersion);
            writer.WriteString("generatedAt", hardSet.GeneratedAt);
            writer.WriteString("tag", hardSet.Tag);
            writer.WriteStartObject("source");
            writer.WriteString("report", hardSet.SourceReport);
            writer.WriteString("command", hardSet.SourceCommand);
            writer.WriteNumber("prefixMs", hardSet.PrefixMs);
            writer.WriteEndObject();
            writer.WriteStartArray("entries");
            foreach (var entry in hardSet.Entries)
            {
                writer.WriteStartObject();
                writer.WriteString("set", entry.Set);
                writer.WriteNumber("rank", entry.Rank);
                writer.WriteString("category", entry.Category);
                writer.WriteString("lane", entry.Lane);
                writer.WriteNumber("laneIndex", entry.LaneIndex);
                writer.WriteNumber("atMs", entry.AtMs);
                writer.WriteNumber("deltaPercent", entry.DeltaPercent);
                writer.WriteString("action", entry.Action);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()).ReplaceLineEndings("\n");
    }

    /// <summary>解析一份 hard set；schema 不对或字段缺失都抛 <see cref="InvalidDataException"/>。</summary>
    public static HardSet Parse(string json, string origin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"hard set {origin} is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            var schema = root.TryGetProperty("schema", out var schemaValue) ? schemaValue.GetString() : null;
            if (!string.Equals(schema, HardSet.SchemaVersion, StringComparison.Ordinal))
                throw new InvalidDataException($"hard set {origin} has schema '{schema}', expected '{HardSet.SchemaVersion}'.");

            var source = root.GetProperty("source");
            var entries = new List<HardSetEntry>();
            foreach (var item in root.GetProperty("entries").EnumerateArray())
            {
                entries.Add(new HardSetEntry(
                    item.GetProperty("set").GetString() ?? string.Empty,
                    item.GetProperty("rank").GetInt32(),
                    item.GetProperty("category").GetString() ?? string.Empty,
                    item.GetProperty("lane").GetString() ?? string.Empty,
                    item.GetProperty("laneIndex").GetInt32(),
                    item.GetProperty("atMs").GetInt64(),
                    item.GetProperty("deltaPercent").GetDouble(),
                    item.GetProperty("action").GetString() ?? string.Empty));
            }

            var hardSet = new HardSet(
                root.GetProperty("generatedAt").GetString() ?? string.Empty,
                root.TryGetProperty("tag", out var tag) ? tag.GetString() ?? string.Empty : string.Empty,
                source.GetProperty("report").GetString() ?? string.Empty,
                source.TryGetProperty("command", out var command) ? command.GetString() ?? string.Empty : string.Empty,
                source.GetProperty("prefixMs").GetInt64(),
                entries);

            hardSet.Validate();
            return hardSet;
        }
    }
}
