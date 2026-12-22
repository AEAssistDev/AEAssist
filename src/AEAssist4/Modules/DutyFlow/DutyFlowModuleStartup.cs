using AEAssist4.CombatRoutine;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AEAssist4.DutyFlow;

/// <summary>
/// DI startup registration for the pure-JSON DutyFlow module.
/// Strictly lazy: zero JSON loading and zero background threads on startup.
/// </summary>
[Module]
internal sealed class DutyFlowModuleStartup : IModuleStartup
{
    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        services.TryAddSingleton<DutyFlowCatalog>();
        services.TryAddSingleton<StuckWatchdog>();
        services.TryAddSingleton<IDutyFlowPort, HostDutyFlowPort>();
        services.TryAddSingleton<IDutyPrepPort, HostDutyPrepPort>();
        services.TryAddSingleton<IDutyCyclePort, HostDutyCyclePort>();
        services.TryAddSingleton<DutyFlowEngine>();
        services.TryAddSingleton<PrepAndRecoveryPlanner>();
        services.TryAddSingleton<DutyCycleOrchestrator>();
        // DutyFlowService carries [Service] and implements IFrameworkUpdate; ServiceRegistrationGenerator registers both.

        services.TryAddSingleton<DutyFlowModule>();
        services.AddSingleton<IModule>(static sp => sp.GetRequiredService<DutyFlowModule>());
    }
}
