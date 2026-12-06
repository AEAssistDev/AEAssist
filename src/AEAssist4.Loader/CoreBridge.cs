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

    private static readonly Type[] EntrySignature =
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

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly object[] _services;
    private readonly IPluginLog _log;
    private AssemblyLoadContext? _loadContext;
    private IDisposable? _coreEntry;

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
        IDutyState dutyState)
    {
        _pluginInterface = pluginInterface;
        _services = [pluginInterface, commandManager, framework, clientState, playerState, dataManager, textureProvider, log,
            objectTable, partyList, targetManager, condition, jobGauges, chatGui, toastGui, buddyList, keyState, gameInteropProvider,
            dutyState];
        _log = log;
    }

    public void Load()
    {
        var loaded = false;
        try
        {
            var coreDir = _pluginInterface.AssemblyLocation.Directory?.FullName;
            var corePath = Path.Combine(coreDir ?? ".", "AEAssist4", "AEAssist4.dll");

            if (!File.Exists(corePath))
            {
                _log.Error($"Core assembly not found: {corePath}");
                return;
            }

            _loadContext = new AssemblyLoadContext("AEAssist4Core", true);
            _loadContext.Resolving += OnResolving;

            var assembly = LoadAssemblyFromFile(_loadContext, corePath);

            var entryType = assembly.GetType(CoreEntryTypeName);
            if (entryType == null)
            {
                _log.Error("CoreEntry type not found in Core assembly");
                return;
            }

            // 按 Dalamud 类型签名选取重载（Dalamud 程序集在两个上下文间共享，Type 身份一致）。
            var initMethod = entryType.GetMethod("Initialize", EntrySignature);
            if (initMethod == null)
            {
                _log.Error("Initialize(Dalamud services...) method not found on CoreEntry");
                return;
            }

            _coreEntry = initMethod.Invoke(null, _services) as IDisposable;
            if (_coreEntry == null)
            {
                _log.Error("CoreEntry.Initialize did not return an IDisposable");
                return;
            }

            loaded = true;
            _log.Information("AEAssist4 loaded successfully");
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
        if (_loadContext == null)
            return;

        _loadContext.Resolving -= OnResolving;
        _loadContext.Unload();
        _loadContext = null;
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

        // 兜底：Core 的自有依赖从磁盘读入内存后加载进收集上下文，避免锁定 DLL 文件。
        var coreDir = _pluginInterface.AssemblyLocation.Directory?.FullName;
        if (coreDir != null)
        {
            var dllPath = Path.Combine(coreDir, name.Name + ".dll");
            if (File.Exists(dllPath))
                return LoadAssemblyFromFile(context, dllPath);

            dllPath = Path.Combine(coreDir, "AEAssist4", name.Name + ".dll");
            if (File.Exists(dllPath))
                return LoadAssemblyFromFile(context, dllPath);
        }

        return null;
    }

    // 由宿主运行时提供、可跨 ALC 共享的程序集前缀；其余程序集都属于 Core 自身。
    private static readonly string[] SharedAssemblyPrefixes =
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
