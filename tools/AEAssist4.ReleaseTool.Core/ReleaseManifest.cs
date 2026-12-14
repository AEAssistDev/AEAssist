using System.Text.Json.Serialization;

namespace AEAssist4.ReleaseTool.Core;

// 自动更新清单（schema v1 的加法扩展）：发布工具在 OSS 清单上追加 releaseVersion/releaseId 与 ACR 条目。
public sealed class ReleaseManifest
{
    public int SchemaVersion { get; init; } = 1;

    // OSS 打包产物自带的 `version` 字段；发布清单保留它，便于其它消费者继续识别版本。
    public string? Version { get; init; }

    public int? ContractVersion { get; init; }

    public string? MinLoaderVersion { get; init; }

    public string? ReleaseVersion { get; init; }

    public string? ReleaseId { get; init; }

    public List<string> RuntimeIgnoredPaths { get; init; } = [];

    // 从 OSS 清单原样透传：可选内容包声明（Loader 只安装用户勾选的包）。
    public List<ReleaseOptionalModule> OptionalModules { get; set; } = [];

    // 从 OSS 清单透传并重算发布版本：Loader 自举更新包（独立于 files[]，兼容旧版 Loader）。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReleaseLoaderPackage? Loader { get; set; }

    public List<ReleaseFileEntry> Files { get; set; } = [];
}

// Loader 自举更新包声明：包含发布版本与 Loader 运行时文件列表。
public sealed class ReleaseLoaderPackage
{
    public string Version { get; init; } = string.Empty;

    public List<ReleaseFileEntry> Files { get; set; } = [];
}

// 可选内容包声明；体积/文件数由 OSS 打包步骤统计，发布工具不再重算。
public sealed class ReleaseOptionalModule
{
    public string Id { get; init; } = string.Empty;

    public string DisplayKey { get; init; } = string.Empty;

    public bool DefaultSelected { get; init; }

    public int FileCount { get; init; }

    public long SizeBytes { get; init; }
}
