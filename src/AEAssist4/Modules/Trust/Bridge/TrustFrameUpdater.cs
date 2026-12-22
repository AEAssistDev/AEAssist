using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Jobs;
using Dalamud.Plugin.Services;

namespace AEAssist4.Trust;

/// <summary>
/// 脱战/宏观双轨每帧驱动服务（<see cref="UpdatePriorities.TrustFrameUpdate"/> = 10）：
/// 每帧驱动 <see cref="DutyCycleOrchestrator"/>、<see cref="DungeonFlowEngine"/>、
/// <see cref="RollingPatchSampler"/> 与 <see cref="MovementArbiter"/>（<c>UserManualOverride &gt; MicroSolver &gt; MacroNavex</c>
/// 及 <c>RMIWalk</c> 互斥握手）。
/// 独立于 ACR 战斗循环暂停/停止状态持续运行；进入 PvP 区域（且开启禁用 PvP）时自动静默安全退出。
/// </summary>
[Service]
public sealed class TrustFrameUpdater : IFrameworkUpdate, IDisposable
{
    private readonly Configuration _configuration;
    private readonly TrustCombatCoordinator _coordinator;
    private readonly DutyCycleOrchestrator _dutyCycle;
    private readonly DungeonFlowEngine _flowEngine;
    private readonly RollingPatchSampler _patchSampler;
    private readonly MovementArbiter _movementArbiter;
    private readonly IMemApiDuty _duty;
    private readonly IMemApiAura _auras;
    private readonly IMemApiClient _client;
    private readonly IMemApiNavigation _navigation;
    private readonly IClock _clock;
    private readonly IObjectTable _objectTable;
    private readonly ICombatRoutineService? _combatRoutine;
    private readonly TrustPackLoader? _packLoader;
    private readonly TrustEncounterHost? _encounterHost;

    private bool _wasTrustEnabled;
    private bool _disposed;
    private uint _lastPrewarmTerritoryId;
    private DutyCycleTickOutput _lastCycleOutput;
    private MovementArbiterDecision _lastArbiterDecision;
    private RollingPatchSampleStats _lastPatchStats;

    /// <summary>构造宏观双轨每帧驱动服务。</summary>
    public TrustFrameUpdater(
        Configuration configuration,
        TrustCombatCoordinator coordinator,
        DutyCycleOrchestrator dutyCycle,
        DungeonFlowEngine flowEngine,
        RollingPatchSampler patchSampler,
        MovementArbiter movementArbiter,
        IMemApiDuty duty,
        IMemApiAura auras,
        IMemApiClient client,
        IMemApiNavigation navigation,
        IClock clock,
        IObjectTable objectTable,
        ICombatRoutineService? combatRoutine = null,
        TrustPackLoader? packLoader = null,
        TrustEncounterHost? encounterHost = null)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _dutyCycle = dutyCycle ?? throw new ArgumentNullException(nameof(dutyCycle));
        _flowEngine = flowEngine ?? throw new ArgumentNullException(nameof(flowEngine));
        _patchSampler = patchSampler ?? throw new ArgumentNullException(nameof(patchSampler));
        _movementArbiter = movementArbiter ?? throw new ArgumentNullException(nameof(movementArbiter));
        _duty = duty ?? throw new ArgumentNullException(nameof(duty));
        _auras = auras ?? throw new ArgumentNullException(nameof(auras));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _objectTable = objectTable ?? throw new ArgumentNullException(nameof(objectTable));
        _combatRoutine = combatRoutine;
        _packLoader = packLoader;
        _encounterHost = encounterHost;
        _coordinator.BindCombatRoutineService(combatRoutine);
    }

    /// <inheritdoc />
    public int Priority => UpdatePriorities.TrustFrameUpdate;

    /// <summary>最近一帧的外层刷本循环输出。</summary>
    public DutyCycleTickOutput LastCycleOutput => _lastCycleOutput;

    /// <summary>最近一帧的运动主权仲裁结果。</summary>
    public MovementArbiterDecision LastArbiterDecision => _lastArbiterDecision;

    /// <summary>最近一帧的走廊局部地形位图采样统计。</summary>
    public RollingPatchSampleStats LastPatchStats => _lastPatchStats;

    /// <summary>显式启动刷本循环与宏观驱动。</summary>
    public void StartCycle()
    {
        _configuration.Trust.Enabled = true;
        _wasTrustEnabled = true;
        var plan = _configuration.Trust.GetActiveRunPlan();
        _dutyCycle.Start(plan);
        _coordinator.SyncActiveSamplingSuppression();
    }

    /// <summary>显式停止刷本循环并释放全部自动移动控制权。</summary>
    public void StopCycle()
    {
        _configuration.Trust.Enabled = false;
        _wasTrustEnabled = false;
        ResetMacroState();
        _coordinator.SyncActiveSamplingSuppression();
    }

    /// <inheritdoc />
    public void OnFrameworkUpdate()
    {
        if (_disposed)
            return;

        TickFrame();
    }

    /// <summary>执行单帧宏观状态机、走廊地形采样与运动主权仲裁（可供无头单元测试直接驱动）。</summary>
    internal void TickFrame()
    {
        var trust = _configuration.Trust;

        // 1. 同步到达死区配置。
        _movementArbiter.ArrivalDeadbandYalms = trust.Coop.ArrivalDeadbandYalms;

        // 2. PvP 区域保护：开启禁用 PvP 时静默安全退出，释放所有自动移动与循环状态。
        if (_configuration.ShouldDisableInPvp(_duty.IsPvP()))
        {
            if (_wasTrustEnabled || _dutyCycle.State != DutyCycleState.Stopped || _movementArbiter.Owner != MovementOwner.None)
            {
                _wasTrustEnabled = false;
                ResetMacroState();
            }

            return;
        }

        // 3. 同步近战期望身位到战内协调器（仅在启用时读取，避免空闲开销）。
        if ((trust.Enabled || trust.Radar.Enabled) && _combatRoutine is not null)
        {
            _coordinator.DesiredPositional = MapDesiredPositional(_combatRoutine.Snapshot.DesiredPositional);
        }

        var nowSec = _clock.ElapsedMs / 1000f;
        var player = _objectTable.LocalPlayer;

        // 4. Trust 主开关关闭：确保宏观状态机与移动控制彻底释放；若独立雷达开启则仍维护走廊地形位图。
        if (!trust.Enabled)
        {
            if (_wasTrustEnabled || _dutyCycle.State != DutyCycleState.Stopped || _movementArbiter.Owner != MovementOwner.None)
            {
                _wasTrustEnabled = false;
                ResetMacroState();
            }

            if (trust.Radar.Enabled && player is not null)
            {
                _lastPatchStats = _patchSampler.UpdateFrame(
                    player.Position,
                    nowSec,
                    activeNavexPlanId: _navigation.CurrentPlanId,
                    fallbackEntitiesXZ: _coordinator.GetFallbackEntitiesXZ());
            }

            return;
        }

        // 5. Trust 主开关由关闭切为开启时自动启动外层刷本循环（不覆盖已完成/报错的手动终态）。
        if (!_wasTrustEnabled)
        {
            _wasTrustEnabled = true;
            if (_dutyCycle.State == DutyCycleState.Stopped)
                _dutyCycle.Start(trust.GetActiveRunPlan());
        }

        if (player is null)
        {
            _movementArbiter.Reset();
            return;
        }

        var playerPos = player.Position;
        var territoryId = _duty.GetCurrentTerritoryId();
        if (territoryId != 0u && territoryId != _lastPrewarmTerritoryId)
        {
            _lastPrewarmTerritoryId = territoryId;
            if (_packLoader is { IsSourceModeActive: true })
                _ = _packLoader.EnsureDutyCompiledAsync(territoryId);
        }
        var playerRole = ResolvePlayerRole(player.ClassJob.RowId);
        var flowContext = new DungeonFlowFrameContext
        {
            PlayerPosition = playerPos,
            InCombat = _auras.IsInCombat(),
            IsDead = _client.IsDead,
            IsBetweenAreas = _auras.IsBetweenAreas(),
            IsDutyStarted = _duty.IsDutyStarted() == true,
            IsDutyOver = _duty.IsOver() == true,
            InBossBattle = _duty.InBossBattle() == true,
            HasNearbyHostiles = _coordinator.LastHasNearbyHostiles,
            MaxPartySpreadYalms = _coordinator.LastMaxPartySpreadYalms,
            Consumables = _coordinator.LastConsumables,
            TerritoryId = territoryId,
            PlayerRole = playerRole,
            PlayerEntityId = player.GameObjectId,
            PlayerFacingRad = player.Rotation
        };

        var cycleContext = new DutyCycleFrameContext
        {
            PlayerLevel = player.Level,
            FlowContext = flowContext,
            PlayerRole = playerRole
        };

        // 6. 推进外层刷本循环与单局副本流程引擎，并将活跃场地边界、副本清单与 v3 Boss 节点元数据同步给战内协调器。
        _lastCycleOutput = _dutyCycle.Update(in cycleContext);
        var activeArena = _lastCycleOutput.FlowOutput.ActiveArenaBounds;
        _coordinator.SetActiveFlowContext(
            in activeArena,
            _flowEngine.ActiveManifest,
            _flowEngine.CurrentNodeId,
            _flowEngine.ActiveBossModuleKey,
            _flowEngine.ActiveBossPrimaryDataId,
            _flowEngine.ActiveFollowNpcOracleWeight);

        // 7. 限流更新走廊局部可行走位图（无 Navex 时自动切入足迹/凸包/受阻软障碍降级模式）。
        var stuck = _lastCycleOutput.FlowOutput.StuckDecision;
        Vector2? blockedDirHint = stuck.ShouldDeflect ? stuck.DeflectDirectionXZ : null;
        _lastPatchStats = _patchSampler.UpdateFrame(
            playerPos,
            nowSec,
            activeNavexPlanId: _navigation.CurrentPlanId,
            fallbackEntitiesXZ: _coordinator.GetFallbackEntitiesXZ(),
            blockedDirectionHint: blockedDirHint);

        // 8. 单一运动主权仲裁：UserManualOverride > MicroSolver > MacroNavex（含 RMIWalk 互斥握手）。
        var microRequest = _coordinator.LatestMicroRequest;
        var macroRequest = _lastCycleOutput.MacroMovement;
        _lastArbiterDecision = _movementArbiter.Update(playerPos, in microRequest, in macroRequest, nowSec);

        // 9. 消费 v2 非阻塞冲刺预约：暂停态或无活动循环态经 TryExecutePausedSprintDirect 安全直通（严守热病/冻结硬闸），
        //    活跃循环态走 RequestSprintScheduled 非阻塞预约。
        if (_coordinator.ConsumeScheduledSprintRequest(
                out var sprintReq,
                out var actionsSuppressed,
                out var imminentSpecialBlocksAction,
                out var isCombatPausedOrStopped))
        {
            if (_combatRoutine is not null)
            {
                if (isCombatPausedOrStopped || _combatRoutine.IsPaused || _combatRoutine.IsStopped)
                {
                    _combatRoutine.TryExecutePausedSprintDirect(in sprintReq, actionsSuppressed, imminentSpecialBlocksAction);
                }
                else if (_combatRoutine.TryExecutePausedSprintDirect(in sprintReq, actionsSuppressed, imminentSpecialBlocksAction))
                {
                    // 无活动 ACR 循环时直通已成功释放冲刺，清理同帧可能挂起的预约。
                    _combatRoutine.CancelScheduledSprint(sprintReq.Source);
                }
                else
                {
                    _combatRoutine.RequestSprintScheduled(in sprintReq);
                }
            }

            _ = _coordinator.ConsumeSprintRequest();
        }
        else if (_coordinator.ConsumeSprintRequest())
        {
            _combatRoutine?.RequestSprint("trust-avoidance");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ResetMacroState();
    }

    private void ResetMacroState()
    {
        _dutyCycle.Stop();
        _flowEngine.Stop();
        _movementArbiter.Reset();
        _combatRoutine?.CancelScheduledSprint("trust-v2-planner");
        _coordinator.InvalidateAsyncEpoch();
        _encounterHost?.UnloadCurrent(unloadPack: false);
        var unbounded = ArenaBounds.CreateUnbounded();
        _coordinator.SetActiveFlowContext(in unbounded, activeManifest: null);
        _lastCycleOutput = default;
        _lastArbiterDecision = default;
    }

    private static JobRole ResolvePlayerRole(uint jobId) =>
        PartyPositionDefaults.For((JobId)jobId) switch
        {
            PartyPosition.MT or PartyPosition.ST => JobRole.Tank,
            PartyPosition.H1 or PartyPosition.H2 => JobRole.Healer,
            PartyPosition.D1 or PartyPosition.D2 => JobRole.MeleeDps,
            PartyPosition.D3 => JobRole.RangedDps,
            PartyPosition.D4 => JobRole.MagicDps,
            _ => JobRole.None
        };

    private static RadarPositionalSector MapDesiredPositional(byte positional) => positional switch
    {
        JobActionPositional.Rear => RadarPositionalSector.Rear,
        JobActionPositional.Flank => RadarPositionalSector.Flank,
        _ => RadarPositionalSector.None
    };
}
