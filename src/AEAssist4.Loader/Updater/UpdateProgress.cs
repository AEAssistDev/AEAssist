using System;

namespace AEAssist4.Loader.Updater;

// 更新器对外状态阶段；UI 与 Plugin 依据此阶段决定显示窗口或加载 Core。
internal enum UpdateStage
{
    Idle,
    Checking,
    Ready,
    Completed,
    Failed,
}

// 单次更新操作内部的细粒度阶段，用于进度展示与取消判定。
internal enum UpdateOperationPhase
{
    Preparing,
    BackingUp,
    Downloading,
    Applying,
    Cleaning,
    RollingBack,
    LoadingCore,
}

// 安装器向服务上报的进度快照（由 SyncProgress 同步派发，避免线程池乱序覆盖）。
internal sealed record UpdateProgress(
    UpdateOperationPhase Phase,
    int CompletedFiles,
    int TotalFiles,
    long CompletedBytes,
    long TotalBytes,
    string? CurrentFile = null);

// 同步 IProgress<T>：在当前执行上下文直接回调，彻底消除 Progress<T> 投递 ThreadPool 导致的乱序竞态。
internal sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    public SyncProgress(Action<T> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public void Report(T value) => _handler(value);
}
