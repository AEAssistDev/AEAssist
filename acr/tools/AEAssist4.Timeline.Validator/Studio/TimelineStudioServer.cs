using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Validation;

namespace AEAssist4.Timeline.Validator.Studio;

/// <summary>
/// 本地时间轴可视化编辑器（Timeline Studio）嵌入式 HTTP 服务：
/// 严格绑定 <c>127.0.0.1</c> 回环地址，投递模块化静态前端资源（<c>/</c>、<c>/assets/*</c>）与
/// <c>/api/state</c>、<c>/api/load</c>、<c>/api/compute-hash</c>、<c>/api/validate</c>（L1–L5）、<c>/api/save</c> 接口，
/// 并委托 <see cref="StudioPathGuard"/> 与 <see cref="StudioWorkspaceDiscovery"/> 执行安全校验与工作区管理。
/// </summary>
public sealed class TimelineStudioServer : IAsyncDisposable, IDisposable
{
    private static readonly JsonSerializerOptions ApiJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ReportJsonOptions = ValidationReportSerializer.JsonOptions;

    private readonly TimelineStudioOptions _options;
    private readonly StudioWorkspaceDiscovery _discovery;
    private readonly StudioPathGuard _pathGuard;
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _validatorGate = new(1, 1);
    private readonly ConcurrentDictionary<int, Task> _inFlightRequests = new();
    private readonly object _stateLock = new();

    private string? _currentEncounterPath;
    private string? _currentJobPath;
    private Task? _acceptLoopTask;
    private int _nextRequestId;
    private int _disposed;

    /// <summary>Studio 实际绑定的本地回环根 URI（始终为 <c>http://127.0.0.1:&lt;port&gt;/</c>）。</summary>
    public Uri BaseUri { get; }

    /// <summary>创建并启动回环 HTTP 监听的 Studio 服务实例。</summary>
    public TimelineStudioServer(TimelineStudioOptions? options = null)
    {
        _options = options ?? new TimelineStudioOptions();
        _discovery = new StudioWorkspaceDiscovery(_options);
        _pathGuard = new StudioPathGuard(_discovery.TimelinesDir);

        if (!string.IsNullOrWhiteSpace(_options.EncounterPath))
        {
            var fullEnc = Path.GetFullPath(_options.EncounterPath);
            if (!File.Exists(fullEnc))
                throw new FileNotFoundException($"Encounter file not found: {fullEnc}", fullEnc);
            _currentEncounterPath = fullEnc;
            _pathGuard.AddAllowedDirectoryForFile(fullEnc);
        }

        if (!string.IsNullOrWhiteSpace(_options.JobPath))
        {
            var fullJob = Path.GetFullPath(_options.JobPath);
            if (!File.Exists(fullJob))
                throw new FileNotFoundException($"Job file not found: {fullJob}", fullJob);
            _currentJobPath = fullJob;
            _pathGuard.AddAllowedDirectoryForFile(fullJob);

            if (_currentEncounterPath is null)
            {
                var paired = _discovery.TryAutoPairEncounter(fullJob);
                if (paired is not null)
                {
                    _currentEncounterPath = paired;
                    _pathGuard.AddAllowedDirectoryForFile(paired);
                }
            }
        }

        (_listener, BaseUri) = StartLoopbackListener(_options.Port);
    }

    /// <summary>在后台启动请求接收循环（主要供测试使用；随后通过 <see cref="DisposeAsync"/> 停止）。</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        lock (_stateLock)
        {
            _acceptLoopTask ??= Task.Run(() => RunAcceptLoopAsync(_cts.Token), _cts.Token);
        }
    }

    /// <summary>运行请求接收循环直至收到取消信号或服务被释放。</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, cancellationToken);
        var task = Task.Run(() => RunAcceptLoopAsync(linked.Token), linked.Token);
        lock (_stateLock)
        {
            _acceptLoopTask = task;
        }

        await task.ConfigureAwait(false);
    }

    /// <summary>校验路径安全性：拒绝 <c>..</c> 越界段、非法字符、不允许的扩展名以及白名单根目录外的写入目标。</summary>
    public bool TryResolveSafePath(
        string? rawPath,
        IReadOnlyList<string> allowedExtensions,
        bool requireInAllowedRoots,
        string? relativeBaseDir,
        out string fullPath,
        out string error)
        => _pathGuard.TryResolveSafePath(rawPath, allowedExtensions, requireInAllowedRoots, relativeBaseDir, out fullPath, out error);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }

        StopListenerQuietly();

        Task? loop;
        lock (_stateLock)
        {
            loop = _acceptLoopTask;
        }

        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (!_inFlightRequests.IsEmpty)
        {
            try
            {
                await Task.WhenAll(_inFlightRequests.Values).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _validatorGate.Dispose();
        _cts.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private async Task RunAcceptLoopAsync(CancellationToken ct)
    {
        using var reg = ct.Register(StopListenerQuietly);

        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (ct.IsCancellationRequested)
                break;

            var reqId = Interlocked.Increment(ref _nextRequestId);
            _inFlightRequests[reqId] = HandleContextSafelyAsync(reqId, ctx);
        }
    }

    private async Task HandleContextSafelyAsync(int requestId, HttpListenerContext ctx)
    {
        try
        {
            await DispatchRequestAsync(ctx).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(ctx.Response, HttpStatusCode.InternalServerError, new ApiErrorResponse(false, ex.Message))
                    .ConfigureAwait(false);
            }
            catch
            {
                // 忽略客户端已断开的异常。
            }
        }
        finally
        {
            _inFlightRequests.TryRemove(requestId, out _);
            try
            {
                ctx.Response.Close();
            }
            catch
            {
            }
        }
    }

    private async Task DispatchRequestAsync(HttpListenerContext ctx)
    {
        var method = ctx.Request.HttpMethod?.ToUpperInvariant() ?? "GET";
        var path = ctx.Request.Url?.AbsolutePath ?? "/";
        if (path.Length > 1 && path.EndsWith('/'))
            path = path.TrimEnd('/');

        if (method == "GET" && await StudioStaticAssets.TryServeAsync(ctx.Request, ctx.Response, path).ConfigureAwait(false))
            return;

        if (method == "GET" && path == "/api/state")
        {
            await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, BuildCurrentSnapshot()).ConfigureAwait(false);
            return;
        }

        if (method == "POST" && path == "/api/load")
        {
            await HandleLoadAsync(ctx.Request, ctx.Response).ConfigureAwait(false);
            return;
        }

        if (method == "POST" && path == "/api/compute-hash")
        {
            await HandleComputeHashAsync(ctx.Request, ctx.Response).ConfigureAwait(false);
            return;
        }

        if (method == "POST" && path == "/api/validate")
        {
            await HandleValidateAsync(ctx.Request, ctx.Response).ConfigureAwait(false);
            return;
        }

        if (method == "POST" && path == "/api/save")
        {
            await HandleSaveAsync(ctx.Request, ctx.Response).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(ctx.Response, HttpStatusCode.NotFound, new ApiErrorResponse(false, $"Unknown endpoint: {method} {path}"))
            .ConfigureAwait(false);
    }

    private StudioStateResponse BuildCurrentSnapshot()
    {
        string? encPath;
        string? jobPath;
        lock (_stateLock)
        {
            encPath = _currentEncounterPath;
            jobPath = _currentJobPath;
        }

        return _discovery.BuildStateSnapshot(encPath, jobPath);
    }

    private async Task HandleLoadAsync(HttpListenerRequest request, HttpListenerResponse response)
    {
        var body = await ReadJsonBodyAsync<LoadRequest>(request).ConfigureAwait(false);
        if (body is null)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Invalid JSON request body."))
                .ConfigureAwait(false);
            return;
        }

        var hasEncounter = !string.IsNullOrWhiteSpace(body.EncounterPath);
        var hasJob = !string.IsNullOrWhiteSpace(body.JobPath);
        var clearJob = body.ClearJob == true && !hasJob;
        if (!hasEncounter && !hasJob && !clearJob)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Provide encounterPath and/or jobPath."))
                .ConfigureAwait(false);
            return;
        }

        string? resolvedEnc = null;
        if (hasEncounter)
        {
            if (!_pathGuard.TryResolveSafePath(body.EncounterPath, StudioPathGuard.AllowedTimelineExtensions, requireInAllowedRoots: false, null, out var encFull, out var encErr))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, encErr))
                    .ConfigureAwait(false);
                return;
            }

            if (!File.Exists(encFull))
            {
                await WriteJsonAsync(response, HttpStatusCode.NotFound, new ApiErrorResponse(false, $"Encounter file not found: {encFull}"))
                    .ConfigureAwait(false);
                return;
            }

            resolvedEnc = encFull;
        }

        string? resolvedJob = null;
        if (hasJob)
        {
            if (!_pathGuard.TryResolveSafePath(body.JobPath, StudioPathGuard.AllowedTimelineExtensions, requireInAllowedRoots: false, null, out var jobFull, out var jobErr))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, jobErr))
                    .ConfigureAwait(false);
                return;
            }

            if (!File.Exists(jobFull))
            {
                await WriteJsonAsync(response, HttpStatusCode.NotFound, new ApiErrorResponse(false, $"Job file not found: {jobFull}"))
                    .ConfigureAwait(false);
                return;
            }

            resolvedJob = jobFull;
        }

        if (clearJob && !hasEncounter)
        {
            bool hasCurrentEnc;
            lock (_stateLock)
            {
                hasCurrentEnc = _currentEncounterPath is not null;
            }

            if (!hasCurrentEnc)
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Cannot clear job when no encounter is loaded."))
                    .ConfigureAwait(false);
                return;
            }
        }

        if (resolvedJob is not null && resolvedEnc is null)
            resolvedEnc = _discovery.TryAutoPairEncounter(resolvedJob);

        lock (_stateLock)
        {
            if (resolvedEnc is not null)
            {
                _currentEncounterPath = resolvedEnc;
                _pathGuard.AddAllowedDirectoryForFile(resolvedEnc);
            }
            else if (hasJob && resolvedJob is not null)
            {
                if (_currentEncounterPath is not null && !StudioWorkspaceDiscovery.EncounterMatchesJob(_currentEncounterPath, resolvedJob))
                    _currentEncounterPath = null;
            }

            if (clearJob)
            {
                _currentJobPath = null;
            }
            else if (resolvedJob is not null)
            {
                _currentJobPath = resolvedJob;
                _pathGuard.AddAllowedDirectoryForFile(resolvedJob);
            }
            else if (hasEncounter && resolvedEnc is not null)
            {
                if (_currentJobPath is not null && !StudioWorkspaceDiscovery.EncounterMatchesJob(resolvedEnc, _currentJobPath))
                    _currentJobPath = null;
            }
        }

        await WriteJsonAsync(response, HttpStatusCode.OK, BuildCurrentSnapshot()).ConfigureAwait(false);
    }

    private static async Task HandleComputeHashAsync(HttpListenerRequest request, HttpListenerResponse response)
    {
        var body = await ReadJsonBodyAsync<ComputeHashRequest>(request).ConfigureAwait(false);
        if (body is null || string.IsNullOrWhiteSpace(body.EncounterJson))
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Provide encounterJson."))
                .ConfigureAwait(false);
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(body.EncounterJson);
            if (!doc.RootElement.TryGetProperty("schedule", out var scheduleEl))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Encounter JSON is missing 'schedule'."))
                    .ConfigureAwait(false);
                return;
            }

            var schedule = TimelineScheduleReader.Read(scheduleEl, "<studio-draft>");
            var hash = TimelineScheduleHash.Of(schedule);
            await WriteJsonAsync(response, HttpStatusCode.OK, new ComputeHashResponse(true, hash)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, ex.Message))
                .ConfigureAwait(false);
        }
    }

    private async Task HandleValidateAsync(HttpListenerRequest request, HttpListenerResponse response)
    {
        var body = await ReadJsonBodyAsync<ValidateRequest>(request).ConfigureAwait(false);
        if (body is null)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Invalid JSON request body."))
                .ConfigureAwait(false);
            return;
        }

        if (body.EncounterJson is null && body.JobJson is null)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Provide encounterJson and/or jobJson."))
                .ConfigureAwait(false);
            return;
        }

        var level = string.IsNullOrWhiteSpace(body.Levels) ? "all" : body.Levels.Trim();
        if (!TimelineValidatorRunner.TryParseLevels(level, out _, out var levelErr))
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, levelErr))
                .ConfigureAwait(false);
            return;
        }

        if (!StudioPathGuard.TryValidateDraftScripts(body.Scripts, out var normalizedScripts, out var scriptErr))
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, scriptErr))
                .ConfigureAwait(false);
            return;
        }

        var tempDir = StudioPathGuard.CreateIsolatedTempDir();
        try
        {
            string? encTempPath = null;
            if (body.EncounterJson is not null)
            {
                encTempPath = Path.Combine(tempDir, "draft.encounter.json");
                await File.WriteAllTextAsync(encTempPath, body.EncounterJson, Encoding.UTF8).ConfigureAwait(false);
            }

            string? jobTempPath = null;
            if (body.JobJson is not null)
            {
                jobTempPath = Path.Combine(tempDir, "draft.job.json");
                await File.WriteAllTextAsync(jobTempPath, body.JobJson, Encoding.UTF8).ConfigureAwait(false);
            }

            await StudioPathGuard.WriteScriptsToDirectoryAsync(tempDir, normalizedScripts).ConfigureAwait(false);

            var matchedProfile = _discovery.TryMatchProfilePathForJobJson(body.JobJson);
            var fastSimulation = body.Fast ?? false;
            ValidationReport report;
            await _validatorGate.WaitAsync(_cts.Token).ConfigureAwait(false);
            try
            {
                report = await Task.Run(() => TimelineValidatorRunner.Run(new ValidationRequest
                {
                    EncounterPath = encTempPath,
                    JobPath = jobTempPath,
                    Level = level,
                    CapabilitiesPath = _discovery.CapabilitiesDir,
                    AcrDirectory = _discovery.AcrDir,
                    ProfileNameOrPath = matchedProfile,
                    FastSimulation = fastSimulation,
                }), _cts.Token).ConfigureAwait(false);
            }
            finally
            {
                _validatorGate.Release();
            }

            var json = JsonSerializer.Serialize(report, ReportJsonOptions);
            await WriteRawJsonAsync(response, HttpStatusCode.OK, json).ConfigureAwait(false);
        }
        finally
        {
            StudioPathGuard.DeleteDirectoryQuietly(tempDir);
        }
    }

    private async Task HandleSaveAsync(HttpListenerRequest request, HttpListenerResponse response)
    {
        var body = await ReadJsonBodyAsync<SaveRequest>(request).ConfigureAwait(false);
        if (body is null)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Invalid JSON request body."))
                .ConfigureAwait(false);
            return;
        }

        var mode = body.Mode?.Trim().ToLowerInvariant();
        if (mode is not ("inplace" or "deploy"))
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Save mode must be 'inplace' or 'deploy'."))
                .ConfigureAwait(false);
            return;
        }

        if (body.EncounterJson is null && body.JobJson is null)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Provide encounterJson and/or jobJson to save."))
                .ConfigureAwait(false);
            return;
        }

        if (!StudioPathGuard.TryValidateDraftScripts(body.Scripts, out var normalizedScripts, out var scriptErr))
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, scriptErr))
                .ConfigureAwait(false);
            return;
        }

        string? currentEnc;
        string? currentJob;
        lock (_stateLock)
        {
            currentEnc = _currentEncounterPath;
            currentJob = _currentJobPath;
        }

        string? targetEncPath = null;
        string? targetJobPath = null;
        if (mode == "inplace")
        {
            if (body.EncounterJson is not null)
            {
                var rawEnc = !string.IsNullOrWhiteSpace(body.EncounterPath) ? body.EncounterPath : currentEnc;
                if (!_pathGuard.TryResolveSafePath(rawEnc, StudioPathGuard.AllowedTimelineExtensions, requireInAllowedRoots: true, null, out var safeEnc, out var encErr))
                {
                    await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, encErr))
                        .ConfigureAwait(false);
                    return;
                }

                targetEncPath = safeEnc;
            }

            if (body.JobJson is not null)
            {
                var rawJob = !string.IsNullOrWhiteSpace(body.JobPath) ? body.JobPath : currentJob;
                if (!_pathGuard.TryResolveSafePath(rawJob, StudioPathGuard.AllowedTimelineExtensions, requireInAllowedRoots: true, null, out var safeJob, out var jobErr))
                {
                    await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, jobErr))
                        .ConfigureAwait(false);
                    return;
                }

                targetJobPath = safeJob;
            }

            if (normalizedScripts.Count > 0)
            {
                var jobDir = targetJobPath is not null
                    ? Path.GetDirectoryName(targetJobPath)!
                    : currentJob is not null
                        ? Path.GetDirectoryName(currentJob)!
                        : null;

                if (string.IsNullOrWhiteSpace(jobDir))
                {
                    await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Cannot save scripts without a target jobPath."))
                        .ConfigureAwait(false);
                    return;
                }

                foreach (var (rel, _) in normalizedScripts)
                {
                    if (!_pathGuard.TryResolveSafePath(rel, StudioPathGuard.AllowedScriptExtensions, requireInAllowedRoots: true, jobDir, out var safeScript, out var scErr))
                    {
                        await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, scErr))
                            .ConfigureAwait(false);
                        return;
                    }

                    var jobDirWithSep = StudioPathGuard.EnsureTrailingSeparator(jobDir);
                    if (!safeScript.StartsWith(jobDirWithSep, StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, $"Script '{rel}' escapes job directory."))
                            .ConfigureAwait(false);
                        return;
                    }
                }
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(body.EncounterPath)
                && !_pathGuard.TryResolveSafePath(body.EncounterPath, StudioPathGuard.AllowedTimelineExtensions, requireInAllowedRoots: false, null, out _, out var encErr))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, encErr))
                    .ConfigureAwait(false);
                return;
            }

            if (!string.IsNullOrWhiteSpace(body.JobPath)
                && !_pathGuard.TryResolveSafePath(body.JobPath, StudioPathGuard.AllowedTimelineExtensions, requireInAllowedRoots: false, null, out _, out var jobErr))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, jobErr))
                    .ConfigureAwait(false);
                return;
            }
        }

        var tempDir = StudioPathGuard.CreateIsolatedTempDir();
        try
        {
            string? encTempPath = null;
            if (body.EncounterJson is not null)
            {
                encTempPath = Path.Combine(tempDir, "draft.encounter.json");
                await File.WriteAllTextAsync(encTempPath, body.EncounterJson, Encoding.UTF8).ConfigureAwait(false);
            }

            string? jobTempPath = null;
            if (body.JobJson is not null)
            {
                jobTempPath = Path.Combine(tempDir, "draft.job.json");
                await File.WriteAllTextAsync(jobTempPath, body.JobJson, Encoding.UTF8).ConfigureAwait(false);
            }

            await StudioPathGuard.WriteScriptsToDirectoryAsync(tempDir, normalizedScripts).ConfigureAwait(false);

            ValidationReport l1Report;
            var savedPaths = new List<string>();
            var backupPaths = new List<string>();
            var doBackup = body.Backup ?? true;

            await _validatorGate.WaitAsync(_cts.Token).ConfigureAwait(false);
            try
            {
                l1Report = await Task.Run(() => TimelineValidatorRunner.Run(new ValidationRequest
                {
                    EncounterPath = encTempPath,
                    JobPath = jobTempPath,
                    Level = "L1",
                    CapabilitiesPath = _discovery.CapabilitiesDir,
                    AcrDirectory = _discovery.AcrDir,
                    ProfileNameOrPath = _discovery.TryMatchProfilePathForJobJson(body.JobJson),
                }), _cts.Token).ConfigureAwait(false);

                if (!l1Report.Passed)
                {
                    var errMsg = string.Join("; ", l1Report.Findings.Where(static f => f.Severity == ValidationSeverity.Error).Select(static f => f.Message));
                    var failPayload = new SaveErrorResponse(false, string.IsNullOrWhiteSpace(errMsg) ? l1Report.Summary : errMsg, l1Report);
                    await WriteRawJsonAsync(response, HttpStatusCode.BadRequest, JsonSerializer.Serialize(failPayload, ReportJsonOptions))
                        .ConfigureAwait(false);
                    return;
                }

                if (mode == "inplace")
                {
                    if (targetEncPath is not null && body.EncounterJson is not null)
                    {
                        StudioPathGuard.EnsureParentDir(targetEncPath);
                        if (StudioPathGuard.CreateBackupIfExists(targetEncPath, doBackup) is { } bak)
                            backupPaths.Add(bak);
                        await File.WriteAllTextAsync(targetEncPath, body.EncounterJson, Encoding.UTF8).ConfigureAwait(false);
                        savedPaths.Add(targetEncPath);
                    }

                    if (targetJobPath is not null && body.JobJson is not null)
                    {
                        StudioPathGuard.EnsureParentDir(targetJobPath);
                        if (StudioPathGuard.CreateBackupIfExists(targetJobPath, doBackup) is { } bak)
                            backupPaths.Add(bak);
                        await File.WriteAllTextAsync(targetJobPath, body.JobJson, Encoding.UTF8).ConfigureAwait(false);
                        savedPaths.Add(targetJobPath);
                    }

                    if (normalizedScripts.Count > 0)
                    {
                        var jobDir = Path.GetDirectoryName(targetJobPath ?? currentJob!)!;
                        foreach (var (rel, content) in normalizedScripts)
                        {
                            var fullScript = Path.GetFullPath(Path.Combine(jobDir, rel));
                            StudioPathGuard.EnsureParentDir(fullScript);
                            if (StudioPathGuard.CreateBackupIfExists(fullScript, doBackup) is { } bak)
                                backupPaths.Add(bak);
                            await File.WriteAllTextAsync(fullScript, content, Encoding.UTF8).ConfigureAwait(false);
                            savedPaths.Add(fullScript);
                        }
                    }

                    lock (_stateLock)
                    {
                        if (targetEncPath is not null)
                        {
                            _currentEncounterPath = targetEncPath;
                            _pathGuard.AddAllowedDirectoryForFile(targetEncPath);
                        }

                        if (targetJobPath is not null)
                        {
                            _currentJobPath = targetJobPath;
                            _pathGuard.AddAllowedDirectoryForFile(targetJobPath);
                        }
                    }
                }
                else
                {
                    var scriptsBase = normalizedScripts.Count > 0
                        ? tempDir
                        : currentJob is not null ? Path.GetDirectoryName(currentJob) : null;

                    var deployResult = TimelineDeployer.Deploy(new TimelineDeployOptions
                    {
                        EncounterPath = encTempPath,
                        JobPath = jobTempPath,
                        TimelinesDir = _discovery.TimelinesDir,
                        ScriptsBaseDir = scriptsBase,
                        Backup = doBackup,
                        CliConfigPath = _options.CliConfigPath,
                    });

                    savedPaths.AddRange(deployResult.DeployedFiles);
                    backupPaths.AddRange(deployResult.BackupFiles);
                }
            }
            finally
            {
                _validatorGate.Release();
            }

            var okPayload = new SaveSuccessResponse(true, savedPaths, backupPaths, l1Report);
            await WriteRawJsonAsync(response, HttpStatusCode.OK, JsonSerializer.Serialize(okPayload, ReportJsonOptions))
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FormatException or FileNotFoundException or DirectoryNotFoundException or InvalidDataException or IOException or JsonException)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, ex.Message))
                .ConfigureAwait(false);
        }
        finally
        {
            StudioPathGuard.DeleteDirectoryQuietly(tempDir);
        }
    }

    private static (HttpListener Listener, Uri BaseUri) StartLoopbackListener(int requestedPort)
    {
        if (requestedPort is < 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(requestedPort), requestedPort, "Port must be 0..65535.");

        var attempts = requestedPort == 0 ? 5 : 1;
        Exception? lastError = null;

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var port = requestedPort == 0 ? AllocateEphemeralLoopbackPort() : requestedPort;
            var prefix = $"http://127.0.0.1:{port}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try
            {
                listener.Start();
                return (listener, new Uri(prefix, UriKind.Absolute));
            }
            catch (HttpListenerException ex)
            {
                lastError = ex;
                try { listener.Close(); } catch { }
            }
        }

        throw new InvalidOperationException($"Failed to start Studio HttpListener on 127.0.0.1: {lastError?.Message}", lastError);
    }

    private static int AllocateEphemeralLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return port;
    }

    private void StopListenerQuietly()
    {
        try
        {
            if (_listener.IsListening)
                _listener.Stop();
            _listener.Close();
        }
        catch
        {
        }
    }

    private static async Task<T?> ReadJsonBodyAsync<T>(HttpListenerRequest request)
    {
        try
        {
            using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
            var text = await reader.ReadToEndAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
                return default;
            return JsonSerializer.Deserialize<T>(text, ApiJsonOptions);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static async Task WriteJsonAsync<T>(HttpListenerResponse response, HttpStatusCode status, T payload)
    {
        var json = JsonSerializer.Serialize(payload, ApiJsonOptions);
        await WriteRawJsonAsync(response, status, json).ConfigureAwait(false);
    }

    private static async Task WriteRawJsonAsync(HttpListenerResponse response, HttpStatusCode status, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = (int)status;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
    }
}
