namespace AEAssist4.ReleaseTool.Core;

// 构建清单的输入：OSS staging 目录 + 已构建 ACR 目录 + 本次选择的包。
public sealed class ReleaseBuildOptions
{
    public required string OssDirectory { get; init; }

    public required string AcrDirectory { get; init; }

    // null/空 = 选择全部 ACR 包。
    public IReadOnlyCollection<string>? SelectedAcrPackages { get; init; }

    public bool IncludePdb { get; init; }

    public required string ReleaseVersion { get; init; }

    // 为 true 时重算 OSS 文件哈希并与 manifest 对比；验证步骤用它，日常构建可关闭。
    public bool VerifyOssHashes { get; init; } = true;

    // 为 true 时从主版本清单剥离可选内容包（它们走独立 modules/<id>/ 频道发布）。
    public bool ExcludeOptionalModules { get; init; }
}

// 单个独立可选内容包的清单构建输入。
public sealed class ReleaseModuleBuildOptions
{
    public required string ModuleId { get; init; }

    public required string SourceDirectory { get; init; }

    public required string ReleaseVersion { get; init; }

    public bool IncludePdb { get; init; }

    public string? DisplayKey { get; init; }

    public bool? DefaultSelected { get; init; }
}
