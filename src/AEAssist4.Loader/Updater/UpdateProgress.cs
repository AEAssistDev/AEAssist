namespace AEAssist4.Loader.Updater;

internal enum UpdateStage
{
    Idle,
    Checking,
    Choosing,
    Downloading,
    Applying,
    Completed,
    Failed,
}

internal sealed record UpdateProgress(
    UpdateStage Stage,
    int CompletedFiles,
    int TotalFiles,
    long CompletedBytes,
    long TotalBytes,
    string? CurrentFile = null);
