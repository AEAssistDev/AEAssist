using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using Dalamud.Plugin;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.CombatRoutine.Repository;

/// <summary>
/// 外部 ACR 仓库管理服务：负责用户仓库列表持久化、后台探查 <c>acr-repo.json</c>、
/// Release/zip/散文件按需下载与安装、本地版本比对以及热重载/卸载联动。
/// </summary>
[Service]
[SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "Background repository probing and package downloads run off the framework thread; UI reads immutable snapshots.")]
[SuppressMessage("AEAssist4", "AEAS0008",
    Justification = "Repository status snapshots record wall-clock UTC timestamps for UI status display.")]
public sealed class AcrRepositoryService : IDisposable
{
    private const int MaxHttpResponseBytes = 64 * 1024 * 1024;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly RotationManager _rotationManager;
    private readonly FrameworkDispatcher? _dispatcher;
    private readonly Action<string>? _reloadOverride;
    private readonly Func<string, bool>? _unloadOverride;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _shutdown = new();
    private AcrRepositorySnapshot _snapshot = AcrRepositorySnapshot.Empty;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public AcrRepositoryService(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        RotationManager rotationManager,
        FrameworkDispatcher dispatcher)
        : this(configuration, pluginInterface, rotationManager, dispatcher, CreateDefaultHandler(), null, null)
    {
    }

    internal AcrRepositoryService(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        RotationManager rotationManager,
        HttpMessageHandler handler,
        Action<string>? reloadOverride = null,
        Func<string, bool>? unloadOverride = null)
        : this(configuration, pluginInterface, rotationManager, null, handler, reloadOverride, unloadOverride)
    {
    }

    private AcrRepositoryService(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        RotationManager rotationManager,
        FrameworkDispatcher? dispatcher,
        HttpMessageHandler handler,
        Action<string>? reloadOverride,
        Func<string, bool>? unloadOverride)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _rotationManager = rotationManager;
        _dispatcher = dispatcher;
        _reloadOverride = reloadOverride;
        _unloadOverride = unloadOverride;
        _http = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxHttpResponseBytes,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AEAssist4/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/octet-stream, */*");

        SyncSourcesFromConfiguration();
        RefreshInstalledSnapshot();
    }

    /// <summary>当前仓库、已安装元数据与操作状态的不可变快照。</summary>
    public AcrRepositorySnapshot Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>添加一条外部 ACR 仓库源并立即在后台发起清单探查。</summary>
    public bool AddSource(string rawUrl, string? label, out string? error)
    {
        if (!AcrRepositoryUrlResolver.TryParse(rawUrl, out var location, out error))
            return false;

        var normalizedUrl = location!.NormalizedInputUrl;
        var entries = _configuration.CombatRoutine.ExternalAcrSources;
        if (entries.Any(e => string.Equals(e.Url, normalizedUrl, StringComparison.OrdinalIgnoreCase)))
        {
            error = "Repository URL is already configured.";
            return false;
        }

        var displayLabel = string.IsNullOrWhiteSpace(label) ? BuildDefaultLabel(location) : label.Trim();
        entries.Add(new ExternalAcrSourceEntry
        {
            Url = normalizedUrl,
            Label = displayLabel,
            Enabled = true,
        });
        _configuration.Save(_pluginInterface);

        SyncSourcesFromConfiguration();
        ProbeSource(normalizedUrl);
        error = null;
        return true;
    }

    /// <summary>移除指定外部 ACR 仓库源（不自动删除已安装的本地 ACR 目录）。</summary>
    public bool RemoveSource(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        var entries = _configuration.CombatRoutine.ExternalAcrSources;
        var removed = entries.RemoveAll(e => string.Equals(e.Url, url, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
            return false;

        _configuration.Save(_pluginInterface);
        SyncSourcesFromConfiguration();
        return true;
    }

    /// <summary>刷新本地 <c>ACR/</c> 目录的已安装元数据快照。</summary>
    public void RefreshInstalledSnapshot()
    {
        var installed = AcrPackageInstaller.ScanInstalledMetadata(_rotationManager.AcrRootDirectory);
        UpdateSnapshot(current => current with { InstalledByFolder = installed });
    }

    /// <summary>触发单个仓库源的后台清单探查。</summary>
    public void ProbeSource(string url)
    {
        if (_disposed || string.IsNullOrWhiteSpace(url))
            return;

        _ = Task.Run(() => ProbeSourceAsync(url, _shutdown.Token));
    }

    /// <summary>触发全部启用仓库源的后台清单探查与本地已安装包扫描。</summary>
    public void ProbeAllSources()
    {
        if (_disposed)
            return;

        RefreshInstalledSnapshot();
        var sources = Snapshot.Sources;
        foreach (var source in sources)
        {
            if (source.Enabled)
                ProbeSource(source.Url);
        }
    }

    /// <summary>后台下载并安装（或更新）指定仓库源中的 ACR 包，成功后自动触发热重载。</summary>
    public void InstallPackage(string sourceUrl, string folderName)
    {
        if (_disposed || string.IsNullOrWhiteSpace(sourceUrl) || string.IsNullOrWhiteSpace(folderName))
            return;

        _ = Task.Run(() => InstallPackageAsync(sourceUrl, folderName, _shutdown.Token));
    }

    /// <summary>卸载并删除本地 <c>ACR/&lt;folderName&gt;/</c> 目录。</summary>
    public bool UninstallPackage(string folderName)
    {
        if (!AcrRepositoryManifest.IsValidFolderName(folderName))
            return false;

        SetPackageOperation(folderName, AcrPackageOperationState.Uninstalling, null);
        var unloaded = _unloadOverride is not null
            ? _unloadOverride(folderName)
            : _rotationManager.Unload(folderName);

        if (!unloaded)
        {
            SetPackageOperation(folderName, AcrPackageOperationState.Failed, "Active rotation session is still closing; try again.");
            return false;
        }

        try
        {
            AcrPackageInstaller.UninstallFolder(_rotationManager.AcrRootDirectory, folderName);
            RefreshInstalledSnapshot();
            SetPackageOperation(folderName, AcrPackageOperationState.Succeeded, null);
            CoreLogger.Info($"Uninstalled external ACR package '{folderName}'.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetPackageOperation(folderName, AcrPackageOperationState.Failed, ex.Message);
            CoreLogger.Warning($"Failed to uninstall external ACR '{folderName}': {ex.Message}");
            return false;
        }
    }

    internal async Task<bool> ProbeSourceAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!AcrRepositoryUrlResolver.TryParse(url, out var location, out var parseError))
        {
            UpdateSourceState(url, AcrSourceProbeState.Failed, null, null, parseError);
            return false;
        }

        UpdateSourceState(url, AcrSourceProbeState.Probing, null, null, null);

        var candidates = AcrRepositoryUrlResolver.BuildManifestProbeCandidates(location!);
        string? lastError = null;

        foreach (var candidate in candidates)
        {
            try
            {
                Uri manifestUri;
                if (candidate.IsGiteeLatestReleaseApi)
                {
                    var releaseJson = await FetchBytesAsync(candidate.Uri, cancellationToken).ConfigureAwait(false);
                    if (!AcrRepositoryUrlResolver.TryExtractGiteeReleaseAssetUrl(releaseJson, "acr-repo.json", out var resolvedAsset))
                    {
                        lastError = "Latest Gitee release does not contain acr-repo.json asset.";
                        continue;
                    }
                    manifestUri = resolvedAsset!;
                }
                else
                {
                    manifestUri = candidate.Uri;
                }

                var manifestBytes = await FetchBytesAsync(manifestUri, cancellationToken).ConfigureAwait(false);
                if (!AcrRepositoryManifest.TryParse(manifestBytes, out var manifest, out var manifestError))
                {
                    lastError = manifestError;
                    continue;
                }

                UpdateSourceState(url, AcrSourceProbeState.Ready, manifest, manifestUri, null);
                return true;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsTransientOrFormatError(ex))
            {
                lastError = ex.Message;
            }
        }

        UpdateSourceState(url, AcrSourceProbeState.Failed, null, null, lastError ?? "Failed to locate acr-repo.json.");
        return false;
    }

    internal async Task<bool> InstallPackageAsync(string sourceUrl, string folderName, CancellationToken cancellationToken = default)
    {
        var source = Snapshot.Sources.FirstOrDefault(s => string.Equals(s.Url, sourceUrl, StringComparison.OrdinalIgnoreCase));
        if (source?.Manifest is null || source.ResolvedManifestUri is null)
        {
            SetPackageOperation(folderName, AcrPackageOperationState.Failed, "Repository manifest is not loaded; refresh source first.");
            return false;
        }

        var package = source.Manifest.Packages.FirstOrDefault(p => string.Equals(p.FolderName, folderName, StringComparison.OrdinalIgnoreCase));
        if (package is null)
        {
            SetPackageOperation(folderName, AcrPackageOperationState.Failed, $"Package '{folderName}' was not found in repository manifest.");
            return false;
        }

        if (!AcrRepositoryManifest.IsContractCompatible(package.ContractVersion))
        {
            SetPackageOperation(
                folderName,
                AcrPackageOperationState.Failed,
                $"Incompatible contractVersion {package.ContractVersion}.");
            return false;
        }

        if (!AcrRepositoryUrlResolver.TryParse(source.Url, out var location, out var urlError))
        {
            SetPackageOperation(folderName, AcrPackageOperationState.Failed, urlError);
            return false;
        }

        SetPackageOperation(folderName, AcrPackageOperationState.Downloading, null);

        var acrRoot = _rotationManager.AcrRootDirectory;
        var stagingRoot = Path.Combine(acrRoot, ".staging");
        var stagingDir = Path.Combine(stagingRoot, $"{package.FolderName}-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(stagingRoot);

            string? zipSha256 = null;
            var staged = false;
            string? lastError = null;

            var zipCandidates = AcrRepositoryUrlResolver.BuildPackageZipCandidates(location!, source.ResolvedManifestUri, package);
            foreach (var candidate in zipCandidates)
            {
                try
                {
                    var downloadUri = candidate.Uri;
                    if (candidate.IsGiteeLatestReleaseApi)
                    {
                        var releaseJson = await FetchBytesAsync(downloadUri, cancellationToken).ConfigureAwait(false);
                        if (!AcrRepositoryUrlResolver.TryExtractGiteeReleaseAssetUrl(releaseJson, candidate.AssetName ?? string.Empty, out var resolvedAsset))
                        {
                            lastError = $"Latest Gitee release does not contain asset '{candidate.AssetName}'.";
                            continue;
                        }
                        downloadUri = resolvedAsset!;
                    }

                    var zipBytes = await FetchBytesAsync(downloadUri, cancellationToken).ConfigureAwait(false);
                    if (!AcrPackageInstaller.VerifySha256(zipBytes, package.Sha256))
                    {
                        lastError = "SHA-256 verification failed for downloaded package archive.";
                        continue;
                    }

                    SetPackageOperation(folderName, AcrPackageOperationState.Installing, null);
                    if (!AcrPackageInstaller.TryStageFromZip(zipBytes, package.FolderName, stagingDir, out var stageError))
                    {
                        lastError = stageError;
                        continue;
                    }

                    zipSha256 = package.Sha256;
                    staged = true;
                    break;
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsTransientOrFormatError(ex))
                {
                    lastError = ex.Message;
                }
            }

            if (!staged && package.Files.Count > 0)
            {
                try
                {
                    var downloadedFiles = new List<(string RelativePath, byte[] Bytes)>(package.Files.Count);
                    foreach (var fileEntry in package.Files)
                    {
                        if (!AcrRepositoryUrlResolver.TryResolvePackageFileUri(source.ResolvedManifestUri, fileEntry, out var fileUri))
                            throw new InvalidDataException($"Invalid file URL for '{fileEntry.Path}'.");

                        var fileBytes = await FetchBytesAsync(fileUri!, cancellationToken).ConfigureAwait(false);
                        if (!AcrPackageInstaller.VerifySha256(fileBytes, fileEntry.Sha256))
                            throw new InvalidDataException($"SHA-256 verification failed for '{fileEntry.Path}'.");

                        downloadedFiles.Add((fileEntry.Path, fileBytes));
                    }

                    SetPackageOperation(folderName, AcrPackageOperationState.Installing, null);
                    if (!AcrPackageInstaller.TryStageFromFiles(downloadedFiles, package.FolderName, stagingDir, out var stageError))
                    {
                        lastError = stageError;
                    }
                    else
                    {
                        staged = true;
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsTransientOrFormatError(ex))
                {
                    lastError = ex.Message;
                }
            }

            if (!staged)
            {
                SetPackageOperation(folderName, AcrPackageOperationState.Failed, lastError ?? "Failed to download or stage ACR package.");
                return false;
            }

            var metadata = new AcrInstalledMetadata(
                package.FolderName,
                package.PackageId,
                package.Version,
                source.Url,
                zipSha256,
                package.ContractVersion,
                TimeProvider.System.GetUtcNow());

            AcrPackageInstaller.CommitStagedFolder(acrRoot, package.FolderName, stagingDir, metadata);
            RefreshInstalledSnapshot();
            SetPackageOperation(folderName, AcrPackageOperationState.Succeeded, null);

            if (_reloadOverride is not null)
                _reloadOverride(package.FolderName);
            else
                _dispatcher?.Post(() => _rotationManager.Reload(package.FolderName));

            CoreLogger.Info($"Installed external ACR package '{package.FolderName}' (version={package.Version ?? "-"}) from {source.Url}.");
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            SetPackageOperation(folderName, AcrPackageOperationState.Failed, ex.Message);
            CoreLogger.Warning($"Failed to install external ACR '{package.FolderName}': {ex.Message}");
            return false;
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _shutdown.Cancel();
        _shutdown.Dispose();
        _http.Dispose();
    }

    private async Task<byte[]> FetchBytesAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private void SyncSourcesFromConfiguration()
    {
        var configured = _configuration.CombatRoutine.ExternalAcrSources;
        UpdateSnapshot(current =>
        {
            var existingByUrl = current.Sources.ToDictionary(s => s.Url, StringComparer.OrdinalIgnoreCase);
            var nextSources = new List<AcrSourceSnapshot>(configured.Count);
            foreach (var entry in configured)
            {
                if (string.IsNullOrWhiteSpace(entry.Url))
                    continue;

                if (existingByUrl.TryGetValue(entry.Url, out var existing))
                {
                    nextSources.Add(existing with
                    {
                        Label = string.IsNullOrWhiteSpace(entry.Label) ? existing.Label : entry.Label,
                        Enabled = entry.Enabled,
                    });
                }
                else
                {
                    var label = string.IsNullOrWhiteSpace(entry.Label) ? entry.Url : entry.Label;
                    nextSources.Add(new AcrSourceSnapshot(
                        entry.Url,
                        label,
                        entry.Enabled,
                        AcrSourceProbeState.Idle,
                        Manifest: null,
                        ResolvedManifestUri: null,
                        Error: null,
                        LastProbedAtUtc: null));
                }
            }

            return current with { Sources = nextSources };
        });
    }

    private void UpdateSourceState(
        string url,
        AcrSourceProbeState state,
        AcrRepositoryManifest? manifest,
        Uri? resolvedManifestUri,
        string? error)
    {
        var now = TimeProvider.System.GetUtcNow();
        UpdateSnapshot(current =>
        {
            var next = new List<AcrSourceSnapshot>(current.Sources.Count);
            foreach (var item in current.Sources)
            {
                if (string.Equals(item.Url, url, StringComparison.OrdinalIgnoreCase))
                {
                    next.Add(item with
                    {
                        State = state,
                        Manifest = state == AcrSourceProbeState.Ready ? manifest : state == AcrSourceProbeState.Probing ? item.Manifest : null,
                        ResolvedManifestUri = state == AcrSourceProbeState.Ready ? resolvedManifestUri : state == AcrSourceProbeState.Probing ? item.ResolvedManifestUri : null,
                        Error = error,
                        LastProbedAtUtc = state is AcrSourceProbeState.Ready or AcrSourceProbeState.Failed ? now : item.LastProbedAtUtc,
                    });
                }
                else
                {
                    next.Add(item);
                }
            }
            return current with { Sources = next };
        });
    }

    private void SetPackageOperation(string folderName, AcrPackageOperationState state, string? error)
    {
        var now = TimeProvider.System.GetUtcNow();
        UpdateSnapshot(current =>
        {
            var next = new Dictionary<string, AcrPackageOperationStatus>(current.OperationsByFolder, StringComparer.OrdinalIgnoreCase)
            {
                [folderName] = new AcrPackageOperationStatus(state, error, now),
            };
            return current with { OperationsByFolder = next };
        });
    }

    private void UpdateSnapshot(Func<AcrRepositorySnapshot, AcrRepositorySnapshot> transform)
    {
        while (true)
        {
            var observed = Volatile.Read(ref _snapshot);
            var updated = transform(observed);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _snapshot, updated, observed), observed))
                return;
        }
    }

    private static string BuildDefaultLabel(AcrRepositoryLocation location) =>
        location.Provider is AcrRepositoryProvider.GitHub or AcrRepositoryProvider.Gitee
            ? $"{location.Owner}/{location.Repo}"
            : location.NormalizedInputUrl;

    private static bool IsTransientOrFormatError(Exception ex) =>
        ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException;

    private static HttpMessageHandler CreateDefaultHandler() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        AllowAutoRedirect = true,
    };

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
