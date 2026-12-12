namespace AEAssist4.ReleaseTool.Core;

// 单个 ACR 包的发布摘要，供界面展示与日志使用。
public sealed class AcrPackageInfo
{
    public required string FolderName { get; init; }

    public int FileCount { get; init; }

    public long TotalBytes { get; init; }
}
