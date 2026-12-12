using System;
using System.Collections.Generic;

namespace AEAssist4.Loader.Updater;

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

    // 版本选择阶段展示的按需内容包（来自所选版本的清单）。
    public IReadOnlyList<UpdateOptionalModuleOption> OptionalModules { get; init; } = [];

    public string? CurrentFile { get; init; }

    public string? Message { get; init; }

    public string? Error { get; init; }

    public int CompletedFiles { get; init; }

    public int TotalFiles { get; init; }

    public long CompletedBytes { get; init; }

    public long TotalBytes { get; init; }

    public bool CanContinueWithLocal { get; init; }

    public bool CanRetry { get; init; }

    public DateTimeOffset StartedUtc { get; init; }

    public string LogPath { get; init; } = string.Empty;

    public bool IsActive => Stage is UpdateStage.Checking or UpdateStage.Choosing
        or UpdateStage.Downloading or UpdateStage.Applying or UpdateStage.Failed;

    public double Progress
    {
        get
        {
            if (Stage != UpdateStage.Downloading || TotalBytes <= 0)
                return 0;

            return Math.Clamp((double)CompletedBytes / TotalBytes, 0, 1);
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

// 可选内容包的一行：体积与文件数由发布清单预先统计。
internal sealed record UpdateOptionalModuleOption(
    string Id,
    string DisplayKey,
    bool IsSelected,
    int FileCount,
    long SizeBytes);
