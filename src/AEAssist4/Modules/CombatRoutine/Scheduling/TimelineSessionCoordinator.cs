using System.Diagnostics.CodeAnalysis;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using AEAssist4.Timeline.Scripting;
using Dalamud.Plugin;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.CombatRoutine;

// 时间轴会话协调器：负责场景/ACR 候选发现、外部轴加载、异步 C# 脚本编译协调、战后复盘与爆发暂缓控制。
[Service]
public sealed class TimelineSessionCoordinator : IDisposable
{
    private readonly EncounterTimelineLoader _timelineLoader;
    // ACR 可读的当前时间轴快照。写入只在这里；ACR 经 ICombatTimeline 读到同一份对象。
    private readonly CombatTimelineService? _timelineSnapshot;
    private readonly FrameworkDispatcher? _dispatcher;
    private readonly bool _allowAsyncScriptCompilation;
    private readonly string _runtimeRoot;
    private readonly string _pluginConfigDirectory;
    private readonly RuntimePathLayout? _pathLayout;
    private readonly TimelineFightRecapTracker _recapTracker = new();

    private AsyncScriptCompileCoordinator? _scriptCompileCoordinator;
    private bool _disposed;
    private string? _explicitTimelinesDirectory;
    private bool _timelineHoldsBurst;
    private bool _scopeHoldsBurst;
    private bool _timelineHoldsInterrupt;
    private PackageSessionKey _timelineOwner;
    private uint _lastTerritoryId;
    private TimelinePublication? _activeTimeline;
    // 当前场景下属于当前 rotation 的候选（按显示名排过序）。UI 用它渲染下拉。
    private IReadOnlyList<TimelineCandidate> _timelineCandidates = [];
    private IReadOnlyList<string> _timelineCandidateNames = [];
    // 用户在本会话里临时指定的候选显示名；null = 自动取第一份。不落盘，换 rotation 或重载即失效。
    private string? _timelineOverride;
    // 上一次据此解析过时间轴的 override 值——它变了就得重新挑一份。
    private string? _appliedTimelineOverride;
    private string? _activeTimelineName;
    private TimelineScriptHost? _scriptHost;
    private EncounterSensorHost? _encounterSensorHost;
    private bool _timelineReloadRequested;
    private string? _activeTimelineFilePath;
    private EncounterTimelineLoadOutcome _lastTimelineOutcome;
    private string? _lastTimelineDiagnostic;
    private TimelinePhaseState _lastObservedPhaseState;
    private string? _lastTrackedPhaseId;
    private long _lastObservedRunGeneration;
    private bool _scriptTripRecorded;
    // 时间轴两条静默 continue 各一个集合：键直接取包内的声明键（已存在的字符串），不拼新的。
    private LogOnceSet _timelineHotkeyMissGate;
    private LogOnceSet _timelineRequestMissGate;

    [ActivatorUtilitiesConstructor]
    public TimelineSessionCoordinator(
        EncounterTimelineLoader timelineLoader,
        IDalamudPluginInterface pluginInterface,
        CombatTimelineService? timelineSnapshot = null,
        FrameworkDispatcher? frameworkDispatcher = null,
        IClock? clock = null,
        RuntimePathLayout? pathLayout = null)
    {
        _timelineLoader = timelineLoader;
        _timelineSnapshot = timelineSnapshot;
        _dispatcher = frameworkDispatcher;
        _allowAsyncScriptCompilation = frameworkDispatcher is not null && (clock is null or Clock);
        _pathLayout = pathLayout;
        _runtimeRoot = pathLayout?.RuntimeRoot
            ?? pluginInterface.AssemblyLocation?.Directory?.FullName
            ?? Path.GetDirectoryName(typeof(TimelineSessionCoordinator).Assembly.Location)
            ?? AppContext.BaseDirectory;
        _pluginConfigDirectory = pluginInterface.GetPluginConfigDirectory();
    }

    public IReadOnlyList<string> CandidateNames => _timelineCandidateNames;
    public int CandidateCount => _timelineCandidates.Count;
    public string? ActiveTimelineName => _activeTimelineName;
    public bool HoldsBurst => _timelineHoldsBurst || _scopeHoldsBurst;
    public bool HoldsInterrupt => _timelineHoldsInterrupt;
    internal TimelineSchedule? CurrentSchedule => _activeTimeline?.Schedule;
    internal TimelinePhaseState CurrentPhaseState => _lastObservedPhaseState;

    public string EffectiveTimelinesDirectory =>
        _explicitTimelinesDirectory
        ?? _pathLayout?.TimelinesDirectory
        ?? RuntimePathLayout.ResolveTimelinesDirectory(_runtimeRoot, _pluginConfigDirectory);

    public void SelectTimeline(string? candidateName)
        => _timelineOverride = string.IsNullOrWhiteSpace(candidateName) ? null : candidateName;

    public void SetTimelinesDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var full = Path.GetFullPath(directory);
        if (string.Equals(_explicitTimelinesDirectory, full, StringComparison.OrdinalIgnoreCase))
            return;
        _explicitTimelinesDirectory = full;
        _timelineReloadRequested = true;
    }

    public void Reload()
    {
        _timelineReloadRequested = true;
        _timelineLoader.ClearIdentityWarnings();
    }

    public TimelineRuntimeStatus GetStatus()
    {
        var scriptState = _scriptHost switch
        {
            null => TimelineScriptRuntimeState.None,
            { IsTripped: true } => TimelineScriptRuntimeState.Tripped,
            _ => TimelineScriptRuntimeState.Active,
        };
        return new TimelineRuntimeStatus(
            _activeTimelineName,
            _activeTimelineFilePath,
            _lastTimelineOutcome,
            _lastTimelineDiagnostic,
            _lastObservedPhaseState.PhaseId,
            _lastObservedPhaseState.PhaseElapsedMs,
            scriptState,
            _scriptHost?.TripReason,
            EffectiveTimelinesDirectory,
            _recapTracker.Count);
    }

    public string BuildRecapMarkdown() => _recapTracker.BuildMarkdownSummary(GetStatus());

    public void ResetDispatchGates()
    {
        _timelineHotkeyMissGate.Reset();
        _timelineRequestMissGate.Reset();
    }

    public void Tick(in CombatFrame frame, LoadedRotation active, TimelineInterpreter timeline, IBindingDispatcher dispatcher)
    {
        // 换 rotation 时把临时选择丢掉——那是上一个 ACR 的名字，留给下一个没有意义。
        if (_timelineOwner != active.SessionKey)
            _timelineOverride = null;
        var needReload = _timelineReloadRequested
                         || _timelineOwner != active.SessionKey
                         || _lastTerritoryId != frame.Header.TerritoryId
                         || _appliedTimelineOverride != _timelineOverride;
        if (needReload)
        {
            _timelineReloadRequested = false;
            DisposeTimelineScript();
            _timelineHoldsBurst = false;
            _scopeHoldsBurst = false;
            _timelineHoldsInterrupt = false;
            _lastTerritoryId = frame.Header.TerritoryId;
            _timelineOwner = active.SessionKey;
            _appliedTimelineOverride = _timelineOverride;
            _activeTimeline = ResolveActiveTimeline(active, frame.Header.TerritoryId, out var pendingScriptMount);
            // Publish 拒绝或无有效时间轴时，清空解释器上一份计划，避免跨轴残留状态。
            if (_activeTimeline is null)
            {
                timeline.Clear();
            }
            else if (timeline.Publish(_activeTimeline, active.SessionKey) is var rejection
                && rejection != TimelineRejectionReason.None)
            {
                CoreLogger.Warning($"Timeline '{_activeTimelineName}' was rejected by the runtime ({rejection}); continuing without a timeline.");
                DisposeTimelineScript();
                _activeTimeline = null;
                _activeTimelineName = null;
                _lastTimelineOutcome = EncounterTimelineLoadOutcome.InvalidReference;
                _lastTimelineDiagnostic = $"Runtime rejected timeline: {rejection}";
                timeline.Clear();
            }
            else if (pendingScriptMount is { } mount && _dispatcher is { } frameworkDispatcher)
            {
                _scriptCompileCoordinator ??= new AsyncScriptCompileCoordinator(frameworkDispatcher);
                _scriptCompileCoordinator.Start(mount.JobRequest, mount.EncounterRequest, (generation, jobOutcome, encounterOutcome) =>
                    CompleteAsyncScriptCompile(generation, mount, timeline, jobOutcome, encounterOutcome));
            }

            _lastObservedPhaseState = _activeTimeline is null ? default : timeline.PhaseState;
            _lastObservedRunGeneration = timeline.RunGeneration;
            _lastTrackedPhaseId = null;
            _scriptTripRecorded = false;
            _recapTracker.Reset(_activeTimelineName, active.Identity.RotationId.Value, frame.Header.TerritoryId);
        }

        // ACR 的 ICombatTimeline 与这里读的是同一份快照；加载/拒绝/换轴后立刻可见。
        // 放在 Tick 之前：本帧 resolver 读到的就是本帧生效的轴。
        _timelineSnapshot?.Set(_activeTimeline?.Schedule);
        if (_activeTimeline is null)
            return;

        // 解释器按帧携带的遭遇事实自己判断"战斗相关"，宿主不必每帧再喂身份四元组。
        // 命名事实由 ACR 在上一帧的 OnUpdate 里写（它在时间轴之后跑），所以这里拿到的是上一帧的值。
        var run = timeline.RunGeneration;
        var scriptHost = _scriptHost;
        var encounterSensorHost = _encounterSensorHost;
        timeline.Tick(frame, active.Rotation.FactSource, scriptHost, encounterSensorHost);
        _scopeHoldsBurst = timeline.ScopeHoldsBurst;
        if (timeline.RunGeneration != run || timeline.RunGeneration != _lastObservedRunGeneration)
        {
            _timelineHoldsBurst = false;
            _timelineHoldsInterrupt = false;
            _lastObservedRunGeneration = timeline.RunGeneration;
            _lastTrackedPhaseId = null;
            _scriptTripRecorded = false;
            _recapTracker.Reset(_activeTimelineName, active.Identity.RotationId.Value, frame.Header.TerritoryId);
        }

        var phaseState = timeline.PhaseState;
        _lastObservedPhaseState = phaseState;
        _timelineSnapshot?.SetPhaseState(phaseState);

        if (frame.Encounter.InCombat != true && frame.Encounter.CountdownRemainingMs is null)
            return;

        var combatElapsedMs = frame.Encounter.CombatElapsedMs ?? 0L;
        var phaseId = phaseState.PhaseId;
        if (frame.Encounter.InCombat == true
            && !string.Equals(phaseId, _lastTrackedPhaseId, StringComparison.Ordinal))
        {
            _recapTracker.RecordPhaseTransition(combatElapsedMs, _lastTrackedPhaseId, phaseId);
            _lastTrackedPhaseId = phaseId;
        }

        foreach (var action in timeline.DrainDispatched())
        {
            if (action is SettingMutationAction mutation)
            {
                if (!ApplyTimelineFrameworkMutation(mutation.MutationKey))
                    active.Ui.ApplyMutation(mutation.MutationKey);
                _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "mutation", mutation.MutationKey);
                continue;
            }

            if (action is HotkeyInvocationAction invocation)
            {
                DispatchHotkey(invocation.HotkeyKey, active, dispatcher, combatElapsedMs, phaseId);
                continue;
            }

            if (action is NamedCommandInvocationAction command)
            {
                dispatcher.Dispatch(
                    new Binding(BindingKind.Command, command.Name),
                    active.SessionKey,
                    invokerKey: null,
                    arguments: command.Arguments);
                _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "command", command.Name);
            }
        }

        if (scriptHost is not null)
        {
            scriptHost.EndFrame();
            DrainScriptOutputs(scriptHost, active, dispatcher, combatElapsedMs, phaseId);
            if (scriptHost.IsTripped && !_scriptTripRecorded)
            {
                _recapTracker.RecordScriptTripped(combatElapsedMs, phaseId, scriptHost.TripReason ?? "script-tripped");
                _scriptTripRecorded = true;
            }
        }

        encounterSensorHost?.EndFrame();
    }

    public void ResetSession()
    {
        DisposeTimelineScript();
        _timelineOwner = default;
        _timelineHoldsBurst = false;
        _scopeHoldsBurst = false;
        _timelineHoldsInterrupt = false;
        _timelineReloadRequested = false;
        _appliedTimelineOverride = null;
        _timelineOverride = null;
        _activeTimeline = null;
        _activeTimelineName = null;
        _activeTimelineFilePath = null;
        _lastTimelineOutcome = EncounterTimelineLoadOutcome.None;
        _lastTimelineDiagnostic = null;
        _lastObservedPhaseState = default;
        _lastTrackedPhaseId = null;
        _lastObservedRunGeneration = 0;
        _scriptTripRecorded = false;
        _recapTracker.Reset(null, null, 0);
        _timelineSnapshot?.Set(null);
        _timelineCandidates = [];
        _timelineCandidateNames = [];
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        DisposeTimelineScript();
        _scriptCompileCoordinator?.Dispose();
    }

    private void DispatchHotkey(string hotkeyKey, LoadedRotation active, IBindingDispatcher dispatcher, long combatElapsedMs, string? phaseId)
    {
        // 与物理热键同口径派发：PriorityRequest 须按 SourceKey 取模板重载。
        RotationHotkey? declared = null;
        var hotkeys = active.Ui.Definition.Hotkeys;
        for (var i = 0; i < hotkeys.Count; i++)
        {
            if (string.Equals(hotkeys[i].Key, hotkeyKey, StringComparison.Ordinal))
            {
                declared = hotkeys[i];
                break;
            }
        }
        if (declared is null)
        {
            // 静默 continue 既不会报错也不会生效，作者只看到"这条时间轴动作没反应"。
            if (_timelineHotkeyMissGate.ShouldLog(hotkeyKey.GetHashCode()))
                CoreLogger.Warning($"ACR timeline: dropped dispatch hotkeyKey={hotkeyKey} reason=undeclared-hotkey");
            _recapTracker.RecordActionDropped(combatElapsedMs, phaseId, hotkeyKey, "undeclared-hotkey");
            return;
        }
        if (declared.Binding.Kind == BindingKind.PriorityRequest)
        {
            // 指向 PriorityRequest 的模板要按 SourceKey 从 Definition.PriorityRequests 里重载，
            // 解析不到就是作者把名字写错了；键空间来自包内声明表，有界。
            PriorityRequestTemplate? request = null;
            var requests = active.Ui.Definition.PriorityRequests;
            for (var i = 0; i < requests.Count; i++)
            {
                if (string.Equals(requests[i].SourceKey, declared.Binding.Name, StringComparison.Ordinal))
                {
                    request = requests[i];
                    break;
                }
            }
            if (request is { } resolvedRequest)
            {
                dispatcher.Dispatch(resolvedRequest, InvocationKind.Hotkey, declared.Key, active.SessionKey);
                _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "hotkey", declared.Key);
            }
            else
            {
                if (_timelineRequestMissGate.ShouldLog(declared.Binding.Name.GetHashCode()))
                    CoreLogger.Warning($"ACR timeline: dropped dispatch hotkeyKey={declared.Key} requestKey={declared.Binding.Name} reason=unresolved-request-template");
                _recapTracker.RecordActionDropped(combatElapsedMs, phaseId, declared.Key, "unresolved-request-template");
            }
            return;
        }
        if (declared.Binding.Kind == BindingKind.Mutation && ApplyTimelineFrameworkMutation(declared.Binding.Name))
        {
            _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "hotkey", declared.Key);
            return;
        }
        dispatcher.Dispatch(declared.Binding, active.SessionKey, declared.Key);
        _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "hotkey", declared.Key);
    }

    private void DrainScriptOutputs(
        TimelineScriptHost scriptHost,
        LoadedRotation active,
        IBindingDispatcher dispatcher,
        long combatElapsedMs,
        string? phaseId)
    {
        var pendingMutations = scriptHost.PendingMutations;
        for (var i = 0; i < pendingMutations.Count; i++)
        {
            var key = pendingMutations[i];
            if (!ApplyTimelineFrameworkMutation(key))
                active.Ui.ApplyMutation(key);
            _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "mutation", key);
        }

        var pendingCommands = scriptHost.PendingCommandCalls;
        for (var i = 0; i < pendingCommands.Count; i++)
        {
            var call = pendingCommands[i];
            dispatcher.Dispatch(new Binding(BindingKind.Command, call.CommandName), active.SessionKey, invokerKey: null, arguments: call.Arguments);
            _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "command", call.CommandName);
        }

        var pendingHotkeys = scriptHost.PendingHotkeys;
        for (var i = 0; i < pendingHotkeys.Count; i++)
            DispatchHotkey(pendingHotkeys[i], active, dispatcher, combatElapsedMs, phaseId);

        if (scriptHost.PendingBurstHold is { } hold)
            _timelineHoldsBurst = hold;

        scriptHost.ClearBufferedOutputs();
    }

    // 时间轴只能在当前一轮内暂缓爆发或抑制自动打断；全局开关始终拥有最终决定权。
    private bool ApplyTimelineFrameworkMutation(string key)
    {
        if (FrameworkBurst.IsMutation(key))
        {
            _timelineHoldsBurst = key == FrameworkBurst.Disable;
            return true;
        }

        if (FrameworkInterrupt.IsMutation(key))
        {
            _timelineHoldsInterrupt = key == FrameworkInterrupt.Disable;
            return true;
        }

        return false;
    }

    private TimelinePublication? ResolveActiveTimeline(
        LoadedRotation rotation,
        uint territoryId,
        out PendingScriptMount? pendingScriptMount)
    {
        pendingScriptMount = null;

        // 外部 timeline 归主工程：场景（territory）→ 按 acrId 过滤 → 多份时用用户临时选择。
        // 无匹配则返回 null，职业循环照常跑。
        var mutationKeys = (rotation.Ui.Definition.Mutations ?? []).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        mutationKeys.Add(FrameworkBurst.Enable);
        mutationKeys.Add(FrameworkBurst.Disable);
        mutationKeys.Add(FrameworkInterrupt.Enable);
        mutationKeys.Add(FrameworkInterrupt.Disable);
        // 没有 plan 名的白名单：外部数据不得命名 plan，时间轴影响 plan 激活只能靠写偏好（mutation）。
        var commandNames = rotation.Rotation.NamedCommands.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var hotkeyKeys = rotation.Ui.Definition.Hotkeys.Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        // action 确认键引用的是 catalog 键，也得进白名单——不校验的话，写错只会静默永不确认。
        var actionKeys = rotation.Rotation.ActionCatalog.Entries.Select(entry => entry.Key.Value).ToHashSet(StringComparer.Ordinal);
        // 命名事实名也进白名单：脚本中写错事实名要当场拒，不能等到运行期静默永不通过。
        var factNames = rotation.Rotation.FactDeclarations.Select(fact => fact.Name).ToHashSet(StringComparer.Ordinal);

        Dictionary<string, CommandSpec>? commandSpecs = null;
        foreach (var cmd in rotation.Rotation.NamedCommands)
        {
            if (cmd.Spec is { } spec)
            {
                commandSpecs ??= new Dictionary<string, CommandSpec>(StringComparer.Ordinal);
                commandSpecs[cmd.Name] = spec;
            }
        }

        _timelineCandidates = _timelineLoader.FindCandidatesInTimelinesRoot(EffectiveTimelinesDirectory, territoryId, rotation.Identity.RotationId.Value);
        _timelineCandidateNames = _timelineCandidates.Select(candidate => candidate.Name).ToArray();

        if (PickTimelineCandidate() is not { } candidate)
        {
            _activeTimelineName = null;
            _activeTimelineFilePath = null;
            _lastTimelineOutcome = EncounterTimelineLoadOutcome.None;
            _lastTimelineDiagnostic = null;
            return null;
        }

        var result = _allowAsyncScriptCompilation
            ? _timelineLoader.LoadWithoutScriptCompilation(candidate.FilePath, rotation.SessionKey, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, commandSpecs)
            : _timelineLoader.Load(candidate.FilePath, rotation.SessionKey, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, commandSpecs);

        _activeTimelineFilePath = result.FilePath ?? candidate.FilePath;
        _lastTimelineOutcome = result.Outcome;
        if (result.Outcome == EncounterTimelineLoadOutcome.Loaded && result.Publication is { } external)
        {
            _activeTimelineName = candidate.Name;
            _lastTimelineDiagnostic = null;

            if (result.PendingScriptCompile is not null || result.PendingEncounterScriptCompile is not null)
            {
                pendingScriptMount = new PendingScriptMount(
                    rotation.SessionKey,
                    territoryId,
                    candidate.Name,
                    _activeTimelineFilePath,
                    result.PendingScriptCompile,
                    result.PendingEncounterScriptCompile,
                    external.Schedule,
                    external.ScriptPaths,
                    external.EncounterScriptPaths,
                    mutationKeys,
                    commandNames,
                    hotkeyKeys,
                    actionKeys,
                    factNames,
                    commandSpecs);
            }
            else
            {
                if (result.CompiledScript is not null || result.ScriptInitFailureReason is not null)
                {
                    _scriptHost = CreateScriptHost(
                        external.Schedule,
                        external.JobPlan,
                        mutationKeys,
                        commandNames,
                        hotkeyKeys,
                        commandSpecs,
                        result.CompiledScript,
                        result.ScriptInitFailureReason);
                }

                if (result.CompiledEncounterScript is not null || result.EncounterScriptInitFailureReason is not null)
                {
                    _encounterSensorHost = CreateEncounterSensorHost(
                        external.Schedule,
                        external.EncounterPlan,
                        result.CompiledEncounterScript,
                        result.EncounterScriptInitFailureReason);
                }
            }
            return external;
        }

        result.CompiledScript?.Dispose();
        result.CompiledEncounterScript?.Dispose();

        // 静默处理的话：文件写坏、引用写错、schema 版本不对，作者看到的只是"时间轴没生效"。
        // 数据从包里搬出来之后"忘了放"会变成常态，至少要留下一条能查的日志。
        CoreLogger.Warning($"Timeline '{candidate.Name}' failed to load ({result.Outcome}): {result.Diagnostic} [{result.FilePath}]");
        _activeTimelineName = null;
        _lastTimelineDiagnostic = result.Diagnostic;
        return null;
    }

    private void CompleteAsyncScriptCompile(
        long generation,
        PendingScriptMount mount,
        TimelineInterpreter timeline,
        TimelineScriptCompileOutcome? jobOutcome,
        TimelineScriptCompileOutcome? encounterOutcome)
    {
        if (encounterOutcome is not null)
            EncounterTimelineLoader.EmitScriptWarnings(encounterOutcome.Warnings);
        if (jobOutcome is not null)
            EncounterTimelineLoader.EmitScriptWarnings(jobOutcome.Warnings);

        if (_disposed
            || _scriptCompileCoordinator is null
            || generation != _scriptCompileCoordinator.Generation
            || _activeTimeline is null
            || _timelineOwner != mount.SessionKey
            || _lastTerritoryId != mount.TerritoryId
            || !string.Equals(_activeTimelineFilePath, mount.ActiveTimelineFilePath, StringComparison.OrdinalIgnoreCase))
        {
            jobOutcome?.CompiledScript?.Dispose();
            encounterOutcome?.CompiledScript?.Dispose();
            return;
        }

        if (encounterOutcome is { FailureOutcome: not EncounterTimelineLoadOutcome.None })
        {
            jobOutcome?.CompiledScript?.Dispose();
            FailAsyncMount(mount, timeline, encounterOutcome.FailureOutcome, encounterOutcome.FailureDiagnostic);
            return;
        }

        if (jobOutcome is { FailureOutcome: not EncounterTimelineLoadOutcome.None })
        {
            encounterOutcome?.CompiledScript?.Dispose();
            FailAsyncMount(mount, timeline, jobOutcome.FailureOutcome, jobOutcome.FailureDiagnostic);
            return;
        }

        CompiledTimelineScript? compiledEncounterScript = null;
        TimelineCompiledEncounterPlan? encounterPlan = null;
        string? encounterInitFailure = null;
        if (encounterOutcome is not null)
        {
            if (encounterOutcome.ScriptInitFailureReason is not null)
            {
                encounterInitFailure = encounterOutcome.ScriptInitFailureReason;
            }
            else if (encounterOutcome.CompiledScript is { } compiledEncounter)
            {
                var encExtraction = TimelineEncounterPlanExtractor.Extract(compiledEncounter, mount.Schedule);
                EncounterTimelineLoader.EmitPlanWarnings(encExtraction.Diagnostics);
                if (!encExtraction.Success || encExtraction.Plan is null)
                {
                    compiledEncounter.Dispose();
                    jobOutcome?.CompiledScript?.Dispose();
                    FailAsyncMount(
                        mount,
                        timeline,
                        EncounterTimelineLoadOutcome.InvalidJson,
                        EncounterTimelineLoader.FormatPlanDiagnostics(encExtraction.Diagnostics));
                    return;
                }

                compiledEncounterScript = compiledEncounter;
                encounterPlan = encExtraction.Plan;
            }
        }

        CompiledTimelineScript? compiledJobScript = null;
        TimelineCompiledJobPlan? jobPlan = null;
        string? jobInitFailure = null;
        if (jobOutcome is not null)
        {
            if (jobOutcome.ScriptInitFailureReason is not null)
            {
                jobInitFailure = jobOutcome.ScriptInitFailureReason;
            }
            else if (jobOutcome.CompiledScript is { } compiledJob)
            {
                var extraction = TimelineScriptPlanExtractor.Extract(compiledJob, mount.Schedule);
                EncounterTimelineLoader.EmitPlanWarnings(extraction.Diagnostics);
                if (!extraction.Success || extraction.Plan is null)
                {
                    compiledJob.Dispose();
                    compiledEncounterScript?.Dispose();
                    FailAsyncMount(
                        mount,
                        timeline,
                        EncounterTimelineLoadOutcome.InvalidJson,
                        EncounterTimelineLoader.FormatPlanDiagnostics(extraction.Diagnostics));
                    return;
                }

                if (!EncounterTimelineLoader.ValidateJobPlanReferences(
                        extraction.Plan,
                        mount.MutationKeys,
                        mount.CommandNames,
                        mount.CommandSpecs,
                        mount.HotkeyKeys,
                        mount.ActionKeys,
                        mount.FactNames,
                        out var refDiagnostic))
                {
                    compiledJob.Dispose();
                    compiledEncounterScript?.Dispose();
                    FailAsyncMount(mount, timeline, EncounterTimelineLoadOutcome.InvalidReference, refDiagnostic);
                    return;
                }

                compiledJobScript = compiledJob;
                jobPlan = extraction.Plan;
            }
        }

        var updatedSchedule = mount.Schedule is not null && jobPlan is not null && jobPlan.ProjectedBurstWindows.Count > 0
            ? mount.Schedule.WithBurstWindows(jobPlan.ProjectedBurstWindows)
            : mount.Schedule;

        var updatedPublication = new TimelinePublication(
            mount.SessionKey,
            updatedSchedule,
            mount.ScriptPaths,
            jobPlan,
            compiledJobScript,
            mount.EncounterScriptPaths,
            encounterPlan,
            compiledEncounterScript);

        var rejection = timeline.Publish(updatedPublication, mount.SessionKey);
        if (rejection != TimelineRejectionReason.None)
        {
            compiledJobScript?.Dispose();
            compiledEncounterScript?.Dispose();
            FailAsyncMount(
                mount,
                timeline,
                EncounterTimelineLoadOutcome.InvalidReference,
                $"Runtime rejected timeline: {rejection}");
            return;
        }

        _activeTimeline = updatedPublication;
        _timelineSnapshot?.Set(updatedSchedule);
        _lastObservedRunGeneration = timeline.RunGeneration;
        _lastObservedPhaseState = timeline.PhaseState;

        DisposeTimelineScriptHostOnly();
        if (compiledJobScript is not null || jobInitFailure is not null)
        {
            _scriptHost = CreateScriptHost(
                updatedSchedule,
                jobPlan,
                mount.MutationKeys,
                mount.CommandNames,
                mount.HotkeyKeys,
                mount.CommandSpecs,
                compiledJobScript,
                jobInitFailure);
        }

        DisposeEncounterSensorHostOnly();
        if (compiledEncounterScript is not null || encounterInitFailure is not null)
        {
            _encounterSensorHost = CreateEncounterSensorHost(
                updatedSchedule,
                encounterPlan,
                compiledEncounterScript,
                encounterInitFailure);
        }
    }

    private void FailAsyncMount(
        PendingScriptMount mount,
        TimelineInterpreter timeline,
        EncounterTimelineLoadOutcome failureOutcome,
        string failureDiagnostic)
    {
        CoreLogger.Warning($"Timeline '{mount.CandidateName}' failed to load ({failureOutcome}): {failureDiagnostic} [{mount.ActiveTimelineFilePath}]");
        DisposeTimelineScriptHostOnly();
        DisposeEncounterSensorHostOnly();
        _timelineHoldsBurst = false;
        _scopeHoldsBurst = false;
        _timelineHoldsInterrupt = false;
        _activeTimeline = null;
        _activeTimelineName = null;
        _lastTimelineOutcome = failureOutcome;
        _lastTimelineDiagnostic = failureDiagnostic;
        _lastObservedPhaseState = default;
        _lastTrackedPhaseId = null;
        timeline.Clear();
        _timelineSnapshot?.Set(null);
    }

    private static TimelineScriptHost CreateScriptHost(
        TimelineSchedule? schedule,
        TimelineCompiledJobPlan? jobPlan,
        HashSet<string> mutationKeys,
        HashSet<string> commandNames,
        HashSet<string> hotkeyKeys,
        Dictionary<string, CommandSpec>? commandSpecs,
        CompiledTimelineScript? compiledScript,
        string? initFailureReason)
        => compiledScript is not null
            ? new TimelineScriptHost(compiledScript, jobPlan, schedule, mutationKeys, commandNames, hotkeyKeys, commandSpecs: commandSpecs)
            : TimelineScriptHost.CreateTripped(
                initFailureReason ?? "script initialization failed",
                schedule,
                mutationKeys,
                commandNames,
                hotkeyKeys,
                commandSpecs: commandSpecs);

    private static EncounterSensorHost CreateEncounterSensorHost(
        TimelineSchedule? schedule,
        TimelineCompiledEncounterPlan? encounterPlan,
        CompiledTimelineScript? compiledEncounterScript,
        string? initFailureReason)
        => compiledEncounterScript is not null
            ? new EncounterSensorHost(compiledEncounterScript, encounterPlan, schedule)
            : EncounterSensorHost.CreateTripped(
                initFailureReason ?? "encounter sensor initialization failed",
                schedule);

    // 场景与 acrId 过滤已经由 FindCandidates 做完；这里只处理"仍有多份"：用户选过就用他选的，
    // 没选过（或选的那份在当前场景里不存在）就取排在最前的那份，结果是确定的。
    private TimelineCandidate? PickTimelineCandidate()
    {
        if (_timelineCandidates.Count == 0)
            return null;
        if (_timelineOverride is { } name)
        {
            foreach (var candidate in _timelineCandidates)
            {
                if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
                    return candidate;
            }
        }
        return _timelineCandidates[0];
    }

    private void DisposeTimelineScript()
    {
        _scriptCompileCoordinator?.CancelPending();
        DisposeTimelineScriptHostOnly();
        DisposeEncounterSensorHostOnly();
    }

    private void DisposeTimelineScriptHostOnly()
    {
        var host = _scriptHost;
        _scriptHost = null;
        host?.Dispose();
    }

    private void DisposeEncounterSensorHostOnly()
    {
        var host = _encounterSensorHost;
        _encounterSensorHost = null;
        host?.Dispose();
    }

    private sealed record PendingScriptMount(
        PackageSessionKey SessionKey,
        uint TerritoryId,
        string CandidateName,
        string ActiveTimelineFilePath,
        TimelineScriptCompileRequest? JobRequest,
        TimelineScriptCompileRequest? EncounterRequest,
        TimelineSchedule? Schedule,
        string[]? ScriptPaths,
        string[]? EncounterScriptPaths,
        HashSet<string> MutationKeys,
        HashSet<string> CommandNames,
        HashSet<string> HotkeyKeys,
        HashSet<string> ActionKeys,
        HashSet<string> FactNames,
        Dictionary<string, CommandSpec>? CommandSpecs);

    // 后台执行冷 Roslyn 编译并通过 FrameworkDispatcher 切回框架线程挂载，同时按代次取消并丢弃过期产物。
    [SuppressMessage("AEAssist4", "AEAS0010",
        Justification = "Cold Roslyn compilation of optional timeline scripts runs off the framework thread and posts back via FrameworkDispatcher.")]
    private sealed class AsyncScriptCompileCoordinator(FrameworkDispatcher dispatcher) : IDisposable
    {
        private CancellationTokenSource? _activeCts;
        private long _generation;
        private bool _disposed;

        public long Generation => _generation;

        public void CancelPending()
        {
            _generation++;
            var cts = _activeCts;
            _activeCts = null;
            if (cts is not null)
            {
                try { cts.Cancel(); }
                catch (ObjectDisposedException) { }
                cts.Dispose();
            }
        }

        public void Start(
            TimelineScriptCompileRequest? jobRequest,
            TimelineScriptCompileRequest? encounterRequest,
            Action<long, TimelineScriptCompileOutcome?, TimelineScriptCompileOutcome?> onCompleted)
        {
            CancelPending();
            if (_disposed)
                return;

            var generation = _generation;
            var cts = new CancellationTokenSource();
            _activeCts = cts;
            var token = cts.Token;

            _ = Task.Run(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                TimelineScriptCompileOutcome? encounterOutcome = null;
                if (encounterRequest is not null)
                    encounterOutcome = CompileSafely(encounterRequest, token);

                if (token.IsCancellationRequested)
                {
                    encounterOutcome?.CompiledScript?.Dispose();
                    return;
                }

                TimelineScriptCompileOutcome? jobOutcome = null;
                if (jobRequest is not null)
                    jobOutcome = CompileSafely(jobRequest, token);

                if (token.IsCancellationRequested)
                {
                    encounterOutcome?.CompiledScript?.Dispose();
                    jobOutcome?.CompiledScript?.Dispose();
                    return;
                }

                try
                {
                    dispatcher.Post(() => onCompleted(generation, jobOutcome, encounterOutcome));
                }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                {
                    encounterOutcome?.CompiledScript?.Dispose();
                    jobOutcome?.CompiledScript?.Dispose();
                }
            }, CancellationToken.None);
        }

        private static TimelineScriptCompileOutcome? CompileSafely(
            TimelineScriptCompileRequest request,
            CancellationToken token)
        {
            try
            {
                return EncounterTimelineLoader.CompilePreparedScripts(request, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception ex)
            {
                return new TimelineScriptCompileOutcome(
                    null,
                    null,
                    EncounterTimelineLoadOutcome.InvalidJson,
                    $"Timeline script compilation failed: {ex.Message}",
                    []);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            CancelPending();
        }
    }
}
