using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.Framework.Lifecycle;

namespace AEAssist4.CombatRoutine;

// ACR 包的可回收 ALC：共享 Contracts 与宿主程序集，包内依赖优先。
// 入口与私有托管依赖都通过流加载，允许包运行时重新构建。
public sealed class PackageAssemblyLoadContext : CollectiblePluginLoadContextBase
{
    private static readonly string ContractName = typeof(IRoutinePackage).Assembly.GetName().Name!;
    // ACR 公共库随各入口包发布，热重载时必须从当前包目录解析。
    private const string PackageCommonAssemblyName = "AEAssist4.ACR.Common";

    public PackageAssemblyLoadContext(string entryAssemblyPath, PackageSessionKey sessionKey)
        : base($"AEAssist4.ACR.{Path.GetFileNameWithoutExtension(entryAssemblyPath)}.{sessionKey.Generation}", entryAssemblyPath)
    {
    }

    protected override string ContextKindLabel => "ACR";

    protected override bool IsExcludedFromSharing(string name) =>
        string.Equals(name, PackageCommonAssemblyName, StringComparison.Ordinal);

    protected override Assembly? ResolveContractOrSiblingAssembly(string? name)
    {
        if (string.Equals(name, ContractName, StringComparison.Ordinal))
            return typeof(IRoutinePackage).Assembly;

        // 优先按当前包目录复用 JobPackCatalog 装载的可回收职业包程序集，
        // 保证同目录入口包与宿主共享同一份职业包身份，且卸载时不会因全局静态缓存阻断 GC 回收。
        if (name != null && JobPackCatalog.TryResolvePackAssembly(PackageDirectory, name, out var jobPackAssembly))
            return jobPackAssembly;

        return null;
    }

    public Assembly? ResolveManagedAssembly(AssemblyName assemblyName) => Load(assemblyName);

    internal static new bool IsSharedAssemblyName(string? name) =>
        name != null && name != PackageCommonAssemblyName
        && CollectiblePluginLoadContextBase.IsSharedAssemblyName(name);
}
