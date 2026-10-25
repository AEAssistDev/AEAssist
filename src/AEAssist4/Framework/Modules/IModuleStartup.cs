using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.Framework.Modules;

// 复杂模块的 DI 注册入口：当模块有额外服务需注册时，实现本接口并标 [Module]，
// 在 ConfigureServices 中注册模块自身服务。源生成器自动发现并调用。
// 简单模块无需实现本接口——[Module] 直接标在 IModule 实现类上即可。
public interface IModuleStartup
{
    void ConfigureServices(IServiceCollection services);
}
