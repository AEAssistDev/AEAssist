using System.Text;
using System.Text.Json;

namespace AEAssist4.ReleaseTool.Core;

// `version.json`：记录“下一次发布”的版本号（如 1.0.0），由发布工具在成功后自增 patch。
// 文件受 git 管理；发布前的读取失败/格式错误必须直接中止，避免覆盖线上版本。
public sealed class ReleaseVersionFile
{
    public const string DefaultFileName = "version.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public int SchemaVersion { get; init; } = 1;

    public string Version { get; set; } = string.Empty;

    public static ReleaseVersionFile Read(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Version file not found: {path}", path);

        var file = JsonSerializer.Deserialize<ReleaseVersionFile>(File.ReadAllText(path, Encoding.UTF8), JsonOptions)
            ?? throw new InvalidDataException($"Version file is empty: {path}");

        if (!ReleaseSemanticVersion.TryParse(file.Version, out _))
            throw new InvalidDataException($"Version file '{path}' has invalid version '{file.Version}'.");

        return file;
    }

    public static ReleaseSemanticVersion ReadVersion(string path) => ReleaseSemanticVersion.Parse(Read(path).Version);

    public void Write(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(this, JsonOptions).ReplaceLineEndings("\n") + "\n";
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    public static void WriteVersion(string path, ReleaseSemanticVersion version)
        => new ReleaseVersionFile { Version = version.ToString() }.Write(path);
}
