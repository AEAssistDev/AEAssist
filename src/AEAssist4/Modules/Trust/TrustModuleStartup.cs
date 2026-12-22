using AEAssist4.CombatRoutine;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using Dalamud.Plugin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AEAssist4.Trust;

/// <summary>
/// 亲信战友与副本导航模块的 DI 启动装配入口：
/// 统一注册模块内部单例服务，并将 <see cref="TrustCombatCoordinator"/> 转发为
/// <see cref="ITrustCombatFrameConsumer"/> 与 <see cref="ITrustRadarStateSource"/> 同一单例实例，
/// 同时注册 <see cref="TrustModule"/> 作为宿主 <see cref="IModule"/> 页面（避免与 <c>[Service]</c> 重复注册）。
/// </summary>
[Module]
internal sealed class TrustModuleStartup : IModuleStartup
{
    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        // 纯几何、配置迁移与目录服务（无 ICombatRoutineService 依赖）。
        services.TryAddSingleton<RollingWalkablePatch>();
        services.TryAddSingleton<DungeonManifestMigrator>();
        services.TryAddSingleton<LegacyTrustConfigMigrator>();
        services.TryAddSingleton(static sp =>
        {
            var config = sp.GetRequiredService<Configuration>();
            var migrator = sp.GetRequiredService<DungeonManifestMigrator>();
            var customDir = config.Trust.CustomManifestDirectory;
            if (string.IsNullOrWhiteSpace(customDir))
            {
                var pluginInterface = sp.GetService<IDalamudPluginInterface>();
                var configDir = pluginInterface?.GetPluginConfigDirectory();
                if (!string.IsNullOrWhiteSpace(configDir))
                    customDir = Path.Combine(configDir, "Trust", "Manifests");
            }

            return new BuiltInDungeonCatalog(customDir, migrator);
        });

        // 战内感知、协同三态、8 人确定性站位与混合求解器单例（均无 ICombatRoutineService 依赖，保证无 DI 环）。
        services.TryAddSingleton<AutoHazardSensor>();
        services.TryAddSingleton(static _ => new AllyKinematicsTracker());
        services.TryAddSingleton<CooperativeHazardResolver>();
        services.TryAddSingleton<PartyPositionResolver>();
        services.TryAddSingleton<HybridAvoidanceSolver>();
        services.TryAddSingleton<RadarSnapshotDoubleBuffer>();

        // v2 绝本编排、攻略流派、8 人 CSP、63s 冲刺预留与副本脚本桥接单例（均无 ICombatRoutineService 环）。
        services.TryAddSingleton<TimelineSprintReservationAdvisor>();
        services.TryAddSingleton(static sp =>
        {
            var config = sp.GetRequiredService<Configuration>();
            var activeId = config.Trust.ActiveStrategyProfileId;
            var preset = TrustSettings.TryParseBuiltInPreset(activeId, out var parsed)
                ? parsed
                : StrategyPresetKind.Game8;
            var strategyCatalog = new StrategyProfileCatalog(preset);
            strategyCatalog.TrySelectById(activeId);
            return strategyCatalog;
        });
        services.TryAddSingleton<ChoreographyGraphBuilder>();
        services.TryAddSingleton<CombinatorialSlotSolver>();
        services.TryAddSingleton(static sp => new TrustTimelineScriptBridge(sp.GetService<IComputeClock>()));

        // v4 源码优先 + 进本单副本按需编译加载器与机制模块宿主运行期（自动注入 RunBlackboardService 与 PartyPositionResolver）。
        services.TryAddSingleton(static sp =>
        {
            var layout = sp.GetService<RuntimePathLayout>();
            var pluginInterface = sp.GetService<IDalamudPluginInterface>();
            var packsDir = ResolveSiblingRuntimeDirectory(layout, "TrustPacks");
            var scriptsDir = ResolveSiblingRuntimeDirectory(layout, "TrustScripts");
            var configDir = pluginInterface?.GetPluginConfigDirectory();
            var userScriptsDir = !string.IsNullOrWhiteSpace(configDir)
                ? Path.Combine(configDir, "Trust", "Scripts")
                : null;
            var overridesDir = !string.IsNullOrWhiteSpace(configDir)
                ? Path.Combine(configDir, "Trust", "Overrides")
                : null;
            var cacheDir = !string.IsNullOrWhiteSpace(scriptsDir)
                ? Path.Combine(scriptsDir, ".cache")
                : (!string.IsNullOrWhiteSpace(userScriptsDir) ? Path.Combine(userScriptsDir, ".cache") : null);
            return new TrustPackLoader(
                packsDir,
                userScriptsDir,
                cacheDir,
                layout?.CoreDirectory,
                scriptsDirectory: scriptsDir,
                overridesDirectory: overridesDir,
                computeClock: sp.GetService<IComputeClock>());
        });
        services.TryAddSingleton(static sp => new TrustEncounterHost(
            sp.GetRequiredService<TrustPackLoader>(),
            sp.GetService<IComputeClock>(),
            logWarning: null,
            runBlackboardService: sp.GetService<RunBlackboardService>(),
            partyPositionResolver: sp.GetService<PartyPositionResolver>(),
            configuration: sp.GetService<Configuration>()));

        // v2 双轨异步战术求解内核、单后台线程执行器（随容器逆序释放非阻塞 Dispose）与主线程同步实时护栏。
        services.TryAddSingleton(static sp => new TacticalPipelineKernel(sp.GetService<IComputeClock>()));
        services.TryAddSingleton<ITacticalSolveKernel>(static sp => sp.GetRequiredService<TacticalPipelineKernel>());
        services.TryAddSingleton(static sp => new AsyncTacticalComputeHost(
            sp.GetRequiredService<ITacticalSolveKernel>(),
            sp.GetRequiredService<IComputeClock>()));
        services.TryAddSingleton<ITacticalComputeExecutor>(static sp => sp.GetRequiredService<AsyncTacticalComputeHost>());
        services.TryAddSingleton<SyncRealtimeGuard>();

        // 战内双轨帧协调器：严格单实例转发给 ITrustCombatFrameConsumer 与 ITrustRadarStateSource。
        services.TryAddSingleton<TrustCombatCoordinator>();
        services.TryAddSingleton<ITrustCombatFrameConsumer>(static sp => sp.GetRequiredService<TrustCombatCoordinator>());
        services.TryAddSingleton<ITrustRadarStateSource>(static sp => sp.GetRequiredService<TrustCombatCoordinator>());

        // 脱战/宏观导航、防卡死、战备恢复、单局步骤机与外层刷本循环。
        services.TryAddSingleton<MacroNavexController>();
        services.TryAddSingleton(static sp => new RollingPatchSampler(
            sp.GetRequiredService<IMemApiNavigation>(),
            sp.GetRequiredService<RollingWalkablePatch>()));
        services.TryAddSingleton<MovementArbiter>();
        services.TryAddSingleton(static _ => new StuckWatchdog());
        services.TryAddSingleton(static sp => new PrepAndRecoveryService(
            sp.GetRequiredService<IMemApiDutyControl>(),
            sp.GetRequiredService<IMemApiWorldInteraction>(),
            sp.GetRequiredService<IMemApiAction>(),
            sp.GetRequiredService<IClock>()));
        services.TryAddSingleton(static sp => new DungeonFlowEngine(
            sp.GetRequiredService<MacroNavexController>(),
            sp.GetRequiredService<IMemApiWorldInteraction>(),
            sp.GetRequiredService<IMemApiDutyControl>(),
            sp.GetRequiredService<IMemApiMovement>(),
            sp.GetRequiredService<PrepAndRecoveryService>(),
            sp.GetRequiredService<StuckWatchdog>(),
            sp.GetRequiredService<IClock>(),
            sp.GetService<ICombatRoutineService>(),
            sp.GetService<ICombatFrameTargetSelector>(),
            confirmSelectYesNo: null,
            sp.GetService<IComputeClock>()));
        services.TryAddSingleton<DutyCycleOrchestrator>();

        // 主窗口「亲信战友」浮岛管理页。
        services.TryAddSingleton<TrustModule>();
        services.AddSingleton<IModule>(static sp => sp.GetRequiredService<TrustModule>());
    }

    private static string? ResolveSiblingRuntimeDirectory(RuntimePathLayout? layout, string folderName)
    {
        if (layout is null || string.IsNullOrWhiteSpace(layout.RuntimeRoot))
            return null;

        var direct = Path.Combine(layout.RuntimeRoot, folderName);
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(layout.RuntimeRoot);
        if (parent is not null
            && (string.Equals(parent.Name, "Debug", StringComparison.OrdinalIgnoreCase)
                || string.Equals(parent.Name, "Release", StringComparison.OrdinalIgnoreCase)))
        {
            return Path.Combine(parent.FullName, folderName);
        }

        return direct;
    }
}
