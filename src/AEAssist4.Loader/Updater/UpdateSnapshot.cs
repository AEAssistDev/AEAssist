using System;
using System.Collections.Generic;

namespace AEAssist4.Loader.Updater;

// Core 主程序及内置必需包的当前状态。
internal enum CoreModuleState
{
    NotInstalled,
    UpToDate,
    PendingLaunch,
    UpdateAvailable,
    RollbackAvailable,
    NeedsRepair,
}

// 单个可选内容包的当前状态。
internal enum OptionalModuleState
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    NeedsRepair,
}

// Loader 启动器自身的自举更新状态。
internal enum LoaderUpdateState
{
    UpToDate,
    UpdateAvailable,
    PendingReload,
}

// Loader 自举更新状态摘要。
internal sealed record UpdateLoaderStatus(
    LoaderUpdateState State,
    string? CurrentVersion,
    string? TargetVersion,
    int PendingFiles,
    long PendingBytes,
    bool RequiresReloadForSelectedCore);

// Core 主程序的状态摘要（仅统计必需文件，不包含可选内容包）。
internal sealed record UpdateCoreStatus(
    CoreModuleState State,
    string? InstalledVersion,
    string TargetVersion,
    int TotalFiles,
    long TotalBytes,
    int PendingFiles,
    long PendingDownloadBytes,
    int PendingDeleteFiles);

// 单个可选内容包的状态摘要与差量信息。
internal sealed record UpdateOptionalModuleStatus(
    string Id,
    string DisplayKey,
    bool DefaultSelected,
    OptionalModuleState State,
    string? InstalledVersion,
    string TargetVersion,
    int TotalFiles,
    long TotalBytes,
    int PendingFiles,
    long PendingDownloadBytes,
    int PendingDeleteFiles);

// 当前正在执行的更新/安装/卸载操作快照。
internal sealed record UpdateActiveOperation(
    string TargetId,
    string TargetDisplayName,
    UpdateOperationPhase Phase,
    int CompletedFiles,
    int TotalFiles,
    long CompletedBytes,
    long TotalBytes,
    string? CurrentFile,
    bool CanCancel)
{
    public double Progress
    {
        get
        {
            if (Phase == UpdateOperationPhase.Downloading && TotalBytes > 0)
                return Math.Clamp((double)CompletedBytes / TotalBytes, 0, 1);

            if (TotalFiles > 0)
                return Math.Clamp((double)CompletedFiles / TotalFiles, 0, 1);

            return 0;
        }
    }
}

// 版本列表里的一行；`IsInstalled` 来自本地 runtime-state.json。
internal sealed record UpdateVersionOption(
    string Version,
    bool IsLatest,
    bool IsInstalled,
    int FileCount,
    long TotalBytes);

// 给 UI 的不可变快照：后台任务只发布它，ImGui 只读它，避免跨线程共享可变状态。
internal sealed record UpdateSnapshot
{
    public static UpdateSnapshot Idle { get; } = new()
    {
        Stage = UpdateStage.Idle,
        StartedUtc = DateTimeOffset.MinValue,
    };

    public UpdateStage Stage { get; init; }

    public string? ReleaseVersion { get; init; }

    public string? SelectedVersion { get; init; }

    public IReadOnlyList<UpdateVersionOption> Versions { get; init; } = [];

    public UpdateLoaderStatus? Loader { get; init; }

    public string? LoaderVersion { get; init; }

    public string? LoaderError { get; init; }

    public UpdateCoreStatus? Core { get; init; }

    public IReadOnlyList<UpdateOptionalModuleStatus> OptionalModules { get; init; } = [];

    public bool IsLoadingManifest { get; init; }

    public UpdateActiveOperation? ActiveOperation { get; init; }

    public bool HasPendingCoreLaunch { get; init; }

    public bool HasBatchUpdates { get; init; }

    public string? Message { get; init; }

    public string? StatusNotice { get; init; }

    public string? Error { get; init; }

    public bool CanContinueWithLocal { get; init; }

    public bool CanRetry { get; init; }

    public DateTimeOffset StartedUtc { get; init; }

    public string LogPath { get; init; } = string.Empty;

    public bool IsActive => Stage is UpdateStage.Checking or UpdateStage.Ready or UpdateStage.Failed;
}
