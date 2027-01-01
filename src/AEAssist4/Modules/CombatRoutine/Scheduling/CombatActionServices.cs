using AEAssist4.Config;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Automation;

namespace AEAssist4.CombatRoutine;

// Native operations shared by submission, status checks and cast tracking.
[Service]
public sealed class CombatActionServices(
    IMemApiAction actions,
    IMemApiAura auras,
    IMemApiClient client,
    IMemApiData? data = null,
    IMemApiManualActions? manualActions = null,
    IMemApiTarget? targets = null,
    IMemApiStatus? statusApi = null,
    IMemApiCombat? combat = null,
    IMemApiMovement? movement = null,
    IMemApiDuty? duty = null)
{
    internal IMemApiAction Actions { get; } = actions;
    internal IMemApiAura Auras { get; } = auras;
    internal IMemApiClient Client { get; } = client;
    internal IMemApiData? Data { get; } = data;
    internal IMemApiManualActions? ManualActions { get; } = manualActions;
    internal IMemApiTarget? Targets { get; } = targets;
    internal Func<uint, bool>? CancelOwnStatus { get; } = statusApi is null ? null : statusApi.CancelOwnStatus;
    internal IMemApiCombat? Combat { get; } = combat;
    internal IMemApiMovement? Movement { get; } = movement;
    internal IMemApiDuty? Duty { get; } = duty;

    internal DutyActionAutomation CreateDutyActions(Configuration configuration)
        => new(configuration, Actions, Data, Duty);
}
