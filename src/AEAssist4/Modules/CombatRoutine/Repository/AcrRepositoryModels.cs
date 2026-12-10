namespace AEAssist4.CombatRoutine.Repository;

/// <summary>外部 ACR 仓库探查状态。</summary>
public enum AcrSourceProbeState : byte
{
    /// <summary>尚未探查。</summary>
    Idle,
    /// <summary>正在请求仓库清单。</summary>
    Probing,
    /// <summary>清单获取并校验成功。</summary>
    Ready,
    /// <summary>清单获取或校验失败。</summary>
    Failed,
}

/// <summary>单个外部 ACR 包的安装/卸载操作状态。</summary>
public enum AcrPackageOperationState : byte
{
    /// <summary>空闲。</summary>
    Idle,
    /// <summary>正在下载资产。</summary>
    Downloading,
    /// <summary>正在校验与落盘安装。</summary>
    Installing,
    /// <summary>正在卸载。</summary>
    Uninstalling,
    /// <summary>操作完成。</summary>
    Succeeded,
    /// <summary>操作失败。</summary>
    Failed,
}

/// <summary>本地已安装的 ACR 包摘要（用于界面识别已安装版本与更新状态）。</summary>
public sealed record AcrInstalledPackageInfo(
    string FolderName,
    string? PackageId,
    string? Version,
    string? SourceUrl,
    bool ManagedByRepository);

/// <summary>单个外部 ACR 仓库源的只读状态快照。</summary>
public sealed record AcrSourceSnapshot(
    string Url,
    string Label,
    bool Enabled,
    AcrSourceProbeState State,
    AcrRepositoryManifest? Manifest,
    Uri? ResolvedManifestUri,
    string? Error,
    DateTimeOffset? LastProbedAtUtc);

/// <summary>单个包当前或最近一次操作的状态快照。</summary>
public sealed record AcrPackageOperationStatus(
    AcrPackageOperationState State,
    string? Error,
    DateTimeOffset? UpdatedAtUtc);

/// <summary>外部 ACR 仓库服务发布给 UI 的整体不可变快照。</summary>
public sealed record AcrRepositorySnapshot(
    IReadOnlyList<AcrSourceSnapshot> Sources,
    IReadOnlyDictionary<string, AcrInstalledPackageInfo> InstalledByFolder,
    IReadOnlyDictionary<string, AcrPackageOperationStatus> OperationsByFolder)
{
    public static readonly AcrRepositorySnapshot Empty = new(
        [],
        new Dictionary<string, AcrInstalledPackageInfo>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, AcrPackageOperationStatus>(StringComparer.OrdinalIgnoreCase));
}
