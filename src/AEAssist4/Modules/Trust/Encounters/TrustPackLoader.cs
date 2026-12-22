using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.Timeline.Scripting;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Flow;
using AEAssist4.Trust.EncounterSdk.Packs;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AEAssist4.Trust;

/// <summary>
/// Trust 剧本包按需加载器与用户热覆写编译器：
/// 1. 启动期仅解析 <c>TrustPacks/pack-index.json</c>（找不到目录或索引时优雅退化为空索引，绝不加载任何 Pack DLL）；
/// 2. 进本时按 <c>TerritoryId</c> / <c>ContentFinderConditionId</c> / <c>PrimaryDataId</c> / <c>ModuleKey</c>
///    仅将命中的单个 Pack DLL 以 <see cref="File.ReadAllBytes(string)"/> → <see cref="MemoryStream"/> 装入可回收
///    <see cref="TrustPackLoadContext"/>（永不锁磁盘文件，切本/释放可卸载回收）；
/// 3. 支持用户热覆写目录（<c>Config/Trust/Scripts/*.cs</c>）经 Roslyn + SHA-256 磁盘缓存编译并优先覆盖内置 Pack；
/// 4. 支持内存直接注册 <see cref="EncounterModule"/> 与 <see cref="DungeonFlowModule"/> 工厂供单测与离线仿真零磁盘运行。
/// </summary>
public sealed class TrustPackLoader : IDisposable
{
    private const string IndexFileName = "pack-index.json";

    private static readonly CSharpParseOptions ScriptParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    private static readonly CSharpCompilationOptions ScriptCompilationOptions =
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithOptimizationLevel(OptimizationLevel.Release)
            .WithAllowUnsafe(false)
            .WithWarningLevel(4);

    private sealed record MemoryEncounterRegistration(
        string ModuleKey,
        uint TerritoryId,
        uint PrimaryDataId,
        TrustEncounterCategory Category,
        Func<EncounterModule> Factory);

    private sealed record MemoryFlowRegistration(
        string DutyKey,
        uint TerritoryId,
        uint ContentFinderConditionId,
        byte MinLevel,
        byte MaxLevel,
        Func<DungeonFlowModule> Factory);

    private sealed class LoadedAssemblySlot : IDisposable
    {
        public string SlotId { get; }
        public TrustPackLoadContext? LoadContext { get; private set; }
        public Assembly? Assembly { get; private set; }
        public string ContentSignature { get; }

        public LoadedAssemblySlot(string slotId, TrustPackLoadContext loadContext, Assembly assembly, string contentSignature)
        {
            SlotId = slotId;
            LoadContext = loadContext;
            Assembly = assembly;
            ContentSignature = contentSignature;
        }

        public WeakReference CreateWeakReference() => new(LoadContext);

        public void Dispose()
        {
            Assembly = null;
            var alc = LoadContext;
            LoadContext = null;
            alc?.Unload();
        }
    }

    private readonly string? _packsDirectory;
    private readonly string? _userScriptsDirectory;
    private readonly string? _scriptCacheDirectory;
    private readonly string? _coreAssemblyDirectory;
    private readonly Action<string>? _logInfo;
    private readonly Action<string>? _logWarning;

    private readonly List<MemoryEncounterRegistration> _memoryEncounters = [];
    private readonly List<MemoryFlowRegistration> _memoryFlows = [];

    private TrustPackIndex _index = new();
    private LoadedAssemblySlot? _activePackSlot;
    private LoadedAssemblySlot? _userScriptsSlot;
    private string _userScriptsSignature = string.Empty;
    private bool _disposed;

    /// <summary>构造 Trust 剧本包按需加载器并立即解析轻量索引（不加载任何 Pack DLL）。</summary>
    public TrustPackLoader(
        string? packsDirectory = null,
        string? userScriptsDirectory = null,
        string? scriptCacheDirectory = null,
        string? coreAssemblyDirectory = null,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null)
    {
        _packsDirectory = packsDirectory;
        _userScriptsDirectory = userScriptsDirectory;
        _scriptCacheDirectory = scriptCacheDirectory;
        _coreAssemblyDirectory = coreAssemblyDirectory;
        _logInfo = logInfo;
        _logWarning = logWarning;

        ReloadIndex();
    }

    /// <summary>当前已解析的轻量剧本包索引。</summary>
    public TrustPackIndex Index => _index;

    /// <summary>当前索引中的剧本包数量。</summary>
    public int IndexedPackCount => _index.Packs.Length;

    /// <summary>当前索引中的 Boss 机制模块条目总数（含内存注册工厂）。</summary>
    public int IndexedEncounterCount
    {
        get
        {
            var total = _memoryEncounters.Count;
            for (var i = 0; i < _index.Packs.Length; i++)
                total += _index.Packs[i].Encounters.Length;
            return total;
        }
    }

    /// <summary>当前索引中的流式 C# NPC 副本流程条目总数（含内存注册工厂）。</summary>
    public int IndexedFlowCount
    {
        get
        {
            var total = _memoryFlows.Count;
            for (var i = 0; i < _index.Packs.Length; i++)
                total += _index.Packs[i].Flows.Length;
            return total;
        }
    }

    /// <summary>当前驻留于可回收 ALC 中的活跃剧本包 ID（未加载时为 null）。</summary>
    public string? LoadedPackId => _activePackSlot?.SlotId;

    /// <summary>当前是否已装载用户热覆写脚本程序集。</summary>
    public bool HasLoadedUserScripts => _userScriptsSlot?.Assembly is not null;

    /// <summary>重新解析 <c>pack-index.json</c> 索引（目录或文件缺失时优雅置空索引，不抛异常）。</summary>
    public void ReloadIndex()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(_packsDirectory))
        {
            _index = new TrustPackIndex();
            return;
        }

        var indexPath = Path.Combine(_packsDirectory, IndexFileName);
        if (!File.Exists(indexPath))
        {
            _index = new TrustPackIndex();
            return;
        }

        try
        {
            var json = File.ReadAllText(indexPath, Encoding.UTF8);
            _index = TrustPackIndex.FromJson(json) ?? new TrustPackIndex();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logWarning?.Invoke($"TrustPackLoader: failed to parse '{indexPath}': {ex.Message}");
            _index = new TrustPackIndex();
        }
    }

    /// <summary>直接注册内存级 Boss 机制模块工厂（供单元测试与离线仿真零磁盘运行）。</summary>
    public void RegisterEncounterFactory(
        string moduleKey,
        uint territoryId,
        uint primaryDataId,
        Func<EncounterModule> factory,
        TrustEncounterCategory category = TrustEncounterCategory.DungeonBoss)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleKey);
        ArgumentNullException.ThrowIfNull(factory);
        ObjectDisposedException.ThrowIf(_disposed, this);

        for (var i = 0; i < _memoryEncounters.Count; i++)
        {
            if (string.Equals(_memoryEncounters[i].ModuleKey, moduleKey, StringComparison.Ordinal))
            {
                _memoryEncounters[i] = new MemoryEncounterRegistration(moduleKey, territoryId, primaryDataId, category, factory);
                return;
            }
        }

        _memoryEncounters.Add(new MemoryEncounterRegistration(moduleKey, territoryId, primaryDataId, category, factory));
    }

    /// <summary>直接注册内存级流式 C# 副本流程模块工厂（供单元测试与离线仿真零磁盘运行）。</summary>
    public void RegisterFlowFactory(
        string dutyKey,
        uint territoryId,
        uint contentFinderConditionId,
        Func<DungeonFlowModule> factory,
        byte minLevel = 1,
        byte maxLevel = 100)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dutyKey);
        ArgumentNullException.ThrowIfNull(factory);
        ObjectDisposedException.ThrowIf(_disposed, this);

        for (var i = 0; i < _memoryFlows.Count; i++)
        {
            if (string.Equals(_memoryFlows[i].DutyKey, dutyKey, StringComparison.Ordinal))
            {
                _memoryFlows[i] = new MemoryFlowRegistration(dutyKey, territoryId, contentFinderConditionId, minLevel, maxLevel, factory);
                return;
            }
        }

        _memoryFlows.Add(new MemoryFlowRegistration(dutyKey, territoryId, contentFinderConditionId, minLevel, maxLevel, factory));
    }

    /// <summary>清空全部内存注册工厂。</summary>
    public void ClearMemoryFactories()
    {
        _memoryEncounters.Clear();
        _memoryFlows.Clear();
    }

    /// <summary>判断给定区域是否存在可用的 Boss 机制模块（内存、用户覆写或索引包）。</summary>
    public bool HasEncounterForTerritory(uint territoryId)
    {
        if (territoryId == 0u)
            return false;

        for (var i = 0; i < _memoryEncounters.Count; i++)
        {
            if (_memoryEncounters[i].TerritoryId == territoryId)
                return true;
        }

        for (var i = 0; i < _index.Packs.Length; i++)
        {
            var encounters = _index.Packs[i].Encounters;
            for (var j = 0; j < encounters.Length; j++)
            {
                if (encounters[j].TerritoryId == territoryId)
                    return true;
            }
        }

        return HasUserOverrideFiles();
    }

    /// <summary>判断给定区域是否存在可用的流式 C# 副本流程模块。</summary>
    public bool HasFlowForTerritory(uint territoryId, uint contentFinderConditionId = 0u)
    {
        if (territoryId == 0u && contentFinderConditionId == 0u)
            return false;

        for (var i = 0; i < _memoryFlows.Count; i++)
        {
            var reg = _memoryFlows[i];
            if ((territoryId != 0u && reg.TerritoryId == territoryId)
                || (contentFinderConditionId != 0u && reg.ContentFinderConditionId == contentFinderConditionId))
                return true;
        }

        for (var i = 0; i < _index.Packs.Length; i++)
        {
            var flows = _index.Packs[i].Flows;
            for (var j = 0; j < flows.Length; j++)
            {
                var f = flows[j];
                if ((territoryId != 0u && f.TerritoryId == territoryId)
                    || (contentFinderConditionId != 0u && f.ContentFinderConditionId == contentFinderConditionId))
                    return true;
            }
        }

        return HasUserOverrideFiles();
    }

    /// <summary>
    /// 按需解析并实例化匹配的 <see cref="EncounterModule"/>：
    /// 优先级：用户热覆写 <c>.cs</c> &gt; 内存注册工厂 &gt; 索引剧本包 DLL（按需单包加载进可回收 ALC）。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool TryCreateEncounter(
        uint territoryId,
        uint primaryDataId,
        out EncounterModule? module,
        out string? resolvedModuleKey,
        string? explicitModuleKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // 1. 优先尝试用户热覆写目录（Config/Trust/Scripts/*.cs）。
        if (TryCreateEncounterFromUserScripts(territoryId, primaryDataId, explicitModuleKey, out module, out resolvedModuleKey))
            return true;

        // 2. 其次尝试内存直接注册工厂。
        if (TryCreateEncounterFromMemory(territoryId, primaryDataId, explicitModuleKey, out module, out resolvedModuleKey))
            return true;

        // 3. 最后从 pack-index.json 定位对应单个剧本包 DLL 并按需加载。
        if (TryFindEncounterIndexEntry(territoryId, primaryDataId, explicitModuleKey, out var packEntry, out var encEntry))
        {
            var assembly = EnsurePackLoaded(packEntry);
            if (assembly is not null && TryInstantiateFromAssembly<EncounterModule>(assembly, encEntry.TypeFullName, out module))
            {
                resolvedModuleKey = encEntry.ModuleKey;
                return true;
            }
        }

        module = null;
        resolvedModuleKey = null;
        return false;
    }

    /// <summary>
    /// 按需解析并实例化匹配的流式 C# <see cref="DungeonFlowModule"/>：
    /// 优先级：用户热覆写 <c>.cs</c> &gt; 内存注册工厂 &gt; 索引剧本包 DLL。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool TryCreateFlow(
        uint territoryId,
        out DungeonFlowModule? flowModule,
        out string? resolvedDutyKey,
        uint contentFinderConditionId = 0u,
        string? explicitDutyKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // 1. 优先尝试用户热覆写目录。
        if (TryCreateFlowFromUserScripts(territoryId, contentFinderConditionId, explicitDutyKey, out flowModule, out resolvedDutyKey))
            return true;

        // 2. 其次尝试内存直接注册工厂。
        if (TryCreateFlowFromMemory(territoryId, contentFinderConditionId, explicitDutyKey, out flowModule, out resolvedDutyKey))
            return true;

        // 3. 最后按需从 pack-index.json 加载对应单个剧本包 DLL。
        if (TryFindFlowIndexEntry(territoryId, contentFinderConditionId, explicitDutyKey, out var packEntry, out var flowEntry))
        {
            var assembly = EnsurePackLoaded(packEntry);
            if (assembly is not null && TryInstantiateFromAssembly<DungeonFlowModule>(assembly, flowEntry.TypeFullName, out flowModule))
            {
                resolvedDutyKey = flowEntry.DutyKey;
                return true;
            }
        }

        flowModule = null;
        resolvedDutyKey = null;
        return false;
    }

    /// <summary>创建指向当前已装载剧本包 <see cref="TrustPackLoadContext"/> 的弱引用（供卸载回收验证）。</summary>
    public WeakReference? CreateActivePackWeakReference() => _activePackSlot?.CreateWeakReference();

    /// <summary>创建指向当前用户热覆写脚本 <see cref="TrustPackLoadContext"/> 的弱引用（供卸载回收验证）。</summary>
    public WeakReference? CreateUserScriptsWeakReference() => _userScriptsSlot?.CreateWeakReference();

    /// <summary>卸载当前活跃剧本包的可回收 ALC。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void UnloadActivePack()
    {
        _activePackSlot?.Dispose();
        _activePackSlot = null;
    }

    /// <summary>卸载当前用户热覆写脚本的可回收 ALC。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void UnloadUserScripts()
    {
        _userScriptsSlot?.Dispose();
        _userScriptsSlot = null;
        _userScriptsSignature = string.Empty;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        UnloadActivePack();
        UnloadUserScripts();
        _memoryEncounters.Clear();
        _memoryFlows.Clear();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Assembly? EnsurePackLoaded(TrustPackEntry packEntry)
    {
        if (_activePackSlot is not null
            && string.Equals(_activePackSlot.SlotId, packEntry.PackId, StringComparison.Ordinal)
            && _activePackSlot.Assembly is not null)
        {
            return _activePackSlot.Assembly;
        }

        if (string.IsNullOrWhiteSpace(_packsDirectory) || string.IsNullOrWhiteSpace(packEntry.AssemblyName))
            return null;

        var dllPath = Path.Combine(_packsDirectory, packEntry.AssemblyName);
        if (!File.Exists(dllPath))
        {
            _logWarning?.Invoke($"TrustPackLoader: pack DLL not found: '{dllPath}'.");
            return null;
        }

        UnloadActivePack();

        try
        {
            // 流式内存加载：File.ReadAllBytes -> MemoryStream，绝不锁定磁盘 DLL 文件。
            var dllBytes = File.ReadAllBytes(dllPath);
            var pdbPath = Path.ChangeExtension(dllPath, ".pdb");
            var pdbBytes = File.Exists(pdbPath) ? File.ReadAllBytes(pdbPath) : null;

            var alc = new TrustPackLoadContext($"TrustPack-{packEntry.PackId}");
            try
            {
                using var dllStream = new MemoryStream(dllBytes, writable: false);
                Assembly loaded;
                if (pdbBytes is not null)
                {
                    using var pdbStream = new MemoryStream(pdbBytes, writable: false);
                    loaded = alc.LoadFromStream(dllStream, pdbStream);
                }
                else
                {
                    loaded = alc.LoadFromStream(dllStream);
                }

                _activePackSlot = new LoadedAssemblySlot(packEntry.PackId, alc, loaded, packEntry.Sha256);
                _logInfo?.Invoke($"TrustPackLoader: loaded pack '{packEntry.PackId}' ({packEntry.AssemblyName}).");
                return loaded;
            }
            catch
            {
                alc.Unload();
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or FileLoadException)
        {
            _logWarning?.Invoke($"TrustPackLoader: failed to load pack '{packEntry.PackId}': {ex.Message}");
            return null;
        }
    }

    private bool TryCreateEncounterFromMemory(
        uint territoryId,
        uint primaryDataId,
        string? explicitModuleKey,
        out EncounterModule? module,
        out string? resolvedModuleKey)
    {
        MemoryEncounterRegistration? fallbackByTerritory = null;
        for (var i = 0; i < _memoryEncounters.Count; i++)
        {
            var reg = _memoryEncounters[i];
            if (!string.IsNullOrEmpty(explicitModuleKey)
                && string.Equals(reg.ModuleKey, explicitModuleKey, StringComparison.Ordinal))
            {
                module = reg.Factory();
                resolvedModuleKey = reg.ModuleKey;
                return true;
            }

            if (territoryId != 0u && reg.TerritoryId == territoryId)
            {
                if (primaryDataId != 0u && reg.PrimaryDataId == primaryDataId)
                {
                    module = reg.Factory();
                    resolvedModuleKey = reg.ModuleKey;
                    return true;
                }

                fallbackByTerritory ??= reg;
            }
        }

        if (fallbackByTerritory is not null && (primaryDataId == 0u || fallbackByTerritory.PrimaryDataId == 0u))
        {
            module = fallbackByTerritory.Factory();
            resolvedModuleKey = fallbackByTerritory.ModuleKey;
            return true;
        }

        module = null;
        resolvedModuleKey = null;
        return false;
    }

    private bool TryCreateFlowFromMemory(
        uint territoryId,
        uint contentFinderConditionId,
        string? explicitDutyKey,
        out DungeonFlowModule? flowModule,
        out string? resolvedDutyKey)
    {
        for (var i = 0; i < _memoryFlows.Count; i++)
        {
            var reg = _memoryFlows[i];
            if (!string.IsNullOrEmpty(explicitDutyKey)
                && string.Equals(reg.DutyKey, explicitDutyKey, StringComparison.Ordinal))
            {
                flowModule = reg.Factory();
                resolvedDutyKey = reg.DutyKey;
                return true;
            }

            if ((territoryId != 0u && reg.TerritoryId == territoryId)
                || (contentFinderConditionId != 0u && reg.ContentFinderConditionId == contentFinderConditionId))
            {
                flowModule = reg.Factory();
                resolvedDutyKey = reg.DutyKey;
                return true;
            }
        }

        flowModule = null;
        resolvedDutyKey = null;
        return false;
    }

    private bool TryFindEncounterIndexEntry(
        uint territoryId,
        uint primaryDataId,
        string? explicitModuleKey,
        out TrustPackEntry matchedPack,
        out TrustEncounterIndexEntry matchedEntry)
    {
        TrustPackEntry? fallbackPack = null;
        TrustEncounterIndexEntry? fallbackEntry = null;

        for (var i = 0; i < _index.Packs.Length; i++)
        {
            var pack = _index.Packs[i];
            for (var j = 0; j < pack.Encounters.Length; j++)
            {
                var enc = pack.Encounters[j];
                if (!string.IsNullOrEmpty(explicitModuleKey)
                    && string.Equals(enc.ModuleKey, explicitModuleKey, StringComparison.Ordinal))
                {
                    matchedPack = pack;
                    matchedEntry = enc;
                    return true;
                }

                if (territoryId != 0u && enc.TerritoryId == territoryId)
                {
                    if (primaryDataId != 0u && enc.PrimaryDataId == primaryDataId)
                    {
                        matchedPack = pack;
                        matchedEntry = enc;
                        return true;
                    }

                    if (fallbackEntry is null)
                    {
                        fallbackPack = pack;
                        fallbackEntry = enc;
                    }
                }
            }
        }

        if (fallbackPack is not null && fallbackEntry is not null && (primaryDataId == 0u || fallbackEntry.PrimaryDataId == 0u))
        {
            matchedPack = fallbackPack;
            matchedEntry = fallbackEntry;
            return true;
        }

        matchedPack = null!;
        matchedEntry = null!;
        return false;
    }

    private bool TryFindFlowIndexEntry(
        uint territoryId,
        uint contentFinderConditionId,
        string? explicitDutyKey,
        out TrustPackEntry matchedPack,
        out TrustFlowIndexEntry matchedEntry)
    {
        for (var i = 0; i < _index.Packs.Length; i++)
        {
            var pack = _index.Packs[i];
            for (var j = 0; j < pack.Flows.Length; j++)
            {
                var flow = pack.Flows[j];
                if (!string.IsNullOrEmpty(explicitDutyKey)
                    && string.Equals(flow.DutyKey, explicitDutyKey, StringComparison.Ordinal))
                {
                    matchedPack = pack;
                    matchedEntry = flow;
                    return true;
                }

                if ((territoryId != 0u && flow.TerritoryId == territoryId)
                    || (contentFinderConditionId != 0u && flow.ContentFinderConditionId == contentFinderConditionId))
                {
                    matchedPack = pack;
                    matchedEntry = flow;
                    return true;
                }
            }
        }

        matchedPack = null!;
        matchedEntry = null!;
        return false;
    }

    private bool HasUserOverrideFiles()
    {
        if (string.IsNullOrWhiteSpace(_userScriptsDirectory) || !Directory.Exists(_userScriptsDirectory))
            return false;

        try
        {
            return Directory.EnumerateFiles(_userScriptsDirectory, "*.cs", SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Assembly? EnsureUserScriptsCompiled()
    {
        if (string.IsNullOrWhiteSpace(_userScriptsDirectory) || !Directory.Exists(_userScriptsDirectory))
            return null;

        string[] files;
        try
        {
            files = Directory.GetFiles(_userScriptsDirectory, "*.cs", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (files.Length == 0)
            return null;

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var sources = new TimelineScriptSource[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            var fullPath = files[i];
            var relPath = Path.GetFileName(fullPath);
            sources[i] = new TimelineScriptSource(relPath, fullPath, File.ReadAllText(fullPath, Encoding.UTF8));
        }

        // 复用 TimelineScriptCompiler 的确定性内容指纹计算（叠加 EncounterSdk MVID）。
        var baseHash = TimelineScriptCompiler.ComputeSourceHash(sources, TimelineScriptKind.Encounter);
        var sdkMvid = typeof(EncounterModule).Assembly.ManifestModule.ModuleVersionId.ToString("N");
        var combinedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(baseHash + ":" + sdkMvid)));

        if (_userScriptsSlot is not null
            && string.Equals(_userScriptsSignature, combinedHash, StringComparison.Ordinal)
            && _userScriptsSlot.Assembly is not null)
        {
            return _userScriptsSlot.Assembly;
        }

        UnloadUserScripts();

        var cacheDir = !string.IsNullOrWhiteSpace(_scriptCacheDirectory)
            ? _scriptCacheDirectory
            : Path.Combine(_userScriptsDirectory, ".cache");
        var cacheDllPath = Path.Combine(cacheDir, combinedHash + ".dll");
        var cacheShaPath = cacheDllPath + ".sha256";

        byte[]? dllBytes = TryReadCachedDll(cacheDllPath, cacheShaPath);
        if (dllBytes is null)
        {
            dllBytes = CompileUserScriptsToBytes(sources, combinedHash);
            if (dllBytes is null)
                return null;

            TryWriteCachedDll(cacheDir, cacheDllPath, cacheShaPath, dllBytes);
        }

        var alc = new TrustPackLoadContext($"TrustUserScripts-{combinedHash[..12]}");
        try
        {
            using var stream = new MemoryStream(dllBytes, writable: false);
            var assembly = alc.LoadFromStream(stream);
            _userScriptsSlot = new LoadedAssemblySlot("user-overrides", alc, assembly, combinedHash);
            _userScriptsSignature = combinedHash;
            return assembly;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or FileLoadException)
        {
            alc.Unload();
            _logWarning?.Invoke($"TrustPackLoader: failed to load compiled user override scripts: {ex.Message}");
            return null;
        }
    }

    private byte[]? CompileUserScriptsToBytes(TimelineScriptSource[] sources, string hash)
    {
        try
        {
            var baseRefs = TimelineScriptMetadataReferences.Resolve(_coreAssemblyDirectory);
            var references = new List<MetadataReference>(baseRefs.Count + 1);
            for (var i = 0; i < baseRefs.Count; i++)
                references.Add(baseRefs[i]);

            var sdkLoc = typeof(EncounterModule).Assembly.Location;
            if (!string.IsNullOrEmpty(sdkLoc) && File.Exists(sdkLoc))
                references.Add(MetadataReference.CreateFromFile(sdkLoc));

            var trees = new SyntaxTree[sources.Length];
            for (var i = 0; i < sources.Length; i++)
            {
                trees[i] = CSharpSyntaxTree.ParseText(
                    sources[i].SourceText,
                    ScriptParseOptions,
                    sources[i].FullPath,
                    Encoding.UTF8);
            }

            var compilation = CSharpCompilation.Create(
                "TrustUserScripts_" + hash[..16],
                trees,
                references,
                ScriptCompilationOptions);

            using var peStream = new MemoryStream();
            var emit = compilation.Emit(peStream);
            if (!emit.Success)
            {
                for (var i = 0; i < emit.Diagnostics.Length; i++)
                {
                    if (emit.Diagnostics[i].Severity == DiagnosticSeverity.Error)
                    {
                        _logWarning?.Invoke($"TrustPackLoader: user script compile error: {emit.Diagnostics[i]}");
                        break;
                    }
                }
                return null;
            }

            return peStream.ToArray();
        }
        catch (Exception ex)
        {
            _logWarning?.Invoke($"TrustPackLoader: user script compilation exception: {ex.Message}");
            return null;
        }
    }

    private bool TryCreateEncounterFromUserScripts(
        uint territoryId,
        uint primaryDataId,
        string? explicitModuleKey,
        out EncounterModule? module,
        out string? resolvedModuleKey)
    {
        var assembly = EnsureUserScriptsCompiled();
        if (assembly is null)
        {
            module = null;
            resolvedModuleKey = null;
            return false;
        }

        Type? fallbackType = null;
        string? fallbackKey = null;

        var types = assembly.GetExportedTypes();
        for (var i = 0; i < types.Length; i++)
        {
            var t = types[i];
            if (t.IsAbstract || !typeof(EncounterModule).IsAssignableFrom(t))
                continue;

            var attr = t.GetCustomAttribute<EncounterModuleAttribute>();
            if (attr is null)
                continue;

            if (!string.IsNullOrEmpty(explicitModuleKey)
                && string.Equals(attr.ModuleKey, explicitModuleKey, StringComparison.Ordinal))
            {
                if (TryCreateInstance<EncounterModule>(t, out module))
                {
                    resolvedModuleKey = attr.ModuleKey;
                    return true;
                }
            }

            if (territoryId != 0u && attr.TerritoryId == territoryId)
            {
                if (primaryDataId != 0u && attr.PrimaryDataId == primaryDataId)
                {
                    if (TryCreateInstance<EncounterModule>(t, out module))
                    {
                        resolvedModuleKey = attr.ModuleKey;
                        return true;
                    }
                }

                if (fallbackType is null && (primaryDataId == 0u || attr.PrimaryDataId == 0u))
                {
                    fallbackType = t;
                    fallbackKey = attr.ModuleKey;
                }
            }
        }

        if (fallbackType is not null && TryCreateInstance<EncounterModule>(fallbackType, out module))
        {
            resolvedModuleKey = fallbackKey;
            return true;
        }

        module = null;
        resolvedModuleKey = null;
        return false;
    }

    private bool TryCreateFlowFromUserScripts(
        uint territoryId,
        uint contentFinderConditionId,
        string? explicitDutyKey,
        out DungeonFlowModule? flowModule,
        out string? resolvedDutyKey)
    {
        var assembly = EnsureUserScriptsCompiled();
        if (assembly is null)
        {
            flowModule = null;
            resolvedDutyKey = null;
            return false;
        }

        var types = assembly.GetExportedTypes();
        for (var i = 0; i < types.Length; i++)
        {
            var t = types[i];
            if (t.IsAbstract || !typeof(DungeonFlowModule).IsAssignableFrom(t))
                continue;

            var attr = t.GetCustomAttribute<DungeonFlowAttribute>();
            if (attr is null)
                continue;

            var matches = (!string.IsNullOrEmpty(explicitDutyKey) && string.Equals(attr.DutyKey, explicitDutyKey, StringComparison.Ordinal))
                || (territoryId != 0u && attr.TerritoryId == territoryId)
                || (contentFinderConditionId != 0u && attr.ContentFinderConditionId == contentFinderConditionId);

            if (matches && TryCreateInstance<DungeonFlowModule>(t, out flowModule))
            {
                resolvedDutyKey = attr.DutyKey;
                return true;
            }
        }

        flowModule = null;
        resolvedDutyKey = null;
        return false;
    }

    private static bool TryInstantiateFromAssembly<T>(Assembly assembly, string typeFullName, out T? instance)
        where T : class
    {
        instance = null;
        if (string.IsNullOrWhiteSpace(typeFullName))
            return false;

        var type = assembly.GetType(typeFullName, throwOnError: false, ignoreCase: false);
        if (type is null || type.IsAbstract || !typeof(T).IsAssignableFrom(type))
            return false;

        return TryCreateInstance(type, out instance);
    }

    private static bool TryCreateInstance<T>(Type type, out T? instance)
        where T : class
    {
        try
        {
            instance = Activator.CreateInstance(type) as T;
            return instance is not null;
        }
        catch
        {
            instance = null;
            return false;
        }
    }

    private static byte[]? TryReadCachedDll(string cacheDllPath, string cacheShaPath)
    {
        try
        {
            if (!File.Exists(cacheDllPath) || !File.Exists(cacheShaPath))
                return null;

            var expected = File.ReadAllText(cacheShaPath, Encoding.UTF8).Trim();
            var bytes = File.ReadAllBytes(cacheDllPath);
            var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
            return string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase) ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryWriteCachedDll(string cacheDir, string cacheDllPath, string cacheShaPath, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            File.WriteAllBytes(cacheDllPath, bytes);
            File.WriteAllText(cacheShaPath, sha, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
