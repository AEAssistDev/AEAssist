using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

// ACR 包的可回收 AssemblyLoadContext：共享 Contracts，包内依赖优先。
namespace AEAssist4.CombatRoutine;

// ACR 包的可回收 ALC：共享宿主程序集并优先加载包内依赖。
public sealed class PackageAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly string ContractName = typeof(IRoutinePackage).Assembly.GetName().Name!;
    // 宿主共享程序集缓存：种子为 Core 自身引用的 Dalamud/Lumina/ImGui/FFXIVClientStructs，
    // 避免 ACR 先于 Core 触发这些程序集加载时产生跨 ALC 类型身份不一致。
    //
    // 并发容器：`JobPackCatalog` 在任意线程装载 `*.jobpack.dll` 后往这里登记（见 `AddHostAssembly`），
    // 而各入口 ALC 的 `Load` 同时在这里查——普通 Dictionary 会读到半改状态。
    private static readonly ConcurrentDictionary<string, Assembly> HostSharedAssemblies = new(StringComparer.Ordinal);
    // ACR 可直接引用的宿主共享程序集前缀。命中时复用宿主已加载的同一份程序集，
    // 保证 typeof(IClientState) 等类型跨 ALC 身份一致；未命中才回落到包目录/默认探测。
    // `AEAssist4` 前缀覆盖宿主发布给包的公共 dll（职业事实 JobFacts 等）：
    // 宿主默认 ALC 里已经加载过就复用，没加载过（如纯生产环境的规划内核）就从包目录取。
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
        // 规划内核与职业事实随包发布，宿主不再登记它们：
        // 上面的 `AEAssist4` 前缀分支会在宿主已加载时复用同一份，
        // 否则由 `_resolver` / 包目录同级 dll 解析（见 `Load` 的末尾回退）。
        // 通用时间轴（`CombatTimeline` / `TimelineScheduleReader`）住在 Contracts 里，
        // 已经由上面的 `ContractName` 分支按 simple name 共享，这里不再单独登记。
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

        if (name != null && HostSharedAssemblies.TryGetValue(name, out var hostAssembly))
            return hostAssembly;

        if (IsSharedAssemblyName(name))
        {
            var shared = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => !assembly.IsDynamic && string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal));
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
        if (path != null)
            return LoadFromAssemblyPath(path);
        return null;
    }

    public Assembly? ResolveManagedAssembly(AssemblyName assemblyName) => Load(assemblyName);

    internal static bool IsRuntimeAssemblyName(string? name) =>
        name is "netstandard" or "mscorlib"
        || name?.StartsWith("System.", StringComparison.Ordinal) == true
        || name?.StartsWith("Microsoft.", StringComparison.Ordinal) == true;

    private static bool IsSharedAssemblyName(string? name) =>
        name != null && SharedAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

    // 登记宿主已装载的程序集，供各入口 ALC 的 `Load` 优先复用。
    //
    // 也用于职业包：`JobPackCatalog` 用 `LoadFromStream` 装 `*.jobpack.dll`（不锁文件），入口包
    // 编译期引用了同一个包，靠这条登记让入口 ALC 复用宿主这一份，而不是在包目录里按路径再装第二份
    // （那会锁住 dll，且同进程出现两份事实表/量谱模型静态）。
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
            // 忽略共享程序集暂不可用的环境（如未部署 Lumina/FFXIVClientStructs 的单元测试）。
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
