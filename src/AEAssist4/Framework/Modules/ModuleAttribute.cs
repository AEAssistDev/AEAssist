namespace AEAssist4.Framework.Modules;

// 标记模块类，由源生成器（ModuleStartupGenerator）自动发现并注册：
// 1. 标在 IModule 实现类上时，直接注册 AddSingleton<IModule, T>()；
// 2. 标在 IModuleStartup 实现类上时，调用 ConfigureServices 注册模块服务与 IModule。
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ModuleAttribute : Attribute
{
}
