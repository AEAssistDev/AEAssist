using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AEAssist4.Loader.Updater;

internal sealed record UpdateOutcome(bool Applied, string RuntimeRoot, string? ReleaseVersion, string? Error);

// 启动时内容更新编排器：版本索引 → 用户选择 → 版本清单 → 下载/应用 → 由 Plugin 加载 Core。
// 这是 Core 启动前的后台 IO 接缝，因此集中豁免 AEAS0010（线程/取消源）与 AEAS0011（互斥/并发原语）。
[SuppressMessage("AEAssist4", "AEAS0010", Justification = "Loader updates Core content before Core starts; HTTP and file IO run on a background task.")]
[SuppressMessage("AEAssist4", "AEAS0011", Justification = "The update service owns a single background workflow; state is published as immutable snapshots.")]
internal sealed class RuntimeUpdateService : IDisposable
{
    private const string LockFileName = "update.lock";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IFramework _framework;
    private readonly IPluginLog _log;
    private readonly LoaderConfig _config;
    private readonly UpdateLog _updateLog;
    private readonly UpdateStateStore _stateStore;
    private readonly HttpContentClient _client;
    private readonly UpdateInstaller _installer;
    private readonly string _configDirectory;

    private UpdateSnapshot _snapshot;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private FileStream? _lockStream;
    private DateTimeOffset _startedUtc = UpdateClock.UtcNow;
    private long _lastProgressTicks;
    private int _completionRaised;
    private bool _userContinued;
    private bool _disposed;
    private bool _choosing;
    private UpdateVersionCatalog? _catalog;
    private string? _selectedVersion;
    private string? _installedVersion;
    private string? _currentReleaseVersion;
    private readonly Dictionary<string, UpdateManifest> _choiceManifests = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _enabledOptionalModules;

    public RuntimeUpdateService(IDalamudPluginInterface pluginInterface, IFramework framework, IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _framework = framework;
        _log = log;
        _configDirectory = pluginInterface.GetPluginConfigDirectory();
        Directory.CreateDirectory(_configDirectory);

        _config = LoaderConfig.Load(_configDirectory);
#if DEBUG
        // 两种构建共用配置目录。Debug 只加载本地内容，不读取线上版本，也不写入 Release 的默认配置。
        _config.AutoUpdate = false;
#else
        _config.SaveDefaultIfMissing(_configDirectory);
#endif
        Localization = new LoaderLocalization(pluginInterface.UiLanguage);
        _updateLog = new UpdateLog(_configDirectory);
        _stateStore = new UpdateStateStore(_configDirectory);
        _client = new HttpContentClient($"AEAssist4.Loader/{typeof(Plugin).Assembly.GetName().Version}");
        _installer = new UpdateInstaller(_client, _stateStore, _updateLog);
        _snapshot = UpdateSnapshot.Idle with { LogPath = _updateLog.LogPath };
    }

    public event Action<UpdateOutcome>? Completed;

    public LoaderLocalization Localization { get; }

    public UpdateSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public string LogPath => _updateLog.LogPath;

    // 仅在线更新进入检查阶段；本地加载期间保持窗口隐藏，失败仍可显示诊断。
    public void Start()
    {
        if (_disposed)
            return;

        var token = BeginRun();
        _choosing = false;
        _startedUtc = UpdateClock.UtcNow;
        _userContinued = false;
        PublishStage(_config.AutoUpdate ? UpdateStage.Checking : UpdateStage.Idle);
        _runTask = Task.Run(() => FetchVersionsAsync(token), token);
    }

    // 任务只持有所属轮次的令牌，重试或确认版本后不能再读到下一轮的令牌。
    private CancellationToken BeginRun()
    {
        _runCts?.Cancel();
        _runCts?.Dispose();
        _runCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _completionRaised, 0);
        return _runCts.Token;
    }

    public void Retry()
    {
        if (_disposed)
            return;

        Start();
    }

    // 用户在版本列表中切换选择；立即持久化，下次启动默认沿用。
    public void SelectVersion(string version)
    {
        if (_disposed || !_choosing || _catalog is null || !UpdateVersionNumber.TryParse(version, out _))
            return;

        if (!_catalog.TryGet(version, out _))
            return;

        _selectedVersion = version;
        _config.SelectedVersion = version;
        _config.Save(_configDirectory);
        PublishChoosing(ResolveLayout());

        // 选到还没预取过清单的版本时后台补取，只为拿到可选包体积；失败不影响确认流程。
        if (!_choiceManifests.ContainsKey(version) && _runCts is { } run)
        {
            var token = run.Token;
            _ = Task.Run(() => PrefetchChoiceManifestAsync(version, token), token);
        }
    }

    // 用户在版本选择阶段勾选/取消可选内容包；立即持久化，下次启动沿用。
    public void SetOptionalModuleEnabled(string id, bool enabled)
    {
        if (_disposed || !_choosing || string.IsNullOrWhiteSpace(id) || _selectedVersion is null)
            return;

        if (!_choiceManifests.TryGetValue(_selectedVersion, out var manifest)
            || manifest.OptionalModules is not { } entries
            || !entries.Any(entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _enabledOptionalModules ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (enabled)
            _enabledOptionalModules.Add(id);
        else
            _enabledOptionalModules.Remove(id);

        PersistOptionalModuleSelection();
        PublishChoosing(ResolveLayout());
    }

    // 用户确认后：下载选中版本（或直接复用已安装版本），完成时由 Plugin 加载 Core。
    public void ConfirmSelection()
    {
        if (_disposed || !_choosing || _selectedVersion is null || _catalog is null)
            return;

        var version = _selectedVersion;
        _choosing = false;
        var token = BeginRun();
        _startedUtc = UpdateClock.UtcNow;
        PublishStage(UpdateStage.Checking, Localization.Get("updater.preparing"));
        _runTask = Task.Run(() => ApplyVersionAsync(version, token), token);
    }

    public void ContinueWithLocal()
    {
        if (_disposed || !Snapshot.CanContinueWithLocal)
            return;

        _userContinued = true;
        _choosing = false;
        var token = BeginRun();

        var layout = ResolveLayout();
        _ = Task.Run(() =>
        {
            string? localVersion = null;
            try
            {
                var state = _stateStore.Load();
                if (state.PendingApply is not null)
                {
                    PublishStage(UpdateStage.Applying, Localization.Get("updater.rollback"));
                    _installer.Rollback(state, layout);
                }
                localVersion = ResolveInstalledVersion(state, layout);
            }
            catch (Exception ex)
            {
                _updateLog.Warn($"Rollback before continuing with local content failed: {ex.Message}");
            }

            Complete(new UpdateOutcome(false, layout.RuntimeRoot, localVersion, Localization.Get("updater.cancelled")), token);
        });
    }

    public void ConfirmCoreLoaded()
    {
        try
        {
            var state = _stateStore.Load();
            _installer.ConfirmCoreLoaded(state, _config.KeepBackupsDays);
            UpdateInstaller.CleanupTemporaryFiles(ResolveLayout());
        }
        catch (Exception ex)
        {
            _updateLog.Warn($"Post-load cleanup failed: {ex.Message}");
        }
    }

    // Core 加载失败（刚应用过更新）时由 Plugin 调用：恢复备份后重新加载。
    public void RollbackAndRetry(Action<string?> onDone)
    {
        _ = Task.Run(() =>
        {
            string? restoredVersion = null;
            try
            {
                var state = _stateStore.Load();
                var layout = ResolveLayout();
                PublishStage(UpdateStage.Applying, Localization.Get("updater.rollback"));
                if (_installer.Rollback(state, layout))
                    restoredVersion = ResolveInstalledVersion(state, layout);
            }
            catch (Exception ex)
            {
                _updateLog.Error($"Rollback failed: {ex}");
            }

            _framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    onDone(restoredVersion);
                }
                catch (Exception ex)
                {
                    _log.Error($"Reload after rollback failed: {ex}");
                }
            });
        });
    }

    public void ReportCoreLoadFailure(string message)
    {
        PublishFailed(message, canContinueWithLocal: false);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _runCts?.Cancel();
        _runCts?.Dispose();
        _lockStream?.Dispose();
        _lockStream = null;
        _client.Dispose();
    }

    private async Task FetchVersionsAsync(CancellationToken cancellationToken)
    {
        var layout = ResolveLayout();

        try
        {
            if (!_config.AutoUpdate)
            {
                _updateLog.Info("Version selection is disabled; loading the installed content.");
#if DEBUG
                string? localVersion = null;
#else
                var localVersion = ResolveInstalledVersion(_stateStore.Load(), layout);
#endif
                Complete(new UpdateOutcome(false, layout.RuntimeRoot, localVersion, Localization.Get("updater.disabled")), cancellationToken);
                return;
            }

            if (!_config.TryGetIndexUri(out var indexUri, out var uriError) || indexUri is null)
            {
                Fail(new UpdateException(uriError ?? "Invalid version index URL."), layout);
                return;
            }

            if (!await AcquireLockAsync(cancellationToken).ConfigureAwait(false))
            {
                Fail(new UpdateException(Localization.Get("updater.busy")), layout);
                return;
            }

            try
            {
                var state = _stateStore.Load();
                if (state.PendingApply is not null)
                {
                    _updateLog.Warn("Found an interrupted apply; rolling back before fetching versions.");
                    PublishStage(UpdateStage.Applying, Localization.Get("updater.rollback"));
                    if (!_installer.Rollback(state, layout))
                    {
                        Fail(new UpdateException(Localization.Get("updater.rollbackFailed")), layout);
                        return;
                    }
                }

                _installedVersion = state.ReleaseVersion;
                var fetch = await _client.GetManifestAsync(indexUri, null, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (fetch.Body is null)
                {
                    Fail(new UpdateException("Version index response did not include a body."), layout);
                    return;
                }

                if (!UpdateVersionCatalog.TryParse(fetch.Body, out var catalog, out var catalogError) || catalog is null)
                {
                    Fail(new UpdateException(catalogError ?? "Invalid versions.json."), layout);
                    return;
                }

                _catalog = catalog;
                _selectedVersion = ResolvePreferredVersion(catalog);
                _choosing = true;
                PublishChoosing(layout);

                // 预取清单让可选包体积在版本选择窗口立即可见；失败时窗口只显示版本列表。
                if (_selectedVersion is not null)
                {
                    var preferred = _selectedVersion;
                    _ = Task.Run(() => PrefetchChoiceManifestAsync(preferred, cancellationToken), cancellationToken);
                }
            }
            finally
            {
                ReleaseLock();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 被新的选择/重试或插件卸载取消：由新流程接管。
        }
        catch (Exception ex)
        {
            Fail(ex, layout);
        }
    }

    private async Task ApplyVersionAsync(string version, CancellationToken cancellationToken)
    {
        var layout = ResolveLayout();

        try
        {
            if (_catalog is null || !_catalog.TryGet(version, out var versionInfo) || versionInfo is null)
            {
                Fail(new UpdateException($"Version '{version}' is not in versions.json."), layout);
                return;
            }

            if (!_config.TryGetIndexUri(out var indexUri, out var uriError) || indexUri is null)
            {
                Fail(new UpdateException(uriError ?? "Invalid version index URL."), layout);
                return;
            }

            if (!await AcquireLockAsync(cancellationToken).ConfigureAwait(false))
            {
                Fail(new UpdateException(Localization.Get("updater.busy")), layout);
                return;
            }

            try
            {
                var state = _stateStore.Load();
                if (state.PendingApply is not null)
                {
                    _updateLog.Warn("Found an interrupted apply; rolling back before applying the selected version.");
                    PublishStage(UpdateStage.Applying, Localization.Get("updater.rollback"));
                    if (!_installer.Rollback(state, layout))
                    {
                        Fail(new UpdateException(Localization.Get("updater.rollbackFailed")), layout);
                        return;
                    }
                }

                _installedVersion = state.ReleaseVersion;
                var indexBaseUri = new Uri(indexUri, "./");
                var manifestUri = new Uri(indexBaseUri, version + "/manifest.json");
                _currentReleaseVersion = version;

                var fetch = await _client.GetManifestAsync(manifestUri, null, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (fetch.Body is null)
                {
                    Fail(new UpdateException("Version manifest response did not include a body."), layout);
                    return;
                }

                if (!UpdateManifestParser.TryParse(fetch.Body, out var manifest, out var manifestError) || manifest is null)
                {
                    Fail(new UpdateException(manifestError ?? "Invalid manifest."), layout);
                    return;
                }

                if (!string.Equals(manifest.ReleaseVersion, version, StringComparison.Ordinal))
                {
                    Fail(new UpdateException($"Version manifest declares '{manifest.ReleaseVersion}', expected '{version}'."), layout);
                    return;
                }

                var versionError = UpdateManifestParser.ValidateMinLoaderVersion(manifest.MinLoaderVersion);
                if (versionError is not null)
                    _updateLog.Warn(versionError);

                var currentVersion = typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
                if (Version.TryParse(manifest.MinLoaderVersion, out var minimum)
                    && minimum.CompareTo(currentVersion) > 0)
                {
                    Fail(
                        new UpdateException($"{Localization.Get("updater.minLoader")} {minimum} (current {currentVersion})."),
                        layout);
                    return;
                }

                var plan = UpdatePlanner.Create(manifest, layout, state, enabledOptionalModules: ResolveEnabledOptionalModules(manifest, layout));
                plan.ManifestETag = fetch.ETag;

                _choiceManifests[version] = manifest;
                state.EnabledOptionalModules = [.. (_enabledOptionalModules ?? [])];

                foreach (var skipped in plan.SkippedOptionalModules)
                    _updateLog.Info($"Skipping optional module '{skipped}' (not selected).");

                foreach (var skipped in plan.SkippedExternalAcrPackages)
                    _updateLog.Info($"Skipping externally managed ACR package '{skipped}'.");

                if (plan.IsEmpty && string.Equals(state.ReleaseVersion, version, StringComparison.Ordinal) && CoreExists(layout))
                {
                    _updateLog.Info($"Selected release {version} is already installed.");
                    Complete(new UpdateOutcome(false, layout.RuntimeRoot, version, null), cancellationToken);
                    return;
                }

                if (plan.IsEmpty)
                {
                    ApplyNoOpState(plan, state, layout);
                    _updateLog.Info($"Content is current (release {version}).");
                    Complete(new UpdateOutcome(false, layout.RuntimeRoot, version, null), cancellationToken);
                    return;
                }

                _updateLog.Info(
                    $"Updating to release {version}: " +
                    $"{plan.ToDownload.Count} download(s), {plan.StaleManagedFiles.Count} stale file(s), " +
                    $"{plan.DownloadBytes} byte(s).");

                var fileBaseUri = new Uri(indexBaseUri, version + "/");
                var progress = new Progress<UpdateProgress>(value => OnProgress(value, cancellationToken));
                var result = await _installer
                    .ApplyAsync(plan, state, _config, fileBaseUri, progress, cancellationToken)
                    .ConfigureAwait(false);

                _updateLog.Info(
                    $"Applied release {version}: " +
                    $"{result.DownloadedFiles} downloaded, {result.DeletedFiles} deleted.");

                Complete(new UpdateOutcome(true, layout.RuntimeRoot, version, null), cancellationToken);
            }
            finally
            {
                ReleaseLock();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 被新的选择/重试或插件卸载取消：已下载的临时文件与 pendingApply 由下一次运行清理或回滚。
        }
        catch (Exception ex)
        {
            Fail(ex, layout);
        }
    }

    private static string ResolvePreferredVersion(UpdateVersionCatalog catalog) => catalog.Latest;

    // 版本选择阶段预取清单，仅用于展示可选内容包的体积与文件数。
    private async Task PrefetchChoiceManifestAsync(string version, CancellationToken cancellationToken)
    {
        try
        {
            if (!_config.TryGetIndexUri(out var indexUri, out _) || indexUri is null)
                return;

            var manifestUri = new Uri(new Uri(indexUri, "./"), version + "/manifest.json");
            var fetch = await _client.GetManifestAsync(manifestUri, null, cancellationToken).ConfigureAwait(false);
            if (fetch.Body is null)
            {
                _updateLog.Warn($"Could not prefetch manifest for {version}: empty body");
                return;
            }

            if (!UpdateManifestParser.TryParse(fetch.Body, out var manifest, out var manifestError) || manifest is null)
            {
                _updateLog.Warn($"Could not prefetch manifest for {version}: {manifestError ?? "invalid manifest"}");
                return;
            }

            if (!string.Equals(manifest.ReleaseVersion, version, StringComparison.Ordinal))
                return;

            await _framework.RunOnFrameworkThread(() =>
            {
                if (cancellationToken.IsCancellationRequested || !_choosing)
                    return;

                _choiceManifests[version] = manifest;
                if (string.Equals(_selectedVersion, version, StringComparison.Ordinal))
                    PublishChoosing(ResolveLayout());
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 退出选择阶段后放弃预取。
        }
        catch (Exception ex)
        {
            _updateLog.Warn($"Prefetching manifest for {version} failed: {ex.Message}");
        }
    }

    // 已勾选集合：优先用内存中选择，其次用持久化选择，最后按「本地已安装或清单默认值」迁移一次。
    private HashSet<string> ResolveEnabledOptionalModules(UpdateManifest manifest, RuntimeLayoutSnapshot layout)
    {
        if (_enabledOptionalModules is not null)
            return _enabledOptionalModules;

        var state = _stateStore.Load();
        if (state.EnabledOptionalModules is { } persisted)
        {
            _enabledOptionalModules = new HashSet<string>(persisted, StringComparer.OrdinalIgnoreCase);
            return _enabledOptionalModules;
        }

        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in manifest.OptionalModules ?? [])
        {
            if (module.DefaultSelected || HasInstalledFileForModule(manifest, layout, module.Id))
                enabled.Add(module.Id);
        }

        _enabledOptionalModules = enabled;

        // 迁移结果立即落盘，避免旧版本 Content 被反复判定为“新用户”。
        state.EnabledOptionalModules = [.. enabled];
        _stateStore.Save(state);
        _updateLog.Info($"Initialized optional modules: {string.Join(", ", enabled)}");
        return enabled;
    }

    // 判断某可选包是否已在本地安装过文件（迁移时保留老用户已有的内容）。
    private static bool HasInstalledFileForModule(UpdateManifest manifest, RuntimeLayoutSnapshot layout, string moduleId)
    {
        foreach (var file in manifest.Files)
        {
            var module = file.Module ?? UpdatePathRules.GetModuleForPath(file.Path);
            if (!string.Equals(module, moduleId, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                if (File.Exists(UpdatePlanner.MapTarget(layout, file.Path)))
                    return true;
            }
            catch (ArgumentException)
            {
                // 清单路径非法会由校验拦下；这里只是探测，忽略即可。
            }
        }

        return false;
    }

    private void PersistOptionalModuleSelection()
    {
        try
        {
            var state = _stateStore.Load();
            state.EnabledOptionalModules = _enabledOptionalModules is null ? null : [.. _enabledOptionalModules];
            _stateStore.Save(state);
        }
        catch (Exception ex)
        {
            _updateLog.Warn($"Persisting optional module selection failed: {ex.Message}");
        }
    }

    private bool IsOptionalModuleSelected(UpdateOptionalModuleEntry entry) =>
        _enabledOptionalModules is null ? entry.DefaultSelected : _enabledOptionalModules.Contains(entry.Id);


    private void PublishChoosing(RuntimeLayoutSnapshot layout)
    {
        if (_catalog is null || _selectedVersion is null)
            return;

        var options = _catalog.Versions
            .Select(item => new UpdateVersionOption(
                item.Version,
                string.Equals(item.Version, _catalog.Latest, StringComparison.Ordinal),
                string.Equals(item.Version, _installedVersion, StringComparison.Ordinal),
                item.FileCount,
                item.TotalBytes))
            .ToList();

        var optionalModules = _choiceManifests.TryGetValue(_selectedVersion, out var choiceManifest)
            && choiceManifest.OptionalModules is { } entries
            ? entries.Select(entry => new UpdateOptionalModuleOption(
                entry.Id,
                entry.DisplayKey,
                IsOptionalModuleSelected(entry),
                entry.FileCount,
                entry.SizeBytes)).ToList()
            : [];

        Publish(new UpdateSnapshot
        {
            Stage = UpdateStage.Choosing,
            Versions = options,
            OptionalModules = optionalModules,
            SelectedVersion = _selectedVersion,
            ReleaseVersion = _installedVersion,
            CanContinueWithLocal = CoreExists(layout),
            StartedUtc = _startedUtc,
            LogPath = _updateLog.LogPath,
        });
    }

    private void ApplyNoOpState(UpdatePlan plan, UpdateState state, RuntimeLayoutSnapshot layout)
    {
        foreach (var pair in plan.LocalFiles)
            state.LocalFiles[pair.Key] = pair.Value;

        state.ReleaseVersion = plan.Manifest.ReleaseVersion ?? state.ReleaseVersion;
        state.ReleaseId = plan.Manifest.ReleaseId ?? state.ReleaseId;
        state.ManifestETag = plan.ManifestETag;
        state.RuntimeRoot = layout.RuntimeRoot;
        state.ManagedFiles = [.. plan.EffectivePaths];
        state.LastUpdatedUtc = UpdateClock.UtcNow;
        _stateStore.Save(state);
    }

    private async Task<bool> AcquireLockAsync(CancellationToken cancellationToken)
    {
        var lockPath = Path.Combine(_configDirectory, LockFileName);
        var deadline = UpdateClock.UtcDateTime.AddMinutes(5);

        while (UpdateClock.UtcDateTime < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _lockStream = new FileStream(
                    lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    options: FileOptions.DeleteOnClose);
                return true;
            }
            catch (IOException)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        return false;
    }

    private void ReleaseLock()
    {
        try
        {
            _lockStream?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 文件锁释放失败不影响后续启动。
        }
        finally
        {
            _lockStream = null;
        }
    }

    // 本地包与在线安装可能共用配置目录；仅当实际 Core 匹配安装记录时才采用其版本。
    internal static string? ResolveInstalledVersion(UpdateState state, RuntimeLayoutSnapshot layout)
    {
        if (!UpdateVersionNumber.TryParse(state.ReleaseVersion, out _) || state.PendingApply is not null
            || !string.Equals(state.RuntimeRoot, layout.RuntimeRoot, StringComparison.OrdinalIgnoreCase)
            || !state.LocalFiles.TryGetValue("Core/AEAssist4.dll", out var stamp) || stamp is null)
            return null;

        var path = Path.Combine(layout.CoreDirectory, "AEAssist4.dll");
        return FileHashing.Matches(path, stamp.Size, stamp.Sha256) ? state.ReleaseVersion : null;
    }

    private RuntimeLayoutSnapshot ResolveLayout()
    {
        var loaderDirectory = _pluginInterface.AssemblyLocation.Directory?.FullName;
        return RuntimeLayout.Resolve(loaderDirectory, _configDirectory);
    }

    private static bool CoreExists(RuntimeLayoutSnapshot layout) =>
        RuntimeLayout.HasInstalledCore(layout.RuntimeRoot);

    private void OnProgress(UpdateProgress progress, CancellationToken cancellationToken)
    {
        if (_disposed || _userContinued || cancellationToken.IsCancellationRequested
            || Snapshot.Stage is UpdateStage.Completed or UpdateStage.Failed)
            return;

        var now = UpdateClock.UtcDateTime.Ticks;
        if (progress.Stage == UpdateStage.Downloading)
        {
            var last = Interlocked.Read(ref _lastProgressTicks);
            if (now - last < TimeSpan.FromMilliseconds(150).Ticks)
                return;

            Interlocked.Exchange(ref _lastProgressTicks, now);
        }

        var snapshot = new UpdateSnapshot
        {
            Stage = progress.Stage,
            ReleaseVersion = _currentReleaseVersion,
            CurrentFile = progress.CurrentFile,
            CompletedFiles = progress.CompletedFiles,
            TotalFiles = progress.TotalFiles,
            CompletedBytes = progress.CompletedBytes,
            TotalBytes = progress.TotalBytes,
            CanContinueWithLocal = CoreExists(ResolveLayout()),
            StartedUtc = _startedUtc,
            LogPath = _updateLog.LogPath,
        };

        Publish(snapshot);
    }

    private void PublishStage(UpdateStage stage, string? message = null)
    {
        Publish(new UpdateSnapshot
        {
            Stage = stage,
            Message = message,
            StartedUtc = _startedUtc,
            LogPath = _updateLog.LogPath,
        });
    }

    private void Publish(UpdateSnapshot snapshot)
    {
        // 不可变快照可直接发布，避免排队的旧阶段在 Completed 之后才覆盖 UI 状态。
        Volatile.Write(ref _snapshot, snapshot);
    }

    private void Fail(Exception exception, RuntimeLayoutSnapshot layout)
    {
        if (_disposed || _userContinued)
            return;

        _updateLog.Error(exception.ToString());
        _log.Warning($"AEAssist4 update failed: {exception.Message}");

        PublishFailed(exception.Message, CoreExists(layout));
    }

    private void PublishFailed(string message, bool canContinueWithLocal)
    {
        var versions = _catalog is null
            ? Snapshot.Versions
            : _catalog.Versions
                .Select(item => new UpdateVersionOption(
                    item.Version,
                    string.Equals(item.Version, _catalog.Latest, StringComparison.Ordinal),
                    string.Equals(item.Version, _installedVersion, StringComparison.Ordinal),
                    item.FileCount,
                    item.TotalBytes))
                .ToList();

        Publish(new UpdateSnapshot
        {
            Stage = UpdateStage.Failed,
            ReleaseVersion = _installedVersion,
            SelectedVersion = _selectedVersion,
            Versions = versions,
            Error = message,
            CanContinueWithLocal = canContinueWithLocal,
            CanRetry = true,
            StartedUtc = _startedUtc,
            LogPath = _updateLog.LogPath,
        });
    }

    private void Complete(UpdateOutcome outcome, CancellationToken cancellationToken)
    {
        var snapshot = new UpdateSnapshot
        {
            Stage = UpdateStage.Completed,
            ReleaseVersion = outcome.ReleaseVersion,
            StartedUtc = _startedUtc,
            LogPath = _updateLog.LogPath,
        };

        _framework.RunOnFrameworkThread(() =>
        {
            // 排队期间可能已经重试或卸载，旧回调不能发布结果或占用新一轮的完成标记。
            if (cancellationToken.IsCancellationRequested || Interlocked.Exchange(ref _completionRaised, 1) == 1)
                return;
            Publish(snapshot);
            Completed?.Invoke(outcome);
        });
    }
}
