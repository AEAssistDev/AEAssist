using System.Text;
using System.Text.Json;

namespace AEAssist4.ReleaseTool.Core;

// 清单 JSON 读写：camelCase、缩进、UTF-8 无 BOM，读取时大小写不敏感。
public static class ReleaseManifestJson
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 64,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 64,
    };

    public static ReleaseManifest Read(string path)
    {
        var json = File.ReadAllText(path, Encoding.UTF8);
        return ReadFromJson(json);
    }

    public static ReleaseManifest ReadFromJson(string json)
    {
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(json, ReadOptions)
            ?? throw new InvalidDataException("manifest.json is empty or null.");
        return manifest;
    }

    public static string Serialize(ReleaseManifest manifest) => JsonSerializer.Serialize(manifest, WriteOptions);

    public static void Write(string path, ReleaseManifest manifest)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var json = Serialize(manifest).ReplaceLineEndings("\n") + "\n";
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }
}
