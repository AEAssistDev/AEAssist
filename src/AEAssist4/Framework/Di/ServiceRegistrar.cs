using AEAssist4.Config;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Services;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AEAssist4.Framework.Di;

// DI 组合根：串联源生成的 Dalamud 服务、业务服务与模块注册，并补充少量无法用特性声明的注册。
public static partial class ServiceRegistrar
{
    public static IServiceProvider Build(IDalamudHost host)
    {
        var services = new ServiceCollection();
        services.AddSingleton(host);
        AddCore(services);
        return services.BuildServiceProvider();
    }

    // Simulator 路径：仅注册 Core 服务到已有 collection，不 Build。
    // 调用方可在 Register 之后、Build 之前覆盖任意注册项。
    public static void Register(IServiceCollection services)
    {
        AddCore(services);
    }

    private static void AddCore(IServiceCollection services)
    {
        // 从 IDalamudHost 提取所有 Dalamud 单服务注册进 DI，使业务代码可直接构造注入。
        AddGeneratedDalamudServices(services);

        // [Service] 标记的框架服务与 MemApi 适配器 → 源生成注册。
        AddGeneratedServices(services);

        // IClock（模拟器可替换为虚拟时钟）与 IComputeClock（计算预算，始终走真实时钟）必须指向同一 Clock 实例。
        services.AddSingleton<IClock>(static sp => sp.GetRequiredService<Clock>());
        services.AddSingleton<IComputeClock>(static sp => sp.GetRequiredService<Clock>());

        services.TryAddSingleton<ICombatRoutineService>(sp => sp.GetRequiredService<CombatRoutineService>());

        // IFrameworkUpdate 的多接口注册由 ServiceRegistrationGenerator 自动补齐，避免手工漏注册导致每帧回调静默缺失。

        // Configuration 需从宿主加载已持久化配置（Dalamud 反序列化要求无参构造，故无法用 [Service]）
        services.AddSingleton(sp =>
            sp.GetRequiredService<IDalamudPluginInterface>().GetPluginConfig() as Configuration
            ?? new Configuration());

        // [Module] 标记的各模块 IModuleStartup / IModule → 源生成调用，注册模块自身服务/IModule
        AddGeneratedModules(services);
    }

    static partial void AddGeneratedDalamudServices(IServiceCollection services);

    static partial void AddGeneratedServices(IServiceCollection services);

    static partial void AddGeneratedModules(IServiceCollection services);
}
