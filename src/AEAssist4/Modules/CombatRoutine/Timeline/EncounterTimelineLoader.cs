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
    // 界面显示名与用户选择键；第三方仓库的文件追加 `@仓库id` 以保证跨仓库唯一。
    string Name,
    // 来源仓库 id（官方为 `_baseline`）。
    string RepositoryId = TimelineRepositoryLayout.BaselineRepositoryId,
    // 来源仓库显示名。
    string RepositoryDisplayName = "AEAssist4");

/// <summary>一次候选扫描使用的仓库作用域（一个 <c>Timelines/</c> 子目录，或旧式扁平布局的根目录）。</summary>
/// <param name="Id">仓库 id；旧式扁平布局与官方仓库都是 <c>_baseline</c>。</param>
/// <param name="DisplayName">界面显示名。</param>
/// <param name="DirectoryPath">仓库目录；旧式扁平布局时为 <c>Timelines/</c> 根目录。</param>
/// <param name="Official">是否官方仓库。</param>
internal sealed record TimelineRepositoryScope(string Id, string DisplayName, string DirectoryPath, bool Official);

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
        var candidates = new List<TimelineCandidate>();
        foreach (var scope in EnumerateRepositoryScopes(timelinesRoot))
            ScanRepositoryScope(scope, territoryId, rotationId, candidates);

        return candidates;
    }

    /// <summary>
    /// 枚举 <c>Timelines/</c> 下的仓库作用域：官方 <c>_baseline</c> 优先，其次旧式扁平布局（隐含 <c>_baseline</c>），
    /// 最后其它第三方仓库按 id 排序；被拒绝的仓库（保留名/清单不符/空目录）在这里统一告警一次。
    /// </summary>
    private List<TimelineRepositoryScope> EnumerateRepositoryScopes(string timelinesRoot)
    {
        var scopes = new List<TimelineRepositoryScope>();
        foreach (var repository in TimelineRepositoryLayout.EnumerateRepositories(timelinesRoot))
        {
            if (!repository.IsValid)
            {
                WarnIdentityOnce(repository.DirectoryPath, $"timeline repository rejected: {repository.Error}");
                continue;
            }

            scopes.Add(new TimelineRepositoryScope(repository.Id, repository.DisplayName, repository.DirectoryPath, repository.Official));
        }

        scopes.Sort(static (left, right) =>
        {
            var leftBaseline = TimelineRepositoryLayout.IsBaselineRepositoryId(left.Id) ? 0 : 1;
            var rightBaseline = TimelineRepositoryLayout.IsBaselineRepositoryId(right.Id) ? 0 : 1;
            return leftBaseline != rightBaseline
                ? leftBaseline.CompareTo(rightBaseline)
                : string.CompareOrdinal(left.Id, right.Id);
        });

        // 旧式扁平布局（Timelines/encounters|jobs 直接挂在根下）只在没有显式官方仓库时读取，避免同一份轴出现两次。
        var hasExplicitBaseline = scopes.Exists(static scope => TimelineRepositoryLayout.IsBaselineRepositoryId(scope.Id));
        if (!hasExplicitBaseline && (scopes.Count == 0 || HasLegacyFlatLayout(timelinesRoot)))
        {
            scopes.Add(new TimelineRepositoryScope(
                TimelineRepositoryLayout.BaselineRepositoryId,
                "AEAssist4",
                timelinesRoot,
                Official: true));
        }

        return scopes;
    }

    private static bool HasLegacyFlatLayout(string timelinesRoot)
        => Directory.Exists(Path.Combine(timelinesRoot, TimelineRepositoryLayout.EncountersFolderName))
            || Directory.Exists(Path.Combine(timelinesRoot, TimelineRepositoryLayout.JobsFolderName))
            || Directory.Exists(Path.Combine(timelinesRoot, "default"));

    /// <summary>
    /// 扫描单个仓库作用域，按「职业轴 → 单文件轴 → 独立副本轴」收集候选；第三方仓库的候选名追加 <c>@仓库id</c>
    /// 以便与官方同名文件区分（选择键与 ImGui ID 都靠它保持唯一）。
    /// </summary>
    private void ScanRepositoryScope(
        TimelineRepositoryScope scope,
        uint territoryId,
        string rotationId,
        List<TimelineCandidate> candidates)
    {
        var territoryText = territoryId.ToString(CultureInfo.InvariantCulture);
        var coveredEncounters = new HashSet<string>(StringComparer.Ordinal);
        var repository = scope.DirectoryPath;

        // 1. 双文件职业轴：<repo>/jobs/{territoryId}/{acrId}/*.job.json -> 回退 jobs/default/{acrId}/
        var jobDir = Path.Combine(repository, TimelineRepositoryLayout.JobsFolderName, territoryText, rotationId);
        if (!Directory.Exists(jobDir))
            jobDir = Path.Combine(repository, TimelineRepositoryLayout.JobsFolderName, "default", rotationId);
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
                    jobCandidates.Add(new(file, acrId, QualifyCandidateName(scope, Path.GetFileNameWithoutExtension(file)), scope.Id, scope.DisplayName));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WarnIdentityOnce(jobDir, $"directory scan failed: {ex.Message}");
            }
            jobCandidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            candidates.AddRange(jobCandidates);
        }

        // 2. 单文件轴：<repo>/{territoryId}/*.json -> 回退 default/
        var singleDir = Path.Combine(repository, territoryText);
        if (!Directory.Exists(singleDir))
            singleDir = Path.Combine(repository, "default");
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
                    singleCandidates.Add(new(file, acrId, QualifyCandidateName(scope, Path.GetFileNameWithoutExtension(file)), scope.Id, scope.DisplayName));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WarnIdentityOnce(singleDir, $"directory scan failed: {ex.Message}");
            }
            singleCandidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            candidates.AddRange(singleCandidates);
        }

        // 3. 独立副本轴：<repo>/encounters/{territoryId}/*.encounter.json -> 回退 encounters/default/
        //    若同一仓库内该 encounterId 已有对应的 .job.json，则优先走职业轴不重复列出。
        var encounterDir = Path.Combine(repository, TimelineRepositoryLayout.EncountersFolderName, territoryText);
        if (!Directory.Exists(encounterDir))
            encounterDir = Path.Combine(repository, TimelineRepositoryLayout.EncountersFolderName, "default");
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
                    encounterCandidates.Add(new(file, rotationId, QualifyCandidateName(scope, Path.GetFileNameWithoutExtension(file)), scope.Id, scope.DisplayName));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WarnIdentityOnce(encounterDir, $"directory scan failed: {ex.Message}");
            }
            encounterCandidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            candidates.AddRange(encounterCandidates);
        }
    }

    private static string QualifyCandidateName(TimelineRepositoryScope scope, string fileNameStem)
        => TimelineRepositoryLayout.IsBaselineRepositoryId(scope.Id) ? fileNameStem : $"{fileNameStem}@{scope.Id}";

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
                    TimelineSchedule? encounterSchedule = null;
                    string? jobEncounterId = null;
                    if (root.TryGetProperty("encounterId", out var encIdEl)
                        && encIdEl.ValueKind == JsonValueKind.String
                        && encIdEl.GetString() is { Length: > 0 } encounterId)
                    {
                        jobEncounterId = encounterId;
                        if (!TryResolveEncounterSchedule(filePath, encounterId, out encounterSchedule, out var encOutcome, out var encDiagnostic))
                            return new(encOutcome, null, filePath, encDiagnostic);
                    }

                    try
                    {
                        // 配套副本轴解析在先，才能把 phaseGraph 可用性下传；否则 phaseBound 无法区分
                        // "绑定真实阶段图" 与 "引用了不存在阶段的永不可能形状"。
                        TimelineDocumentValidator.Validate(
                            root,
                            filePath,
                            requireAcrId: true,
                            encounterHasPhaseGraph: encounterSchedule is null ? null : encounterSchedule.PhaseGraph is not null);
                    }
                    catch (FormatException ex)
                    {
                        return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}");
                    }

                    if (encounterSchedule is not null)
                    {
                        var actualHash = TimelineScheduleHash.Of(encounterSchedule);
                        var declaredHash = root.TryGetProperty("encounterHash", out var hashEl) && hashEl.ValueKind == JsonValueKind.String
                            ? hashEl.GetString()
                            : null;
                        if (!string.Equals(declaredHash, actualHash, StringComparison.Ordinal))
                        {
                            return new(
                                EncounterTimelineLoadOutcome.InvalidJson,
                                null,
                                filePath,
                                $"Encounter hash mismatch for '{jobEncounterId}': expected '{declaredHash ?? "<missing>"}', actual '{actualHash}'.");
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

        var cacheDir = TryLocateTimelinesRootAndTerritory(fullTimelinePath, out var timelinesRoot, out _, out _)
            ? Path.Combine(timelinesRoot, ".cache")
            : Path.Combine(timelineDir, ".cache");

        var coreDir = ResolveCoreAssemblyDirectory();
        compileRequest = new TimelineScriptCompileRequest(timelineFilePath, sources, cacheDir, coreDir);
        return true;
    }

    /// <summary>执行已准备好的时间轴脚本编译请求（纯 CPU/缓存 IO，可在后台线程调用）。</summary>
    internal static TimelineScriptCompileOutcome CompilePreparedScripts(
        TimelineScriptCompileRequest request,
        CancellationToken cancellationToken = default)
    {
        var compileResult = TimelineScriptCompiler.CompileOrLoadFromCache(
            request.Sources,
            request.CacheDirectory,
            request.CoreAssemblyDirectory,
            cancellationToken: cancellationToken);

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

        if (!TryLocateTimelinesRootAndTerritory(jobFilePath, out var timelinesRoot, out var territoryFolder, out var repositoryDirectory))
        {
            outcome = EncounterTimelineLoadOutcome.InvalidReference;
            diagnostic = $"Referenced encounter '{encounterId}' cannot be resolved outside a Timelines directory.";
            return false;
        }

        // 解析顺序：本仓库 → 官方 _baseline 仓库 → 旧式扁平布局（新数据一律写仓库子目录）。
        var searchDirectories = new List<string>(6);
        void AddSearch(string repository, string territory)
        {
            var directory = Path.Combine(repository, TimelineRepositoryLayout.EncountersFolderName, territory);
            if (!searchDirectories.Contains(directory, StringComparer.OrdinalIgnoreCase))
                searchDirectories.Add(directory);
        }

        AddSearch(repositoryDirectory, territoryFolder);
        AddSearch(repositoryDirectory, "default");
        if (!string.Equals(repositoryDirectory, timelinesRoot, StringComparison.OrdinalIgnoreCase))
        {
            var baselineDirectory = Path.Combine(timelinesRoot, TimelineRepositoryLayout.BaselineRepositoryId);
            AddSearch(baselineDirectory, territoryFolder);
            AddSearch(baselineDirectory, "default");
            AddSearch(timelinesRoot, territoryFolder);
            AddSearch(timelinesRoot, "default");
        }

        string? encounterPath = null;
        foreach (var directory in searchDirectories)
        {
            encounterPath = FindEncounterFile(directory, encounterId);
            if (encounterPath is not null)
                break;
        }

        if (encounterPath is null)
        {
            outcome = EncounterTimelineLoadOutcome.InvalidReference;
            diagnostic = $"Referenced encounter '{encounterId}' was not found under '{Path.Combine(repositoryDirectory, TimelineRepositoryLayout.EncountersFolderName)}' or the official baseline repository.";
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

    private static bool TryLocateTimelinesRootAndTerritory(
        string jobFilePath,
        out string timelinesRoot,
        out string territoryFolder,
        out string repositoryDirectory)
    {
        // 布局：<Timelines>/<repo>/jobs/{territory}/{acrId}/{name}.job.json；旧式扁平布局没有仓库层。
        var acrDir = Path.GetDirectoryName(Path.GetFullPath(jobFilePath));
        var territoryDir = acrDir is null ? null : Path.GetDirectoryName(acrDir);
        var jobsDir = territoryDir is null ? null : Path.GetDirectoryName(territoryDir);
        var scopeDir = jobsDir is null ? null : Path.GetDirectoryName(jobsDir);

        if (acrDir is not null
            && territoryDir is not null
            && jobsDir is not null
            && scopeDir is not null
            && string.Equals(Path.GetFileName(jobsDir), "jobs", StringComparison.OrdinalIgnoreCase))
        {
            territoryFolder = Path.GetFileName(territoryDir)!;
            if (string.Equals(Path.GetFileName(scopeDir), TimelinesFolderName, StringComparison.OrdinalIgnoreCase))
            {
                timelinesRoot = scopeDir;
                repositoryDirectory = scopeDir;
                return true;
            }

            var parent = Path.GetDirectoryName(scopeDir);
            if (parent is not null && string.Equals(Path.GetFileName(parent), TimelinesFolderName, StringComparison.OrdinalIgnoreCase))
            {
                timelinesRoot = parent;
                repositoryDirectory = scopeDir;
                return true;
            }
        }

        // 回退：向上查找名为 Timelines 的祖先目录，按旧式扁平布局处理。
        var cursor = acrDir;
        while (!string.IsNullOrEmpty(cursor))
        {
            if (string.Equals(Path.GetFileName(cursor), TimelinesFolderName, StringComparison.OrdinalIgnoreCase))
            {
                timelinesRoot = cursor;
                repositoryDirectory = cursor;
                territoryFolder = "default";
                return true;
            }
            cursor = Path.GetDirectoryName(cursor);
        }

        timelinesRoot = string.Empty;
        territoryFolder = string.Empty;
        repositoryDirectory = string.Empty;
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

            case TimelineConfirmedNode confirmed when !actionKeys.Contains(confirmed.ActionKey.Value):
                diagnostic = $"Timeline confirmation references undeclared action '{confirmed.ActionKey.Value}'.";
                return false;

            case TimelineScopeNode scope:
                return ValidateNodes(scope.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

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
