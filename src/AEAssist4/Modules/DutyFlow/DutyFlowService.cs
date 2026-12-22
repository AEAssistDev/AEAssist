using System.Numerics;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Mechanics;
using AEAssist4.Movement;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace AEAssist4.DutyFlow;

/// <summary>
/// Lazy host service driving the pure-JSON <see cref="DutyFlowEngine"/>, <see cref="DutyCycleOrchestrator"/>,
/// <see cref="RollingPatchSampler"/>, and unified <see cref="MovementArbiter"/>.
/// Zero JSON reads, zero actor scans, and zero movement calls happen while disabled.
/// </summary>
[Service]
public sealed class DutyFlowService : IFrameworkUpdate, IDisposable
{
    private const int MaxPartyBuffer = 8;
    private const int MaxNearbyBuffer = 64;

    private readonly Configuration _configuration;
    private readonly RuntimePathLayout? _pathLayout;
    private readonly DutyFlowCatalog _catalog;
    private readonly DutyFlowEngine _flowEngine;
    private readonly DutyCycleOrchestrator _cycle;
    private readonly MacroNavexController _macroNav;
    private readonly RollingPatchSampler _patchSampler;
    private readonly MovementArbiter _movementArbiter;
    private readonly MechanicsCoordinator _mechanics;
    private readonly IMemApiDuty _duty;
    private readonly IMemApiDutyControl _dutyControl;
    private readonly IMemApiAura _auras;
    private readonly IMemApiClient _client;
    private readonly IMemApiNavigation _navigation;
    private readonly IMemApiWorldInteraction _worldInteraction;
    private readonly IClock _clock;
    private readonly IObjectTable _objectTable;
    private readonly IPartyList? _partyList;

    private readonly DutyFlowActor[] _partyBuffer = new DutyFlowActor[MaxPartyBuffer];
    private readonly DutyFlowActor[] _nearbyBuffer = new DutyFlowActor[MaxNearbyBuffer];
    private readonly WorldInteractableSnapshot[] _interactScratch = new WorldInteractableSnapshot[32];

    private bool _catalogLoaded;
    private bool _wasEnabled;
    private uint _lastTerritoryId;
    private bool _disposed;

    /// <summary>Constructs the lazy duty-flow host service.</summary>
    public DutyFlowService(
        Configuration configuration,
        DutyFlowCatalog catalog,
        DutyFlowEngine flowEngine,
        DutyCycleOrchestrator cycle,
        MacroNavexController macroNav,
        RollingPatchSampler patchSampler,
        MovementArbiter movementArbiter,
        MechanicsCoordinator mechanics,
        IMemApiDuty duty,
        IMemApiDutyControl dutyControl,
        IMemApiAura auras,
        IMemApiClient client,
        IMemApiNavigation navigation,
        IMemApiWorldInteraction worldInteraction,
        IClock clock,
        IObjectTable objectTable,
        RuntimePathLayout? pathLayout = null,
        IPartyList? partyList = null)
    {
        _configuration = configuration;
        _catalog = catalog;
        _flowEngine = flowEngine;
        _cycle = cycle;
        _macroNav = macroNav;
        _patchSampler = patchSampler;
        _movementArbiter = movementArbiter;
        _mechanics = mechanics;
        _duty = duty;
        _dutyControl = dutyControl;
        _auras = auras;
        _client = client;
        _navigation = navigation;
        _worldInteraction = worldInteraction;
        _clock = clock;
        _objectTable = objectTable;
        _pathLayout = pathLayout;
        _partyList = partyList;
    }

    /// <inheritdoc />
    public int Priority => UpdatePriorities.DutyFlowFrameUpdate;

    /// <summary>Latest duty-cycle state.</summary>
    public DutyCycleState CycleState => _cycle.State;

    /// <summary>Current flow node index.</summary>
    public int CurrentNodeIndex => _flowEngine.CurrentNodeIndex;

    /// <summary>Total flow nodes in the active document.</summary>
    public int TotalNodes => _flowEngine.TotalNodes;

    /// <summary>Latest movement arbitration owner.</summary>
    public MovementOwner MovementOwner => _movementArbiter.Owner;

    /// <summary>Starts the duty-flow loop lazily loading *.flow.json from Duties/flows/.</summary>
    public void StartCycle()
    {
        _configuration.DutyFlow.Enabled = true;
        EnsureCatalogLoaded();
        var plan = BuildCyclePlan(_configuration.DutyFlow.GetActiveRunPlan());
        _cycle.Start(plan, _clock.ElapsedMs / 1000f);
        _wasEnabled = true;
    }

    /// <summary>Stops the duty-flow loop and releases all active documents, actor references, and movement control.</summary>
    public void StopCycle()
    {
        _configuration.DutyFlow.Enabled = false;
        _wasEnabled = false;
        ResetAndRelease();
    }

    /// <inheritdoc />
    public void OnFrameworkUpdate()
    {
        if (_disposed)
            return;

        var dutyFlowEnabled = _configuration.DutyFlow.Enabled;
        var mechanicsEnabled = _configuration.Mechanics.Enabled;

        // PvP protection.
        if (_configuration.ShouldDisableInPvp(_duty.IsPvP()))
        {
            if (_wasEnabled || _movementArbiter.Owner != MovementOwner.None)
            {
                _wasEnabled = false;
                ResetAndRelease();
            }

            return;
        }

        // Strict zero-intrusion when both DutyFlow and Mechanics are disabled.
        if (!dutyFlowEnabled && !mechanicsEnabled)
        {
            if (_wasEnabled || _movementArbiter.Owner != MovementOwner.None)
            {
                _wasEnabled = false;
                ResetAndRelease();
            }

            return;
        }

        var player = _objectTable.LocalPlayer;
        if (player is null)
        {
            _movementArbiter.Reset();
            return;
        }

        var nowSec = _clock.ElapsedMs / 1000f;
        var playerPos = player.Position;
        var territoryId = _duty.GetCurrentTerritoryId();
        var macroRequest = MacroMovementRequest.None;
        _movementArbiter.ArrivalDeadbandYalms = _configuration.Mechanics.Coop.ArrivalDeadbandYalms;

        if (dutyFlowEnabled)
        {
            EnsureCatalogLoaded();
            if (!_wasEnabled)
            {
                _wasEnabled = true;
                if (_cycle.State == DutyCycleState.Stopped)
                    _cycle.Start(BuildCyclePlan(_configuration.DutyFlow.GetActiveRunPlan()), nowSec);
            }

            if (territoryId != _lastTerritoryId)
            {
                _lastTerritoryId = territoryId;
                _macroNav.Stop();
                Array.Clear(_partyBuffer);
                Array.Clear(_nearbyBuffer);
            }

            var partyCount = PopulatePartyActors(out _);
            var nearbyCount = PopulateNearbyActors(playerPos);

            var flowCtx = new DutyFlowContext
            {
                NowSec = nowSec,
                TerritoryId = territoryId,
                InDuty = territoryId != 0u && _duty.IsDutyStarted() == true,
                InCombat = _auras.IsInCombat(),
                IsDead = _client.IsDead,
                IsBetweenAreas = _auras.IsBetweenAreas(),
                IsCutscene = _dutyControl.IsInCutscene(),
                IsDutyStarted = _duty.IsDutyStarted() == true,
                IsDutyOver = _duty.IsOver() == true,
                IsRevivePromptOpen = _dutyControl.IsRevivePromptOpen(),
                PlayerRole = ResolveRole(MemApiCombat.ReadClassJobRole(player.ClassJob)),
                PlayerGameObjectId = player.GameObjectId,
                PlayerPosition = playerPos,
                PartyActors = _partyBuffer.AsMemory(0, partyCount),
                NearbyActors = _nearbyBuffer.AsMemory(0, nearbyCount)
            };

            var cycleCtx = new DutyCycleContext
            {
                PlayerLevel = player.Level,
                FlowContext = flowCtx,
                IsDutyPanelOpen = true
            };

            var step = _cycle.Tick(in cycleCtx);
            var moveReq = step.FlowResult.MoveRequest;
            if (moveReq.IsActive)
                macroRequest = new MacroMovementRequest(true, moveReq.TargetPosition, _macroNav.IsDegradedMode);

            _patchSampler.UpdateFrame(
                playerPos,
                nowSec,
                activeNavexPlanId: _navigation.CurrentPlanId);
        }
        else if (_wasEnabled)
        {
            _wasEnabled = false;
            ResetAndRelease();
        }

        var microRequest = mechanicsEnabled ? _mechanics.LatestMicroRequest : MicroMovementRequest.None;
        _movementArbiter.Update(playerPos, in microRequest, in macroRequest, nowSec);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ResetAndRelease();
    }

    private void EnsureCatalogLoaded()
    {
        if (_catalogLoaded)
            return;

        _catalogLoaded = true;
        var flowsDir = ResolveFlowsDirectory();
        if (!string.IsNullOrWhiteSpace(flowsDir) && Directory.Exists(flowsDir))
            _catalog.LoadFromDirectory(flowsDir);
    }

    private string? ResolveFlowsDirectory()
    {
        var custom = _configuration.DutyFlow.CustomFlowsDirectory;
        if (!string.IsNullOrWhiteSpace(custom))
            return custom.Trim();

        var dutiesDir = EncounterHost.ResolveDutiesDirectory(_pathLayout, _configuration.Mechanics.CustomDutiesDirectory);
        return string.IsNullOrWhiteSpace(dutiesDir) ? null : Path.Combine(dutiesDir, "flows");
    }

    private void ResetAndRelease()
    {
        _cycle.Stop();
        _flowEngine.Stop();
        _macroNav.Stop();
        _movementArbiter.Reset();
        Array.Clear(_partyBuffer);
        Array.Clear(_nearbyBuffer);
        _catalog.Clear();
        _catalogLoaded = false;
        _lastTerritoryId = 0u;
    }

    private int PopulatePartyActors(out int total)
    {
        total = 0;
        var inCombat = _auras.IsInCombat();
        var player = _objectTable.LocalPlayer;
        var playerId = player?.GameObjectId ?? 0UL;

        if (player is not null && total < _partyBuffer.Length)
        {
            _partyBuffer[total++] = new DutyFlowActor
            {
                GameObjectId = player.GameObjectId,
                DataId = player.BaseId,
                Kind = DutyFlowActorKind.Player,
                Role = ResolveRole(MemApiCombat.ReadClassJobRole(player.ClassJob)),
                Position = player.Position,
                HpRatio = player.MaxHp > 0 ? (float)player.CurrentHp / player.MaxHp : 1f,
                MpRatio = player.MaxMp > 0 ? (float)player.CurrentMp / player.MaxMp : 1f,
                IsDead = player.IsDead,
                InCombat = inCombat
            };
        }

        if (_partyList is not null)
        {
            for (var i = 0; i < _partyList.Length && total < _partyBuffer.Length; i++)
            {
                var member = _partyList[i];
                if (member is null || member.GameObject is not ICharacter ch)
                    continue;
                if (ch.GameObjectId == 0UL || ch.GameObjectId == playerId)
                    continue;

                _partyBuffer[total++] = new DutyFlowActor
                {
                    GameObjectId = ch.GameObjectId,
                    DataId = ch.BaseId,
                    Kind = DutyFlowActorKind.PartyMember,
                    Role = ResolveRole(MemApiCombat.ReadClassJobRole(ch.ClassJob)),
                    Position = ch.Position,
                    HpRatio = ch.MaxHp > 0 ? (float)ch.CurrentHp / ch.MaxHp : 1f,
                    MpRatio = ch.MaxMp > 0 ? (float)ch.CurrentMp / ch.MaxMp : 1f,
                    IsDead = ch.IsDead,
                    IsNpcBuddy = ch.ObjectKind == ObjectKind.BattleNpc,
                    InCombat = inCombat
                };
            }
        }

        return total;
    }

    private int PopulateNearbyActors(Vector3 playerPos)
    {
        var count = 0;
        var interactCount = _worldInteraction.CopyInteractables(_interactScratch, 60f);
        for (var i = 0; i < interactCount && count < _nearbyBuffer.Length; i++)
        {
            ref readonly var item = ref _interactScratch[i];
            _nearbyBuffer[count++] = new DutyFlowActor
            {
                GameObjectId = item.EntityId,
                DataId = item.DataId,
                Kind = item.Kind switch
                {
                    WorldInteractableKind.Treasure => DutyFlowActorKind.Chest,
                    WorldInteractableKind.EventNpc => DutyFlowActorKind.Npc,
                    WorldInteractableKind.AreaExit => DutyFlowActorKind.Shortcut,
                    _ => DutyFlowActorKind.Interactable
                },
                Position = item.PositionYalms,
                IsInteractable = item.IsInteractable
            };
        }

        return count;
    }

    private static DutyCyclePlan BuildCyclePlan(DutyRunPlan runPlan)
    {
        var cyclePlan = new DutyCyclePlan
        {
            EntryMode = runPlan.EntryMode,
            TargetRunCount = runPlan.TargetRunCount,
            ExitDutyDelaySec = runPlan.ExitDutyDelaySec,
            RosterStrategy = runPlan.RosterStrategy,
            LootRule = runPlan.LootRule,
            QueueOptions = new DutyQueueOptions
            {
                Unsynced = runPlan.UnrestrictedParty,
                MinimumItemLevel = runPlan.MinimalItemLevel,
                NoEcho = runPlan.SilenceEcho,
                LevelSync = runPlan.LevelSync
            },
            PrepOptions = new DutyPrepOptions
            {
                AutoEquipRecommendedGear = runPlan.AutoEquipRecommendedGear,
                RepairMode = runPlan.RepairMode,
                RepairThresholdPercent = runPlan.RepairThresholdPercent,
                RepairNpcSearchRangeYalms = runPlan.NpcRepairSearchRangeYalms,
                AutoExtractMateria = runPlan.AutoExtractMateria,
                FoodItemId = runPlan.FoodItemId,
                FoodHighQuality = runPlan.FoodHighQuality,
                FoodRefreshRemainingSec = runPlan.FoodRefreshRemainingSec
            }
        };

        for (var i = 0; i < runPlan.FixedTrustMemberIds.Count; i++)
            cyclePlan.FixedTrustMemberIds.Add(runPlan.FixedTrustMemberIds[i]);

        for (var i = 0; i < runPlan.LevelBandRules.Count; i++)
        {
            var r = runPlan.LevelBandRules[i];
            cyclePlan.LevelBandRules.Add(new DutyLevelBandRule
            {
                MinLevel = r.MinLevel,
                MaxLevel = r.MaxLevel,
                TerritoryId = r.TerritoryId,
                ContentFinderConditionId = r.ContentFinderConditionId,
                DutyKey = r.DutyKey
            });
        }

        return cyclePlan;
    }

    private static DutyFlowRoleCategory ResolveRole(byte? classJobRole) => classJobRole switch
    {
        1 => DutyFlowRoleCategory.Tank,
        2 => DutyFlowRoleCategory.Melee,
        3 => DutyFlowRoleCategory.Ranged,
        4 => DutyFlowRoleCategory.Healer,
        5 => DutyFlowRoleCategory.Caster,
        _ => DutyFlowRoleCategory.None
    };
}
