using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using Dalamud.Plugin;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.CombatRoutine;

// CombatRoutine 调度服务的门面：`ICombatRoutineService`（UI 与外部请求）、`ICombatRoutineHost`（rotation
// 生命周期）、`IActionExecutionHost`（提交与实时校验）三个接口都落在这一个对象上，共用同一份会话状态。
// 按职责拆分为四个 partial 文件：主文件（生命周期与每帧编排）、Telemetry（日志门控与心跳）、
// Timeline（外部时间轴选择与派发）、Execution（请求冻结、实时校验与提交）。
[Service]
public sealed partial class CombatRoutineService : ICombatRoutineService, ICombatRoutineHost, IActionExecutionHost, IManualActionExecutionHost, IDisposable
{
    private const int SnapshotSchemaVersion = 7;
    private const int AoeOutlineDurationMs = 2_500;
    private readonly CombatScheduler _execution;
    private readonly EnemyAoeRecorder? _aoeRecorder;
    private readonly DamageMarkerTracker? _damageMarkers;
    private readonly BossModRebornIpc _bossModReborn;
    private readonly OnlineDataCenter? _onlineData;
    private readonly GcdCycleTracker _gcdCycles = new();
    private readonly DutyActionAutomation _dutyActions;
    private HotbarPressSequence _hotbarPresses;
    private readonly IMemApiAction _actions;
    private readonly IMemApiManualActions? _manualActions;
    private readonly Func<ManualActionPress, bool> _captureManualAction;
    private readonly CombatFrameHandler _runFrameHandler;
    private TimelineInterpreter? _frameTimeline;
    private IBindingDispatcher? _frameDispatcher;
    private readonly IMemApiAura _auras;
    private readonly IMemApiClient _client;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly CombatFramePublisher _frames;
    private readonly ICombatFrameSnapshotSource _source;
    private readonly ICombatFrameTargetSelector? _targetSelector;
    private readonly IMemApiTargetOutline? _targetOutline;
    private ((ulong ObjectId, uint DataId) Target, CombatFrameHeader Scope, long ExpiresAtMs)? _aoeOutline;
    // 真机世界探针：只读旁路，所有入口自带异常隔离；关掉时每帧只剩一次布尔判断。
    private readonly IWorldProbe _probe;
    // 视线拒绝记忆：ValidateLive 拿到游戏的 562 就记一笔，发布器把未过期的项上帧，选择时跳过它们。
    private readonly TargetRejectionMemory _rejections = new();
    // 目标准入的限流日志与"来源不支持敌对列表"的一次性告警。
    private readonly TargetSelectionLog _targetAdmissionLog = new();
    // 目标准入的只读计数（按结论分桶 + 列表不可用帧数）。
    private TargetSelectionDiagnostics _targetSelectionDiagnostics;
    private LoadedRotation? _rotation;
    private bool _updating;
    private bool _enabled;
    private bool _paused;
    private bool _stopped;
    private long _burstSuppressedUntilMs = long.MinValue;
    private uint? _noCastingStatusId;

    [ActivatorUtilitiesConstructor]
    public CombatRoutineService(
        IMemApiAction actions,
        IMemApiAura auras,
        IMemApiClient client,
        ICombatFrameSnapshotSource source,
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        EncounterTimelineLoader timelineLoader,
        CombatTimelineService? timelineSnapshot,
        IWorldProbe probe,
        ICombatFrameTargetSelector? targetSelector = null,
        IMemApiTargetOutline? targetOutline = null,
        OnlineDataCenter? onlineData = null,
        EnemyAoeRecorder? aoeRecorder = null,
        IMemApiDamageVfx? damageVfx = null,
        IMemApiManualActions? manualActions = null,
        IMemApiData? data = null)
    {
        _actions = actions;
        _manualActions = manualActions;
        _auras = auras;
        _client = client;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _bossModReborn = new(pluginInterface);
        _source = source;
        _dutyActions = new(configuration, actions, data);
        if (onlineData is not null && damageVfx is not null)
            _damageMarkers = new(damageVfx, onlineData.ClassifyDamageVfx);
        _execution = new(configuration.CombatRoutine, onlineData is null ? null : () => onlineData.AoeActions,
            frameworkActionDecision: new(configuration.CombatRoutine, actions, data),
            tankBusterActions: onlineData is null ? null : () => onlineData.TankDeathSentence, damageMarkers: _damageMarkers,
            actions: actions, dutyActions: _dutyActions);
        _captureManualAction = press => CanCaptureManualActions && _execution.TryQueueManualAction(press);
        _runFrameHandler = RunFrameFromPublisher;
        _aoeRecorder = aoeRecorder;
        _onlineData = onlineData;
        _targetSelector = targetSelector;
        _targetOutline = targetOutline;
        _timelineLoader = timelineLoader;
        _timelineSnapshot = timelineSnapshot;
        _probe = probe;
        _runtimeRoot = pluginInterface.AssemblyLocation?.Directory?.FullName
            ?? Path.GetDirectoryName(typeof(CombatRoutineService).Assembly.Location)
            ?? AppContext.BaseDirectory;
        _pluginConfigDirectory = pluginInterface.GetPluginConfigDirectory();
        _frames = new CombatFramePublisher(source, new TargetMemory(), rejections: _rejections);
        _enabled = configuration.CombatRoutine.IsEnabled;
    }

    public bool IsEnabled
    {
        get => _enabled;
        set => SetEnabled(value);
    }

    /// <summary>受控发布一帧供无头夹具直接驱动，与服务内部帧发布器同源，避免反射访问私有字段。</summary>
    public bool TryPublishFrame(Action<CombatFrame> callback) => _frames.TryPublish(callback);

    public bool IsAutoMitigationEnabled
    {
        get => _configuration.CombatRoutine.AutoMitigation;
        set
        {
            if (IsAutoMitigationEnabled == value)
                return;
            _configuration.CombatRoutine.AutoMitigation = value;
            _configuration.Save(_pluginInterface);
        }
    }

    public bool IsBurstEnabled
    {
        get => _configuration.CombatRoutine.BurstEnabled;
        set
        {
            if (value)
                _burstSuppressedUntilMs = long.MinValue;
            if (IsBurstEnabled == value)
                return;
            _configuration.CombatRoutine.BurstEnabled = value;
            _configuration.Save(_pluginInterface);
            CoreLogger.Info($"ACR state: burstEnabled={value}");
        }
    }

    private bool BurstDisabledAt(long nowMs) =>
        !IsBurstEnabled || _timelineHoldsBurst || nowMs < _burstSuppressedUntilMs;

    public bool IsAoeEnabled
    {
        get => _configuration.CombatRoutine.AoeEnabled;
        set
        {
            if (IsAoeEnabled == value)
                return;
            _configuration.CombatRoutine.AoeEnabled = value;
            _configuration.Save(_pluginInterface);
            CoreLogger.Info($"ACR state: aoeEnabled={value}");
        }
    }

    private void SetEnabled(bool value)
    {
        if (_enabled == value)
            return;
        _enabled = value;
        if (value)
            _execution.Restart(_rotation?.Rotation);
        else
        {
            _hotbarPresses.Reset();
            _execution.Stop(_rotation?.Rotation, _execution.LastFrame);
        }
        _configuration.CombatRoutine.IsEnabled = value;
        _configuration.Save(_pluginInterface);
        // 只在这次真的翻转时记一条：这三个开关是"整个循环到底跑不跑"的第一现场，
        // 日志里没有它的话，看到满屏静止的读数根本不知道是没启用还是被卡住了。
        CoreLogger.Info($"ACR state: enabled={value} rotation={_rotation?.Key ?? "<none>"}");
    }

    public bool IsPaused
    {
        get => _paused;
        set
        {
            var changed = _paused != value;
            _paused = value;
            if (changed && value)
                _hotbarPresses.Reset();
            // 用帧时钟，不用 IClock：恢复时这个 nowMs 会被写进 plan 的步骤预算基准
            // （PlanStateMachine.Resume），而那里的其余输入全是 frame.Header.SampledAtMs。
            // 混第二个时钟会让下一次 CheckBoundaries 的 delta 变成跨时基的负数。
            _execution.SetPaused(value || _noCastingStatusId.HasValue, _execution.LastFrame.Header.SampledAtMs);
            // 注意这里没有提前 return：SetPaused 必须每帧都能被调到（暂停要记起算时刻、
            // 恢复要补回暂停时长），日志只是顺带。
            if (changed)
                CoreLogger.Info($"ACR state: paused={value}");
        }
    }

    public bool IsStopped
    {
        get => _stopped;
        set
        {
            if (_stopped == value)
                return;

            _stopped = value;
            if (value)
            {
                _hotbarPresses.Reset();
                _execution.Stop(_rotation?.Rotation, _execution.LastFrame);
            }
            else
                _execution.Restart(_rotation?.Rotation);
            CoreLogger.Info($"ACR state: stopped={value}");
        }
    }

    public uint? NoCastingStatusId => _noCastingStatusId;

    public CombatRoutineSnapshot Snapshot => new(SnapshotSchemaVersion, IsEnabled, IsPaused, IsStopped, _execution.Epoch, _rotation?.Key, _execution.LastWindow, _execution.Attempts.ToArray(), _execution.PlanState, _execution.LastResult, _execution.Diagnostics.ToArray(), _frames.Diagnostics, _execution.ActivePlanSnapshot, _execution.LastFrame, _execution.LastHostState, _execution.Verdicts, _targetSelectionDiagnostics)
    { NoCastingStatusId = _noCastingStatusId };

    private bool CanCaptureManualActions => _configuration.CombatRoutine.QueueManualActions
        && IsEnabled && !IsPaused && !IsStopped && _rotation is not null;

    internal void ProcessFrame(CombatRoutineHotkeys hotkeys, TimelineInterpreter timeline, IBindingDispatcher dispatcher)
    {
        if (_updating)
            return;

        _updating = true;
        // 时刻必须在 try 里面取：`_source` 是可替换的快照源（Simulator 与测试都有自己的实现），
        // 它抛异常时如果这个赋值在 try 外面，`finally` 就不会跑，`_updating` 永远停在 true，
        // 之后每一帧都在重入保护处直接返回——整条战斗链当场死掉，而且日志里只剩下一片安静。
        // catch 里用的仍然是同一个时刻：它由 `catch` 从局部变量读，不会另取一次。
        long monotonicMs = 0;
        try
        {
            monotonicMs = _source.MonotonicTimeMs;
            _aoeRecorder?.UpdateSetting();
            // 输入采样独立于帧发布：跳帧（未登录/采样失败）时热键仍要处理，否则按住的键无法等待释放。
            hotkeys.Process(IsEnabled, IsPaused, IsStopped, _auras.IsInCombat(), monotonicMs);
            _manualActions?.SetCapture(CanCaptureManualActions ? _captureManualAction : null);
            // 设置随框架更新发布；没有本地玩家时也要让界面显示本次修改和已加载的配置。
            if (_rotation is { } rotation)
            {
                rotation.Ui.PublishFrame();
                rotation.Rotation.SettingsValues = rotation.Ui.ContractSettings;
            }
            _processFrameCount++;
            _frameTimeline = timeline;
            _frameDispatcher = dispatcher;
            if (!_frames.TryPublish(_runFrameHandler))
            {
                _aoeRecorder?.Idle();
                _damageMarkers?.Reset();
                _hotbarPresses.Reset();
                _execution.ResetManualActions();
                ClearAoeOutline();
            }
            EmitPublishDiagnostics(monotonicMs);
            EmitGaugeDiagnostics(monotonicMs);
            EmitHeartbeat(monotonicMs);
        }
        catch (Exception exception)
        {
            _hotbarPresses.Reset();
            _execution.ResetManualActions();
            ClearAoeOutline();
            EmitPipelineFault(exception, monotonicMs);
        }
        finally
        {
            _frameTimeline = null;
            _frameDispatcher = null;
            _updating = false;
        }
    }

    private void RunFrameFromPublisher(in CombatFrame frame) => RunFrame(in frame, _frameTimeline!, _frameDispatcher!);

    private void RunFrame(in CombatFrame publishedFrame, TimelineInterpreter timeline, IBindingDispatcher dispatcher)
    {
        var initialBurstDisabled = BurstDisabledAt(publishedFrame.Header.SampledAtMs);
        var aoeDisabled = !IsAoeEnabled;
        var frame = publishedFrame.BurstDisabled == initialBurstDisabled && publishedFrame.AoeDisabled == aoeDisabled
            ? publishedFrame
            : publishedFrame with { BurstDisabled = initialBurstDisabled, AoeDisabled = aoeDisabled };
        _aoeRecorder?.Observe(frame);
        // 来源不支持敌对列表时只报一次：列表规则会退化成既有行为，这件事必须看得见。
        _targetAdmissionLog.ObserveEnemyList(frame.EnemyList);
        if (!frame.EnemyList.IsAvailable)
            _targetSelectionDiagnostics = _targetSelectionDiagnostics.WithEnemyListUnavailableFrame();
        var isDead = _client.IsDead;
        var betweenAreas = _auras.IsBetweenAreas();
        // 被游戏状态占住（骑乘/过场/任务事件/潜水/游泳/镶嵌…）时也不许提交：这些状态里游戏要么不执行，
        // 要么执行之后把我们带到一个不想要的地方去——**骑乘时用动作会下坐骑**。
        // 判据只有一处：`MemApiAura.IsPlayerOccupied`；回归网 `PlayerOccupancyGateTests`。
        var occupied = _auras.IsPlayerOccupied();
        var executionEnabled = IsEnabled && !isDead && !betweenAreas && !occupied;
        _damageMarkers?.Observe(frame, executionEnabled && !IsStopped && _onlineData?.HasDamageVfx == true
            && (_configuration.CombatRoutine.AutoMitigation || _dutyActions.IsMitigationEnabled(frame)));
        _noCastingStatusId = executionEnabled && !IsStopped ? FindNoCastingStatus(frame, _onlineData?.NoCastingStatus) : null;
        var actionsSuppressed = _noCastingStatusId.HasValue;
        var effectivePaused = IsPaused || actionsSuppressed;
        _execution.SetPaused(effectivePaused, frame.Header.SampledAtMs);
        if (actionsSuppressed)
            _actions.SuppressCombatActions(frame.Player.ObjectId);

        var bossMod = executionEnabled && !effectivePaused && !IsStopped ? _bossModReborn.Read(in frame) : default;
        var gcdRemainingMs = _actions.GetRemainingGCDMs();
        var gcdDurationMs = _actions.GetGCDDurationMs();
        var state = new ExecutionHostState(
            frame.Header.SampledAtMs,
            frame.Player.ObjectId,
            gcdRemainingMs,
            gcdDurationMs,
            _actions.AnimationLock,
            _actions.CurrentCastingActionId() != 0,
            GcdCycle: _gcdCycles.Advance(frame.Header.SampledAtMs, gcdRemainingMs, gcdDurationMs),
            AllowTripleWeave: _configuration.CombatRoutine.AllowTripleWeave)
        {
            ActionsSuppressed = actionsSuppressed,
            HoldCasts = bossMod.HoldCasts,
            RaidwideAtMs = bossMod.RaidwideAtMs,
            TankBusterAtMs = bossMod.TankBusterAtMs,
            MaxCastTimeMs = bossMod.MaxCastTimeMs,
            ManualActionsEnabled = CanCaptureManualActions
        };
        if (!isDead && !betweenAreas && !occupied && !actionsSuppressed && _targetSelector is { } selector)
            ApplyTargetSelection(selector, ref frame, state);
        // 这个总闸默认完全静默：没启用、玩家死了、过场中、被占住，四种情况在日志里长得一模一样（都是什么都没发生）。
        // 把判决和它的四个输入一起记下来，"为什么整个循环不动"就不用猜了。
        // 门控只吃这四个输入——暂停/停止本身已经有各自的翻转日志，放进位里会重复报。
        var gateBits = (IsEnabled ? 1 : 0) | (isDead ? 2 : 0) | (betweenAreas ? 4 : 0) | (occupied ? 8 : 0);
        if (_executionGate.ShouldLog(gateBits, frame.Header.SampledAtMs, 5_000, out _))
            CoreLogger.Info($"ACR state: executionGate={executionEnabled} enabled={IsEnabled} dead={isDead} betweenAreas={betweenAreas} occupied={occupied} paused={IsPaused} stopped={IsStopped}");
        timeline.SetPaused(effectivePaused || IsStopped || !executionEnabled);
        if (_rotation is { } active)
            TickTimeline(in frame, active, timeline, dispatcher);

        var finalBurstDisabled = BurstDisabledAt(frame.Header.SampledAtMs);
        if (finalBurstDisabled != frame.BurstDisabled)
            frame = frame with { BurstDisabled = finalBurstDisabled };
        _execution.ExecuteFrame(in frame, state, this, _rotation?.Rotation, executionEnabled, effectivePaused);
        RefreshAoeOutline(frame, executionEnabled && !actionsSuppressed);
        if (executionEnabled && !effectivePaused && !IsStopped)
            _hotbarPresses.Advance(_actions, frame, state);
        else
            _hotbarPresses.Reset();

        // 世界探针放在最后：这一帧的决策、提交与结算都已经发生，读到的是"ACR 完整看过一遍的世界"。
        // 传的是调度器补过窗口的 `LastFrame`（`PackageView` 的产物），**不是**发布器交进来的原始帧：
        // 后者的 `ExecutionWindow` 还是默认值，GCD/插槽字段会全是 `-`。它自带异常隔离，
        // 不会把异常带出 RunFrame（那会让这一帧被记成跳帧）。
        _probe.ObserveFrame(_execution.LastFrame, ProbeRotationSettings);
    }

    internal static uint? FindNoCastingStatus(in CombatFrame frame, IReadOnlySet<uint>? statusIds)
    {
        if (statusIds is not null)
            foreach (ref readonly var status in frame.Statuses.Span)
                if (status.TargetObjectId == frame.Player.ObjectId && statusIds.Contains(status.StatusId))
                    return status.StatusId;
        return null;
    }

    private void ApplyTargetSelection(ICombatFrameTargetSelector selector, ref CombatFrame frame, ExecutionHostState state)
    {
        try
        {
            var provider = !frame.AoeDisabled && IsEnabled && !IsPaused && !IsStopped && _execution.PlanState != PlanState.Active
                ? _rotation?.Rotation : null;
            var targetingFrame = frame with
            {
                ExecutionWindow = _execution.LastWindow with
                {
                    GcdRemainingMs = (long)state.GcdRemainingMs,
                    GcdDurationMs = (long)state.GcdDurationMs
                }
            };
            var switched = selector.TrySelectTarget(targetingFrame, provider, _execution.Epoch, out var objectId, out var aoe);
            var effectiveAoe = frame.AoeDisabled ? default : aoe;
            if (!switched)
            {
                if (effectiveAoe != frame.AoeTargeting)
                    frame = frame with { AoeTargeting = effectiveAoe };
                return;
            }

            ulong? confirmedTarget = objectId == 0 ? null : objectId;
            frame = frame with
            {
                AoeTargeting = effectiveAoe,
                CurrentTarget = new CurrentTargetSnapshot(confirmedTarget),
                Player = frame.Player with { CurrentTargetObjectId = confirmedTarget }
            };
            _source.OnProgrammaticTargetSelected(objectId);
        }
        catch (Exception exception)
        {
            // 副本规则或目标适配器故障不应中断本帧的循环与动作结算。
            if (_targetSelectorFaultGate.ShouldLog(frame.Header.SampledAtMs, 5_000))
                CoreLogger.Warning($"Target selector failed: {exception}");
        }
    }

    private void RefreshAoeOutline(in CombatFrame frame, bool executionEnabled)
    {
        if (_aoeOutline is not { } outline)
            return;

        if (!frame.AoeDisabled && executionEnabled && !IsPaused && !IsStopped
            && frame.Encounter is { InCombat: true, DutyState: DutyState.InProgress }
            && frame.Header.RuntimeSessionId == outline.Scope.RuntimeSessionId
            && frame.Header.TerritoryId == outline.Scope.TerritoryId
            && frame.Header.SampledAtMs < outline.ExpiresAtMs
            && frame.CurrentTarget.ObjectId != outline.Target.ObjectId
            && TargetSelection.Admit(frame, outline.Target.ObjectId) == TargetAdmission.Admitted)
            _targetOutline?.Update(outline.Target);
        else
            ClearAoeOutline();
    }

    private void ClearAoeOutline()
    {
        if (_aoeOutline is null)
            return;
        _aoeOutline = null;
        _targetOutline?.Update(null);
    }

    public void Dispose()
    {
        DisposeTimelineScript();
    }

    private IReadOnlyDictionary<string, SettingValue>? ProbeRotationSettings => _rotation?.Rotation.SettingsValues;

    void ICombatRoutineHost.SetCurrentRotation(LoadedRotation? rotation)
    {
        if (ReferenceEquals(_rotation, rotation))
            return;

        // rotation 切换是 publication 边界：先去掉旧包状态，才能允许其 session 关闭和 ALC 回收。
        _execution.UnloadPublication();
        ClearAoeOutline();
        _hotbarPresses.Reset();
        _execution.MarkEntered(false);
        _rotation = rotation;
        // 换 rotation 就是换会话：服务侧的门控一起清掉，否则"每个 key 只报一次"这类会跨会话串。
        ResetGates();
        // 没有这条日志就分不清"没选中 ACR"与"选中了但一个动作都不出"——后者是调度器直接返回。
        CoreLogger.Info(rotation is null
            ? "ACR rotation: none selected"
            : $"ACR rotation: selected key={rotation.Key} session={rotation.SessionKey} jobs=[{string.Join(",", rotation.SupportedJobs)}]");
        var catalog = rotation?.Rotation is PackageRotationProxy package ? package.Metadata.ActionCatalog.Entries : [];
        _frames.ConfigureActions(catalog.Select(entry => new ActionSamplerEntry(entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution)).ToArray());
        // 换 rotation 就是换时间轴数据源：候选、生效项、用户的临时选择全部作废，下一帧重新解析。
        ResetTimelineState();
        if (rotation != null)
        {
            _execution.InstallPublication(rotation.Rotation);
            // RotationManager 在选定后立即调用 Enter；之后的停止/重启切换由调度器负责。
            _execution.MarkEntered(true);
        }
    }
}
