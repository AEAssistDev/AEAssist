using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Job;
using AEAssist4.Timeline.Validator.Validation;

namespace AEAssist4.Timeline.Validator.Studio;

/// <summary>
/// 本地时间轴可视化编辑器（Timeline Studio）嵌入式 HTTP 服务：
/// 严格绑定 <c>127.0.0.1</c> 回环地址，提供单页 HTML 界面与 <c>/api/state</c>、<c>/api/load</c>、
/// <c>/api/validate</c>（L1–L5）、<c>/api/save</c>（原地覆写与一键部署）接口，并执行严格的路径白名单与越界防护。
/// </summary>
public sealed class TimelineStudioServer : IAsyncDisposable, IDisposable
{
    private const string EmbeddedHtmlResourceName = "AEAssist4.Timeline.Validator.Studio.index.html";

    private static readonly JsonSerializerOptions ApiJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ReportJsonOptions = ValidationReportSerializer.JsonOptions;

    private static readonly string[] AllowedTimelineExtensions = [".encounter.json", ".job.json", ".json"];
    private static readonly string[] AllowedScriptExtensions = [".cs"];

    private readonly TimelineStudioOptions _options;
    private readonly string _timelinesDir;
    private readonly string? _capabilitiesDir;
    private readonly string? _jobProfilesDir;
    private readonly string? _acrDir;
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _stateLock = new();
    private readonly HashSet<string> _allowedRoots = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<DiscoveredJobProfileInfo> _jobProfiles = [];
    private readonly List<AcrCapabilityManifest> _capabilities = [];

    private string? _currentEncounterPath;
    private string? _currentJobPath;
    private Task? _acceptLoopTask;
    private int _disposed;

    /// <summary>Studio 实际绑定的本地回环根 URI（始终为 <c>http://127.0.0.1:&lt;port&gt;/</c>）。</summary>
    public Uri BaseUri { get; }

    /// <summary>创建并启动回环 HTTP 监听的 Studio 服务实例。</summary>
    public TimelineStudioServer(TimelineStudioOptions? options = null)
    {
        _options = options ?? new TimelineStudioOptions();
        _timelinesDir = ResolveTimelinesDir(_options.TimelinesDir, _options.CliConfigPath);
        _capabilitiesDir = ResolveCapabilitiesDir(_options.CapabilitiesDir, _options.CliConfigPath);
        _jobProfilesDir = ResolveJobProfilesDir(_options.JobProfilesDir, _options.CliConfigPath);
        _acrDir = CapabilitiesCommand.TryResolveAcrDirectory(_options.AcrDir);

        _allowedRoots.Add(EnsureTrailingSeparator(_timelinesDir));

        if (!string.IsNullOrWhiteSpace(_options.EncounterPath))
        {
            var fullEnc = Path.GetFullPath(_options.EncounterPath);
            if (!File.Exists(fullEnc))
                throw new FileNotFoundException($"Encounter file not found: {fullEnc}", fullEnc);
            _currentEncounterPath = fullEnc;
            AddAllowedDirectoryForFile(fullEnc);
        }

        if (!string.IsNullOrWhiteSpace(_options.JobPath))
        {
            var fullJob = Path.GetFullPath(_options.JobPath);
            if (!File.Exists(fullJob))
                throw new FileNotFoundException($"Job file not found: {fullJob}", fullJob);
            _currentJobPath = fullJob;
            AddAllowedDirectoryForFile(fullJob);

            if (_currentEncounterPath is null)
            {
                var paired = TryAutoPairEncounter(fullJob);
                if (paired is not null)
                {
                    _currentEncounterPath = paired;
                    AddAllowedDirectoryForFile(paired);
                }
            }
        }

        LoadJobProfiles();
        LoadCapabilities();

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
    {
        fullPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = "Path cannot be empty.";
            return false;
        }

        var trimmed = rawPath.Trim();
        if (trimmed.IndexOf('\0') >= 0 || trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            error = $"Path '{rawPath}' contains invalid characters.";
            return false;
        }

        var segments = trimmed.Split(['/', '\\'], StringSplitOptions.None);
        foreach (var seg in segments)
        {
            if (seg == "..")
            {
                error = $"Path '{rawPath}' must not contain '..' traversal segments.";
                return false;
            }
        }

        string candidate;
        if (Path.IsPathRooted(trimmed))
        {
            candidate = Path.GetFullPath(trimmed);
        }
        else if (!string.IsNullOrWhiteSpace(relativeBaseDir))
        {
            candidate = Path.GetFullPath(Path.Combine(relativeBaseDir, trimmed));
        }
        else
        {
            candidate = Path.GetFullPath(Path.Combine(_timelinesDir, trimmed));
        }

        var hasAllowedExt = false;
        for (var i = 0; i < allowedExtensions.Count; i++)
        {
            if (candidate.EndsWith(allowedExtensions[i], StringComparison.OrdinalIgnoreCase))
            {
                hasAllowedExt = true;
                break;
            }
        }

        if (!hasAllowedExt)
        {
            error = $"Path '{rawPath}' has disallowed extension (expected {string.Join(", ", allowedExtensions)}).";
            return false;
        }

        if (requireInAllowedRoots)
        {
            lock (_stateLock)
            {
                var allowed = false;
                foreach (var root in _allowedRoots)
                {
                    if (candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        allowed = true;
                        break;
                    }
                }

                if (!allowed)
                {
                    error = $"Path '{rawPath}' is outside allowed session directories.";
                    return false;
                }
            }
        }

        fullPath = candidate;
        return true;
    }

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

            await HandleContextSafelyAsync(ctx).ConfigureAwait(false);
        }
    }

    private async Task HandleContextSafelyAsync(HttpListenerContext ctx)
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

        if (method == "GET" && path == "/")
        {
            await ServeEmbeddedHtmlAsync(ctx.Response).ConfigureAwait(false);
            return;
        }

        if (method == "GET" && path == "/api/state")
        {
            var state = BuildStateSnapshot();
            await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, state).ConfigureAwait(false);
            return;
        }

        if (method == "POST" && path == "/api/load")
        {
            await HandleLoadAsync(ctx.Request, ctx.Response).ConfigureAwait(false);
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

    private async Task ServeEmbeddedHtmlAsync(HttpListenerResponse response)
    {
        var asm = typeof(TimelineStudioServer).Assembly;
        await using var stream = asm.GetManifestResourceStream(EmbeddedHtmlResourceName)
            ?? throw new InvalidOperationException($"Embedded Studio HTML resource '{EmbeddedHtmlResourceName}' not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var html = await reader.ReadToEndAsync().ConfigureAwait(false);
        var bytes = Encoding.UTF8.GetBytes(html);

        response.StatusCode = (int)HttpStatusCode.OK;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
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
        if (!hasEncounter && !hasJob)
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, "Provide encounterPath and/or jobPath."))
                .ConfigureAwait(false);
            return;
        }

        string? resolvedEnc = null;
        if (hasEncounter)
        {
            if (!TryResolveSafePath(body.EncounterPath, AllowedTimelineExtensions, requireInAllowedRoots: false, null, out var encFull, out var encErr))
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
            if (!TryResolveSafePath(body.JobPath, AllowedTimelineExtensions, requireInAllowedRoots: false, null, out var jobFull, out var jobErr))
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

        if (resolvedJob is not null && resolvedEnc is null)
            resolvedEnc = TryAutoPairEncounter(resolvedJob);

        lock (_stateLock)
        {
            if (resolvedEnc is not null)
            {
                _currentEncounterPath = resolvedEnc;
                AddAllowedDirectoryForFile(resolvedEnc);
            }
            else if (hasJob && resolvedJob is not null)
            {
                // 若只加载了新的职业轴且未匹配到副本轴，保留同 encounterId 的当前副本轴，否则清空旧副本轴。
                if (_currentEncounterPath is not null && !EncounterMatchesJob(_currentEncounterPath, resolvedJob))
                    _currentEncounterPath = null;
            }

            if (resolvedJob is not null)
            {
                _currentJobPath = resolvedJob;
                AddAllowedDirectoryForFile(resolvedJob);
            }
            else if (hasEncounter && resolvedEnc is not null)
            {
                // 仅切换副本轴时，若当前职业轴不匹配该副本则清空。
                if (_currentJobPath is not null && !EncounterMatchesJob(resolvedEnc, _currentJobPath))
                    _currentJobPath = null;
            }
        }

        var state = BuildStateSnapshot();
        await WriteJsonAsync(response, HttpStatusCode.OK, state).ConfigureAwait(false);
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

        if (!TryValidateDraftScripts(body.Scripts, out var normalizedScripts, out var scriptErr))
        {
            await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, scriptErr))
                .ConfigureAwait(false);
            return;
        }

        var tempDir = CreateIsolatedTempDir();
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

            await WriteScriptsToDirectoryAsync(tempDir, normalizedScripts).ConfigureAwait(false);

            var matchedProfile = TryMatchProfilePathForJobJson(body.JobJson);
            var report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encTempPath,
                JobPath = jobTempPath,
                Level = level,
                CapabilitiesPath = _capabilitiesDir,
                AcrDirectory = _acrDir,
                ProfileNameOrPath = matchedProfile,
            });

            var json = JsonSerializer.Serialize(report, ReportJsonOptions);
            await WriteRawJsonAsync(response, HttpStatusCode.OK, json).ConfigureAwait(false);
        }
        finally
        {
            DeleteDirectoryQuietly(tempDir);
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

        if (!TryValidateDraftScripts(body.Scripts, out var normalizedScripts, out var scriptErr))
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

        // 先执行严格的路径安全校验。
        string? targetEncPath = null;
        string? targetJobPath = null;
        if (mode == "inplace")
        {
            if (body.EncounterJson is not null)
            {
                var rawEnc = !string.IsNullOrWhiteSpace(body.EncounterPath) ? body.EncounterPath : currentEnc;
                if (!TryResolveSafePath(rawEnc, AllowedTimelineExtensions, requireInAllowedRoots: true, null, out var safeEnc, out var encErr))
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
                if (!TryResolveSafePath(rawJob, AllowedTimelineExtensions, requireInAllowedRoots: true, null, out var safeJob, out var jobErr))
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
                    if (!TryResolveSafePath(rel, AllowedScriptExtensions, requireInAllowedRoots: true, jobDir, out var safeScript, out var scErr))
                    {
                        await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, scErr))
                            .ConfigureAwait(false);
                        return;
                    }

                    var jobDirWithSep = EnsureTrailingSeparator(jobDir);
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
            // deploy 模式同样拒绝包含 .. 的传入路径。
            if (!string.IsNullOrWhiteSpace(body.EncounterPath)
                && !TryResolveSafePath(body.EncounterPath, AllowedTimelineExtensions, requireInAllowedRoots: false, null, out _, out var encErr))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, encErr))
                    .ConfigureAwait(false);
                return;
            }

            if (!string.IsNullOrWhiteSpace(body.JobPath)
                && !TryResolveSafePath(body.JobPath, AllowedTimelineExtensions, requireInAllowedRoots: false, null, out _, out var jobErr))
            {
                await WriteJsonAsync(response, HttpStatusCode.BadRequest, new ApiErrorResponse(false, jobErr))
                    .ConfigureAwait(false);
                return;
            }
        }

        // L1 语法与结构前置校验。
        var tempDir = CreateIsolatedTempDir();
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

            await WriteScriptsToDirectoryAsync(tempDir, normalizedScripts).ConfigureAwait(false);

            var l1Report = TimelineValidatorRunner.Run(new ValidationRequest
            {
                EncounterPath = encTempPath,
                JobPath = jobTempPath,
                Level = "L1",
                CapabilitiesPath = _capabilitiesDir,
                AcrDirectory = _acrDir,
                ProfileNameOrPath = TryMatchProfilePathForJobJson(body.JobJson),
            });

            if (!l1Report.Passed)
            {
                var errMsg = string.Join("; ", l1Report.Findings.Where(static f => f.Severity == ValidationSeverity.Error).Select(static f => f.Message));
                var failPayload = new SaveErrorResponse(false, string.IsNullOrWhiteSpace(errMsg) ? l1Report.Summary : errMsg, l1Report);
                await WriteRawJsonAsync(response, HttpStatusCode.BadRequest, JsonSerializer.Serialize(failPayload, ReportJsonOptions))
                    .ConfigureAwait(false);
                return;
            }

            var doBackup = body.Backup ?? true;
            var savedPaths = new List<string>();
            var backupPaths = new List<string>();

            if (mode == "inplace")
            {
                if (targetEncPath is not null && body.EncounterJson is not null)
                {
                    EnsureParentDir(targetEncPath);
                    if (CreateBackupIfExists(targetEncPath, doBackup) is { } bak)
                        backupPaths.Add(bak);
                    await File.WriteAllTextAsync(targetEncPath, body.EncounterJson, Encoding.UTF8).ConfigureAwait(false);
                    savedPaths.Add(targetEncPath);
                }

                if (targetJobPath is not null && body.JobJson is not null)
                {
                    EnsureParentDir(targetJobPath);
                    if (CreateBackupIfExists(targetJobPath, doBackup) is { } bak)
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
                        EnsureParentDir(fullScript);
                        if (CreateBackupIfExists(fullScript, doBackup) is { } bak)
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
                        AddAllowedDirectoryForFile(targetEncPath);
                    }

                    if (targetJobPath is not null)
                    {
                        _currentJobPath = targetJobPath;
                        AddAllowedDirectoryForFile(targetJobPath);
                    }
                }
            }
            else
            {
                string? scriptsBase = null;
                if (normalizedScripts.Count > 0)
                {
                    scriptsBase = tempDir;
                }
                else if (currentJob is not null)
                {
                    scriptsBase = Path.GetDirectoryName(currentJob);
                }

                var deployResult = TimelineDeployer.Deploy(new TimelineDeployOptions
                {
                    EncounterPath = encTempPath,
                    JobPath = jobTempPath,
                    TimelinesDir = _timelinesDir,
                    ScriptsBaseDir = scriptsBase,
                    Backup = doBackup,
                    CliConfigPath = _options.CliConfigPath,
                });

                savedPaths.AddRange(deployResult.DeployedFiles);
                backupPaths.AddRange(deployResult.BackupFiles);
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
            DeleteDirectoryQuietly(tempDir);
        }
    }

    private StudioStateResponse BuildStateSnapshot()
    {
        string? encPath;
        string? jobPath;
        lock (_stateLock)
        {
            encPath = _currentEncounterPath;
            jobPath = _currentJobPath;
        }

        var encounters = DiscoverEncounters(encPath);
        var jobs = DiscoverJobs(jobPath);

        LoadedEncounterState? encState = null;
        if (encPath is not null && File.Exists(encPath))
        {
            var json = File.ReadAllText(encPath);
            var (encId, encHash) = TryInspectEncounter(json, encPath);
            encState = new LoadedEncounterState(encPath, json, encId, encHash);
        }

        LoadedJobState? jobState = null;
        var scripts = new List<LoadedScriptState>();
        if (jobPath is not null && File.Exists(jobPath))
        {
            var json = File.ReadAllText(jobPath);
            var (acrId, encId, scriptPaths) = TryInspectJob(json);
            jobState = new LoadedJobState(jobPath, json, acrId, encId);

            var jobDir = Path.GetDirectoryName(jobPath)!;
            var jobDirWithSep = EnsureTrailingSeparator(jobDir);
            foreach (var rawScript in scriptPaths)
            {
                if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(rawScript, out var normalized, out _))
                    continue;

                var fullScript = Path.GetFullPath(Path.Combine(jobDir, normalized));
                if (!fullScript.StartsWith(jobDirWithSep, StringComparison.OrdinalIgnoreCase))
                    continue;

                var content = File.Exists(fullScript) ? File.ReadAllText(fullScript) : string.Empty;
                scripts.Add(new LoadedScriptState(fullScript, normalized, content));
            }
        }

        return new StudioStateResponse
        {
            Ok = true,
            TimelinesDir = _timelinesDir,
            DiscoveredEncounters = encounters,
            DiscoveredJobs = jobs,
            Encounter = encState,
            Job = jobState,
            Scripts = scripts,
            JobProfiles = _jobProfiles,
            Capabilities = _capabilities,
        };
    }

    private List<DiscoveredEncounterItem> DiscoverEncounters(string? currentEncPath)
    {
        var items = new List<DiscoveredEncounterItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var encRoot = Path.Combine(_timelinesDir, "encounters");
        if (Directory.Exists(encRoot))
        {
            foreach (var file in EnumerateTimelineJsonFiles(encRoot))
            {
                if (seen.Add(file))
                    items.Add(ReadDiscoveredEncounterItem(file));
            }
        }

        if (!string.IsNullOrWhiteSpace(currentEncPath) && File.Exists(currentEncPath) && seen.Add(currentEncPath))
            items.Add(ReadDiscoveredEncounterItem(currentEncPath));

        items.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    private List<DiscoveredJobItem> DiscoverJobs(string? currentJobPath)
    {
        var items = new List<DiscoveredJobItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var jobsRoot = Path.Combine(_timelinesDir, "jobs");
        if (Directory.Exists(jobsRoot))
        {
            foreach (var file in EnumerateTimelineJsonFiles(jobsRoot))
            {
                if (seen.Add(file))
                    items.Add(ReadDiscoveredJobItem(file));
            }
        }

        if (!string.IsNullOrWhiteSpace(currentJobPath) && File.Exists(currentJobPath) && seen.Add(currentJobPath))
            items.Add(ReadDiscoveredJobItem(currentJobPath));

        items.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    private static IEnumerable<string> EnumerateTimelineJsonFiles(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            var dirName = Path.GetFileName(Path.GetDirectoryName(file) ?? string.Empty);
            if (string.Equals(dirName, "responses", StringComparison.OrdinalIgnoreCase))
                continue;
            if (file.Contains(".bak.", StringComparison.OrdinalIgnoreCase))
                continue;
            yield return Path.GetFullPath(file);
        }
    }

    private static DiscoveredEncounterItem ReadDiscoveredEncounterItem(string filePath)
    {
        string name = Path.GetFileName(filePath);
        uint? territoryId = null;
        string? encounterId = null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                encounterId = idEl.GetString();
            if (root.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(titleEl.GetString()))
                name = titleEl.GetString()!;
            else if (!string.IsNullOrWhiteSpace(encounterId))
                name = encounterId!;

            if (root.TryGetProperty("territoryId", out var tidEl) && tidEl.ValueKind == JsonValueKind.Number && tidEl.TryGetUInt32(out var tid))
                territoryId = tid;
        }
        catch
        {
        }

        territoryId ??= TryParseParentTerritoryId(filePath);
        encounterId ??= StripCompoundExtension(filePath, ".encounter");
        return new DiscoveredEncounterItem(name, filePath, territoryId, encounterId);
    }

    private static DiscoveredJobItem ReadDiscoveredJobItem(string filePath)
    {
        string name = Path.GetFileName(filePath);
        uint? territoryId = null;
        string? acrId = null;
        string? encounterId = null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = doc.RootElement;
            if (root.TryGetProperty("acrId", out var acrEl) && acrEl.ValueKind == JsonValueKind.String)
                acrId = acrEl.GetString();
            if (root.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String)
                encounterId = encEl.GetString();
            if (root.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(titleEl.GetString()))
                name = titleEl.GetString()!;
            else if (acrId is not null && encounterId is not null)
                name = $"{acrId} / {encounterId}";
        }
        catch
        {
        }

        territoryId ??= TryParseAncestorTerritoryId(filePath);
        encounterId ??= StripCompoundExtension(filePath, ".job");
        return new DiscoveredJobItem(name, filePath, territoryId, acrId, encounterId);
    }

    private string? TryAutoPairEncounter(string jobPath)
    {
        string? encounterId = null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jobPath));
            if (doc.RootElement.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String)
                encounterId = encEl.GetString();
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(encounterId))
            return null;

        var searchDirs = new List<string>();
        var encRoot = Path.Combine(_timelinesDir, "encounters");
        if (Directory.Exists(encRoot))
            searchDirs.Add(encRoot);

        var jobDir = Path.GetDirectoryName(Path.GetFullPath(jobPath));
        if (!string.IsNullOrEmpty(jobDir))
        {
            searchDirs.Add(jobDir);
            var parent1 = Path.GetDirectoryName(jobDir);
            if (!string.IsNullOrEmpty(parent1))
            {
                var siblingEnc1 = Path.Combine(parent1, "encounters");
                if (Directory.Exists(siblingEnc1))
                    searchDirs.Add(siblingEnc1);

                var parent2 = Path.GetDirectoryName(parent1);
                if (!string.IsNullOrEmpty(parent2))
                {
                    var siblingEnc2 = Path.Combine(parent2, "encounters");
                    if (Directory.Exists(siblingEnc2))
                        searchDirs.Add(siblingEnc2);
                }
            }
        }

        foreach (var dir in searchDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir))
                continue;

            foreach (var file in EnumerateTimelineJsonFiles(dir))
            {
                if (string.Equals(file, jobPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("schedule", out _))
                        continue;
                    if (root.TryGetProperty("kind", out var kEl) && kEl.ValueKind == JsonValueKind.String
                        && string.Equals(kEl.GetString(), "job", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var candidateId = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                        ? idEl.GetString()
                        : StripCompoundExtension(file, ".encounter");

                    if (string.Equals(candidateId, encounterId, StringComparison.OrdinalIgnoreCase))
                        return Path.GetFullPath(file);
                }
                catch
                {
                }
            }
        }

        return null;
    }

    private static bool EncounterMatchesJob(string encPath, string jobPath)
    {
        try
        {
            var (encId, _) = TryInspectEncounter(File.ReadAllText(encPath), encPath);
            var (_, jobEncId, _) = TryInspectJob(File.ReadAllText(jobPath));
            return !string.IsNullOrWhiteSpace(encId)
                && !string.IsNullOrWhiteSpace(jobEncId)
                && string.Equals(encId, jobEncId, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void LoadJobProfiles()
    {
        _jobProfiles.Clear();
        if (string.IsNullOrWhiteSpace(_jobProfilesDir) || !Directory.Exists(_jobProfilesDir))
            return;

        foreach (var file in Directory.EnumerateFiles(_jobProfilesDir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var doc = JobProfileLoader.Load(file);
                var name = Path.GetFileNameWithoutExtension(file);
                _jobProfiles.Add(new DiscoveredJobProfileInfo(
                    name,
                    Path.GetFullPath(file),
                    doc.AcrId,
                    doc.JobName,
                    doc.Role,
                    doc.BurstProfile,
                    doc.MitigationProfile));
            }
            catch
            {
            }
        }
    }

    private void LoadCapabilities()
    {
        _capabilities.Clear();
        var loadedByAcr = new Dictionary<string, AcrCapabilityManifest>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(_capabilitiesDir) && Directory.Exists(_capabilitiesDir))
        {
            foreach (var file in Directory.EnumerateFiles(_capabilitiesDir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var manifest = CapabilitiesCommand.DeserializeManifest(File.ReadAllText(file));
                    loadedByAcr[manifest.AcrId] = manifest;
                }
                catch
                {
                }
            }
        }

        if (loadedByAcr.Count == 0 && !string.IsNullOrWhiteSpace(_acrDir))
        {
            try
            {
                foreach (var pkg in CapabilitiesCommand.ExportFromAcrDirectory(_acrDir))
                    loadedByAcr[pkg.Manifest.AcrId] = pkg.Manifest;
            }
            catch
            {
            }
        }

        _capabilities.AddRange(loadedByAcr.Values.OrderBy(static m => m.AcrId, StringComparer.Ordinal));
    }

    private string? TryMatchProfilePathForJobJson(string? jobJson)
    {
        if (string.IsNullOrWhiteSpace(jobJson))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(jobJson);
            if (!doc.RootElement.TryGetProperty("acrId", out var acrEl) || acrEl.ValueKind != JsonValueKind.String)
                return null;

            var acrId = acrEl.GetString();
            if (string.IsNullOrWhiteSpace(acrId))
                return null;

            var matched = _jobProfiles.FirstOrDefault(p => string.Equals(p.AcrId, acrId, StringComparison.OrdinalIgnoreCase));
            return matched?.Path;
        }
        catch
        {
            return null;
        }
    }

    private void AddAllowedDirectoryForFile(string fullFilePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(fullFilePath));
        if (!string.IsNullOrEmpty(dir))
            _allowedRoots.Add(EnsureTrailingSeparator(dir));
    }

    private static bool TryValidateDraftScripts(
        IReadOnlyList<ScriptDraftItem>? scripts,
        out List<(string RelativePath, string Content)> normalized,
        out string error)
    {
        normalized = [];
        error = string.Empty;
        if (scripts is null || scripts.Count == 0)
            return true;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in scripts)
        {
            if (string.IsNullOrWhiteSpace(item.RelativePath))
            {
                error = "Script relativePath cannot be empty.";
                return false;
            }

            if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(item.RelativePath, out var cleanPath, out var reason))
            {
                error = $"Invalid script path '{item.RelativePath}': {reason}.";
                return false;
            }

            if (!seen.Add(cleanPath))
            {
                error = $"Duplicate script path '{cleanPath}'.";
                return false;
            }

            normalized.Add((cleanPath, item.Content ?? string.Empty));
        }

        return true;
    }

    private static async Task WriteScriptsToDirectoryAsync(string baseDir, List<(string RelativePath, string Content)> scripts)
    {
        var baseWithSep = EnsureTrailingSeparator(Path.GetFullPath(baseDir));
        foreach (var (rel, content) in scripts)
        {
            var dest = Path.GetFullPath(Path.Combine(baseDir, rel));
            if (!dest.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Script path '{rel}' escapes target directory.");

            EnsureParentDir(dest);
            await File.WriteAllTextAsync(dest, content, Encoding.UTF8).ConfigureAwait(false);
        }
    }

    private static (string? EncounterId, string? EncounterHash) TryInspectEncounter(string json, string origin)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? encId = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : StripCompoundExtension(origin, ".encounter");

            string? encHash = null;
            if (root.TryGetProperty("schedule", out var schedEl))
            {
                var schedule = TimelineScheduleReader.Read(schedEl, origin);
                encHash = TimelineScheduleHash.Of(schedule);
            }

            return (encId, encHash);
        }
        catch
        {
            return (null, null);
        }
    }

    private static (string? AcrId, string? EncounterId, List<string> ScriptPaths) TryInspectJob(string json)
    {
        var scripts = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var acrId = root.TryGetProperty("acrId", out var acrEl) && acrEl.ValueKind == JsonValueKind.String
                ? acrEl.GetString()
                : null;
            var encId = root.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String
                ? encEl.GetString()
                : null;

            if (root.TryGetProperty("scripts", out var scriptsEl) && scriptsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in scriptsEl.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } p)
                        scripts.Add(p);
                }
            }

            return (acrId, encId, scripts);
        }
        catch
        {
            return (null, null, scripts);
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

    private static string ResolveTimelinesDir(string? explicitDir, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        var cfg = TimelineCliConfig.Load(cliConfigPath);
        if (!string.IsNullOrWhiteSpace(cfg.TimelinesDir))
            return Path.GetFullPath(cfg.TimelinesDir);

        return Path.GetFullPath(TimelineCliConfig.DetectDefaultTimelinesDir());
    }

    private static string? ResolveCapabilitiesDir(string? explicitDir, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            var full = Path.GetFullPath(explicitDir);
            return Directory.Exists(full) ? full : null;
        }

        var cfg = TimelineCliConfig.Load(cliConfigPath);
        if (!string.IsNullOrWhiteSpace(cfg.CapabilitiesDir) && Directory.Exists(cfg.CapabilitiesDir))
            return Path.GetFullPath(cfg.CapabilitiesDir);

        foreach (var candidate in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "capabilities"),
            Path.Combine(AppContext.BaseDirectory, "..", "capabilities"),
            Path.Combine(Directory.GetCurrentDirectory(), "capabilities"),
        })
        {
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    private static string? ResolveJobProfilesDir(string? explicitDir, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            var full = Path.GetFullPath(explicitDir);
            return Directory.Exists(full) ? full : null;
        }

        var cfg = TimelineCliConfig.Load(cliConfigPath);
        if (!string.IsNullOrWhiteSpace(cfg.JobProfilesDir) && Directory.Exists(cfg.JobProfilesDir))
            return Path.GetFullPath(cfg.JobProfilesDir);

        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "job-profiles"),
            Path.Combine(AppContext.BaseDirectory, "..", "job-profiles"),
            Path.Combine(Directory.GetCurrentDirectory(), "job-profiles"),
            Path.Combine(Directory.GetCurrentDirectory(), "acr", "config", "job-profiles"),
        };

        var cursor = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && !string.IsNullOrEmpty(cursor); i++)
        {
            candidates.Add(Path.Combine(cursor, "acr", "config", "job-profiles"));
            cursor = Path.GetDirectoryName(cursor);
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    private static uint? TryParseParentTerritoryId(string filePath)
    {
        var dir = Path.GetFileName(Path.GetDirectoryName(filePath) ?? string.Empty);
        return uint.TryParse(dir, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tid) ? tid : null;
    }

    private static uint? TryParseAncestorTerritoryId(string filePath)
    {
        var acrDir = Path.GetDirectoryName(filePath);
        var territoryDir = acrDir is null ? null : Path.GetFileName(Path.GetDirectoryName(acrDir) ?? string.Empty);
        return uint.TryParse(territoryDir, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tid) ? tid : null;
    }

    private static string StripCompoundExtension(string filePath, string suffix)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^suffix.Length];
        return name;
    }

    private static string EnsureTrailingSeparator(string path)
    {
        var full = Path.GetFullPath(path);
        return full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
    }

    private static void EnsureParentDir(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    private static string? CreateBackupIfExists(string targetPath, bool backup)
    {
        if (!backup || !File.Exists(targetPath))
            return null;

        var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var candidate = $"{targetPath}.bak.{timestamp}";
        var suffix = 1;
        while (File.Exists(candidate))
        {
            candidate = $"{targetPath}.bak.{timestamp}.{suffix}";
            suffix++;
        }

        File.Copy(targetPath, candidate, overwrite: false);
        return candidate;
    }

    private static string CreateIsolatedTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ae4-studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDirectoryQuietly(string dir)
    {
        if (!Directory.Exists(dir))
            return;

        try
        {
            Directory.Delete(dir, recursive: true);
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

    private sealed record LoadRequest
    {
        public string? EncounterPath { get; init; }
        public string? JobPath { get; init; }
    }

    private sealed record ValidateRequest
    {
        public string? EncounterJson { get; init; }
        public string? JobJson { get; init; }
        public IReadOnlyList<ScriptDraftItem>? Scripts { get; init; }
        public string? Levels { get; init; }
    }

    private sealed record SaveRequest
    {
        public string? Mode { get; init; }
        public string? EncounterJson { get; init; }
        public string? JobJson { get; init; }
        public string? EncounterPath { get; init; }
        public string? JobPath { get; init; }
        public IReadOnlyList<ScriptDraftItem>? Scripts { get; init; }
        public bool? Backup { get; init; }
    }

    private sealed record ScriptDraftItem
    {
        public string RelativePath { get; init; } = string.Empty;
        public string? Content { get; init; }
    }

    private sealed record ApiErrorResponse(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("error")] string Error);

    private sealed record SaveErrorResponse(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("error")] string Error,
        [property: JsonPropertyName("validation")] ValidationReport Validation);

    private sealed record SaveSuccessResponse(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("savedPaths")] IReadOnlyList<string> SavedPaths,
        [property: JsonPropertyName("backupPaths")] IReadOnlyList<string> BackupPaths,
        [property: JsonPropertyName("validation")] ValidationReport Validation);

    private sealed record StudioStateResponse
    {
        public bool Ok { get; init; }
        public string TimelinesDir { get; init; } = string.Empty;
        public IReadOnlyList<DiscoveredEncounterItem> DiscoveredEncounters { get; init; } = [];
        public IReadOnlyList<DiscoveredJobItem> DiscoveredJobs { get; init; } = [];
        public LoadedEncounterState? Encounter { get; init; }
        public LoadedJobState? Job { get; init; }
        public IReadOnlyList<LoadedScriptState> Scripts { get; init; } = [];
        public IReadOnlyList<DiscoveredJobProfileInfo> JobProfiles { get; init; } = [];
        public IReadOnlyList<AcrCapabilityManifest> Capabilities { get; init; } = [];
    }

    private sealed record DiscoveredEncounterItem(string Name, string Path, uint? TerritoryId, string EncounterId);
    private sealed record DiscoveredJobItem(string Name, string Path, uint? TerritoryId, string? AcrId, string EncounterId);
    private sealed record LoadedEncounterState(string Path, string Json, string? EncounterId, string? EncounterHash);
    private sealed record LoadedJobState(string Path, string Json, string? AcrId, string? EncounterId);
    private sealed record LoadedScriptState(string Path, string RelativePath, string Content);

    private sealed record DiscoveredJobProfileInfo(
        string Name,
        string Path,
        string AcrId,
        string JobName,
        string Role,
        BurstProfileSpec BurstProfile,
        IReadOnlyList<MitigationSkillSpec> MitigationProfile);
}
