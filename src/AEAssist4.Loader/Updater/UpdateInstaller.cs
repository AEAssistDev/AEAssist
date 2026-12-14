using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AEAssist4.Loader.Updater;

internal sealed record ApplyResult(
    int DownloadedFiles,
    long DownloadedBytes,
    int DeletedFiles,
    string BackupDirectory);

// 文件应用器：备份 → 下载（临时文件+校验）→ 原子替换 → 写状态 → 删旧受管文件。
// 任何一步失败都按 `pendingApply` 恢复；崩溃后的恢复由服务在下次启动调用 Rollback。
[SuppressMessage(
    "AEAssist4",
    "AEAS0010",
    Justification = "Boot-time content update performs HTTP and file IO before Core starts.")]
[SuppressMessage(
    "AEAssist4",
    "AEAS0011",
    Justification = "Download worker state is confined to the single background update task.")]
internal sealed class UpdateInstaller
{
    private const int ConcurrentDownloads = 4;
    private const long DiskSpaceHeadroom = 64L * 1024 * 1024;

    private readonly HttpContentClient _client;
    private readonly UpdateStateStore _stateStore;
    private readonly UpdateLog _log;

    public UpdateInstaller(HttpContentClient client, UpdateStateStore stateStore, UpdateLog log)
    {
        _client = client;
        _stateStore = stateStore;
        _log = log;
    }

    public async Task<ApplyResult> ApplyAsync(
        UpdatePlan plan,
        UpdateState state,
        LoaderConfig config,
        Uri fileBaseUri,
        IProgress<UpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        var backupDirectory = Path.Combine(
            _stateStore.ConfigDirectory,
            "RuntimeBackup",
            plan.Manifest.ReleaseId ?? UpdateClock.UtcDateTime.ToString("yyyyMMddHHmmss"));

        EnsureFreeSpace(plan, backupDirectory, plan.Layout.RuntimeRoot);

        var pending = CreatePendingApply(plan, state, config, backupDirectory, progress, cancellationToken);
        state.PendingApply = pending;
        _stateStore.Save(state);

        var results = new DownloadedFile?[plan.ToDownload.Count];
        var completedFiles = 0;
        var completedBytes = 0L;
        var totalFiles = plan.ToDownload.Count;
        var totalBytes = plan.DownloadBytes;
        var semaphore = new SemaphoreSlim(ConcurrentDownloads, ConcurrentDownloads);

        try
        {
            var tasks = new Task[plan.ToDownload.Count];
            for (var i = 0; i < plan.ToDownload.Count; i++)
            {
                var index = i;
                var file = plan.ToDownload[i];
                tasks[i] = Task.Run(
                    async () =>
                    {
                        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            var target = UpdatePlanner.MapTarget(plan.Layout, file.Path);
                            var tempPath = target + ".tmp-" + Guid.NewGuid().ToString("N");
                            var directory = Path.GetDirectoryName(target);
                            if (!string.IsNullOrEmpty(directory))
                                Directory.CreateDirectory(directory);

                            var fileUri = BuildFileUri(fileBaseUri, file.Path);
                            var perFileProgress = new Progress<long>(_ => { });

                            progress?.Report(new UpdateProgress(
                                UpdateStage.Downloading,
                                Volatile.Read(ref completedFiles),
                                totalFiles,
                                Volatile.Read(ref completedBytes),
                                totalBytes,
                                file.Path));

                            var bytes = await _client.DownloadToAsync(
                                fileUri,
                                tempPath,
                                file.Size,
                                file.Sha256,
                                perFileProgress,
                                cancellationToken).ConfigureAwait(false);

                            results[index] = new DownloadedFile(file, tempPath, bytes);

                            var files = Interlocked.Increment(ref completedFiles);
                            var written = Interlocked.Add(ref completedBytes, bytes);
                            progress?.Report(new UpdateProgress(
                                UpdateStage.Downloading,
                                files,
                                totalFiles,
                                written,
                                totalBytes,
                                file.Path));
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    },
                    cancellationToken);
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            DeleteTemporaryFiles(results);
            state.PendingApply = null;
            _stateStore.Save(state);
            throw;
        }
        finally
        {
            semaphore.Dispose();
        }

        progress?.Report(new UpdateProgress(
            UpdateStage.Applying,
            completedFiles,
            totalFiles,
            completedBytes,
            totalBytes,
            "applying"));

        var applied = new List<DownloadedFile>(results.Length);
        try
        {
            foreach (var item in results)
            {
                if (item is null)
                    throw new UpdateException("A download completed without producing a file.");

                var target = UpdatePlanner.MapTarget(plan.Layout, item.Entry.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target) ?? ".");
                File.Move(item.TempPath, target, overwrite: true);
                applied.Add(item);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Apply failed, rolling back: {ex.Message}");
            RollbackInternal(state, plan.Layout, applied, results);
            throw;
        }

        var deleted = DeleteStaleFiles(plan);
        deleted += MigrateLegacyFlatCoreFiles(plan, state);

        state.ReleaseVersion = plan.Manifest.ReleaseVersion;
        state.ReleaseId = plan.Manifest.ReleaseId;
        state.ManifestETag = plan.ManifestETag;
        state.RuntimeRoot = plan.Layout.RuntimeRoot;
        state.ManagedFiles = [.. plan.EffectivePaths];
        state.LastUpdatedUtc = UpdateClock.UtcNow;
        UpdateLocalFiles(plan, state);
        _stateStore.Save(state);

        progress?.Report(new UpdateProgress(
            UpdateStage.Applying,
            completedFiles,
            totalFiles,
            completedBytes,
            totalBytes,
            "deleting-stale"));

        return new ApplyResult(plan.ToDownload.Count, plan.DownloadBytes, deleted, backupDirectory);
    }

    // 恢复 `pendingApply` 记录的文件；返回 false 表示有文件恢复失败，保留日志供下次启动重试。
    public bool Rollback(UpdateState state, RuntimeLayoutSnapshot layout)
    {
        var pending = state.PendingApply;
        if (pending is null)
            return true;

        var succeeded = true;
        foreach (var entry in pending.Entries)
        {
            try
            {
                var target = ResolvePendingTarget(layout, entry);
                if (entry.Existed)
                {
                    if (string.IsNullOrWhiteSpace(entry.BackupPath) || !File.Exists(entry.BackupPath))
                    {
                        // 用户关闭备份时没有可恢复副本：保留当前文件并视为已处理，避免 pendingApply 永久卡住。
                        _log.Warn($"Rollback backup missing for {entry.Path}; leaving the current file in place.");
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target) ?? ".");
                    File.Copy(entry.BackupPath, target, overwrite: true);
                }
                else if (File.Exists(target))
                {
                    File.Delete(target);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException)
            {
                succeeded = false;
                _log.Error($"Rollback failed for {entry.Path}: {ex.Message}");
            }
        }

        if (succeeded)
        {
            if (pending.HasPreviousSnapshot)
            {
                state.ReleaseVersion = pending.PreviousReleaseVersion;
                state.ReleaseId = pending.PreviousReleaseId;
                state.ManagedFiles = [.. pending.PreviousManagedFiles];
                state.LocalFiles = pending.PreviousLocalFiles.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.OrdinalIgnoreCase);
            }

            state.PendingApply = null;
            _stateStore.Save(state);
        }

        return succeeded;
    }

    public void ConfirmCoreLoaded(UpdateState state, int keepBackupsDays)
    {
        if (state.PendingApply is not null)
        {
            state.PendingApply = null;
            _stateStore.Save(state);
        }

        CleanupBackups(keepBackupsDays);
    }

    public static void CleanupTemporaryFiles(RuntimeLayoutSnapshot layout)
    {
        foreach (var root in new[]
                 {
                     layout.CoreDirectory,
                     layout.ResourcesDirectory,
                     layout.TimelineSkillsDirectory,
                     layout.AcrRootDirectory,
                     layout.TimelinesDirectory,
                 })
        {
            try
            {
                if (!Directory.Exists(root))
                    continue;

                foreach (var path in Directory.EnumerateFiles(root, "*.tmp-*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(path);
                    if (UpdateClock.UtcDateTime - info.LastWriteTimeUtc > TimeSpan.FromHours(1))
                        info.Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理是尽力而为。
            }
        }
    }

    private static PendingApply CreatePendingApply(
        UpdatePlan plan,
        UpdateState state,
        LoaderConfig config,
        string backupDirectory,
        IProgress<UpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        var pending = new PendingApply
        {
            BackupDirectory = backupDirectory,
            HasPreviousSnapshot = true,
            PreviousReleaseVersion = state.ReleaseVersion,
            PreviousReleaseId = state.ReleaseId,
            PreviousManagedFiles = [.. state.ManagedFiles],
            PreviousLocalFiles = state.LocalFiles.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.OrdinalIgnoreCase),
        };

        foreach (var file in plan.ToDownload)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddBackupEntry(pending, plan.Layout, config, backupDirectory, file.Path);
        }

        foreach (var stale in plan.StaleManagedFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddBackupEntry(pending, plan.Layout, config, backupDirectory, stale);
        }

        progress?.Report(new UpdateProgress(
            UpdateStage.Applying,
            0,
            plan.ToDownload.Count,
            0,
            plan.DownloadBytes,
            "backing-up"));

        return pending;
    }

    private static void AddBackupEntry(
        PendingApply pending,
        RuntimeLayoutSnapshot layout,
        LoaderConfig config,
        string backupDirectory,
        string path)
    {
        foreach (var entry in pending.Entries)
        {
            if (string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase))
                return;
        }

        var target = UpdatePlanner.MapTarget(layout, path);
        var existed = File.Exists(target);
        string? backupPath = null;

        if (existed && config.BackupBeforeUpdate)
        {
            backupPath = Path.Combine(backupDirectory, "files", path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath) ?? ".");
            File.Copy(target, backupPath, overwrite: true);
        }

        pending.Entries.Add(new PendingApplyEntry
        {
            Path = path,
            Existed = existed,
            BackupPath = backupPath,
            TargetPath = target,
        });
    }

    // 旧版把 `Core/*` 平铺在运行时根目录（Loader 旁边）；规范布局要求它们位于 `{root}/Core`。
    // 成功应用后清掉这些平铺副本，使更新后的目录布局与本地构建、发布包一致；只删除「上次受管且
    // 规范位置已存在新副本」的文件，失败仅告警（下次更新重试），删除边界仍是运行时根目录内的文件。
    private int MigrateLegacyFlatCoreFiles(UpdatePlan plan, UpdateState state)
    {
        var migrated = 0;
        foreach (var path in state.ManagedFiles)
        {
            if (!path.StartsWith("Core/", StringComparison.Ordinal))
                continue;

            try
            {
                var target = UpdatePlanner.MapTarget(plan.Layout, path);
                var legacy = Path.Combine(
                    plan.Layout.RuntimeRoot,
                    path["Core/".Length..].Replace('/', Path.DirectorySeparatorChar));
                if (string.Equals(
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(legacy)),
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!File.Exists(legacy))
                    continue;

                // 规范位置已有新副本才迁移；本次不再发布的文件（旧平铺副本）也一并清掉。
                var published = plan.EffectivePaths.Contains(path, StringComparer.OrdinalIgnoreCase);
                if (published && !File.Exists(target))
                    continue;

                File.Delete(legacy);
                migrated++;
                RemoveEmptyDirectories(plan.Layout, Path.GetDirectoryName(legacy));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or ArgumentException)
            {
                _log.Warn($"Could not move legacy flat core file {path} into Core/: {ex.Message}");
            }
        }

        return migrated;
    }

    private static string ResolvePendingTarget(RuntimeLayoutSnapshot layout, PendingApplyEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.TargetPath))
            return entry.TargetPath;

        // 旧状态文件没有 TargetPath：可能是平铺布局写入的，优先回滚到仍然存在的平铺副本。
        var target = UpdatePlanner.MapTarget(layout, entry.Path);
        if (File.Exists(target) || !entry.Path.StartsWith("Core/", StringComparison.Ordinal))
            return target;

        var legacy = Path.Combine(
            layout.RuntimeRoot,
            entry.Path["Core/".Length..].Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(legacy) ? legacy : target;
    }

    private int DeleteStaleFiles(UpdatePlan plan)
    {
        var deleted = 0;
        foreach (var stale in plan.StaleManagedFiles)
        {
            try
            {
                var target = UpdatePlanner.MapTarget(plan.Layout, stale);
                if (File.Exists(target))
                {
                    File.Delete(target);
                    deleted++;
                }

                RemoveEmptyDirectories(plan.Layout, Path.GetDirectoryName(target));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException)
            {
                _log.Warn($"Could not delete stale managed file {stale}: {ex.Message}");
            }
        }

        return deleted;
    }

    private static void UpdateLocalFiles(UpdatePlan plan, UpdateState state)
    {
        state.LocalFiles = new Dictionary<string, LocalFileStamp>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in plan.EffectiveFiles)
        {
            var target = UpdatePlanner.MapTarget(plan.Layout, file.Path);
            if (!FileHashing.TryReadStamp(target, out var stamp))
                continue;

            stamp.Size = file.Size;
            stamp.Sha256 = file.Sha256;
            state.LocalFiles[file.Path] = stamp;
        }
    }

    private void RollbackInternal(
        UpdateState state,
        RuntimeLayoutSnapshot layout,
        List<DownloadedFile> applied,
        DownloadedFile?[] results)
    {
        foreach (var item in applied)
        {
            try
            {
                var target = UpdatePlanner.MapTarget(layout, item.Entry.Path);
                if (File.Exists(target))
                    File.Delete(target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Could not remove partially applied file {item.Entry.Path}: {ex.Message}");
            }
        }

        foreach (var item in results)
        {
            if (item is null || applied.Contains(item))
                continue;

            try
            {
                if (File.Exists(item.TempPath))
                    File.Delete(item.TempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 临时文件留在下次启动清理。
            }
        }

        if (!Rollback(state, layout))
            _log.Warn("Rollback did not fully restore all files; the next launch will retry.");
    }

    private static void DeleteTemporaryFiles(DownloadedFile?[] results)
    {
        foreach (var item in results)
        {
            if (item is null)
                continue;

            try
            {
                if (File.Exists(item.TempPath))
                    File.Delete(item.TempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 留给启动清理。
            }
        }
    }

    private static void RemoveEmptyDirectories(RuntimeLayoutSnapshot layout, string? directory)
    {
        if (string.IsNullOrEmpty(directory))
            return;

        var roots = new[]
        {
            Path.GetFullPath(layout.CoreDirectory),
            Path.GetFullPath(layout.ResourcesDirectory),
            Path.GetFullPath(layout.TimelineSkillsDirectory),
            Path.GetFullPath(layout.AcrRootDirectory),
            Path.GetFullPath(layout.TimelinesDirectory),
        };

        var current = Path.GetFullPath(directory);
        while (true)
        {
            if (roots.Any(root => string.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(current), StringComparison.OrdinalIgnoreCase)))
                return;

            if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).Any())
                return;

            Directory.Delete(current);
            current = Path.GetDirectoryName(current) ?? string.Empty;
            if (string.IsNullOrEmpty(current))
                return;
        }
    }

    private static Uri BuildFileUri(Uri fileBaseUri, string relativePath)
    {
        var segments = relativePath.Split('/').Select(Uri.EscapeDataString);
        return new Uri(fileBaseUri, string.Join('/', segments));
    }

    private static void EnsureFreeSpace(UpdatePlan plan, string backupDirectory, string runtimeRoot)
    {
        try
        {
            var existingBytes = 0L;
            foreach (var file in plan.ToDownload)
            {
                var target = UpdatePlanner.MapTarget(plan.Layout, file.Path);
                var info = new FileInfo(target);
                if (info.Exists)
                    existingBytes += info.Length;
            }

            foreach (var stale in plan.StaleManagedFiles)
            {
                var info = new FileInfo(UpdatePlanner.MapTarget(plan.Layout, stale));
                if (info.Exists)
                    existingBytes += info.Length;
            }

            var required = plan.DownloadBytes + existingBytes + DiskSpaceHeadroom;
            var root = Path.GetPathRoot(Path.GetFullPath(runtimeRoot));
            if (string.IsNullOrEmpty(root))
                return;

            var drive = new DriveInfo(root);
            if (drive.AvailableFreeSpace < required)
            {
                throw new UpdateException(
                    $"Not enough disk space on {root}: need about {UpdateManifestParser.FormatSize(required)}, " +
                    $"available {UpdateManifestParser.FormatSize(drive.AvailableFreeSpace)}.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 拿不到磁盘信息时不阻断；实际写入失败会走回滚。
        }
    }

    private void CleanupBackups(int keepBackupsDays)
    {
        try
        {
            var root = Path.Combine(_stateStore.ConfigDirectory, "RuntimeBackup");
            if (!Directory.Exists(root))
                return;

            var directories = new DirectoryInfo(root)
                .GetDirectories()
                .OrderByDescending(directory => directory.CreationTimeUtc)
                .ToArray();

            var cutoff = UpdateClock.UtcDateTime.AddDays(-keepBackupsDays);
            for (var i = 3; i < directories.Length; i++)
            {
                var directory = directories[i];
                if (keepBackupsDays > 0 && directory.CreationTimeUtc >= cutoff)
                    continue;

                try
                {
                    directory.Delete(recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 备份清理失败不影响结果。
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 同上。
        }
    }

    private sealed record DownloadedFile(UpdateFileEntry Entry, string TempPath, long Bytes);
}
