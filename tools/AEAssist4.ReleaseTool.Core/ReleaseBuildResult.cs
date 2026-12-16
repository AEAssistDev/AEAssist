namespace AEAssist4.ReleaseTool.Core;

// 构建结果：清单本身 + 可展示的警告 + 本次纳入的 ACR 包摘要。
public sealed class ReleaseBuildResult
{
    public required ReleaseManifest Manifest { get; init; }

    public List<string> Warnings { get; init; } = [];

    public List<AcrPackageInfo> AcrPackages { get; init; } = [];
}

// 单个独立可选内容包的清单构建结果。
public sealed class ReleaseModuleBuildResult
{
    public required string ModuleId { get; init; }

    public required ReleaseManifest Manifest { get; init; }

    public required string SourceDirectory { get; init; }

    public List<string> Warnings { get; init; } = [];
}

// 清单构建进度：当前已完成文件数/总文件数与当前文件名。
public readonly record struct ReleaseBuildProgress(int Completed, int Total, string Path);
