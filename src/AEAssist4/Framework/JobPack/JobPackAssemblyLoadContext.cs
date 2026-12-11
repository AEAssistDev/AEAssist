using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.JobPack;

namespace AEAssist4.Framework;

/// <summary>
/// 职业包（<c>*.jobpack.dll</c>）的可回收 ALC：复用宿主共享契约与 Dalamud/Lumina 程序集，
/// 通过流加载职业包及其私有依赖，保证热重载时旧字节可完整卸载回收且不锁盘。
/// </summary>
public sealed class JobPackAssemblyLoadContext : CollectiblePluginLoadContextBase
{
    private static readonly string RoutineContractName = typeof(IRoutinePackage).Assembly.GetName().Name!;
    private static readonly string JobPackContractName = typeof(IJobPack).Assembly.GetName().Name!;

    public JobPackAssemblyLoadContext(string packAssemblyPath, long generation)
        : base($"AEAssist4.JobPack.{Path.GetFileNameWithoutExtension(packAssemblyPath)}.{generation}", packAssemblyPath)
    {
    }

    protected override string ContextKindLabel => "JobPack";

    protected override Assembly? ResolveContractOrSiblingAssembly(string? name)
    {
        if (string.Equals(name, JobPackContractName, StringComparison.Ordinal))
            return typeof(IJobPack).Assembly;

        if (string.Equals(name, RoutineContractName, StringComparison.Ordinal))
            return typeof(IRoutinePackage).Assembly;

        return null;
    }
}
