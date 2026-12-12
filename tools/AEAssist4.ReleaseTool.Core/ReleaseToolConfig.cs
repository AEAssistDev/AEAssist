using System.Text.Json;

namespace AEAssist4.ReleaseTool.Core;

// 发布工具配置（`config/local/release.json`）：COS 目标与凭据、默认输入目录、版本与包选择。
// 文件含明文密钥，默认位置已在 `.gitignore` 的 `config/local/` 下，禁止提交。
public sealed class ReleaseToolConfig
{
    public const string DefaultBucket = "aeassist-4-1257185819";

    public const string DefaultRegion = "ap-hongkong";

    public const string DefaultPrefix = "AEAssist4/Release";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public string Bucket { get; set; } = DefaultBucket;

    public string Region { get; set; } = DefaultRegion;

    public string Prefix { get; set; } = DefaultPrefix;

    public string SecretId { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    // 相对仓库根的路径（如 `Output/Release/OssRelease`）；留空时用工具默认值。
    public string Source { get; set; } = string.Empty;

    public string Acr { get; set; } = string.Empty;

    // 空列表表示发布全部非外部 ACR 包。
    public List<string> Packages { get; set; } = [];

    public bool IncludePdb { get; set; }

    public bool KeepStale { get; set; }

    public static ReleaseToolConfig Load(string path)
    {
        if (!File.Exists(path))
            return new ReleaseToolConfig();

        var bytes = File.ReadAllBytes(path);
        var config = JsonSerializer.Deserialize<ReleaseToolConfig>(bytes, JsonOptions) ?? new ReleaseToolConfig();
        config.Packages ??= [];
        config.Bucket = string.IsNullOrWhiteSpace(config.Bucket) ? DefaultBucket : config.Bucket;
        config.Region = string.IsNullOrWhiteSpace(config.Region) ? DefaultRegion : config.Region;
        config.Prefix = string.IsNullOrWhiteSpace(config.Prefix) ? DefaultPrefix : config.Prefix;
        config.SecretId ??= string.Empty;
        config.SecretKey ??= string.Empty;
        config.Source ??= string.Empty;
        config.Acr ??= string.Empty;
        return config;
    }

    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions));
    }
}
