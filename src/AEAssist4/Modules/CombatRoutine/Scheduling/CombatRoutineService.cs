using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.Actions;
using Dalamud.Plugin;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.CombatRoutine;

// CombatRoutine 调度服务的门面：`ICombatRoutineService`（UI 与外部请求）、`ICombatRoutineHost`（rotation
// 生命周期）、`IActionExecutionHost`（提交与实时校验）三个接口都落在这一个对象上，共用同一份会话状态。
[Service]
public sealed class CombatRoutineService : ICombatRoutineService, ICombatRoutineHost, IActionExecutionHost, IManualActionExecutionHost
{
    private const int SnapshotSchemaVersion = 7;
    private const int AoeOutlineDurationMs = 2_500;
    private const uint SprintId = 3;
    // 代码路径的动作意图统一包装成 forced 请求再进调度：策略由宿主封闭，作者不在回调返回值里覆盖。
    private const long CodePathRequestTtlMs = 3_000;
    private const int CodePathRequestPriority = 100;
    private readonly CombatScheduler _execution;
    private readonly EnemyAoeRecorder? _aoeRecorder;
    private readonly DamageMarkerTracker? _damageMarkers;
    private readonly OnlineDataCenter? _onlineData;
    private readonly GcdCycleTracker _gcdCycles = new();
    private readonly DutyActionAutomation _dutyActions;
    private HotbarPressSequence _hotbarPresses;
    private readonly IMemApiAction _actions;
    private readonly IMemApiManualActions? _manualActions;
    private readonly Func<ManualActionPress, bool> _captureManualAction;
    private readonly IMemApiAura _auras;
    private readonly IMemApiClient _client;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly CombatFramePublisher _frames;
    private readonly ICombatFrameSnapshotSource _source;
    private readonly ICombatFrameTargetSelector? _targetSelector;
    private readonly IMemApiTargetOutline? _targetOutline;
    private ((ulong ObjectId, uint DataId) Target, CombatFrameHeader Scope, long ExpiresAtMs)? _aoeOutline;
    private readonly EncounterTimelineLoader _timelineLoader;
    // ACR 可读的当前时间轴快照。写入只在这里；ACR 经 ICombatTimeline 读到同一份对象。
    private readonly CombatTimelineService? _timelineSnapshot;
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
    private bool _timelineHoldsBurst;
    private uint? _noCastingStatusId;
    private PackageSessionKey _timelineOwner;
    private uint _lastTerritoryId;
    private TimelinePublication? _activeTimeline;
    // 时间轴数据归主工程所有，放在插件配置目录下的 Timelines/；ACR 包不携带这一层。
    private readonly string _pluginConfigDirectory;
    // 当前场景下属于当前 rotation 的候选（按显示名排过序）。UI 用它渲染下拉。
    private IReadOnlyList<TimelineCandidate> _timelineCandidates = [];
    private IReadOnlyList<string> _timelineCandidateNames = [];
    // 用户在本会话里临时指定的候选显示名；null = 自动取第一份。不落盘，换 rotation 或重载即失效。
    private string? _timelineOverride;
    // 上一次据此解析过时间轴的 override 值——它变了就得重新挑一份。
    private string? _appliedTimelineOverride;
    private string? _activeTimelineName;

    // ── 调试日志的限流门控 ──────────────────────────────────────────────
    // 全部是实例字段（不是静态的），理由见 Framework/Log/LogGates.cs 的文件头：本服务在
    // 测试与 Simulator 里会被反复构造，静态状态会串味。这些门控只被框架线程碰。
    // 跳帧检测每帧都要差分，心跳则按自己的节奏差分，所以两份基线各留一份。
    private FramePublishDiagnostics _lastPublishDiagnostics;
    private FramePublishDiagnostics _heartbeatDiagnostics;
    // 量谱那两路（丢分区 / 离谱读数）各留一份基线：它们不是跳帧，与上面那份分开差分。
    private FramePublishDiagnostics _lastGaugeDiagnostics;
    private long _observedAttempts;
    private long _processFrameCount;
    private long _observedProcessFrames;
    private int _consecutiveSkips;
    private LogPeriodicGate _heartbeatGate;
    private LogChangeGate _skipGate;
    private LogPeriodicGate _skipRateGate;
    // 量谱那两路各一对（最低间隔 + 变化门控）。丢帧那路的键是枚举的底层整数；越界那路的键是
    // **字段名**（`GaugeAnomaly` 已经是字符串，不额外分配）——按名字比较，两个不同字段的哈希碰撞
    // 才不会互相压掉一条警告。
    private LogChangeGate _gaugeDropGate;
    private LogPeriodicGate _gaugeDropRateGate;
    private LogKeyChangeGate _gaugeAnomalyGate;
    private LogPeriodicGate _gaugeAnomalyRateGate;
    private LogChangeGate _pipelineFaultGate;
    private LogPeriodicGate _pipelineFaultRateGate;
    private LogPeriodicGate _targetSelectorFaultGate;
    private LogChangeGate _executionGate;
    private LogChangeGate _actionNotUsableGate;
    private LogChangeGate _itemNotUsableGate;
    private LogKeyChangeGate _resolveMissGate;
    // 目标种类是枚举，用 int 型的 LogChangeGate：包成字符串 key 会诱使调用方写 ToString()，
    // 而那是一次每帧都会发生的装箱（实参先求值）。见 Framework/Log/LogGates.cs 的 LogOnceSet 注释。
    private LogChangeGate _targetResolveGate;
    // 目录声明把作者意图里的目标改掉时的那条 Warning（键取生效的目标种类：枚举不进 key，见上面那条注释）。
    private LogChangeGate _declaredTargetGate;
    // 时间轴两条静默 continue 各一个集合：键直接取包内的声明键（已存在的字符串），不拼新的。
    private LogOnceSet _timelineHotkeyMissGate;
    private LogOnceSet _timelineRequestMissGate;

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
        _source = source;
        _dutyActions = new(configuration, actions, data);
        if (onlineData is not null && damageVfx is not null)
            _damageMarkers = new(damageVfx, onlineData.ClassifyDamageVfx);
        _execution = new(configuration.CombatRoutine, onlineData is null ? null : () => onlineData.AoeActions,
            frameworkActionDecision: new(configuration.CombatRoutine, actions),
            tankBusterActions: onlineData is null ? null : () => onlineData.TankDeathSentence, damageMarkers: _damageMarkers,
            actions: actions, dutyActions: _dutyActions);
        _captureManualAction = press => CanCaptureManualActions && _execution.TryQueueManualAction(press);
        _aoeRecorder = aoeRecorder;
        _onlineData = onlineData;
        _targetSelector = targetSelector;
        _targetOutline = targetOutline;
        _timelineLoader = timelineLoader;
        _timelineSnapshot = timelineSnapshot;
        _probe = probe;
        _pluginConfigDirectory = pluginInterface.GetPluginConfigDirectory();
        _frames = new CombatFramePublisher(source, new TargetMemory(), rejections: _rejections);
        _enabled = configuration.CombatRoutine.IsEnabled;
    }

    public bool IsEnabled
    {
        get => _enabled;
        set => SetEnabled(value);
    }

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

    private void SetEnabled(bool value, bool preserveOpener = false)
    {
        if (_enabled == value)
            return;
        _enabled = value;
        if (value)
        {
            if (preserveOpener)
                _execution.RestartForOpener(_rotation?.Rotation);
            else
                _execution.Restart(_rotation?.Rotation);
        }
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
            if (!_frames.TryPublish(frame => RunFrame(frame, timeline, dispatcher)))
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
            _updating = false;
        }
    }

    // 帧发布回调抛异常时的故障日志。首条记录完整堆栈，后续重复异常按类型折叠成计数，避免高频异常引发框架线程上的同步落盘与 I/O 阻塞。
    private void EmitPipelineFault(Exception exception, long monotonicMs)
    {
        var type = exception.GetType().Name;
        if (!_pipelineFaultGate.ShouldLog(type.GetHashCode(), monotonicMs, 3_000, out var suppressed))
            return;
        // 再加一道最低间隔：变化检测的固有弱点是"两种异常逐帧交替"会让它每帧都放行，
        // 而 Error 走的是同步 sink——那正好退化成"每种异常每帧一条"，与上面折叠的意图相反。
        if (!_pipelineFaultRateGate.ShouldLog(monotonicMs, 500))
            return;

        if (suppressed == 0)
            CoreLogger.Error($"CombatRoutine execution failed: {exception}");
        else
            CoreLogger.Error($"CombatRoutine execution failed with {type} {suppressed} more time(s) in the last 3s; the first occurrence's stack is above.");
    }

    // 跳帧日志：由这里按区间差分报，不在 CombatFramePublisher 里报——那里每帧计数是它的本职，
    // 在那里打日志就是 60 条/秒。这里只在"开始跳 / 跳的原因变了 / 卡住时的固定节奏重报"时出一条。
    private void EmitPublishDiagnostics(long monotonicMs)
    {
        var current = _frames.Diagnostics;
        // 这份基线每帧推进：跳帧原因要按"这一帧发生了什么"判，比整段区间更准。
        // 代价是下面不能再拿它算区间总量——所以消息里报两个数：`consecutive` 是"已经连着跳了几帧"，
        // `suppressed` 是"这段区间里被折叠掉了多少条"。
        var previous = _lastPublishDiagnostics;
        _lastPublishDiagnostics = current;

        if (current.SkippedFrames - previous.SkippedFrames <= 0)
        {
            _consecutiveSkips = 0;
            return;
        }

        _consecutiveSkips++;
        var (ordinal, reason) = DominantSkipReason(previous, current);
        // 先过最低间隔再过变化门控：反过来的话，被间隔挡下的那一次已经把"变化"消费掉了，
        // 折叠计数会被丢掉，而且那条变化要等满 3 秒才会再出现。这个顺序下变化最多晚 500ms 报。
        if (!_skipRateGate.ShouldLog(monotonicMs, 500))
            return;
        if (!_skipGate.ShouldLog(ordinal, monotonicMs, 3_000, out var suppressed))
            return;

        CoreLogger.Info($"ACR frame skip: reason={reason} consecutive={_consecutiveSkips} suppressed={suppressed}");
    }

    // 心跳：回答"整个循环还在不在跑、现在看到的是什么"。放在 ProcessFrame 而不是 RunFrame，
    // 因为 RunFrame 只在帧发布成功时才被调到——而跳帧恰恰是"什么都没发生"的头号原因，必须照样可见。
    //
    // 这个位置不在热路径上（战斗中 3 秒一次），所以是全仓唯一允许读会分配的快照
    // （ActivePlanSnapshot 的 History 是 AsReadOnly 出来的）的地方。
    private void EmitHeartbeat(long monotonicMs)
    {
        var combatActive = _auras.IsInCombat() || (IsEnabled && !IsPaused && !IsStopped);
        if (!_heartbeatGate.ShouldLog(monotonicMs, combatActive ? 3_000 : 30_000))
            return;

        var diagnostics = _frames.Diagnostics;
        var published = diagnostics.PublishedFrames - _heartbeatDiagnostics.PublishedFrames;
        var skipped = diagnostics.SkippedFrames - _heartbeatDiagnostics.SkippedFrames;
        var (_, skipReason) = DominantSkipReason(_heartbeatDiagnostics, diagnostics);
        _heartbeatDiagnostics = diagnostics;

        // 用单调的累计数，不用 `Attempts.Count`：后者是容量 64 的滚动表，涨到 64 就永远不变了，
        // 一场长一点的仗之后这个字段会一直是 0。
        var attempts = _execution.Attempts;
        var attemptDelta = _execution.SubmittedCount - _observedAttempts;
        _observedAttempts = _execution.SubmittedCount;
        // 每一次 ProcessFrame 恰好把 published 或 skipped 推进一格；回调抛异常时两个都不推进
        // （Published() 在回调之后），所以这三者的差就是"回调炸了几次"。
        // 注意别拿 attempt 增量来比——attempt 只在真的提交了动作时才涨，跟帧数不是一回事。
        var processFrames = _processFrameCount - _observedProcessFrames;
        _observedProcessFrames = _processFrameCount;
        var callbackFaults = processFrames - published - skipped;
        var drift = callbackFaults > 0 ? $" callbackFault=+{callbackFaults}" : string.Empty;

        var window = _execution.LastWindow;
        var plan = _execution.ActivePlanSnapshot;
        var last = attempts.Count > 0 ? attempts[^1] : default;
        var lastText = attempts.Count == 0
            ? "none"
            : $"{last.ActionKey.Value}/{last.ActualId}/{last.State}/cyc{last.GcdCycle}/src{last.Source}";

        // LastWindow 只在 RunFrame 里刷新：这一区间一帧都没发出去时，它是上一帧的陈旧值。
        var windowText = published == 0
            ? "stale"
            : $"gcd:{window.CanSubmitGcd} ogcd:{window.CanSubmitOgcd} cycle:{window.GcdCycle} remain:{window.GcdRemainingMs} dur:{window.GcdDurationMs} lock:{window.AnimationLockRemainingMs} weave:{window.ConfirmedWeaveCount}+{window.SubmittedWeaveReservations}/{window.AllowedWeaves} closed:{window.ClosedForCycle}";

        CoreLogger.Info(
            $"ACR heartbeat: frames=+{published}pub/+{skipped}skip attempts=+{attemptDelta}{drift} skipReason={skipReason} "
            + $"enabled={IsEnabled} paused={IsPaused} stopped={IsStopped} dead={_client.IsDead} betweenAreas={_auras.IsBetweenAreas()} inCombat={_auras.IsInCombat()} "
            + $"rotation={_rotation?.Key ?? "<none>"} epoch={_execution.Epoch} "
            + $"plan={plan?.State.ToString() ?? "Idle"}/{plan?.PlanKey ?? "-"} step={plan?.StepKey ?? "-"}#{plan?.StepIndex ?? -1} abort={plan?.AbortReason.ToString() ?? "-"} "
            + $"window[{windowText}] last={lastText} lastError={_execution.LastResult.ErrorCode} "
            + $"pull={_execution.PullWindowRemainingMs}ms "
            + $"timeline={_activeTimelineName ?? "<none>"} candidates={_timelineCandidates.Count}");
    }

    // 本区间跳帧的主导原因（增量最大的那一个）。返回稳定序号供门控判"变没变"，
    // 名字全是字符串常量，所以这条路径零分配。
    private static (int Ordinal, string Name) DominantSkipReason(in FramePublishDiagnostics before, in FramePublishDiagnostics after)
    {
        var ordinal = 0;
        var best = 0L;
        var name = "None";
        var noPlayer = after.SkippedNoPlayer - before.SkippedNoPlayer;
        if (noPlayer > best) { best = noPlayer; ordinal = 1; name = "NoPlayer"; }
        var sourceFault = after.SkippedSourceFault - before.SkippedSourceFault;
        if (sourceFault > best) { best = sourceFault; ordinal = 2; name = "SourceFault"; }
        var overflow = after.SkippedCapacityOverflow - before.SkippedCapacityOverflow;
        if (overflow > best) { best = overflow; ordinal = 3; name = "CapacityOverflow"; }
        var samplerFault = after.SkippedActionSamplerFault - before.SkippedActionSamplerFault;
        if (samplerFault > best) { best = samplerFault; ordinal = 4; name = "ActionSamplerFault"; }
        var skew = after.SkippedGenerationSkew - before.SkippedGenerationSkew;
        if (skew > best) { best = skew; ordinal = 5; name = "GenerationSkew"; }
        var enemyList = after.SkippedEnemyListFault - before.SkippedEnemyListFault;
        if (enemyList > best) { best = enemyList; ordinal = 6; name = "EnemyListFault"; }
        return (ordinal, name);
    }

    // 量谱那两路诊断**不是跳帧**，所以不走 `DominantSkipReason`：载荷结构非法只丢量谱分区（帧照发），
    // 离谱读数只记一笔报告。两者都在这里按"这一帧发生了什么"差分报出，门控顺序与跳帧那条一致
    // （先最低间隔、再变化门控），理由见 `EmitPublishDiagnostics`。
    private void EmitGaugeDiagnostics(long monotonicMs)
    {
        var current = _frames.Diagnostics;
        var previous = _lastGaugeDiagnostics;
        _lastGaugeDiagnostics = current;

        var dropped = current.DroppedInvalidGauge - previous.DroppedInvalidGauge;
        if (dropped > 0
            && _gaugeDropRateGate.ShouldLog(monotonicMs, 500)
            && _gaugeDropGate.ShouldLog((int)current.GaugeDrop, monotonicMs, 3_000, out var dropSuppressed))
        {
            // 丢掉的是"这一帧的量谱分区"，不是整帧：帧照发，量谱相关的规则这一帧不成立。
            CoreLogger.Warning($"ACR gauge dropped: reason={current.GaugeDrop} frames=+{dropped} total={current.DroppedInvalidGauge} suppressed={dropSuppressed}");
        }

        var anomalies = current.GaugeAnomalies - previous.GaugeAnomalies;
        if (anomalies > 0
            && _gaugeAnomalyRateGate.ShouldLog(monotonicMs, 500)
            && _gaugeAnomalyGate.ShouldLog(current.GaugeAnomaly ?? string.Empty, monotonicMs, 3_000, out var anomalySuppressed))
        {
            // 只报不拦：这个读数越界了，但帧已经照原样带出去了——它是"来源结构可能变了"的信号，不是判定。
            CoreLogger.Warning($"ACR gauge anomaly: field={current.GaugeAnomaly} value={current.GaugeAnomalyValue} readings=+{anomalies} total={current.GaugeAnomalies} suppressed={anomalySuppressed}");
        }
    }

    // 会话边界清门控。不清的话"每个 key 只报一次"会退化成"每个进程只报一次"——
    // 重载之后同一个 resolver 再抛异常就再也看不见了。
    private void ResetGates()
    {
        _skipGate.Reset();
        // 纯时间型的 `LogPeriodicGate`（`_skipRateGate` / 两个 `_gauge*RateGate`）不在这里清：
        // 它们自己按时间恢复，清了只会让卸载重载之后立刻多出一条。见 src/AEAssist4/Framework/AGENTS.md。
        _gaugeDropGate.Reset();
        _gaugeAnomalyGate.Reset();
        _executionGate.Reset();
        _actionNotUsableGate.Reset();
        _itemNotUsableGate.Reset();
        _resolveMissGate.Reset();
        _targetResolveGate.Reset();
        _declaredTargetGate.Reset();
        _timelineHotkeyMissGate.Reset();
        _timelineRequestMissGate.Reset();
        // 目标准入的两份会话状态：日志门控 + 视线拒绝记忆。不一起清的话，上一个 ACR 挡过的目标
        // 会在新 ACR 的前 400ms 里继续被跳过，而日志里看不出这是跨会话的残留。
        _targetAdmissionLog.Reset();
        _rejections.Reset();
        // 连续跳帧计数是状态而不是门控，但同样不能跨会话留着。
        _consecutiveSkips = 0;
    }

    private void RunFrame(CombatFrame frame, TimelineInterpreter timeline, IBindingDispatcher dispatcher)
    {
        frame = frame with { BurstDisabled = BurstDisabledAt(frame.Header.SampledAtMs), AoeDisabled = !IsAoeEnabled };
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
        {
            // 换 rotation 时把临时选择丢掉——那是上一个 ACR 的名字，留给下一个没有意义。
            if (_timelineOwner != active.SessionKey)
                _timelineOverride = null;
            var needReload = _timelineOwner != active.SessionKey
                             || _lastTerritoryId != frame.Header.TerritoryId
                             || _appliedTimelineOverride != _timelineOverride;
            if (needReload)
            {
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
                    _activeTimeline = null;
                    _activeTimelineName = null;
                }
            }

            // ACR 的 ICombatTimeline 与这里读的是同一份快照；加载/拒绝/换轴后立刻可见。
            // 放在 Tick 之前：本帧 resolver 读到的就是本帧生效的轴。
            _timelineSnapshot?.Set(_activeTimeline?.Schedule);
            if (_activeTimeline is not null)
            {
                // 树按帧携带的遭遇事实自己判断"战斗相关"，宿主不必每帧再喂身份四元组。
                // 命名事实由 ACR 在上一帧的 OnUpdate 里写（它在时间轴之后跑），所以这里拿到的是上一帧的值。
                var run = timeline.RunGeneration;
                timeline.Tick(frame, active.Rotation.FactSource);
                if (timeline.RunGeneration != run)
                    _timelineHoldsBurst = false;
                foreach (var action in timeline.DrainDispatched())
                {
                    if (action is SettingMutationAction mutation)
                    {
                        if (!ApplyTimelineBurstMutation(mutation.MutationKey))
                            active.Ui.ApplyMutation(mutation.MutationKey);
                        continue;
                    }

                    // timeline 触发的热键按物理热键同样的口径派发。指向 PriorityRequest 的热键，
                    // 它的模板得从 Definition.PriorityRequests 里按 SourceKey 取、走模板重载——
                    // 只把 Binding 丢给 Dispatch 会被它的 switch 落到 default 分支，静默拒绝（不报错、不生效）。
                    // 物理热键那条路在 CombatRoutineHotkeys 里做的是同一件事。
                    if (action is HotkeyInvocationAction invocation)
                    {
                        // timeline 里引用了未声明的热键 key 时 FirstOrDefault 会返回 null，不能直接解 .Binding。
                        if (active.Ui.Definition.Hotkeys.FirstOrDefault(h => h.Key == invocation.HotkeyKey) is not { } declared)
                        {
                            // 静默 continue 既不会报错也不会生效，作者只看到"这条时间轴动作没反应"。
                            if (_timelineHotkeyMissGate.ShouldLog(invocation.HotkeyKey.GetHashCode()))
                                CoreLogger.Warning($"ACR timeline: dropped dispatch hotkeyKey={invocation.HotkeyKey} reason=undeclared-hotkey");
                            continue;
                        }
                        if (declared.Binding.Kind == BindingKind.PriorityRequest)
                        {
                            // 指向 PriorityRequest 的模板要按 SourceKey 从 Definition.PriorityRequests 里重载，
                            // 解析不到就是作者把名字写错了；键空间来自包内声明表，有界。
                            if (active.Ui.Definition.PriorityRequests.FirstOrDefault(template => template.SourceKey == declared.Binding.Name) is { } request)
                                dispatcher.Dispatch(request, InvocationKind.Hotkey, declared.Key, active.SessionKey);
                            else if (_timelineRequestMissGate.ShouldLog(declared.Binding.Name.GetHashCode()))
                                CoreLogger.Warning($"ACR timeline: dropped dispatch hotkeyKey={declared.Key} requestKey={declared.Binding.Name} reason=unresolved-request-template");
                            continue;
                        }
                        if (declared.Binding.Kind == BindingKind.Mutation && ApplyTimelineBurstMutation(declared.Binding.Name))
                            continue;
                        dispatcher.Dispatch(declared.Binding, active.SessionKey, declared.Key);
                        continue;
                    }

                    if (action is NamedCommandInvocationAction command)
                        dispatcher.Dispatch(new Binding(BindingKind.Command, command.Name), active.SessionKey);
                }
            }
        }
        frame = frame with { BurstDisabled = BurstDisabledAt(frame.Header.SampledAtMs) };
        _execution.ExecuteFrame(frame, state, this, _rotation?.Rotation, executionEnabled, effectivePaused);
        RefreshAoeOutline(frame, executionEnabled && !actionsSuppressed);
        if (executionEnabled && !effectivePaused && !IsStopped)
            _hotbarPresses.Advance(_actions, frame, state);
        else
            _hotbarPresses.Reset();

        // 倒计时/战斗开始激活了 opener，但用户还没手动启用调度——自动打开。
        // opener 激活在执行门之前跑（TryActivateOpener → 执行门），所以这里能检测到"opener 刚激活但 enabled=false"。
        // 不自动启用的话，opener 会一直卡在 step 0 永远不推进，日志里只有满屏 enabled=False。
        if (_execution.OpenerJustActivated && !IsEnabled)
            SetEnabled(true, preserveOpener: true);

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
            frame = frame with { AoeTargeting = frame.AoeDisabled ? default : aoe };
            if (!switched)
                return;

            ulong? confirmedTarget = objectId == 0 ? null : objectId;
            frame = frame with
            {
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

        if (!frame.AoeDisabled && executionEnabled && !IsPaused && !IsStopped && _configuration.TargetSelector.Enabled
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

    private IReadOnlyDictionary<string, SettingValue>? ProbeRotationSettings => _rotation?.Rotation.SettingsValues;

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

        _timelineCandidates = _timelineLoader.FindCandidates(_pluginConfigDirectory, territoryId, rotation.Identity.RotationId.Value);
        _timelineCandidateNames = _timelineCandidates.Select(candidate => candidate.Name).ToArray();

        if (PickTimelineCandidate() is not { } candidate)
        {
            _activeTimelineName = null;
            return null;
        }

        var result = _timelineLoader.Load(candidate.FilePath, rotation.SessionKey, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames);
        if (result.Outcome == EncounterTimelineLoadOutcome.Loaded && result.Publication is { } external)
        {
            _activeTimelineName = candidate.Name;
            return external;
        }

        // 静默处理的话：文件写坏、引用写错、schema 版本不对，作者看到的只是"时间轴没生效"。
        // 数据从包里搬出来之后"忘了放"会变成常态，至少要留下一条能查的日志。
        CoreLogger.Warning($"Timeline '{candidate.Name}' failed to load ({result.Outcome}): {result.Diagnostic} [{result.FilePath}]");
        _activeTimelineName = null;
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

    public IReadOnlyList<string> TimelineCandidates => _timelineCandidateNames;
    public string? ActiveTimelineName => _activeTimelineName;
    public void SelectTimeline(string? candidateName) => _timelineOverride = string.IsNullOrWhiteSpace(candidateName) ? null : candidateName;
    public ContractExecutionResult RequestSprint(string source = "ui-sprint") => RequestUtility(new(UtilityKind.Sprint, "sprint", source));

    public bool InvokeNamedCommand(string name, string? invokerKey = null)
    {
        if (_rotation is null || string.IsNullOrWhiteSpace(name))
            return false;

        try
        {
            var result = _execution.InvokeNamedCommand(name, _execution.LastFrame, _rotation.Rotation);
            if (result.Outcome == NamedCommandOutcome.SuppressBurst)
            {
                var frame = _execution.LastFrame;
                if (frame.Header.RuntimeSessionId == 0 || result.BurstSuppressionMs <= 0)
                    return false;
                _burstSuppressedUntilMs = Math.Max(_burstSuppressedUntilMs, checked(frame.Header.SampledAtMs + result.BurstSuppressionMs));
                CoreLogger.Info($"ACR state: burst suppressed for {result.BurstSuppressionMs}ms");
                return true;
            }
            if (result.Outcome != NamedCommandOutcome.Execute)
                // Completed（含"故意什么都不做"，如只打日志）与 RequestPlan 都算派发成功，只有 Rejected 不算。
                return result.Outcome != NamedCommandOutcome.Rejected;

            var sourceKey = invokerKey ?? name;
            return SubmitPriorityRequest(CodePathRequest(sourceKey, result.Intent), InvocationKind.NamedCommand, sourceKey).Outcome == PriorityRequestSubmitOutcome.Accepted;
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Named command failed: {exception.GetType().Name}");
            return false;
        }
    }

    // internal 而不是 private：包装出来的策略是契约的一部分（forced / 宿主默认 TTL / 打断 plan），
    // 单测直接盯这一处，不用为了验证"包装得对不对"去搭一整套服务。
    internal static PriorityRequestTemplate CodePathRequest(string sourceKey, ActionIntent intent) => new(
        SourceKey: sourceKey,
        ActionKey: intent.ActionKey,
        Lane: intent.Lane,
        PriorityClass: PriorityClass.Forced,
        Priority: CodePathRequestPriority,
        Target: intent.Target,
        Weave: intent.Weave,
        TtlMs: CodePathRequestTtlMs,
        DeadlineMs: intent.DeadlineMs,
        ReplacementKey: sourceKey,
        InterruptionPolicy: PriorityInterruptionPolicy.InterruptPlan,
        ConfirmPolicy: intent.ConfirmPolicy);
    public PriorityRequestResult SubmitPriorityRequest(PriorityRequestTemplate template, InvocationKind sourceKind, string sourceKey)
    {
        if (_rotation is null) return new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
        var frame = _execution.LastFrame;
        frame = frame with { BurstDisabled = BurstDisabledAt(frame.Header.SampledAtMs), AoeDisabled = !IsAoeEnabled };
        return _execution.SubmitPriorityRequest(template, _rotation.SessionKey, _execution.Epoch, new(_rotation.Identity, sourceKind, sourceKey), frame, this, _rotation.Rotation);
    }
    // 宿主发起的通用动作请求。药水已经不在这条路上——作者在自己的 catalog 里声明一个
    // CanonicalId 为 0 的 Potion 条目、宿主按用户配置解析成具体物品，不需要宿主代为决定吃什么。
    private ContractExecutionResult RequestUtility(UtilityRequest request)
    {
        var id = request.Kind switch
        {
            UtilityKind.Sprint => SprintId,
            _ => 0u
        };
        if (id == 0)
            return ContractExecutionResult.Error(ContractErrorCode.CapabilityDenied);

        var intent = new ActionIntent(
            new($"host.utility.{id}"),
            Contracts.ActionKind.Ogcd,
            ActionLane.Ogcd,
            ActionTarget.Self,
            Source: request.Source);
        return _execution.RequestUtility(intent);
    }

    FrozenSubmission IActionExecutionHost.Freeze(ActionIntent intent, CombatFrame frame)
    {
        if (FrameworkActionDecision.OwnsKey(intent.ActionKey) || DutyActionAutomation.OwnsKey(intent.ActionKey))
            return new(ContractErrorCode.CapabilityDenied, 0, null);

        var query = FrameQuery.Action(frame, intent.ActionKey);
        var actual = query is { ResolvedId: { } resolved } ? resolved : 0u;
        if (actual == 0)
        {
            // 这里和 ValidateLive 的 ActionUnavailable 用同一个错误码，但病因完全不同：
            // 这边是"这个 catalog 键压根解析不出动作 id"，那边是"解析出来了、但此刻不能用"。
            // 不分开的话，两者在诊断里长得一模一样，只能靠猜。
            if (_resolveMissGate.ShouldLog(intent.ActionKey.Value, frame.Header.SampledAtMs, 2_000, out var missedSuppressed))
                CoreLogger.Warning($"ACR action resolve miss: key={intent.ActionKey.Value} source={intent.Source} declared={query is not null} resolvedId={query?.ResolvedId} suppressed={missedSuppressed}");
            return new(ContractErrorCode.ActionUnavailable, 0, null);
        }
        // 已发布帧保证采样连贯，目标解析只会因目标缺失/不可用而失败，没有"分区不可用"这条分支。
        // **目录声明优先于作者意图**：声明 Self 的动作一律锁给自己（见 `DeclaredTarget`）——
        // 射程 0 的自身技拿别人做射程判定会被游戏回 566，这里兜住并把它报出来。
        var declared = ActionTargetResolver.DeclaredTarget(query, intent.Target);
        if (declared.Kind != intent.Target.Kind
            && _declaredTargetGate.ShouldLog((int)declared.Kind, frame.Header.SampledAtMs, 2_000, out var declaredSuppressed))
            CoreLogger.Warning($"ACR target overridden by catalog: action={intent.ActionKey.Value} source={intent.Source} intentTarget={intent.Target.Kind} declaredTarget={declared.Kind} suppressed={declaredSuppressed}");
        var target = ActionTargetResolver.Resolve(frame, declared,
            query?.TargetCompatibility == ActionTargetCompatibility.DeadPartyMember);
        if (!target.Succeeded)
        {
            // key 用 int 不用 Kind.ToString()：枚举的 ToString 会装箱，而实参是**先求值**的，
            // 哪怕这次门控不放行也已付过那 24 字节。Freeze 在热路径上，这一处就是每帧一次。
            if (_targetResolveGate.ShouldLog((int)intent.Target.Kind, frame.Header.SampledAtMs, 2_000, out var targetSuppressed))
                CoreLogger.Warning($"ACR target resolve failed: code={target.ErrorCode} spec={intent.Target.Kind} action={intent.ActionKey.Value} source={intent.Source} suppressed={targetSuppressed}");
            return new(target.ErrorCode, actual, null);
        }

        // 目标准入：倒计时只许当前目标，常规战斗追加敌人列表，迷宫仇恨动作可补列表外的小怪。
        // 这是**否决**——拒绝同一个 ObjectId，绝不重解析成另一个目标（见 combat-routine-targeting spec）；
        // 只对敌对意图生效，治伤/上盾/地面 AoE 不归这里管。判定与训练器共用 HostileTargetAdmission。
        var admission = HostileTargetAdmission.Check(query, frame, target.Target, intent.DungeonTrash);
        if (admission != TargetAdmission.Admitted)
        {
            _targetAdmissionLog.Reject(frame.Header.SampledAtMs, intent, target.Target.GetValueOrDefault().ObjectId,
                admission, TargetSelection.PhaseOf(frame));
            _targetSelectionDiagnostics = _targetSelectionDiagnostics.RejectedAs(admission);
            return new(ContractErrorCode.TargetUnavailable, actual, null);
        }

        return new(ContractErrorCode.None, actual, target.Target);
    }


    // 目标型 GCD 可以通过游戏队列出手；地面动作直接使用坐标，没有原生排队路径。
    private bool IsActionPlayable(ActionIntent intent, uint actual, ResolvedActionTarget target, bool checkExplicitTarget)
        => _actions.IsUnlocked(actual) && _actions.IsLevelEnough(actual)
            && ((checkExplicitTarget ? _actions.IsReadyOnTarget(actual, target.ObjectId) : _actions.IsReady(actual))
                || (intent.Kind == Contracts.ActionKind.Gcd && target.Kind == ResolvedActionTargetKind.ObjectId
                    && _actions.CanQueueGcd(actual, _actions.GetCooldownMs(actual), target.ObjectId)));

    ContractErrorCode IManualActionExecutionHost.ValidateManualAction(ActionIntent intent, uint actual, ResolvedActionTarget target)
    {
        if (!_source.TryReadLiveEntity(target.ObjectId, out var live) || live.IsTargetable != true
            || live.DataId != target.FrozenDataId)
            return ContractErrorCode.TargetUnavailable;
        if (_actions.ReadActionQueue() is { ActionId: > 0 })
            return ContractErrorCode.WindowUnavailable;
        if (!IsActionPlayable(intent, actual, target, checkExplicitTarget: true))
            return ContractErrorCode.ActionUnavailable;
        return _actions.CheckActionRange(actual, target) switch
        {
            Framework.MemApi.ActionRangeCheck.Ok => ContractErrorCode.None,
            Framework.MemApi.ActionRangeCheck.OutOfRange => ContractErrorCode.OutOfRange,
            Framework.MemApi.ActionRangeCheck.LineOfSightBlocked => ContractErrorCode.LineOfSightBlocked,
            _ => ContractErrorCode.TargetUnavailable
        };
    }

    ContractErrorCode IActionExecutionHost.ValidateLive(ActionIntent intent, uint actual, ResolvedActionTarget target)
    {
        if (DutyActionAutomation.OwnsKey(intent.ActionKey))
            return _dutyActions.Validate(_execution.LastFrame, intent.ActionKey, actual, target, _source);
        if (_rotation is null && !FrameworkActionDecision.OwnsKey(intent.ActionKey))
            return ContractErrorCode.StaleSession;
        // 窗口不在此处校验：已由 ExecutionWindowGates.Allows 在 CombatScheduler.Submit 中判决完毕。
        // 此处刻意不重复判定，避免策略上限（如常规 2 插）冲突覆盖 plan 允许的第三插物理上限。
        // 回归网：CombatRoutineServiceWindowTests。
        // 道具/药水只有两个事实：背包里有没有、道具自己的复唱转没转。
        // 缺一个就当场失败——不建 attempt、不重试，调用方（plan 步骤）按"直接跳过"处理。
        if (intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion)
        {
            var item = _actions.ReadItemState(actual);
            if (item.Owned && item.RecastRemainingMs <= 0)
                return ContractErrorCode.None;
            // ItemUnavailable 一个码盖住了"背包里没有"和"正在复唱"两件事，处理方式却完全不同
            // （前者要换物品，后者只要等）。日志里必须分得开。
            if (_itemNotUsableGate.ShouldLog((int)actual, _execution.LastFrame.Header.SampledAtMs, 2_000, out var itemSuppressed))
                CoreLogger.Warning($"ACR item not usable: id={actual} owned={item.Owned} recastMs={item.RecastRemainingMs:F0} action={intent.ActionKey.Value} suppressed={itemSuppressed}");
            _probe.ObserveBlocked(ContractErrorCode.ItemUnavailable.ToString(), intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.Ok);
            return ContractErrorCode.ItemUnavailable;
        }
        var frameworkRaise = FrameworkActionDecision.IsRaise(intent.ActionKey);
        var frameworkInterrupt = FrameworkInterruptDecision.OwnsKey(intent.ActionKey);
        var compatibility = FrameQuery.Action(_execution.LastFrame, intent.ActionKey)?.TargetCompatibility;
        var deadPartyMember = compatibility == ActionTargetCompatibility.DeadPartyMember;
        var targetsDead = frameworkRaise || deadPartyMember;
        var friendlyTarget = compatibility == ActionTargetCompatibility.Friendly
            && target.Kind == ResolvedActionTargetKind.ObjectId && target.ObjectId != _execution.LastFrame.Player.ObjectId;
        var checkExplicitTarget = targetsDead || frameworkInterrupt || intent.DungeonTrash;
        if (intent.Kind is (Contracts.ActionKind.Gcd or Contracts.ActionKind.Ogcd)
            && !friendlyTarget && !IsActionPlayable(intent, actual, target, checkExplicitTarget))
            return ReportUnavailableAction(intent, actual, target, checkExplicitTarget);
        if (target.Kind == ResolvedActionTargetKind.ObjectId && target.ObjectId == 0)
        {
            _probe.ObserveBlocked(ContractErrorCode.InvalidTarget.ToString(), intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.TargetUnresolved, ProbeRotationSettings);
            return ContractErrorCode.InvalidTarget;
        }
        // 拆成两条而不是合成一个大 `||`：合起来写在编译器眼里 `live` 是"可能未赋值"（CS0165），
        // 因为 `&&`/`||` 的短路保证不进定值分析；拆开之后第一条的早返回本身就是那条保证。
        // 可空事实的判据一字未改：`!= true` / `!= false` 读不到（null）一样算"不可用"。
        if (target.Kind == ResolvedActionTargetKind.ObjectId)
        {
            if (!_source.TryReadLiveEntity(target.ObjectId, out var live) || live.IsTargetable != true
                || live.IsDead != targetsDead
                || (frameworkRaise && !FrameworkRaiseDecision.AllowsTarget(_execution.LastFrame, live, _configuration.CombatRoutine.EffectiveRaiseScope))
                || (frameworkInterrupt && !FrameworkInterruptDecision.IsInterruptibleCast(live))
                || (intent.DungeonTrash && !TargetSelection.IsDungeonTrash(live))
                || (deadPartyMember && !ActionTargetResolver.IsDeadPartyMember(_execution.LastFrame, live)))
            {
                _probe.ObserveBlocked(ContractErrorCode.TargetUnavailable.ToString(), intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.TargetUnresolved, ProbeRotationSettings);
                return ContractErrorCode.TargetUnavailable;
            }
            // 光凭 ObjectId 只建立得起"存在一个 id 相同、可选中、没死的对象"，从来不是"它就是当初那个对象"：
            // 槽位回收之后同一个整数会指向另一个敌人，而这一发 GCD 就落到它身上。锁定时抄下来的 DataId
            // 是同一性佐证，对不上就拒绝——**绝不重新解析**、绝不改成"退而求其次打另一个"。
            // `FrozenDataId` 为 null 表示这个目标形态没有可比项（地面坐标，或本字段加入之前锁定的目标），
            // 那时退回上面那条弱判据：宁可维持既有行为，也不拿一个猜出来的期望值去误拒。
            if (target.FrozenDataId is { } expectedDataId && live.DataId != expectedDataId)
            {
                _probe.ObserveBlocked(ContractErrorCode.TargetUnavailable.ToString(), intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.TargetUnresolved, ProbeRotationSettings);
                return ContractErrorCode.TargetUnavailable;
            }
        }
        // 射程与视线分开报：合成一个 OutOfRange 会让"隔着墙"在诊断里永远显示成"太远了"。
        if (intent.Kind is Contracts.ActionKind.Gcd or Contracts.ActionKind.Ogcd)
        {
            var rangeCheck = _actions.CheckActionRange(actual, target);
            if (rangeCheck != Framework.MemApi.ActionRangeCheck.Ok)
            {
                var blockedCode = rangeCheck == Framework.MemApi.ActionRangeCheck.LineOfSightBlocked
                    ? ContractErrorCode.LineOfSightBlocked
                    : ContractErrorCode.OutOfRange;
                // 视线被挡是游戏给的权威答案，记一小段：下一帧的选择不再挑它。
                // 超距不记——那是"正在靠近"的正常状态，记了会形成"靠近→被排除→没有目标→不动"的自锁。
                if (blockedCode == ContractErrorCode.LineOfSightBlocked)
                    _rejections.Observe(target.ObjectId, _execution.LastFrame.Header.SampledAtMs);
                _probe.ObserveBlocked(blockedCode.ToString(), intent, actual, target, _execution.LastFrame, rangeCheck, ProbeRotationSettings);
            }
            // 先记录友方目标的射程与视线，再向原生入口查询该队友的动作可用性。
            if (rangeCheck == Framework.MemApi.ActionRangeCheck.Ok && friendlyTarget
                && !IsActionPlayable(intent, actual, target, checkExplicitTarget: true))
                return ReportUnavailableAction(intent, actual, target, checkExplicitTarget: true);
            return rangeCheck switch
            {
                Framework.MemApi.ActionRangeCheck.Ok => ContractErrorCode.None,
                Framework.MemApi.ActionRangeCheck.OutOfRange => ContractErrorCode.OutOfRange,
                Framework.MemApi.ActionRangeCheck.LineOfSightBlocked => ContractErrorCode.LineOfSightBlocked,
                _ => ContractErrorCode.TargetUnavailable
            };
        }
        return ContractErrorCode.None;
    }

    private ContractErrorCode ReportUnavailableAction(ActionIntent intent, uint actual, ResolvedActionTarget target, bool checkExplicitTarget)
    {
        // 等级、解锁和游戏就绪原因只在确实需要写日志时补读。
        if (_actionNotUsableGate.ShouldLog((int)actual, _execution.LastFrame.Header.SampledAtMs, 2_000, out var suppressed))
        {
            var ready = checkExplicitTarget ? _actions.IsReadyOnTarget(actual, target.ObjectId) : _actions.IsReady(actual);
            CoreLogger.Warning($"ACR action not usable: id={actual} unlocked={_actions.IsUnlocked(actual)} levelEnough={_actions.IsLevelEnough(actual)} ready={ready} key={intent.ActionKey.Value} suppressed={suppressed}");
        }
        _probe.ObserveBlocked(ContractErrorCode.ActionUnavailable.ToString(), intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.Ok, ProbeRotationSettings);
        return ContractErrorCode.ActionUnavailable;
    }
    bool IActionExecutionHost.Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
    {
        var isAction = intent.Kind is Contracts.ActionKind.Gcd or Contracts.ActionKind.Ogcd;
        var state = _execution.LastHostState;
        var trackQueue = isAction && intent.Lane == ActionLane.Gcd && target.Kind == ResolvedActionTargetKind.ObjectId
            && HotbarPressSequence.InQueueWindow(state.GcdRemainingMs);
        var before = trackQueue ? _actions.ReadActionQueue() : null;
        var adjusted = isAction ? _actions.CheckActionChange(actualId) : 0u;
        if (isAction)
            _hotbarPresses.Pulse(_actions, adjusted, state.NowMs);

        var result = _actions.TryUseAction(actualId, intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion ? Framework.MemApi.ActionKind.Item : Framework.MemApi.ActionKind.Action, target);
        if (result.Succeeded && before is not null)
            _hotbarPresses.Track(before, _actions.ReadActionQueue(), adjusted, target.ObjectId, _execution.LastFrame, state);
        var frame = _execution.LastFrame;
        var aoe = frame.AoeTargeting;
        if (result.Succeeded && aoe.IsValid && intent.ActionKey == aoe.ActionKey
            && intent.Target.Kind == ActionTargetKind.ObjectId && target.Kind == ResolvedActionTargetKind.ObjectId
            && target.ObjectId == aoe.ObjectId && target.FrozenDataId is { } dataId)
        {
            if (target.ObjectId != frame.CurrentTarget.ObjectId)
                _aoeOutline = ((target.ObjectId, dataId), frame.Header, state.NowMs + AoeOutlineDurationMs);
            else
                ClearAoeOutline();
        }
        // 探针在 `TryUseAction` 之后读：提交瞬间的"可用性/复唱/射程"读数与动作结果必须在同一行里，
        // 否则事后对不上"这一发是为什么出去的"。`LastFrame` 就是本帧 ACR 看过的那份帧。
        _probe.ObserveUse(intent, actualId, target, result, _execution.LastFrame, ProbeRotationSettings);
        return result.Succeeded;
    }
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
        _timelineOwner = default;
        _timelineHoldsBurst = false;
        _appliedTimelineOverride = null;
        _timelineOverride = null;
        _activeTimeline = null;
        _activeTimelineName = null;
        _timelineSnapshot?.Set(null);
        _timelineCandidates = [];
        _timelineCandidateNames = [];
        if (rotation != null)
        {
            _execution.InstallPublication(rotation.Rotation);
            // RotationManager 在选定后立即调用 Enter；之后的停止/重启切换由调度器负责。
            _execution.MarkEntered(true);
        }
    }
}
