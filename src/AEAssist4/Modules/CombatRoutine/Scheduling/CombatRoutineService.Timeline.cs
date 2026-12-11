using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Log;

namespace AEAssist4.CombatRoutine;

// CombatRoutineService 的外部时间轴分段：负责场景/ACR 候选发现、临时选择切换、
// 运行时发布校验以及单帧触发动作派发。
public sealed partial class CombatRoutineService
{
    private readonly EncounterTimelineLoader _timelineLoader;
    // ACR 可读的当前时间轴快照。写入只在这里；ACR 经 ICombatTimeline 读到同一份对象。
    private readonly CombatTimelineService? _timelineSnapshot;
    // 时间轴数据归主工程所有，默认相对运行时根目录下的 Timelines/（并兼容旧插件配置目录）；ACR 包不携带这一层。
    private readonly string _runtimeRoot;
    private readonly string _pluginConfigDirectory;
    private string? _explicitTimelinesDirectory;
    private bool _timelineHoldsBurst;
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
    private bool _timelineReloadRequested;
    private string? _activeTimelineFilePath;
    private EncounterTimelineLoadOutcome _lastTimelineOutcome;
    private string? _lastTimelineDiagnostic;
    private TimelinePhaseState _lastObservedPhaseState;
    private string? _lastTrackedPhaseId;
    private long _lastObservedRunGeneration;
    private bool _scriptTripRecorded;
    private readonly TimelineFightRecapTracker _recapTracker = new();

    public IReadOnlyList<string> TimelineCandidates => _timelineCandidateNames;
    public string? ActiveTimelineName => _activeTimelineName;
    public void SelectTimeline(string? candidateName) => _timelineOverride = string.IsNullOrWhiteSpace(candidateName) ? null : candidateName;

    /// <summary>同步运行时解析得到的时间轴根目录，并在目录变化时标记重载。</summary>
    internal void SetTimelinesDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var full = Path.GetFullPath(directory);
        if (string.Equals(_explicitTimelinesDirectory, full, StringComparison.OrdinalIgnoreCase))
            return;
        _explicitTimelinesDirectory = full;
        _timelineReloadRequested = true;
    }

    private string EffectiveTimelinesDirectory =>
        _explicitTimelinesDirectory
        ?? Framework.RuntimePathLayout.ResolveTimelinesDirectory(_runtimeRoot, _pluginConfigDirectory);

    public void ReloadTimeline()
    {
        _timelineReloadRequested = true;
        _timelineLoader.ClearIdentityWarnings();
    }

    public TimelineRuntimeStatus TimelineStatus
    {
        get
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
                _recapTracker?.Count ?? 0);
        }
    }

    public string BuildTimelineRecapMarkdown() => (_recapTracker ?? new TimelineFightRecapTracker()).BuildMarkdownSummary(TimelineStatus);

    private void TickTimeline(in CombatFrame frame, LoadedRotation active, TimelineInterpreter timeline, IBindingDispatcher dispatcher)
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
            _lastTerritoryId = frame.Header.TerritoryId;
            _timelineOwner = active.SessionKey;
            _appliedTimelineOverride = _timelineOverride;
            _activeTimeline = ResolveActiveTimeline(active, frame.Header.TerritoryId);
            // Publish 的返回值不再丢：它拒绝时解释器保留的是**上一份**的节点树与变量
            // （TimelineInterpreter.Publish 只在全部校验通过后才覆盖），所以宿主侧也必须一起退回
            // "没有时间轴"。只打日志不清引用，下面就会拿着旧时间轴继续跑、却以为新的生效了。
            if (_activeTimeline is { } resolved
                && timeline.Publish(resolved, active.SessionKey) is var rejection
                && rejection != TimelineRejectionReason.None)
            {
                CoreLogger.Warning($"Timeline '{_activeTimelineName}' was rejected by the runtime ({rejection}); continuing without a timeline.");
                DisposeTimelineScript();
                _activeTimeline = null;
                _activeTimelineName = null;
                _lastTimelineOutcome = EncounterTimelineLoadOutcome.InvalidReference;
                _lastTimelineDiagnostic = $"Runtime rejected timeline: {rejection}";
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

        // 树按帧携带的遭遇事实自己判断"战斗相关"，宿主不必每帧再喂身份四元组。
        // 命名事实由 ACR 在上一帧的 OnUpdate 里写（它在时间轴之后跑），所以这里拿到的是上一帧的值。
        var run = timeline.RunGeneration;
        var scriptHost = _scriptHost;
        timeline.Tick(frame, active.Rotation.FactSource, scriptHost);
        if (timeline.RunGeneration != run || timeline.RunGeneration != _lastObservedRunGeneration)
        {
            _timelineHoldsBurst = false;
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
                if (!ApplyTimelineBurstMutation(mutation.MutationKey))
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
                dispatcher.Dispatch(new Binding(BindingKind.Command, command.Name), active.SessionKey);
                _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "command", command.Name);
                continue;
            }

            if (action is ScriptInvocationAction scriptAction && scriptHost is not null)
            {
                scriptHost.ExecuteAction(scriptAction.Entry, in frame);
                _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "script", scriptAction.Entry);
            }
        }

        if (scriptHost is not null)
        {
            scriptHost.EndFrame();
            DrainScriptOutputs(scriptHost, timeline, active, dispatcher, combatElapsedMs, phaseId);
            if (scriptHost.IsTripped && !_scriptTripRecorded)
            {
                _recapTracker.RecordScriptTripped(combatElapsedMs, phaseId, scriptHost.TripReason ?? "script-tripped");
                _scriptTripRecorded = true;
            }
        }
    }

    private void DispatchHotkey(string hotkeyKey, LoadedRotation active, IBindingDispatcher dispatcher, long combatElapsedMs, string? phaseId)
    {
        // timeline 触发的热键按物理热键同样的口径派发。指向 PriorityRequest 的热键，
        // 它的模板得从 Definition.PriorityRequests 里按 SourceKey 取、走模板重载——
        // 只把 Binding 丢给 Dispatch 会被它的 switch 落到 default 分支，静默拒绝（不报错、不生效）。
        // 物理热键那条路在 CombatRoutineHotkeys 里做的是同一件事。
        // timeline 里引用了未声明的热键 key 时 FirstOrDefault 会返回 null，不能直接解 .Binding。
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
        if (declared.Binding.Kind == BindingKind.Mutation && ApplyTimelineBurstMutation(declared.Binding.Name))
        {
            _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "hotkey", declared.Key);
            return;
        }
        dispatcher.Dispatch(declared.Binding, active.SessionKey, declared.Key);
        _recapTracker.RecordActionDispatched(combatElapsedMs, phaseId, "hotkey", declared.Key);
    }

    private void DrainScriptOutputs(
        TimelineScriptHost scriptHost,
        TimelineInterpreter timeline,
        LoadedRotation active,
        IBindingDispatcher dispatcher,
        long combatElapsedMs,
        string? phaseId)
    {
        var pendingVars = scriptHost.PendingVariables;
        for (var i = 0; i < pendingVars.Count; i++)
        {
            var (name, value) = pendingVars[i];
            if (!timeline.QueueVariableMutation(name, value))
                CoreLogger.Warning($"Timeline script attempted to write incompatible or undeclared variable '{name}'.");
        }

        var pendingMutations = scriptHost.PendingMutations;
        for (var i = 0; i < pendingMutations.Count; i++)
        {
            var key = pendingMutations[i];
            if (!ApplyTimelineBurstMutation(key))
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

    // 时间轴只能在当前一轮内暂缓爆发；全局开关始终拥有最终决定权。
    private bool ApplyTimelineBurstMutation(string key)
    {
        if (!FrameworkBurst.IsMutation(key))
            return false;
        _timelineHoldsBurst = key == FrameworkBurst.Disable;
        return true;
    }

    private TimelinePublication? ResolveActiveTimeline(LoadedRotation rotation, uint territoryId)
    {
        // 外部 timeline 归主工程：场景（territory）→ 按 acrId 过滤 → 多份时用用户临时选择。
        // 无匹配则返回 null，职业循环照常跑。
        var mutationKeys = (rotation.Ui.Definition.Mutations ?? []).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        mutationKeys.Add(FrameworkBurst.Enable);
        mutationKeys.Add(FrameworkBurst.Disable);
        // 没有 plan 名的白名单：外部数据不得命名 plan，时间轴影响 plan 激活只能靠写偏好（mutation）。
        var commandNames = rotation.Rotation.NamedCommands.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var hotkeyKeys = rotation.Ui.Definition.Hotkeys.Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        // action 条件引用的是 catalog 键，也得进白名单——不校验的话，写错只会静默永不触发。
        var actionKeys = rotation.Rotation.ActionCatalog.Entries.Select(entry => entry.Key.Value).ToHashSet(StringComparer.Ordinal);
        // 命名事实名也进白名单：时间轴条件里写错事实名要当场拒，不能等到运行期静默永不通过。
        var factNames = rotation.Rotation.FactDeclarations.Select(fact => fact.Name).ToHashSet(StringComparer.Ordinal);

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

        var result = _timelineLoader.Load(candidate.FilePath, rotation.SessionKey, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames);
        _activeTimelineFilePath = result.FilePath ?? candidate.FilePath;
        _lastTimelineOutcome = result.Outcome;
        if (result.Outcome == EncounterTimelineLoadOutcome.Loaded && result.Publication is { } external)
        {
            _activeTimelineName = candidate.Name;
            _lastTimelineDiagnostic = null;
            if (result.CompiledScript is not null || result.ScriptInitFailureReason is not null)
            {
                var declaredVars = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < external.Variables.Length; i++)
                    declaredVars.Add(external.Variables[i].Name);

                Dictionary<string, CommandSpec>? commandSpecs = null;
                foreach (var cmd in rotation.Rotation.NamedCommands)
                {
                    if (cmd.Spec is { } spec)
                    {
                        commandSpecs ??= new Dictionary<string, CommandSpec>(StringComparer.Ordinal);
                        commandSpecs[cmd.Name] = spec;
                    }
                }

                _scriptHost = result.CompiledScript is not null
                    ? new TimelineScriptHost(result.CompiledScript, external.Schedule, declaredVars, mutationKeys, commandNames, hotkeyKeys, commandSpecs: commandSpecs)
                    : TimelineScriptHost.CreateTripped(
                        result.ScriptInitFailureReason ?? "script initialization failed",
                        external.Schedule,
                        declaredVars,
                        mutationKeys,
                        commandNames,
                        hotkeyKeys,
                        commandSpecs: commandSpecs);
            }
            return external;
        }

        result.CompiledScript?.Dispose();

        // 静默处理的话：文件写坏、引用写错、schema 版本不对，作者看到的只是"时间轴没生效"。
        // 数据从包里搬出来之后"忘了放"会变成常态，至少要留下一条能查的日志。
        CoreLogger.Warning($"Timeline '{candidate.Name}' failed to load ({result.Outcome}): {result.Diagnostic} [{result.FilePath}]");
        _activeTimelineName = null;
        _lastTimelineDiagnostic = result.Diagnostic;
        return null;
    }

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

    private void ResetTimelineState()
    {
        DisposeTimelineScript();
        _timelineOwner = default;
        _timelineHoldsBurst = false;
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
        _recapTracker?.Reset(null, null, 0);
        _timelineSnapshot?.Set(null);
        _timelineCandidates = [];
        _timelineCandidateNames = [];
    }

    private void DisposeTimelineScript()
    {
        var host = _scriptHost;
        _scriptHost = null;
        host?.Dispose();
    }
}
