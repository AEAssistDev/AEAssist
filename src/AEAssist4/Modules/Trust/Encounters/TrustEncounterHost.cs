using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// 副本 Boss 机制模块宿主运行期：
/// 负责管理当前副本活跃 <see cref="EncounterModule"/> 的全生命周期（按需激活 / 换 Boss / 团灭 <see cref="EncounterModule.ResetRun"/> / 切本卸载），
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
    private readonly EncounterWorldTracker _worldTracker = new();
    private readonly TrustMechanicSinkAdapter _sinkAdapter = new();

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

    /// <summary>构造副本 Boss 机制模块宿主。</summary>
    public TrustEncounterHost(
        TrustPackLoader packLoader,
        IComputeClock? computeClock = null,
        Action<string>? logWarning = null)
    {
        _packLoader = packLoader ?? throw new ArgumentNullException(nameof(packLoader));
        _computeClock = computeClock;
        _logWarning = logWarning;
    }

    /// <summary>底层零分配实体追踪器与事件派发器。</summary>
    public EncounterWorldTracker WorldTracker => _worldTracker;

    /// <summary>底层零分配机制输出适配器（提供危险原语、动态场地、8 类编排原语、目标与雷达地标）。</summary>
    public TrustMechanicSinkAdapter Sink => _sinkAdapter;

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

    /// <summary>直接激活给定的 <see cref="EncounterModule"/> 实例（供无头集成测试或流程节点强类型绑定）。</summary>
    public void ActivateModule(
        EncounterModule module,
        string moduleKey,
        uint territoryId = 0u,
        uint primaryDataId = 0u)
    {
        ArgumentNullException.ThrowIfNull(module);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _activeModule = module;
        _activeModuleKey = moduleKey;
        _activeTerritoryId = territoryId;
        _activePrimaryDataId = primaryDataId;
        _consecutiveSlowFrames = 0;
        _lastFrameMicroseconds = 0L;
        _isTripped = false;
        _tripReason = null;
        _worldTracker.Reset();
        _activeModule.ResetRun();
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

        ActivateModule(created, resolvedKey ?? explicitModuleKey ?? created.GetType().Name, territoryId, primaryDataId);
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

    /// <summary>卸载当前活跃机制模块（切本或停用时调用）。</summary>
    public void UnloadCurrent(bool unloadPack = false)
    {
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
        _worldTracker.Reset();
        _sinkAdapter.BeginFrame(0f, 0UL);
        if (unloadPack)
            _packLoader.UnloadActivePack();
    }

    /// <summary>
    /// 单帧驱动活跃机制模块（含实体差分、事件派发、状态机推进、原语输出与 1.0ms×5 帧 / 异常熔断保护）。
    /// 返回 true 表示本帧机制模块正常执行并填充了 <see cref="Sink"/>；返回 false 表示无活跃模块或已熔断，上游应无缝回退。
    /// </summary>
    public bool UpdateFrame(in CombatFrame frame, string? flowBossModuleKey = null, uint flowBossPrimaryDataId = 0u)
    {
        if (_disposed)
            return false;

        var nowSec = frame.Header.SampledAtMs * 0.001f;
        _sinkAdapter.BeginFrame(nowSec, frame.Player.ObjectId);

        var territoryId = frame.Header.TerritoryId;
        var sessionId = frame.Header.RuntimeSessionId;

        // 1. 切图自动卸载旧副本模块与对应可回收 Pack ALC。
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

        var module = _activeModule!;
        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;

        try
        {
            var worldView = _worldTracker.ProcessFrame(in frame, module, _activePrimaryDataId);
            module.Update(in worldView);
            module.Emit(in worldView, _sinkAdapter);
        }
        catch (Exception ex)
        {
            Trip($"EncounterModule '{_activeModuleKey}' threw {ex.GetType().Name}: {ex.Message}", nowSec, frame.Player.ObjectId);
            return false;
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
                        frame.Player.ObjectId);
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

    private void Trip(string reason, float nowSec, ulong selfEntityId)
    {
        _isTripped = true;
        _tripReason = reason;
        _sinkAdapter.BeginFrame(nowSec, selfEntityId);
        _logWarning?.Invoke(reason);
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
