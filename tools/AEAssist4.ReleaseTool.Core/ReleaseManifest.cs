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

    public List<ReleaseFileEntry> Files { get; set; } = [];
}
