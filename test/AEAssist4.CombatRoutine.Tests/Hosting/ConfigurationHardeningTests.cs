using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.HostTestKit;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 配置加载与落盘加固：验证损坏配置回退、null 嵌套对象规范化、Save 异常隔离以及 CoreLogger 异步错误落盘。
[Collection("CoreLogger Dalamud sink")]
public sealed class ConfigurationHardeningTests
{
    [Fact]
    public void CorruptPluginConfigFallsBackToNormalizedDefaultsAndLogsWarning()
    {
        var warnings = new List<string>();
        var pluginInterface = DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) => method.Name switch
        {
            "GetPluginConfig" => throw new InvalidOperationException("corrupt config json"),
            "GetPluginConfigDirectory" => Path.GetTempPath(),
            "get_AssemblyLocation" => new FileInfo(typeof(CoreEntry).Assembly.Location),
            "get_UiLanguage" => "en",
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var pluginLog = DispatchProxyStub.Create<IPluginLog>((method, args) =>
        {
            if (method.Name == "Warning" && args is { Length: > 0 } && args[0] is string msg)
                warnings.Add(msg);
            return null;
        });

        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);
        services.AddSingleton(pluginInterface);
        services.AddSingleton(pluginLog);

        using var provider = services.BuildServiceProvider();
        var config = provider.GetRequiredService<Configuration>();

        Assert.NotNull(config);
        Assert.NotNull(config.CombatRoutine);
        Assert.NotNull(config.TargetSelector);
        Assert.NotNull(config.DutyActions);
        Assert.NotNull(config.DebugRpc);
        Assert.NotNull(config.Probe);
        Assert.Contains(warnings, w => w.Contains("corrupt config json", StringComparison.Ordinal));
    }

    [Fact]
    public void NormalizeRepairsNullNestedConfigsAndCollectionsOnLoad()
    {
        var raw = new Configuration
        {
            AuthKey = null!,
            CombatRoutine = null!,
            TargetSelector = null!,
            DutyActions = null!,
            DebugRpc = null!,
            Probe = null!,
        };

        var pluginInterface = DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) => method.Name switch
        {
            "GetPluginConfig" => raw,
            "GetPluginConfigDirectory" => Path.GetTempPath(),
            "get_AssemblyLocation" => new FileInfo(typeof(CoreEntry).Assembly.Location),
            "get_UiLanguage" => "en",
            _ => DispatchProxyStub.Default(method.ReturnType),
        });

        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);
        services.AddSingleton(pluginInterface);

        using var provider = services.BuildServiceProvider();
        var loaded = provider.GetRequiredService<Configuration>();

        Assert.Same(raw, loaded);
        Assert.NotNull(loaded.AuthKey);
        Assert.NotNull(loaded.CombatRoutine);
        Assert.NotNull(loaded.CombatRoutine.SelectedRotationKey);
        Assert.NotNull(loaded.CombatRoutine.LastReloadFolder);
        Assert.NotNull(loaded.CombatRoutine.PotionChoices);
        Assert.NotNull(loaded.CombatRoutine.ExternalAcrSources);
        Assert.NotNull(loaded.TargetSelector);
        Assert.NotNull(loaded.DutyActions);
        Assert.NotNull(loaded.DutyActions.DisabledOccultCrescentActions);
        Assert.NotNull(loaded.DutyActions.OccultCrescentConditions);
        Assert.NotNull(loaded.DebugRpc);
        Assert.NotNull(loaded.Probe);
    }

    [Fact]
    public void SaveSwallowsIoAndPermissionExceptionsWithoutThrowing()
    {
        var config = new Configuration();
        var pluginInterface = DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) =>
        {
            if (method.Name == "SavePluginConfig")
                throw new UnauthorizedAccessException("read-only directory");
            return DispatchProxyStub.Default(method.ReturnType);
        });

        var ex = Record.Exception(() => config.Save(pluginInterface));
        Assert.Null(ex);
    }

    [Fact]
    public void CoreLoggerFlushesAsyncErrorSinkOnShutdown()
    {
        using var logDir = new TemporaryDirectory();
        CoreLogger.Initialize(logDir.Path);
        CoreLogger.Error("async-error-sink-check");
        CoreLogger.Shutdown();

        var errorFiles = Directory.GetFiles(logDir.Path, "Error-*.log");
        Assert.NotEmpty(errorFiles);
        var content = File.ReadAllText(errorFiles[0]);
        Assert.Contains("async-error-sink-check", content, StringComparison.Ordinal);
    }
}
