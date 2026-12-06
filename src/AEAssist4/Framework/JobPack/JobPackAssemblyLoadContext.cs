using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using AEAssist4.JobPack;

namespace AEAssist4.Framework;

/// <summary>
/// 职业包（<c>*.jobpack.dll</c>）的可回收 ALC：复用宿主共享契约与 Dalamud/Lumina 程序集，
/// 通过流加载职业包及其私有依赖，保证热重载时旧字节可完整卸载回收且不锁盘。
/// </summary>
public sealed class JobPackAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly string RoutineContractName = typeof(IRoutinePackage).Assembly.GetName().Name!;
    private static readonly string JobPackContractName = typeof(IJobPack).Assembly.GetName().Name!;

    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _packDirectory;

    public JobPackAssemblyLoadContext(string packAssemblyPath, long generation)
        : base($"AEAssist4.JobPack.{Path.GetFileNameWithoutExtension(packAssemblyPath)}.{generation}", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(packAssemblyPath);
        _packDirectory = Path.GetDirectoryName(packAssemblyPath)
            ?? throw new ArgumentException("The job pack assembly path must include a directory.", nameof(packAssemblyPath));
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.Equals(name, JobPackContractName, StringComparison.Ordinal))
            return typeof(IJobPack).Assembly;

        if (string.Equals(name, RoutineContractName, StringComparison.Ordinal))
            return typeof(IRoutinePackage).Assembly;

        if (PackageAssemblyLoadContext.IsSharedAssemblyName(name)
            && GetLoadContext(typeof(JobPackAssemblyLoadContext).Assembly) is { } coreContext
            && !ReferenceEquals(coreContext, this))
        {
            try
            {
                return coreContext.LoadFromAssemblyName(assemblyName);
            }
            catch (FileNotFoundException)
            {
                // Core 上下文中不存在该程序集，继续回落到宿主共享缓存或包目录探测。
            }
            catch (FileLoadException)
            {
                // 同上：解析失败交由后续步骤决定。
            }
        }

        if (name != null && PackageAssemblyLoadContext.TryGetHostSharedAssembly(name, out var hostAssembly))
            return hostAssembly;

        if (PackageAssemblyLoadContext.IsSharedAssemblyName(name))
        {
            var shared = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => !assembly.IsDynamic
                    && GetLoadContext(assembly) is not (PackageAssemblyLoadContext or JobPackAssemblyLoadContext)
                    && string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal));
            if (shared != null)
                return shared;
        }

        if (PackageAssemblyLoadContext.IsRuntimeAssemblyName(name))
            return null;

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (path == null && name != null)
        {
            var sibling = Path.Combine(_packDirectory, name + ".dll");
            if (File.Exists(sibling))
                path = sibling;
        }

        return path is null ? null : LoadManagedFile(path);
    }

    // 流式加载职业包与私有托管依赖，立即释放文件句柄以允许运行期重新编译。
    internal Assembly LoadManagedFile(string path)
    {
        var symbolPath = Path.ChangeExtension(path, ".pdb");
        if (File.Exists(symbolPath))
        {
            try
            {
                using var assemblyStream = File.OpenRead(path);
                using var symbolStream = File.OpenRead(symbolPath);
                return LoadFromStream(assemblyStream, symbolStream);
            }
            catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException)
            {
                CoreLogger.Warning($"JobPack symbols {Path.GetFileName(symbolPath)} beside {Path.GetFileName(path)} could not be used; {Name} is loaded without line numbers. {exception.Message}");
            }
        }

        using var stream = File.OpenRead(path);
        return LoadFromStream(stream);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (path == null)
        {
            var fileName = Path.HasExtension(unmanagedDllName) ? unmanagedDllName : unmanagedDllName + ".dll";
            var sibling = Path.Combine(_packDirectory, fileName);
            if (File.Exists(sibling))
                path = sibling;
        }

        return path == null ? 0 : LoadUnmanagedDllFromPath(path);
    }
}
