using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.Framework.Log;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AEAssist4.CombatRoutine;

// ACR 包的可回收 ALC：共享 Contracts 与宿主程序集，包内依赖优先。
// 入口与私有托管依赖都通过流加载，允许包运行时重新构建。
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Assembly resolution can overlap the unload drain; the gate keeps the loaded set consistent.")]
public sealed class PackageAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly string ContractName = typeof(IRoutinePackage).Assembly.GetName().Name!;
    // ACR 公共库随各入口包发布，热重载时必须从当前包目录解析。
    private const string PackageCommonAssemblyName = "AEAssist4.ACR.Common";
    // 宿主共享程序集缓存：种子为 Core 自身引用的 Dalamud/Lumina/ImGui/FFXIVClientStructs，
    // 避免 ACR 先于 Core 触发这些程序集加载时产生跨 ALC 类型身份不一致。
    //
    // 并发容器：`JobPackCatalog` 在任意线程装载 `*.jobpack.dll` 后往这里登记（见 `AddHostAssembly`），
    // 而各入口 ALC 的 `Load` 同时在这里查——普通 Dictionary 会读到半改状态。
    private static readonly ConcurrentDictionary<string, Assembly> HostSharedAssemblies = new(StringComparer.Ordinal);
    // ACR 可直接引用的宿主共享程序集前缀。命中时复用宿主已加载的同一份程序集，
    // 保证 typeof(IClientState) 等类型跨 ALC 身份一致；未命中才回落到包目录/默认探测。
    // `AEAssist4` 前缀覆盖其余公共依赖（含 `AEAssist4.ImGuiEx`、`AEAssist4.JobPack.Contracts`）；
    // 找不到已加载的程序集时继续探测包目录。
    private static readonly string[] SharedAssemblyPrefixes =
    [
        "Dalamud",
        "Lumina",
        "FFXIVClientStructs",
        "InteropGenerator.Runtime",
        "Terrafx.Placeholder",
        "TerraFX.Interop.Windows",
        "AEAssist4",
    ];
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _packageDirectory;

    static PackageAssemblyLoadContext()
    {
        // 测试/宿主编译环境下部分共享程序集可能尚未部署，逐个尝试并忽略无法加载的项。
        TryAddHostAssembly(() => typeof(IDalamudPluginInterface).Assembly);
        TryAddHostAssembly(() => typeof(Dalamud.Bindings.ImGui.ImGui).Assembly);
        TryAddHostAssembly(() => typeof(Lumina.Excel.Sheets.Action).Assembly);
        TryAddHostAssembly(() => typeof(FFXIVClientStructs.FFXIV.Client.Game.GameMain).Assembly);
    }

    public PackageAssemblyLoadContext(string entryAssemblyPath, PackageSessionKey sessionKey)
        : base($"AEAssist4.ACR.{Path.GetFileNameWithoutExtension(entryAssemblyPath)}.{sessionKey.Generation}", true)
    {
        _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
        _packageDirectory = Path.GetDirectoryName(entryAssemblyPath) ?? throw new ArgumentException("The entry assembly path must include a directory.", nameof(entryAssemblyPath));
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.Equals(name, ContractName, StringComparison.Ordinal))
            return typeof(IRoutinePackage).Assembly;

        // 优先按当前包目录复用 JobPackCatalog 装载的可回收职业包程序集，
        // 保证同目录入口包与宿主共享同一份职业包身份，且卸载时不会因全局静态缓存阻断 GC 回收。
        if (name != null && JobPackCatalog.TryResolvePackAssembly(_packageDirectory, name, out var jobPackAssembly))
            return jobPackAssembly;

        // 首个 ACR 可能先于 Core 使用宿主侧公共依赖（职业包 ABI 等），由当前 Core 的上下文按需
        // 解析同一份——冷启动时 Core 整个住在可回收 ALC 里，`AppDomain` 扫描会先扫到别处的副本。
        if (IsSharedAssemblyName(name) && GetLoadContext(typeof(PackageAssemblyLoadContext).Assembly) is { } coreContext
            && !ReferenceEquals(coreContext, this))
        {
            try
            {
                return coreContext.LoadFromAssemblyName(assemblyName);
            }
            catch (FileNotFoundException)
            {
                // Core 那边也没有（如包自带的规划内核），回落到包目录探测。
            }
            catch (FileLoadException)
            {
                // 同上：解析失败不在这里定案。
            }
        }

        if (name != null && HostSharedAssemblies.TryGetValue(name, out var hostAssembly))
            return hostAssembly;

        if (IsSharedAssemblyName(name))
        {
            var shared = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => !assembly.IsDynamic
                    && GetLoadContext(assembly) is not (PackageAssemblyLoadContext or JobPackAssemblyLoadContext)
                    && string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal));
            if (shared != null)
                return shared;
        }

        if (IsRuntimeAssemblyName(name))
            return null;

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (path == null && name != null)
        {
            var sibling = Path.Combine(_packageDirectory, name + ".dll");
            if (File.Exists(sibling))
                path = sibling;
        }
        return path is null ? null : LoadManagedFile(path);
    }

    // 立即关闭输入文件，避免 Windows 在包运行时锁住 DLL。符号缺失或读失败时仍可加载程序集。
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
                CoreLogger.Warning($"ACR symbols {Path.GetFileName(symbolPath)} beside {Path.GetFileName(path)} could not be used; {Name} is loaded without line numbers. {exception.Message}");
            }
        }

        using var stream = File.OpenRead(path);
        return LoadFromStream(stream);
    }

    public Assembly? ResolveManagedAssembly(AssemblyName assemblyName) => Load(assemblyName);

    internal static bool IsRuntimeAssemblyName(string? name) =>
        name is "netstandard" or "mscorlib"
        || name?.StartsWith("System.", StringComparison.Ordinal) == true
        || name?.StartsWith("Microsoft.", StringComparison.Ordinal) == true;

    internal static bool IsSharedAssemblyName(string? name) =>
        name != null && name != PackageCommonAssemblyName
        && SharedAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

    internal static bool TryGetHostSharedAssembly(string name, [NotNullWhen(true)] out Assembly? assembly) =>
        HostSharedAssemblies.TryGetValue(name, out assembly);

    // 登记宿主固定共享程序集（Dalamud/ImGui/Lumina/FFXIVClientStructs），供可回收 ALC 复用。
    internal static void AddHostAssembly(Assembly assembly)
    {
        HostSharedAssemblies[assembly.GetName().Name!] = assembly;
    }

    private static void TryAddHostAssembly(Func<Assembly> assemblyFactory)
    {
        try
        {
            AddHostAssembly(assemblyFactory());
        }
        catch
        {
            // 忽略共享程序集不可用的环境（如未部署 Lumina/FFXIVClientStructs 的单元测试）。
        }
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (path == null)
        {
            var fileName = Path.HasExtension(unmanagedDllName) ? unmanagedDllName : unmanagedDllName + ".dll";
            var sibling = Path.Combine(_packageDirectory, fileName);
            if (File.Exists(sibling))
                path = sibling;
        }
        return path == null ? 0 : LoadUnmanagedDllFromPath(path);
    }
}
