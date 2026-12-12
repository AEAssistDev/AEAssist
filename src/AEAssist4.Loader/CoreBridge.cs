using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace AEAssist4.Loader;

// 纯反射加载器：对 AEAssist4 零编译期依赖。
// 仅按约定（类型名 "AEAssist4.CoreEntry" + Initialize 的 Dalamud 类型签名）反射调用，
// 因此 Loader 不引用 Core 项目，Core 只被收集 ALC 加载一次，配合 Dalamud 程序集共享，跨 ALC 类型身份统一。
public class CoreBridge
{
    private const string CoreEntryTypeName = "AEAssist4.CoreEntry";

    private static readonly Type[] LegacyEntrySignature =
    [
        typeof(IDalamudPluginInterface),
        typeof(ICommandManager),
        typeof(IFramework),
        typeof(IClientState),
        typeof(IPlayerState),
        typeof(IDataManager),
        typeof(ITextureProvider),
        typeof(IPluginLog),
        typeof(IObjectTable),
        typeof(IPartyList),
        typeof(ITargetManager),
        typeof(ICondition),
        typeof(IJobGauges),
        typeof(IChatGui),
        typeof(IToastGui),
        typeof(IBuddyList),
        typeof(IKeyState),
        typeof(IGameInteropProvider),
        typeof(IDutyState),
    ];

    internal static readonly Type[] EntrySignature = [.. LegacyEntrySignature, typeof(IDtrBar)];

    internal static readonly Type[] EntrySignatureWithRuntimeRoot =
    [
        .. EntrySignature,
        typeof(string),
    ];

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly object[] _services;
    private readonly IPluginLog _log;
    private AssemblyLoadContext? _loadContext;
    private IDisposable? _coreEntry;
    private string? _resolvedRuntimeRoot;
    private string? _resolvedCoreDir;

    public CoreBridge(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        IDataManager dataManager,
        ITextureProvider textureProvider,
        IPluginLog log,
        IObjectTable objectTable,
        IPartyList partyList,
        ITargetManager targetManager,
        ICondition condition,
        IJobGauges jobGauges,
        IChatGui chatGui,
        IToastGui toastGui,
        IBuddyList buddyList,
        IKeyState keyState,
        IGameInteropProvider gameInteropProvider,
        IDutyState dutyState,
        IDtrBar dtrBar)
    {
        _pluginInterface = pluginInterface;
        _services = [pluginInterface, commandManager, framework, clientState, playerState, dataManager, textureProvider, log,
            objectTable, partyList, targetManager, condition, jobGauges, chatGui, toastGui, buddyList, keyState, gameInteropProvider,
            dutyState, dtrBar];
        _log = log;
    }

    public void Load()
    {
        var loaded = false;
        try
        {
            if (!TryResolveCorePaths(out var runtimeRoot, out var coreDir, out var corePath))
            {
                _log.Error($"Core assembly not found: {corePath}");
                return;
            }

            _resolvedRuntimeRoot = runtimeRoot;
            _resolvedCoreDir = coreDir;

            _loadContext = new AssemblyLoadContext("AEAssist4Core", true);
            _loadContext.Resolving += OnResolving;

            var assembly = LoadAssemblyFromFile(_loadContext, corePath);

            var entryType = assembly.GetType(CoreEntryTypeName);
            if (entryType == null)
            {
                _log.Error("CoreEntry type not found in Core assembly");
                return;
            }

            // 优先匹配带显式 runtimeRoot 的重载，兼容尚未接入 DTR 的旧 Core。
            var services = _services;
            var init = entryType.GetMethod("Initialize", EntrySignatureWithRuntimeRoot)
                ?? entryType.GetMethod("Initialize", EntrySignature);
            if (init == null)
            {
                services = _services[..LegacyEntrySignature.Length];
                init = entryType.GetMethod("Initialize", [.. LegacyEntrySignature, typeof(string)])
                    ?? entryType.GetMethod("Initialize", LegacyEntrySignature);
            }
            if (init == null)
            {
                _log.Error("Initialize(Dalamud services...) method not found on CoreEntry");
                return;
            }

            _coreEntry = init.Invoke(null, init.GetParameters().Length == services.Length
                ? services : [.. services, runtimeRoot]) as IDisposable;

            if (_coreEntry == null)
            {
                _log.Error("CoreEntry.Initialize did not return an IDisposable");
                return;
            }

            loaded = true;
            _log.Information($"AEAssist4 loaded successfully from {corePath}");
        }
        catch (Exception ex)
        {
            _log.Error($"Failed to load AEAssist4: {ex}");
        }
        finally
        {
            // 任何失败路径都必须解绑 Resolving 并卸载 ALC，避免半成品上下文常驻泄漏。
            if (!loaded)
                ReleaseLoadContext();
        }
    }

    public void Unload()
    {
        try
        {
            _coreEntry?.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error($"Error unloading Core: {ex}");
        }
        _coreEntry = null;

        ReleaseLoadContext();

        _log.Information("AEAssist4 unloaded");
    }

    private void ReleaseLoadContext()
    {
        _resolvedRuntimeRoot = null;
        _resolvedCoreDir = null;

        if (_loadContext == null)
            return;

        _loadContext.Resolving -= OnResolving;
        _loadContext.Unload();
        _loadContext = null;
    }

    private bool TryResolveCorePaths(out string runtimeRoot, out string coreDir, out string corePath)
    {
        var loaderDir = _pluginInterface.AssemblyLocation.Directory?.FullName ?? ".";

        // 1. 开发布局 / 同目录新布局：{loaderDir}/Core/AEAssist4.dll
        var adjacentCoreDir = Path.Combine(loaderDir, "Core");
        var adjacentCorePath = Path.Combine(adjacentCoreDir, "AEAssist4.dll");
        if (File.Exists(adjacentCorePath))
        {
            runtimeRoot = loaderDir;
            coreDir = adjacentCoreDir;
            corePath = adjacentCorePath;
            return true;
        }

        // 2. 旧布局兜底：{loaderDir}/AEAssist4/AEAssist4.dll
        var legacyCoreDir = Path.Combine(loaderDir, "AEAssist4");
        var legacyCorePath = Path.Combine(legacyCoreDir, "AEAssist4.dll");
        if (File.Exists(legacyCorePath))
        {
            runtimeRoot = loaderDir;
            coreDir = legacyCoreDir;
            corePath = legacyCorePath;
            return true;
        }

        // 3. 云端同步运行时根目录：{pluginConfigDir}/Runtime/Core/AEAssist4.dll
        var configDir = _pluginInterface.GetPluginConfigDirectory();
        if (!string.IsNullOrWhiteSpace(configDir))
        {
            var managedRoot = Path.Combine(configDir, "Runtime");
            var managedCoreDir = Path.Combine(managedRoot, "Core");
            var managedCorePath = Path.Combine(managedCoreDir, "AEAssist4.dll");
            if (File.Exists(managedCorePath))
            {
                runtimeRoot = managedRoot;
                coreDir = managedCoreDir;
                corePath = managedCorePath;
                return true;
            }
        }

        runtimeRoot = loaderDir;
        coreDir = adjacentCoreDir;
        corePath = adjacentCorePath;
        return false;
    }

    private Assembly? OnResolving(AssemblyLoadContext context, AssemblyName name)
    {
        // 只有宿主运行时自己的程序集才跨 ALC 复用（Dalamud/Lumina/ImGui/Serilog 等）；
        // Core 自有依赖（Contracts / ImGuiEx / ME.DI）必须从 Core 所在目录重新读入，
        // 否则会绑到旧 ALC 里的 Contracts，新 ACR 在类型加载时失败（只记 PrepareFailed）。
        if (IsSharedAssemblyName(name.Name))
        {
            // 不能只扫 AssemblyLoadContext.Default.Assemblies：插件宿主可能把共享程序集
            // 加载在别的自定义 ALC 中，只扫 Default 会漏掉。
            var shared = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == name.Name);
            return shared;
        }

        if (string.IsNullOrEmpty(name.Name))
            return null;

        // 优先从已解析的 Core 目录与运行时根目录读取，并支持附属文化程序集子目录。
        if (!string.IsNullOrEmpty(_resolvedCoreDir))
        {
            if (!string.IsNullOrEmpty(name.CultureName))
            {
                var satellitePath = Path.Combine(_resolvedCoreDir, name.CultureName, name.Name + ".dll");
                if (File.Exists(satellitePath))
                    return LoadAssemblyFromFile(context, satellitePath);
            }

            var coreDllPath = Path.Combine(_resolvedCoreDir, name.Name + ".dll");
            if (File.Exists(coreDllPath))
                return LoadAssemblyFromFile(context, coreDllPath);
        }

        if (!string.IsNullOrEmpty(_resolvedRuntimeRoot))
        {
            var rootDllPath = Path.Combine(_resolvedRuntimeRoot, name.Name + ".dll");
            if (File.Exists(rootDllPath))
                return LoadAssemblyFromFile(context, rootDllPath);
        }

        // 兜底：Loader 同级目录、Core/ 与 AEAssist4/ 子目录。
        var loaderDir = _pluginInterface.AssemblyLocation.Directory?.FullName;
        if (loaderDir != null)
        {
            var dllPath = Path.Combine(loaderDir, name.Name + ".dll");
            if (File.Exists(dllPath))
                return LoadAssemblyFromFile(context, dllPath);

            dllPath = Path.Combine(loaderDir, "Core", name.Name + ".dll");
            if (File.Exists(dllPath))
                return LoadAssemblyFromFile(context, dllPath);

            dllPath = Path.Combine(loaderDir, "AEAssist4", name.Name + ".dll");
            if (File.Exists(dllPath))
                return LoadAssemblyFromFile(context, dllPath);
        }

        return null;
    }

    // 由宿主运行时提供、可跨 ALC 共享的程序集前缀；其余程序集都属于 Core 自身。
    // 须与 Core 侧 CollectiblePluginLoadContextBase.HostRuntimeSharedPrefixes 保持逐项一致（由单测锁定）。
    internal static readonly string[] SharedAssemblyPrefixes =
    [
        "Dalamud",
        "Lumina",
        "FFXIVClientStructs",
        "InteropGenerator.Runtime",
        "Serilog",
        "TerraFX.Interop.Windows",
    ];

    private static bool IsSharedAssemblyName(string? name) =>
        name != null && SharedAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

    private static Assembly LoadAssemblyFromFile(AssemblyLoadContext context, string path)
    {
        var assemblyBytes = File.ReadAllBytes(path);
        var pdbPath = Path.ChangeExtension(path, ".pdb");

        if (!File.Exists(pdbPath))
            return context.LoadFromStream(new MemoryStream(assemblyBytes));

        var symbolBytes = File.ReadAllBytes(pdbPath);
        return context.LoadFromStream(new MemoryStream(assemblyBytes), new MemoryStream(symbolBytes));
    }
}
