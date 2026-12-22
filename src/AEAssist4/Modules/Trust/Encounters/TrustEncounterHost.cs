using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// 副本 Boss 机制模块宿主运行期：
/// 负责管理当前副本活跃 <see cref="EncounterModule"/> 的全生命周期（按需激活 / 换 Boss / 团灭 <see cref="EncounterModule.ResetRun"/> / 切本卸载），
/// 自动挂接全宿主 Run 级共享黑板（<see cref="RunBlackboardService"/>）、确定性 8 人站位解析（<see cref="PartyPositionResolver"/>）与按副本独立攻略配置，
/// 并通过 <see cref="IComputeClock"/> 执行单帧 <c>1.0ms</c> × 连续 5 帧超时熔断与异常捕获熔断；
/// 一旦熔断立即停用脚本、清空输出槽并让上游无缝回退 <see cref="AutoHazardSensor"/> + <c>FollowNpcOracle</c>。
/// </summary>
public sealed class TrustEncounterHost : IDisposable
{
    /// <summary>单帧机制模块执行耗时熔断阈值（1000 微秒 = 1.0ms）。</summary>
    public const long SlowFrameBudgetMicroseconds = 1000L;

    /// <summary>触发耗时熔断的连续超时帧数上限。</summary>
    public const int MaxConsecutiveSlowFrames = 5;

    private readonly TrustPackLoader _packLoader;
    private readonly IComputeClock? _computeClock;
    private readonly Action<string>? _logWarning;
    private readonly EncounterWorldTracker _worldTracker;
    private readonly TrustMechanicSinkAdapter _sinkAdapter = new();

    private RunBlackboardService? _runBlackboardService;
    private Configuration? _configuration;

    private EncounterModule? _activeModule;
    private string? _activeModuleKey;
    private uint _activeTerritoryId;
    private uint _activePrimaryDataId;
    private ulong _lastRuntimeSessionId;
    private bool _wasInCombat;
    private bool _wasPlayerDead;
    private int _consecutiveSlowFrames;
    private long _lastFrameMicroseconds;
    private bool _isTripped;
    private string? _tripReason;
    private bool _disposed;

    // 零分配攻略变更检测状态（避免热路径调用 GetEffectiveSelection 产生堆分配）。
    private string? _lastGlobalStrategyProfileId;
    private EncounterStrategySelection? _lastStrategySelectionRef;
    private string? _lastStrategySelectionPresetId;
    private int _lastStrategySelectionOverrideCount;
    private ulong _lastStrategySelectionOverrideHash;
    private int _strategyAppliedRevision;

    /// <summary>构造副本 Boss 机制模块宿主（可选注入共享黑板、8 人站位解析器与配置）。</summary>
    public TrustEncounterHost(
        TrustPackLoader packLoader,
        IComputeClock? computeClock = null,
        Action<string>? logWarning = null,
        RunBlackboardService? runBlackboardService = null,
        PartyPositionResolver? partyPositionResolver = null,
        Configuration? configuration = null)
    {
        _packLoader = packLoader ?? throw new ArgumentNullException(nameof(packLoader));
        _computeClock = computeClock;
        _logWarning = logWarning;
        _runBlackboardService = runBlackboardService;
        _configuration = configuration;
        _worldTracker = new EncounterWorldTracker(partyPositionResolver);
    }

    /// <summary>底层零分配实体追踪器与事件派发器。</summary>
    public EncounterWorldTracker WorldTracker => _worldTracker;

    /// <summary>底层零分配机制输出适配器（提供危险原语、动态场地、8 类编排原语、目标与雷达地标）。</summary>
    public TrustMechanicSinkAdapter Sink => _sinkAdapter;

    /// <summary>当前绑定的全宿主 Run 级共享黑板服务（可为 null）。</summary>
    public RunBlackboardService? RunBlackboardService => _runBlackboardService;

    /// <summary>最近一帧通过 <see cref="PartyPositionResolver"/> 解析的 8 人无碰撞小队站位快照。</summary>
    public PartyRosterSnapshot LastPartyRoster => _worldTracker.LastPartyRoster;

    /// <summary>当前活跃机制模块实例（未激活或已熔断时可为 null）。</summary>
    public EncounterModule? ActiveModule => _activeModule;

    /// <summary>当前机制模块是否处于活跃且未熔断状态。</summary>
    public bool IsModuleActive => !_disposed && !_isTripped && _activeModule is not null;

    /// <summary>当前模块是否已触发耗时或异常熔断。</summary>
    public bool IsTripped => _isTripped;

    /// <summary>熔断原因说明（未熔断时为 null）。</summary>
    public string? TripReason => _tripReason;

    /// <summary>当前活跃模块键名（未激活时为 null）。</summary>
    public string? ActiveModuleKey => _activeModuleKey;

    /// <summary>当前状态机活跃阶段 ID。</summary>
    public string? ActivePhaseId => IsModuleActive ? _activeModule!.CurrentPhaseId : null;

    /// <summary>当前状态机活跃状态名。</summary>
    public string? ActiveStateName => IsModuleActive ? _activeModule!.StateMachine.CurrentState?.Name : null;

    /// <summary>最近一帧机制模块耗时（微秒）。</summary>
    public long LastFrameMicroseconds => _lastFrameMicroseconds;

    /// <summary>当前连续超时帧计数。</summary>
    public int ConsecutiveSlowFrames => _consecutiveSlowFrames;

    /// <summary>按副本攻略选择被应用或热切换时的单调递增版本号（供上游触发异步求解器 <c>InvalidateEpoch</c>）。</summary>
    public int StrategyAppliedRevision => _strategyAppliedRevision;

    /// <summary>补挂全宿主共享黑板服务（若已存在活跃模块则立即挂接其黑板）。</summary>
    internal void BindRunBlackboardService(RunBlackboardService? runBlackboardService)
    {
        if (runBlackboardService is null || ReferenceEquals(_runBlackboardService, runBlackboardService))
            return;

        _runBlackboardService = runBlackboardService;
        _activeModule?.Blackboard.AttachSharedBlackboard(runBlackboardService.Blackboard);
    }

    /// <summary>补挂宿主配置引用（用于按副本攻略选择自动同步）。</summary>
    internal void BindConfiguration(Configuration? configuration)
    {
        if (configuration is null || ReferenceEquals(_configuration, configuration))
            return;

        _configuration = configuration;
        if (_activeModule is not null && !string.IsNullOrEmpty(_activeModuleKey))
            SyncStrategySelection(configuration.Trust, forceApply: true);
    }

    /// <summary>直接激活给定的 <see cref="EncounterModule"/> 实例（自动挂接共享黑板并应用副本独立攻略）。</summary>
    public void ActivateModule(
        EncounterModule module,
        string moduleKey,
        uint territoryId = 0u,
        uint primaryDataId = 0u)
    {
        ArgumentNullException.ThrowIfNull(module);
        ObjectDisposedException.ThrowIf(_disposed, this);

        // 先解绑旧模块共享黑板引用，避免旧可回收 ALC 被宿主长期持有。
        _activeModule?.Blackboard.AttachSharedBlackboard(null);

        _activeModule = module;
        _activeModuleKey = moduleKey;
        _activeTerritoryId = territoryId;
        _activePrimaryDataId = primaryDataId;
        _consecutiveSlowFrames = 0;
        _lastFrameMicroseconds = 0L;
        _isTripped = false;
        _tripReason = null;
        ResetStrategySyncState();
        _worldTracker.Reset();

        // 自动挂接全宿主 Run 级共享黑板（时间轴与 Trust 读写同一份跨阶段黑板）。
        _activeModule.Blackboard.AttachSharedBlackboard(_runBlackboardService?.Blackboard);
        _activeModule.ResetRun();

        // 激活时自动应用按副本独立攻略选择（未配置独立方案时自动回落全局流派）。
        if (_configuration is not null)
            SyncStrategySelection(_configuration.Trust, forceApply: true);
    }

    /// <summary>按区域、Boss DataId 或显式模块键按需从 <see cref="TrustPackLoader"/> 激活机制模块。</summary>
    public bool TryActivateForEncounter(
        uint territoryId,
        uint primaryDataId = 0u,
        string? explicitModuleKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_activeModule is not null
            && !_isTripped
            && _activeTerritoryId == territoryId
            && (string.IsNullOrEmpty(explicitModuleKey)
                ? (_activePrimaryDataId == primaryDataId || primaryDataId == 0u)
                : string.Equals(_activeModuleKey, explicitModuleKey, StringComparison.Ordinal)))
        {
            return true;
        }

        if (!_packLoader.TryCreateEncounter(territoryId, primaryDataId, out var created, out var resolvedKey, explicitModuleKey)
            || created is null)
        {
            return false;
        }

        var finalKey = resolvedKey ?? explicitModuleKey ?? created.GetType().Name;
        ActivateModule(created, finalKey, territoryId, primaryDataId);
        return true;
    }

    /// <summary>
    /// 零分配检测并同步按副本攻略选择至当前活跃模块；若配置发生变更则调用
    /// <see cref="EncounterModule.ApplyStrategySelection"/> 并递增 <see cref="StrategyAppliedRevision"/>。
    /// </summary>
    public bool SyncStrategySelection(TrustSettings? trustSettings = null, bool forceApply = false)
    {
        var settings = trustSettings ?? _configuration?.Trust;
        if (settings is null || _activeModule is null || _isTripped || string.IsNullOrEmpty(_activeModuleKey))
            return false;

        EncounterStrategySelection? perEncounter = null;
        if (settings.EncounterStrategies is { Count: > 0 })
            settings.EncounterStrategies.TryGetValue(_activeModuleKey, out perEncounter);

        var globalProfile = settings.ActiveStrategyProfileId;
        var entryPreset = perEncounter?.PresetId;
        var overrideCount = perEncounter?.OptionOverrides?.Count ?? 0;
        var overrideHash = ComputeOverrideFingerprint(perEncounter?.OptionOverrides);

        if (!forceApply
            && string.Equals(_lastGlobalStrategyProfileId, globalProfile, StringComparison.Ordinal)
            && ReferenceEquals(_lastStrategySelectionRef, perEncounter)
            && string.Equals(_lastStrategySelectionPresetId, entryPreset, StringComparison.Ordinal)
            && _lastStrategySelectionOverrideCount == overrideCount
            && _lastStrategySelectionOverrideHash == overrideHash)
        {
            return false;
        }

        _lastGlobalStrategyProfileId = globalProfile;
        _lastStrategySelectionRef = perEncounter;
        _lastStrategySelectionPresetId = entryPreset;
        _lastStrategySelectionOverrideCount = overrideCount;
        _lastStrategySelectionOverrideHash = overrideHash;

        var effective = settings.GetEffectiveSelection(_activeModuleKey);
        _activeModule.ApplyStrategySelection(effective);
        _strategyAppliedRevision++;
        return true;
    }

    /// <summary>团灭或重新开怪时重置当前活跃模块的 Pull 级黑板、状态机与组件。</summary>
    public void ResetCurrentRun()
    {
        _worldTracker.Reset();
        _sinkAdapter.BeginFrame(0f, 0UL);
        _wasInCombat = false;
        _wasPlayerDead = false;
        if (_activeModule is not null && !_isTripped)
            _activeModule.ResetRun();
    }

    /// <summary>卸载当前活跃机制模块（切本或停用时调用，先解绑共享黑板确保可回收 ALC 零残留引用）。</summary>
    public void UnloadCurrent(bool unloadPack = false)
    {
        _activeModule?.Blackboard.AttachSharedBlackboard(null);
        _activeModule = null;
        _activeModuleKey = null;
        _activeTerritoryId = 0u;
        _activePrimaryDataId = 0u;
        _consecutiveSlowFrames = 0;
        _lastFrameMicroseconds = 0L;
        _isTripped = false;
        _tripReason = null;
        _wasInCombat = false;
        _wasPlayerDead = false;
        ResetStrategySyncState();
        _worldTracker.Reset();
        _sinkAdapter.BeginFrame(0f, 0UL);
        if (unloadPack)
            _packLoader.UnloadActivePack();
    }

    /// <summary>
    /// 单帧驱动活跃机制模块（含 8 人确定性站位解析、实体差分、事件派发、状态机推进、攻略同步、原语输出与 1.0ms×5 帧 / 异常熔断保护）。
    /// 返回 true 表示本帧机制模块正常执行并填充了 <see cref="Sink"/>；返回 false 表示无活跃模块或已熔断，上游应无缝回退。
    /// </summary>
    public bool UpdateFrame(
        in CombatFrame frame,
        string? flowBossModuleKey = null,
        uint flowBossPrimaryDataId = 0u,
        PartyPositionOverrideTable? partyOverrides = null)
    {
        if (_disposed)
            return false;

        var nowSec = frame.Header.SampledAtMs * 0.001f;
        _sinkAdapter.BeginFrame(nowSec, frame.Player.ObjectId);

        var territoryId = frame.Header.TerritoryId;
        var sessionId = frame.Header.RuntimeSessionId;

        // 1. 切图自动卸载旧副本模块与对应可回收 ALC。
        if (_activeTerritoryId != 0u && territoryId != 0u && territoryId != _activeTerritoryId)
            UnloadCurrent(unloadPack: true);

        // 2. 会话重开（例如重新进入同副本）或团灭重置（死亡脱离战斗后）。
        if (sessionId != 0UL && _lastRuntimeSessionId != 0UL && sessionId != _lastRuntimeSessionId)
            ResetCurrentRun();
        _lastRuntimeSessionId = sessionId;

        var inCombat = frame.Player.InCombat == true;
        var isDead = frame.Player.IsDead == true;
        if (_activeModule is not null && !_isTripped && _wasInCombat && !inCombat && (_wasPlayerDead || isDead))
            ResetCurrentRun();
        _wasInCombat = inCombat;
        _wasPlayerDead = isDead;

        // 3. 若当前未熔断，按需自动激活或切换 Boss 机制模块。
        if (!_isTripped)
        {
            var desiredBossDataId = flowBossPrimaryDataId != 0u
                ? flowBossPrimaryDataId
                : DetectPrimaryBossDataId(in frame);

            var needsSwitch = _activeModule is null
                || (!string.IsNullOrEmpty(flowBossModuleKey)
                    && !string.Equals(_activeModuleKey, flowBossModuleKey, StringComparison.Ordinal))
                || (desiredBossDataId != 0u
                    && _activePrimaryDataId != 0u
                    && desiredBossDataId != _activePrimaryDataId);

            if (needsSwitch && (territoryId != 0u || !string.IsNullOrEmpty(flowBossModuleKey)))
                TryActivateForEncounter(territoryId, desiredBossDataId, flowBossModuleKey);
        }

        if (!IsModuleActive)
            return false;

        // 4. 零分配检测并热同步按副本攻略选择（仅配置边沿变更时触发重烘焙）。
        if (_configuration is not null)
            SyncStrategySelection(_configuration.Trust, forceApply: false);

        var module = _activeModule!;
        var prevPhaseId = module.CurrentPhaseId;
        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;

        try
        {
            var worldView = _worldTracker.ProcessFrame(in frame, module, _activePrimaryDataId, partyOverrides);
            module.Update(in worldView);
            module.Emit(in worldView, _sinkAdapter);
        }
        catch (Exception ex)
        {
            Trip($"EncounterModule '{_activeModuleKey}' threw {ex.GetType().Name}: {ex.Message}", nowSec, frame.Player.ObjectId, elapsedMs: 0.0, breaches: 1);
            return false;
        }

        var nextPhaseId = module.CurrentPhaseId;
        if (!string.Equals(prevPhaseId, nextPhaseId, StringComparison.Ordinal) && !string.IsNullOrEmpty(nextPhaseId))
        {
            CombatLog.TrustPhase(
                string.IsNullOrEmpty(prevPhaseId) ? null : prevPhaseId,
                nextPhaseId,
                trigger: "encounter_state_machine",
                phaseElapsedMs: 0L,
                src: nameof(TrustEncounterHost));
        }

        if (_computeClock is not null)
        {
            var elapsedUs = Math.Max(0L, _computeClock.ElapsedMicroseconds - startUs);
            _lastFrameMicroseconds = elapsedUs;

            if (elapsedUs > SlowFrameBudgetMicroseconds)
            {
                _consecutiveSlowFrames++;
                if (_consecutiveSlowFrames >= MaxConsecutiveSlowFrames)
                {
                    Trip(
                        $"EncounterModule '{_activeModuleKey}' exceeded 1.0ms budget for {_consecutiveSlowFrames} consecutive frames ({elapsedUs}us).",
                        nowSec,
                        frame.Player.ObjectId,
                        elapsedMs: elapsedUs * 0.001,
                        breaches: _consecutiveSlowFrames);
                    return false;
                }
            }
            else
            {
                _consecutiveSlowFrames = 0;
            }
        }

        return true;
    }

    private void Trip(string reason, float nowSec, ulong selfEntityId, double elapsedMs, int breaches)
    {
        _isTripped = true;
        _tripReason = reason;
        _sinkAdapter.BeginFrame(nowSec, selfEntityId);
        CombatLog.TrustGuardFallback(
            reason,
            elapsedMs: elapsedMs,
            budgetMs: SlowFrameBudgetMicroseconds * 0.001,
            consecutiveBreaches: breaches,
            fallbackLevel: "AutoHazardSensor",
            src: nameof(TrustEncounterHost));
        _logWarning?.Invoke(reason);
    }

    private void ResetStrategySyncState()
    {
        _lastGlobalStrategyProfileId = null;
        _lastStrategySelectionRef = null;
        _lastStrategySelectionPresetId = null;
        _lastStrategySelectionOverrideCount = 0;
        _lastStrategySelectionOverrideHash = 0UL;
    }

    private static ulong ComputeOverrideFingerprint(Dictionary<string, string>? overrides)
    {
        if (overrides is null || overrides.Count == 0)
            return 0UL;

        ulong hash = 0x9E3779B97F4A7C15UL ^ (uint)overrides.Count;
        foreach (var kv in overrides)
        {
            var entryHash = (SdkMath.Fnv1a64(kv.Key) * 1099511628211UL) ^ SdkMath.Fnv1a64(kv.Value);
            hash ^= entryHash;
            hash += entryHash * 0xBF58476D1CE4E5B9UL;
        }
        return hash;
    }

    private static uint DetectPrimaryBossDataId(in CombatFrame frame)
    {
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var e = ref entities[i];
            if (e.IsBoss == true && e.IsDead != true && e.DataId != 0u)
                return e.DataId;
        }

        return 0u;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        UnloadCurrent(unloadPack: true);
    }
}
