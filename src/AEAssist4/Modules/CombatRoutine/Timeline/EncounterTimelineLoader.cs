using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Timeline.Scripting;
using Dalamud.Plugin;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 外部 encounter timeline 加载结果。
/// </summary>
public enum EncounterTimelineLoadOutcome
{
    /// <summary>没有结果（默认值）。</summary>
    None,
    /// <summary>解析与引用校验都通过。</summary>
    Loaded,
    /// <summary>文件读不了，或 JSON 不合 schema / hash。</summary>
    InvalidJson,
    /// <summary>JSON 合法，但引用了 rotation 或 encounter 没声明的东西。</summary>
    InvalidReference
}

/// <summary>待编译的时间轴脚本输入包（已完成路径校验与源码读取）。</summary>
public sealed record TimelineScriptCompileRequest(
    string TimelineFilePath,
    IReadOnlyList<TimelineScriptSource> Sources,
    string CacheDirectory,
    string? CoreAssemblyDirectory);

/// <summary>后台或同步脚本编译的结果摘要（不直接写日志，交由框架线程统一输出）。</summary>
internal sealed record TimelineScriptCompileOutcome(
    CompiledTimelineScript? CompiledScript,
    string? ScriptInitFailureReason,
    EncounterTimelineLoadOutcome FailureOutcome,
    string FailureDiagnostic,
    IReadOnlyList<TimelineScriptDiagnostic> Warnings);

/// <summary>外部 encounter timeline 加载结果。</summary>
public sealed record EncounterTimelineLoadResult(
    EncounterTimelineLoadOutcome Outcome,
    TimelinePublication? Publication,
    string? FilePath,
    string Diagnostic,
    CompiledTimelineScript? CompiledScript = null,
    string? ScriptInitFailureReason = null,
    TimelineScriptCompileRequest? PendingScriptCompile = null);

/// <summary>
/// 某个场景下的一份候选时间轴：文件路径 + 它自己声明的 <c>acrId</c> + 显示名（文件名去扩展名）。
/// 显示名同时是用户临时选择用的稳定键。
/// </summary>
public sealed record TimelineCandidate(
    // 时间轴 JSON 的完整路径。
    string FilePath,
    // 该文件声明的适用 ACR（rotation id）。
    string AcrId,
    // 文件名去扩展名，用于界面显示与用户选择。
    string Name);

/// <summary>
/// 从宿主配置目录下的 <c>Timelines/</c> 加载外部 timeline（schema v4），支持三种布局：
/// <list type="bullet">
/// <item><c>Timelines/encounters/{territoryId}/*.encounter.json</c>（回退 <c>encounters/default/</c>）</item>
/// <item><c>Timelines/jobs/{territoryId}/{acrId}/*.job.json</c>（回退 <c>jobs/default/{acrId}/</c>，按 <c>encounterId</c> 关联副本轴并校验 <c>encounterHash</c>）</item>
/// <item>单文件 <c>Timelines/{territoryId}/*.json</c>（回退 <c>Timelines/default/</c>）</item>
/// </list>
/// 读盘只发生在 rotation 或 territory 变化这些边界上，不在每帧热路径里。
/// </summary>
[Service]
public sealed class EncounterTimelineLoader
{
    /// <summary>时间轴数据在插件配置目录下的子目录名。</summary>
    public const string TimelinesFolderName = "Timelines";

    private readonly IDalamudPluginInterface? _pluginInterface;
    private readonly RuntimePathLayout? _pathLayout;
    private readonly HashSet<string> _identityWarnings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>无参构造（供离线校验器与单元测试直接使用）。</summary>
    public EncounterTimelineLoader()
        : this(null, null)
    {
    }

    /// <summary>DI 构造（从插件接口与运行时路径布局定位 Core 程序集目录以支持流式加载回退）。</summary>
    [ActivatorUtilitiesConstructor]
    public EncounterTimelineLoader(IDalamudPluginInterface? pluginInterface, RuntimePathLayout? pathLayout = null)
    {
        _pluginInterface = pluginInterface;
        _pathLayout = pathLayout;
    }

    /// <summary>清空候选扫描期间去重过的身份解析警告，供用户点击重载时间轴后重新暴露文件错误。</summary>
    public void ClearIdentityWarnings() => _identityWarnings.Clear();

    /// <summary>
    /// 从配置根目录下的 <c>Timelines/</c> 子目录列出属于该 rotation 的候选时间轴。
    /// </summary>
    public IReadOnlyList<TimelineCandidate> FindCandidates(string configDirectory, uint territoryId, string rotationId)
        => FindCandidatesInTimelinesRoot(Path.Combine(configDirectory, TimelinesFolderName), territoryId, rotationId);

    /// <summary>
    /// 列出某个场景下属于该 rotation 的候选时间轴（直接以 <paramref name="timelinesRoot"/> 为 <c>Timelines/</c> 根目录）。
    /// </summary>
    public IReadOnlyList<TimelineCandidate> FindCandidatesInTimelinesRoot(string timelinesRoot, uint territoryId, string rotationId)
    {
        var territoryText = territoryId.ToString(CultureInfo.InvariantCulture);
        var candidates = new List<TimelineCandidate>();
        var coveredEncounters = new HashSet<string>(StringComparer.Ordinal);

        // 1. 双文件职业轴：Timelines/jobs/{territoryId}/{acrId}/*.job.json -> 回退 jobs/default/{acrId}/
        var jobDir = Path.Combine(timelinesRoot, "jobs", territoryText, rotationId);
        if (!Directory.Exists(jobDir))
            jobDir = Path.Combine(timelinesRoot, "jobs", "default", rotationId);
        if (Directory.Exists(jobDir))
        {
            var jobCandidates = new List<TimelineCandidate>();
            try
            {
                foreach (var file in Directory.EnumerateFiles(jobDir, "*.job.json"))
                {
                    if (!TryReadIdentity(file, out var acrId, out var encounterId, out var diagnostic))
                    {
                        WarnIdentityOnce(file, diagnostic);
                        continue;
                    }
                    if (!string.Equals(acrId, rotationId, StringComparison.Ordinal))
                        continue;
                    if (!string.IsNullOrWhiteSpace(encounterId))
                        coveredEncounters.Add(encounterId);
                    jobCandidates.Add(new(file, acrId, Path.GetFileNameWithoutExtension(file)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WarnIdentityOnce(jobDir, $"directory scan failed: {ex.Message}");
            }
            jobCandidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            candidates.AddRange(jobCandidates);
        }

        // 2. 单文件轴：Timelines/{territoryId}/*.json -> 回退 default/
        var singleDir = Path.Combine(timelinesRoot, territoryText);
        if (!Directory.Exists(singleDir))
            singleDir = Path.Combine(timelinesRoot, "default");
        if (Directory.Exists(singleDir))
        {
            var singleCandidates = new List<TimelineCandidate>();
            try
            {
                foreach (var file in Directory.EnumerateFiles(singleDir, "*.json"))
                {
                    if (file.EndsWith(".encounter.json", StringComparison.OrdinalIgnoreCase)
                        || file.EndsWith(".job.json", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!TryReadIdentity(file, out var acrId, out _, out var diagnostic))
                    {
                        WarnIdentityOnce(file, diagnostic);
                        continue;
                    }
                    if (!string.Equals(acrId, rotationId, StringComparison.Ordinal))
                        continue;
                    singleCandidates.Add(new(file, acrId, Path.GetFileNameWithoutExtension(file)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WarnIdentityOnce(singleDir, $"directory scan failed: {ex.Message}");
            }
            singleCandidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            candidates.AddRange(singleCandidates);
        }

        // 3. 独立副本轴：Timelines/encounters/{territoryId}/*.encounter.json -> 回退 encounters/default/
        //    若同一 encounterId 已有对应的 .job.json，则优先走职业轴不重复列出。
        var encounterDir = Path.Combine(timelinesRoot, "encounters", territoryText);
        if (!Directory.Exists(encounterDir))
            encounterDir = Path.Combine(timelinesRoot, "encounters", "default");
        if (Directory.Exists(encounterDir))
        {
            var encounterCandidates = new List<TimelineCandidate>();
            try
            {
                foreach (var file in Directory.EnumerateFiles(encounterDir, "*.encounter.json"))
                {
                    if (!TryReadEncounterIdentity(file, out var encounterId, out var diagnostic))
                    {
                        WarnIdentityOnce(file, diagnostic);
                        continue;
                    }
                    if (encounterId is not null && coveredEncounters.Contains(encounterId))
                        continue;
                    encounterCandidates.Add(new(file, rotationId, Path.GetFileNameWithoutExtension(file)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WarnIdentityOnce(encounterDir, $"directory scan failed: {ex.Message}");
            }
            encounterCandidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            candidates.AddRange(encounterCandidates);
        }

        return candidates;
    }

    /// <summary>
    /// 加载一份指定的时间轴文件（单文件、职业轴 `.job.json` 或副本轴 `.encounter.json`），校验声明名单引用后返回 <see cref="TimelinePublication"/>。
    /// 若包含 <c>scripts[]</c>，将在当前线程同步完成编译与初始化。
    /// </summary>
    public EncounterTimelineLoadResult Load(
        string filePath,
        PackageSessionKey sessionKey,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> factNames)
        => LoadCore(filePath, sessionKey, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, compileScripts: true);

    /// <summary>
    /// 仅加载并校验时间轴声明部分；若包含 <c>scripts[]</c>，仅完成路径校验与源码读取并返回
    /// <see cref="EncounterTimelineLoadResult.PendingScriptCompile"/>，供宿主在后台线程异步编译并在完成后挂载脚本。
    /// </summary>
    public EncounterTimelineLoadResult LoadWithoutScriptCompilation(
        string filePath,
        PackageSessionKey sessionKey,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> factNames)
        => LoadCore(filePath, sessionKey, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, compileScripts: false);

    private EncounterTimelineLoadResult LoadCore(
        string filePath,
        PackageSessionKey sessionKey,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> factNames,
        bool compileScripts)
    {
        string json;
        try { json = File.ReadAllText(filePath); }
        catch (Exception ex) { return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"File read failed: {ex.Message}"); }

        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException ex) { return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}"); }

        TimelinePublication publication;
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, "Schema error: top-level JSON must be an object.");

            var docKind = root.TryGetProperty("kind", out var kindEl) && kindEl.ValueKind == JsonValueKind.String
                ? kindEl.GetString()
                : null;

            var isEncounterOnly = docKind == "encounter"
                || filePath.EndsWith(".encounter.json", StringComparison.OrdinalIgnoreCase)
                || (docKind is null && !root.TryGetProperty("acrId", out _) && root.TryGetProperty("schedule", out _));

            if (isEncounterOnly)
            {
                try
                {
                    TimelineDocumentValidator.Validate(root, filePath, requireAcrId: false);
                    var schedule = TimelineScheduleReader.Read(root.GetProperty("schedule"), filePath);
                    publication = new TimelinePublication(sessionKey, new TimelineDelayNode(0), [], schedule);
                }
                catch (FormatException ex)
                {
                    return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}");
                }
            }
            else
            {
                var isJobFile = docKind == "job"
                    || filePath.EndsWith(".job.json", StringComparison.OrdinalIgnoreCase)
                    || root.TryGetProperty("encounterId", out _)
                    || root.TryGetProperty("burstPlan", out _)
                    || root.TryGetProperty("mitigationPlan", out _)
                    || root.TryGetProperty("jobResponse", out _)
                    || root.TryGetProperty("rules", out _)
                    || root.TryGetProperty("scripts", out _);

                if (isJobFile)
                {
                    try
                    {
                        TimelineDocumentValidator.Validate(root, filePath, requireAcrId: true);
                    }
                    catch (FormatException ex)
                    {
                        return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}");
                    }

                    TimelineSchedule? encounterSchedule = null;
                    if (root.TryGetProperty("encounterId", out var encIdEl)
                        && encIdEl.ValueKind == JsonValueKind.String
                        && encIdEl.GetString() is { Length: > 0 } encounterId)
                    {
                        if (!TryResolveEncounterSchedule(filePath, encounterId, out encounterSchedule, out var encOutcome, out var encDiagnostic))
                            return new(encOutcome, null, filePath, encDiagnostic);

                        var actualHash = TimelineScheduleHash.Of(encounterSchedule!);
                        var declaredHash = root.TryGetProperty("encounterHash", out var hashEl) && hashEl.ValueKind == JsonValueKind.String
                            ? hashEl.GetString()
                            : null;
                        if (!string.Equals(declaredHash, actualHash, StringComparison.Ordinal))
                        {
                            return new(
                                EncounterTimelineLoadOutcome.InvalidJson,
                                null,
                                filePath,
                                $"Encounter hash mismatch for '{encounterId}': expected '{declaredHash ?? "<missing>"}', actual '{actualHash}'.");
                        }
                    }

                    try
                    {
                        publication = TimelineJobLowering.Lower(root, encounterSchedule, sessionKey, filePath);
                    }
                    catch (FormatException ex)
                    {
                        return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}");
                    }
                }
                else
                {
                    try { publication = TimelineJsonReader.Parse(json, sessionKey); }
                    catch (FormatException ex) { return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}"); }
                }
            }
        }

        // 同目录 `responses/<文件名>.json` 存在且尚未附带 ResponsePayload 时贴回。
        if (publication.Schedule is { ResponsePayload: null } existingSchedule)
        {
            var responsePath = Path.Combine(
                Path.GetDirectoryName(filePath) ?? string.Empty,
                "responses",
                Path.GetFileNameWithoutExtension(filePath) + ".json");
            if (File.Exists(responsePath))
            {
                try
                {
                    publication = publication with
                    {
                        Schedule = TimelineResponseWindows.Bind(existingSchedule, File.ReadAllText(responsePath), responsePath),
                    };
                }
                catch (FormatException ex)
                {
                    return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Response error: {ex.Message}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Response file read failed: {ex.Message}");
                }
            }
        }

        if (!ValidateReferences(publication, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, out var diagnostic))
            return new(EncounterTimelineLoadOutcome.InvalidReference, null, filePath, diagnostic);

        CompiledTimelineScript? compiledScript = null;
        string? scriptInitFailureReason = null;
        TimelineScriptCompileRequest? pendingScriptCompile = null;
        if (publication.ScriptPaths is { Length: > 0 } scriptPaths)
        {
            if (!TryPrepareScriptCompileRequest(
                    filePath,
                    scriptPaths,
                    out var compileRequest,
                    out var scriptOutcome,
                    out var scriptDiagnostic))
            {
                return new(scriptOutcome, null, filePath, scriptDiagnostic);
            }

            if (compileScripts)
            {
                var compiledOutcome = CompilePreparedScripts(compileRequest!);
                EmitScriptWarnings(compiledOutcome.Warnings);
                if (compiledOutcome.FailureOutcome != EncounterTimelineLoadOutcome.None)
                    return new(compiledOutcome.FailureOutcome, null, filePath, compiledOutcome.FailureDiagnostic);

                compiledScript = compiledOutcome.CompiledScript;
                scriptInitFailureReason = compiledOutcome.ScriptInitFailureReason;
            }
            else
            {
                pendingScriptCompile = compileRequest;
            }
        }

        return new(EncounterTimelineLoadOutcome.Loaded, publication, filePath, "Loaded.", compiledScript, scriptInitFailureReason, pendingScriptCompile);
    }

    private bool TryPrepareScriptCompileRequest(
        string timelineFilePath,
        string[] scriptPaths,
        out TimelineScriptCompileRequest? compileRequest,
        out EncounterTimelineLoadOutcome failureOutcome,
        out string failureDiagnostic)
    {
        compileRequest = null;
        failureOutcome = EncounterTimelineLoadOutcome.None;
        failureDiagnostic = string.Empty;

        var fullTimelinePath = Path.GetFullPath(timelineFilePath);
        var timelineDir = Path.GetDirectoryName(fullTimelinePath);
        if (string.IsNullOrEmpty(timelineDir))
        {
            failureOutcome = EncounterTimelineLoadOutcome.InvalidReference;
            failureDiagnostic = "Cannot resolve directory for timeline scripts.";
            return false;
        }

        var timelineDirWithSep = timelineDir.EndsWith(Path.DirectorySeparatorChar)
            ? timelineDir
            : timelineDir + Path.DirectorySeparatorChar;

        var sources = new List<TimelineScriptSource>(scriptPaths.Length);
        for (var i = 0; i < scriptPaths.Length; i++)
        {
            var relPath = scriptPaths[i];
            if (!TimelineDocumentValidator.TryValidateRelativeScriptPath(relPath, out var normalizedRel, out var reason))
            {
                failureOutcome = EncounterTimelineLoadOutcome.InvalidReference;
                failureDiagnostic = $"Invalid script path '{relPath}': {reason}.";
                return false;
            }

            var candidatePath = Path.GetFullPath(Path.Combine(timelineDir, normalizedRel));
            if (!candidatePath.StartsWith(timelineDirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                failureOutcome = EncounterTimelineLoadOutcome.InvalidReference;
                failureDiagnostic = $"Script path '{relPath}' escapes timeline directory.";
                return false;
            }

            if (!File.Exists(candidatePath))
            {
                failureOutcome = EncounterTimelineLoadOutcome.InvalidReference;
                failureDiagnostic = $"Referenced timeline script not found: '{normalizedRel}'.";
                return false;
            }

            try
            {
                var sourceText = File.ReadAllText(candidatePath);
                sources.Add(new TimelineScriptSource(normalizedRel, candidatePath, sourceText));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failureOutcome = EncounterTimelineLoadOutcome.InvalidJson;
                failureDiagnostic = $"Timeline script read failed '{normalizedRel}': {ex.Message}";
                return false;
            }
        }

        var cacheDir = TryLocateTimelinesRootAndTerritory(fullTimelinePath, out var timelinesRoot, out _)
            ? Path.Combine(timelinesRoot, ".cache")
            : Path.Combine(timelineDir, ".cache");

        var coreDir = ResolveCoreAssemblyDirectory();
        compileRequest = new TimelineScriptCompileRequest(timelineFilePath, sources, cacheDir, coreDir);
        return true;
    }

    /// <summary>执行已准备好的时间轴脚本编译请求（纯 CPU/缓存 IO，可在后台线程调用）。</summary>
    internal static TimelineScriptCompileOutcome CompilePreparedScripts(TimelineScriptCompileRequest request)
    {
        var compileResult = TimelineScriptCompiler.CompileOrLoadFromCache(
            request.Sources,
            request.CacheDirectory,
            request.CoreAssemblyDirectory);

        var warnings = new List<TimelineScriptDiagnostic>();
        for (var i = 0; i < compileResult.Diagnostics.Count; i++)
        {
            var d = compileResult.Diagnostics[i];
            if (d.Severity == TimelineScriptDiagnosticSeverity.Warning)
                warnings.Add(d);
        }

        if (!compileResult.Success || compileResult.Compiled is null)
        {
            var allInitFailures = compileResult.Diagnostics.Count > 0;
            for (var i = 0; i < compileResult.Diagnostics.Count; i++)
            {
                if (compileResult.Diagnostics[i].Severity == TimelineScriptDiagnosticSeverity.Error
                    && compileResult.Diagnostics[i].Code != "SCRIPT-INIT")
                {
                    allInitFailures = false;
                    break;
                }
            }

            if (allInitFailures)
            {
                return new(
                    null,
                    compileResult.Diagnostics[0].Message,
                    EncounterTimelineLoadOutcome.None,
                    string.Empty,
                    warnings);
            }

            return new(
                null,
                null,
                EncounterTimelineLoadOutcome.InvalidJson,
                FormatFirstErrorDiagnostics(compileResult.Diagnostics),
                warnings);
        }

        return new(
            compileResult.Compiled,
            null,
            EncounterTimelineLoadOutcome.None,
            string.Empty,
            warnings);
    }

    /// <summary>在框架线程统一输出脚本编译产生的告警诊断。</summary>
    internal static void EmitScriptWarnings(IReadOnlyList<TimelineScriptDiagnostic> warnings)
    {
        for (var i = 0; i < warnings.Count; i++)
            CoreLogger.Warning($"Timeline script warning: {warnings[i]}");
    }

    private string? ResolveCoreAssemblyDirectory()
    {
        if (_pathLayout is not null && !string.IsNullOrWhiteSpace(_pathLayout.CoreDirectory) && Directory.Exists(_pathLayout.CoreDirectory))
            return _pathLayout.CoreDirectory;

        if (!string.IsNullOrWhiteSpace(App.CoreDirectory) && Directory.Exists(App.CoreDirectory))
            return App.CoreDirectory;

        var pluginDir = _pluginInterface?.AssemblyLocation.Directory?.FullName;
        if (!string.IsNullOrWhiteSpace(pluginDir))
        {
            var coreDir = Path.Combine(pluginDir, "Core");
            if (Directory.Exists(coreDir))
                return coreDir;

            var nestedCore = Path.Combine(pluginDir, "AEAssist4");
            if (Directory.Exists(nestedCore))
                return nestedCore;
            return pluginDir;
        }

        var resolvedCorePath = CoreEntry.ResolveAssemblyFilePath(null, null);
        return resolvedCorePath is null ? AppContext.BaseDirectory : Path.GetDirectoryName(resolvedCorePath);
    }

    private static string FormatFirstErrorDiagnostics(IReadOnlyList<TimelineScriptDiagnostic> diagnostics)
    {
        var messages = new List<string>(3);
        for (var i = 0; i < diagnostics.Count && messages.Count < 3; i++)
        {
            if (diagnostics[i].Severity == TimelineScriptDiagnosticSeverity.Error)
                messages.Add(diagnostics[i].ToString());
        }
        return messages.Count > 0
            ? $"Timeline script compilation/security error: {string.Join(" | ", messages)}"
            : "Timeline script compilation failed.";
    }

    private static bool TryResolveEncounterSchedule(
        string jobFilePath,
        string encounterId,
        out TimelineSchedule? schedule,
        out EncounterTimelineLoadOutcome outcome,
        out string diagnostic)
    {
        schedule = null;
        outcome = EncounterTimelineLoadOutcome.None;
        diagnostic = string.Empty;

        if (!TryLocateTimelinesRootAndTerritory(jobFilePath, out var timelinesRoot, out var territoryFolder))
        {
            outcome = EncounterTimelineLoadOutcome.InvalidReference;
            diagnostic = $"Referenced encounter '{encounterId}' cannot be resolved outside a Timelines directory.";
            return false;
        }

        string? encounterPath = FindEncounterFile(Path.Combine(timelinesRoot, "encounters", territoryFolder), encounterId)
            ?? FindEncounterFile(Path.Combine(timelinesRoot, "encounters", "default"), encounterId);

        if (encounterPath is null)
        {
            outcome = EncounterTimelineLoadOutcome.InvalidReference;
            diagnostic = $"Referenced encounter '{encounterId}' was not found under '{Path.Combine(timelinesRoot, "encounters")}'.";
            return false;
        }

        try
        {
            var encounterJson = File.ReadAllText(encounterPath);
            using var doc = JsonDocument.Parse(encounterJson);
            TimelineDocumentValidator.Validate(doc.RootElement, encounterPath, requireAcrId: false);
            schedule = TimelineScheduleReader.Read(doc.RootElement.GetProperty("schedule"), encounterPath);
            return true;
        }
        catch (Exception ex) when (TimelineJsonReader.IsShapeError(ex))
        {
            outcome = EncounterTimelineLoadOutcome.InvalidJson;
            diagnostic = $"Encounter '{encounterId}' schema error: {ex.Message}";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            outcome = EncounterTimelineLoadOutcome.InvalidJson;
            diagnostic = $"Encounter '{encounterId}' read failed: {ex.Message}";
            return false;
        }
    }

    private static bool TryLocateTimelinesRootAndTerritory(string jobFilePath, out string timelinesRoot, out string territoryFolder)
    {
        // 标准布局：<config>/Timelines/jobs/{territory}/{acrId}/{name}.job.json
        var acrDir = Path.GetDirectoryName(Path.GetFullPath(jobFilePath));
        var territoryDir = acrDir is null ? null : Path.GetDirectoryName(acrDir);
        var jobsDir = territoryDir is null ? null : Path.GetDirectoryName(territoryDir);
        var rootDir = jobsDir is null ? null : Path.GetDirectoryName(jobsDir);

        if (rootDir is not null
            && jobsDir is not null
            && string.Equals(Path.GetFileName(jobsDir), "jobs", StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileName(rootDir), TimelinesFolderName, StringComparison.OrdinalIgnoreCase))
        {
            timelinesRoot = rootDir;
            territoryFolder = Path.GetFileName(territoryDir)!;
            return true;
        }

        // 回退：向上查找名为 Timelines 的祖先目录。
        var cursor = acrDir;
        while (!string.IsNullOrEmpty(cursor))
        {
            if (string.Equals(Path.GetFileName(cursor), TimelinesFolderName, StringComparison.OrdinalIgnoreCase))
            {
                timelinesRoot = cursor;
                territoryFolder = "default";
                return true;
            }
            cursor = Path.GetDirectoryName(cursor);
        }

        timelinesRoot = string.Empty;
        territoryFolder = string.Empty;
        return false;
    }

    private static string? FindEncounterFile(string directory, string encounterId)
    {
        if (!Directory.Exists(directory))
            return null;

        var direct = Path.Combine(directory, encounterId + ".encounter.json");
        if (File.Exists(direct))
            return direct;

        foreach (var file in Directory.EnumerateFiles(directory, "*.encounter.json"))
        {
            if (TryReadEncounterIdentity(file, out var id, out _)
                && string.Equals(id, encounterId, StringComparison.Ordinal))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>校验外部 timeline 全部 action 与 condition 引用命中 rotation 声明的声明名单。</summary>
    internal static bool ValidateReferences(
        TimelinePublication timeline,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        var variableNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in timeline.Variables)
            variableNames.Add(definition.Name);

        return ValidateNode(timeline.Root, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);
    }

    private static bool ValidateNode(
        TimelineNode node,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> variableNames,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        switch (node)
        {
            case TimelineActionNode action:
                for (var index = 0; index < action.Actions.Length; index++)
                    if (!ValidateAction(action.Actions[index], mutationKeys, commandNames, hotkeyKeys, variableNames, out diagnostic))
                        return false;
                diagnostic = string.Empty;
                return true;

            case TimelineWaitNode wait:
                return ValidateCondition(wait.Condition, actionKeys, variableNames, factNames, out diagnostic);

            case TimelineSequenceNode sequence:
                return ValidateNodes(sequence.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

            case TimelineParallelNode parallel:
                return ValidateNodes(parallel.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

            case TimelineLoopNode loop:
                return ValidateNodes(loop.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

            default:
                diagnostic = string.Empty;
                return true;
        }
    }

    private static bool ValidateNodes(
        TimelineNode[] nodes,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> variableNames,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        for (var index = 0; index < nodes.Length; index++)
            if (!ValidateNode(nodes[index], mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic))
                return false;
        diagnostic = string.Empty;
        return true;
    }

    private static bool ValidateAction(
        TimelineTriggerAction action,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> variableNames,
        out string diagnostic)
    {
        switch (action)
        {
            case SettingMutationAction mutation when !mutationKeys.Contains(mutation.MutationKey):
                diagnostic = $"Timeline action references undeclared mutation '{mutation.MutationKey}'.";
                return false;
            case NamedCommandInvocationAction command when !commandNames.Contains(command.Name):
                diagnostic = $"Timeline action references undeclared command '{command.Name}'.";
                return false;
            case HotkeyInvocationAction hotkey when !hotkeyKeys.Contains(hotkey.HotkeyKey):
                diagnostic = $"Timeline action references undeclared hotkey '{hotkey.HotkeyKey}'.";
                return false;
            case TimelineVariableMutationAction variable when !variableNames.Contains(variable.Name):
                diagnostic = $"Timeline action references undeclared timeline variable '{variable.Name}'.";
                return false;
            default:
                diagnostic = string.Empty;
                return true;
        }
    }

    private static bool ValidateCondition(
        TimelineCondition condition,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> variableNames,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        switch (condition)
        {
            case TimelineActionCondition action when !actionKeys.Contains(action.ActionKey.Value):
                diagnostic = $"Timeline condition references undeclared action '{action.ActionKey.Value}'.";
                return false;
            case TimelineVariableCondition variable when !variableNames.Contains(variable.Name):
                diagnostic = $"Timeline condition references undeclared timeline variable '{variable.Name}'.";
                return false;
            case TimelineFactCondition fact when !factNames.Contains(fact.Name):
                diagnostic = $"Timeline condition references undeclared rotation fact '{fact.Name}'.";
                return false;
            case TimelineNotCondition not:
                return ValidateCondition(not.Operand, actionKeys, variableNames, factNames, out diagnostic);
            case TimelineAllCondition all:
                return ValidateConditions(all.Operands, actionKeys, variableNames, factNames, out diagnostic);
            case TimelineAnyCondition any:
                return ValidateConditions(any.Operands, actionKeys, variableNames, factNames, out diagnostic);
            default:
                diagnostic = string.Empty;
                return true;
        }
    }

    private static bool ValidateConditions(
        TimelineCondition[] conditions,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> variableNames,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        for (var index = 0; index < conditions.Length; index++)
        {
            if (!ValidateCondition(conditions[index], actionKeys, variableNames, factNames, out diagnostic))
                return false;
        }
        diagnostic = string.Empty;
        return true;
    }

    private static bool TryReadIdentity(string filePath, out string acrId, out string? encounterId, out string diagnostic)
    {
        acrId = string.Empty;
        encounterId = null;
        diagnostic = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out var version))
            {
                diagnostic = "top-level schemaVersion is missing";
                return false;
            }
            if (version.GetInt32() != TimelineJsonReader.SupportedSchemaVersion)
            {
                diagnostic = $"unsupported schemaVersion (expected {TimelineJsonReader.SupportedSchemaVersion})";
                return false;
            }
            if (!root.TryGetProperty("acrId", out var identity) || identity.ValueKind != JsonValueKind.String)
            {
                diagnostic = "top-level acrId is missing or not a string";
                return false;
            }
            acrId = identity.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(acrId))
            {
                diagnostic = "top-level acrId is blank";
                return false;
            }
            if (root.TryGetProperty("encounterId", out var encEl) && encEl.ValueKind == JsonValueKind.String)
                encounterId = encEl.GetString();
            return true;
        }
        catch (Exception ex) when (TimelineJsonReader.IsShapeError(ex)) { diagnostic = $"JSON parse failed: {ex.Message}"; return false; }
        catch (IOException ex) { diagnostic = $"file read failed: {ex.Message}"; return false; }
        catch (UnauthorizedAccessException ex) { diagnostic = $"file read failed: {ex.Message}"; return false; }
    }

    private static bool TryReadEncounterIdentity(string filePath, out string? encounterId, out string diagnostic)
    {
        encounterId = null;
        diagnostic = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out var version))
            {
                diagnostic = "top-level schemaVersion is missing";
                return false;
            }
            if (version.GetInt32() != TimelineJsonReader.SupportedSchemaVersion)
            {
                diagnostic = $"unsupported schemaVersion (expected {TimelineJsonReader.SupportedSchemaVersion})";
                return false;
            }
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                encounterId = idEl.GetString();
            else
                encounterId = Path.GetFileNameWithoutExtension(filePath);
            return true;
        }
        catch (Exception ex) when (TimelineJsonReader.IsShapeError(ex)) { diagnostic = $"JSON parse failed: {ex.Message}"; return false; }
        catch (IOException ex) { diagnostic = $"file read failed: {ex.Message}"; return false; }
        catch (UnauthorizedAccessException ex) { diagnostic = $"file read failed: {ex.Message}"; return false; }
    }

    private void WarnIdentityOnce(string filePath, string diagnostic)
    {
        if (_identityWarnings.Add(filePath))
            CoreLogger.Warning($"Timeline '{Path.GetFileName(filePath)}' was skipped while listing candidates: {diagnostic} [{filePath}]");
    }
}
