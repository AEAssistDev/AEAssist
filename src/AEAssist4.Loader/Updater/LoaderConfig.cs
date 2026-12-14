using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.Loader.Updater;

// Loader 本地配置（`{pluginConfigDir}/loader.config.json`）：只放非敏感项；
// 版本索引地址可被环境变量 `AEASSIST4_INDEX_URL` 覆盖，`AEASSIST4_SKIP_UPDATE=1` 强制使用已安装版本。
internal sealed class LoaderConfig
{
    public const string DefaultIndexUrl =
        "https://aeassist-4-1257185819.cos.ap-hongkong.myqcloud.com/AEAssist4/Release/versions.json";

    public const string SkipUpdateEnvironmentVariable = "AEASSIST4_SKIP_UPDATE";

    public const string IndexUrlEnvironmentVariable = "AEASSIST4_INDEX_URL";

    // 旧版配置/脚本使用的名字；只读取，用于把根 manifest.json 迁移到 versions.json。
    public const string LegacyManifestUrlEnvironmentVariable = "AEASSIST4_MANIFEST_URL";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public bool AutoUpdate { get; set; } = true;

    public bool AutoUpdateLoader { get; set; } = true;

    public string IndexUrl { get; set; } = DefaultIndexUrl;

    public string? SelectedVersion { get; set; }

    public bool BackupBeforeUpdate { get; set; } = true;

    public int KeepBackupsDays { get; set; } = 7;

    // 旧版字段：仅用于从根 manifest.json 配置迁移到 versions.json。
    public string? ManifestUrl { get; set; }

    public static LoaderConfig Load(string configDirectory)
    {
        var config = new LoaderConfig();
        var path = Path.Combine(configDirectory, "loader.config.json");

        try
        {
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                var loaded = JsonSerializer.Deserialize<LoaderConfig>(bytes, JsonOptions);
                if (loaded is not null)
                {
                    config.AutoUpdate = loaded.AutoUpdate;
                    config.AutoUpdateLoader = loaded.AutoUpdateLoader;
                    if (!string.IsNullOrWhiteSpace(loaded.IndexUrl))
                        config.IndexUrl = loaded.IndexUrl;
                    else if (!string.IsNullOrWhiteSpace(loaded.ManifestUrl))
                        config.IndexUrl = MigrateManifestUrl(loaded.ManifestUrl);
                    if (!string.IsNullOrWhiteSpace(loaded.SelectedVersion)
                        && UpdateVersionNumber.TryParse(loaded.SelectedVersion, out _))
                    {
                        config.SelectedVersion = loaded.SelectedVersion;
                    }

                    config.BackupBeforeUpdate = loaded.BackupBeforeUpdate;
                    config.KeepBackupsDays = loaded.KeepBackupsDays;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 配置坏了就回退默认值，绝不因为配置问题阻断启动。
        }

        var envIndexUrl = Environment.GetEnvironmentVariable(IndexUrlEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(envIndexUrl))
            config.IndexUrl = envIndexUrl;
        else
        {
            var legacy = Environment.GetEnvironmentVariable(LegacyManifestUrlEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(legacy))
                config.IndexUrl = MigrateManifestUrl(legacy);
        }

        if (string.Equals(Environment.GetEnvironmentVariable(SkipUpdateEnvironmentVariable), "1", StringComparison.Ordinal))
            config.AutoUpdate = false;

        if (config.KeepBackupsDays < 0)
            config.KeepBackupsDays = 0;
        else if (config.KeepBackupsDays > 365)
            config.KeepBackupsDays = 365;

        return config;
    }

    public bool TryGetIndexUri(out Uri? uri, out string? error)
    {
        uri = null;
        error = null;

        if (!Uri.TryCreate(IndexUrl?.Trim(), UriKind.Absolute, out var parsed))
        {
            error = $"Version index URL is not an absolute URI: {IndexUrl}";
            return false;
        }

        var isLocal = parsed.Host is "127.0.0.1" or "localhost" or "::1";
        if (parsed.Scheme != Uri.UriSchemeHttps && !(parsed.Scheme == Uri.UriSchemeHttp && isLocal))
        {
            error = $"Version index URL must use HTTPS (HTTP is only allowed for localhost): {IndexUrl}";
            return false;
        }

        uri = parsed;
        return true;
    }

    public void Save(string configDirectory)
    {
        try
        {
            Directory.CreateDirectory(configDirectory);
            var path = Path.Combine(configDirectory, "loader.config.json");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
            var tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 配置保存失败不影响本次更新；下次启动退回旧选择。
        }
    }

    public void SaveDefaultIfMissing(string configDirectory)
    {
        var path = Path.Combine(configDirectory, "loader.config.json");
        if (File.Exists(path))
            return;

        Save(configDirectory);
    }

    private static string MigrateManifestUrl(string value)
    {
        var trimmed = value.Trim();
        return trimmed.EndsWith("/manifest.json", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^"manifest.json".Length] + "versions.json"
            : trimmed;
    }
}
