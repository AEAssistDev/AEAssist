using AEAssist4.Config;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Services;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AEAssist4.Framework.Di;

// DI 组合根：集中编排容器构建。
// IDalamudHost 服务袋属性由源生成器补全 AddGeneratedDalamudServices partial hook；
// [Service]/[Update] 标记的服务由源生成器补全 AddGeneratedServices partial hook；
// [Module] 标记的 IModuleStartup / IModule 由源生成器补全 AddGeneratedModules partial hook。
// 这里只做"无法用标记表达"的少量注册（如 Configuration 从宿主加载）。
internal static partial class ServiceRegistrar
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

        // [Service]/[Update] 标记的框架服务与 MemApi 适配器 → 源生成注册。
        AddGeneratedServices(services);

        // **`Clock` 的两个身份。** `Clock` 只标无参 `[Service]`（生成器给它 `AddSingleton<Clock>()`），
        // 而 `[Service(typeof(X))]` 只能表达**一个**服务类型，所以两个接口映射写在这里。
        //
        // 为什么不分成两个实现各拿一个：`IClock` 与 `IComputeClock` 的回答必须**同源**
        // （见 `Clock` 的类注释），两块 Stopwatch 会让一次搜索的预算在两边换算。
        //
        // **`IClock` 这一条必须存在且指向同一个实例**：模拟器按 `IClock` 这个服务类型替换成虚拟时钟
        // （`SimulatorEnvironment.Register` 先摘掉同 ServiceType 的全部描述符），于是
        // "环境时基可换、计算预算不可换"由容器结构保证，而不是靠约定。
        services.AddSingleton<IClock>(static sp => sp.GetRequiredService<Clock>());
        services.AddSingleton<IComputeClock>(static sp => sp.GetRequiredService<Clock>());

        services.TryAddSingleton<ICombatRoutineService>(sp => sp.GetRequiredService<CombatRoutineService>());

        // 每帧服务（IFrameworkUpdate）的注册不在这里：由 ServiceRegistrationGenerator 对每个实现了
        // IFrameworkUpdate 的 [Service] 类自动补上。手工补过一轮漏了 5 个——漏掉的类不报错，
        // 只是 OnFrameworkUpdate 一次都不跑（FrameworkDispatcher 的投递队列因此永不排空），
        // 所以这一层交给生成器，别再手工维护。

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
