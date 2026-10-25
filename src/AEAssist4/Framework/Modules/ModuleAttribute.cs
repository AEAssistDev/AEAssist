namespace AEAssist4.Framework.Modules;

// 标记一个类为"模块"，由源生成器（AEAssist4.Analyzers 的 ModuleStartupGenerator）自动发现并注册。
// 支持两种用法：
//
//   1. 简单模块——直接标在 IModule 实现类上（源生成器生成 AddSingleton<IModule, T>()）：
//
//      [Module]
//      public class HomeModule : IModule
//      {
//          // ...
//      }
//
//   2. 复杂模块——标在 IModuleStartup 实现类上（源生成器实例化并调用 ConfigureServices，
//      在其中注册模块自身额外服务 + IModule）：
//
//      [Module]
//      public class CombatModuleStartup : IModuleStartup
//      {
//          public void ConfigureServices(IServiceCollection services)
//          {
//              services.AddSingleton<CombatService>();
//              services.AddSingleton<IModule, CombatModule>();
//          }
//      }
// [Module] 标记特性，供源生成器发现模块。
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ModuleAttribute : Attribute
{
}
