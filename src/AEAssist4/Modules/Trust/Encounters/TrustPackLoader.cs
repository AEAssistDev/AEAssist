using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Flow;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.Trust;

/// <summary>
/// Trust v4 双模按需加载器（源码优先 + 进本单副本 Roslyn 编译与磁盘缓存 + 优雅回退 v3 DLL 剧本包）：
/// 1. 优先解析 <c>TrustScripts/trust-index.json</c>（并支持 <c>Config/Trust/Overrides/&lt;DutyKey&gt;/*.cs</c> 覆盖同副本源码）；
/// 2. 进本按 <c>TerritoryId</c> / <c>ContentFinderConditionId</c> 仅针对当前副本所需的 1~N 个 <c>.cs</c> 执行按需编译或磁盘缓存命中，
///    支持同步 <see cref="CompileDutyOnDemand"/>、非阻塞后台预热 <see cref="EnsureDutyCompiledAsync"/> 与热重载 <see cref="HotReloadDuty"/>；
/// 3. 完整兼容既有 <c>TrustPacks/pack-index.json</c> 预编译 DLL 流式加载模式、<c>Config/Trust/Scripts/*.cs</c> 用户覆写与内存工厂注册。
/// </summary>
public sealed class TrustPackLoader : IDisposable
{
    private const string PackIndexFileName = "pack-index.json";
    private const string SourceIndexFileName = "trust-index.json";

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

    private sealed class PrewarmedDutyPackage : IDisposable
    {
        public string DutyKey { get; }
        public LoadedAssemblySlot? Slot { get; private set; }
        public TrustScriptCompileResult Result { get; }

        public PrewarmedDutyPackage(string dutyKey, LoadedAssemblySlot? slot, TrustScriptCompileResult result)
        {
            DutyKey = dutyKey;
            Slot = slot;
            Result = result;
        }

        public LoadedAssemblySlot? DetachSlot()
        {
            var slot = Slot;
            Slot = null;
            return slot;
        }

        public void Dispose()
        {
            var slot = Slot;
            Slot = null;
            slot?.Dispose();
        }
    }

    /// <summary>
    /// 隔离后台按需编译预热的极薄合规接缝（仅此处豁免 AEAS0010；后台任务自带顶层异常兜底，不触碰 Dalamud/MemApi/ImGui，
    /// 通过 <see cref="Interlocked.Exchange{T}(ref T, T)"/> 原子交接结果，框架线程绝不阻塞等待）。
    /// </summary>
    [SuppressMessage(
        "AEAssist4",
        "AEAS0010",
        Justification = "Isolated single background pre-warm seam for on-demand Roslyn compilation of a single duty's .cs sources; never touches Dalamud/MemApi/ImGui/Configuration and commits results atomically without blocking framework thread.")]
    private sealed class DutyBackgroundPrewarmer
    {
        private PrewarmedDutyPackage? _pending;
        private string? _inFlightDutyKey;
        private int _disposed;

        public Task<TrustScriptCompileResult?> StartPrewarm(
            string dutyKey,
            TrustScriptSource[] sources,
            string cacheDirectory,
            string? coreAssemblyDirectory,
            IComputeClock? computeClock)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return Task.FromResult<TrustScriptCompileResult?>(null);

            Volatile.Write(ref _inFlightDutyKey, dutyKey);

            return Task.Run(() =>
            {
                try
                {
                    if (Volatile.Read(ref _disposed) != 0)
                        return null;

                    var result = TrustScriptCompiler.CompileOrLoadFromCache(
                        sources,
                        cacheDirectory,
                        coreAssemblyDirectory,
                        bypassCache: false,
                        computeClock: computeClock,
                        contextNamePrefix: $"TrustDuty-{dutyKey}");

                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        result.LoadContext?.Unload();
                        return null;
                    }

                    LoadedAssemblySlot? slot = null;
                    if (result.Success && result.LoadContext is not null && result.Assembly is not null)
                        slot = new LoadedAssemblySlot(dutyKey, result.LoadContext, result.Assembly, result.ContentHash);

                    var pkg = new PrewarmedDutyPackage(dutyKey, slot, result);
                    var previous = Interlocked.Exchange(ref _pending, pkg);
                    previous?.Dispose();

                    // 若在发布瞬间发生释放，立即回收避免 ALC 泄漏。
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        var stale = Interlocked.Exchange(ref _pending, null);
                        stale?.Dispose();
                    }

                    return result;
                }
                catch (Exception ex)
                {
                    CoreLogger.Warning($"[TrustPackLoader] Background prewarm failed for duty '{dutyKey}': {ex.GetType().Name}: {ex.Message}");
                    return null;
                }
                finally
                {
                    Interlocked.CompareExchange(ref _inFlightDutyKey, null, dutyKey);
                }
            });
        }

        public bool IsPrewarming(string dutyKey) =>
            string.Equals(Volatile.Read(ref _inFlightDutyKey), dutyKey, StringComparison.OrdinalIgnoreCase);

        public PrewarmedDutyPackage? TryTakePending(string expectedDutyKey)
        {
            var current = Volatile.Read(ref _pending);
            if (current is null || !string.Equals(current.DutyKey, expectedDutyKey, StringComparison.OrdinalIgnoreCase))
                return null;

            var taken = Interlocked.CompareExchange(ref _pending, null, current);
            return ReferenceEquals(taken, current) ? taken : null;
        }

        public void ClearPending()
        {
            var prev = Interlocked.Exchange(ref _pending, null);
            prev?.Dispose();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            ClearPending();
        }
    }

    private readonly string? _packsDirectory;
    private readonly string? _userScriptsDirectory;
    private readonly string? _scriptCacheDirectory;
    private readonly string? _coreAssemblyDirectory;
    private readonly string? _scriptsDirectory;
    private readonly string? _overridesDirectory;
    private readonly IComputeClock? _computeClock;
    private readonly Action<string>? _logInfo;
    private readonly Action<string>? _logWarning;
    private readonly DutyBackgroundPrewarmer _prewarmer = new();

    private readonly List<MemoryEncounterRegistration> _memoryEncounters = [];
    private readonly List<MemoryFlowRegistration> _memoryFlows = [];

    private TrustPackIndex _index = new();
    private TrustSourceIndex _sourceIndex = new();
    private LoadedAssemblySlot? _activePackSlot;
    private LoadedAssemblySlot? _activeDutySlot;
    private LoadedAssemblySlot? _userScriptsSlot;
    private TrustScriptCompileResult? _lastCompileResult;
    private string _userScriptsSignature = string.Empty;
    private bool _disposed;

    /// <summary>构造 Trust 双模按需加载器并立即解析轻量索引（不加载任何 Pack DLL，也不预编无关副本）。</summary>
    public TrustPackLoader(
        string? packsDirectory = null,
        string? userScriptsDirectory = null,
        string? scriptCacheDirectory = null,
        string? coreAssemblyDirectory = null,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null,
        string? scriptsDirectory = null,
        string? overridesDirectory = null,
        IComputeClock? computeClock = null)
    {
        _packsDirectory = packsDirectory;
        _userScriptsDirectory = userScriptsDirectory;
        _scriptCacheDirectory = scriptCacheDirectory;
        _coreAssemblyDirectory = coreAssemblyDirectory;
        _logInfo = logInfo;
        _logWarning = logWarning;
        _scriptsDirectory = scriptsDirectory;
        _overridesDirectory = overridesDirectory;
        _computeClock = computeClock;

        ReloadIndex();
    }

    /// <summary>当前已解析的轻量 v3 DLL 剧本包索引。</summary>
    public TrustPackIndex Index => _index;

    /// <summary>当前已解析的 v4 源码优先索引。</summary>
    public TrustSourceIndex SourceIndex => _sourceIndex;

    /// <summary>当前是否启用了源码优先模式（已解析到有效 <c>trust-index.json</c>）。</summary>
    public bool IsSourceModeActive => _sourceIndex.Duties.Length > 0;

    /// <summary>当前源码索引中的副本总数。</summary>
    public int IndexedSourceDutyCount => _sourceIndex.Duties.Length;

    /// <summary>当前索引中的 v3 剧本包数量。</summary>
    public int IndexedPackCount => _index.Packs.Length;

    /// <summary>当前索引中的 Boss 机制模块条目总数（源码模式优先统计源码索引，否则统计 v3 包索引，叠加内存工厂）。</summary>
    public int IndexedEncounterCount
    {
        get
        {
            var total = _memoryEncounters.Count;
            if (_sourceIndex.Duties.Length > 0)
            {
                for (var i = 0; i < _sourceIndex.Duties.Length; i++)
                    total += _sourceIndex.Duties[i].EncounterEntries.Length;
                return total;
            }

            for (var i = 0; i < _index.Packs.Length; i++)
                total += _index.Packs[i].Encounters.Length;
            return total;
        }
    }

    /// <summary>当前索引中的流式 C# NPC 副本流程条目总数（源码模式优先统计源码索引，否则统计 v3 包索引，叠加内存工厂）。</summary>
    public int IndexedFlowCount
    {
        get
        {
            var total = _memoryFlows.Count;
            if (_sourceIndex.Duties.Length > 0)
            {
                for (var i = 0; i < _sourceIndex.Duties.Length; i++)
                {
                    if (!string.IsNullOrEmpty(_sourceIndex.Duties[i].FlowTypeName))
                        total++;
                }
                return total;
            }

            for (var i = 0; i < _index.Packs.Length; i++)
                total += _index.Packs[i].Flows.Length;
            return total;
        }
    }

    /// <summary>当前驻留于可回收 ALC 中的活跃 v3 剧本包 ID（未加载时为 null）。</summary>
    public string? LoadedPackId => _activePackSlot?.SlotId;

    /// <summary>当前驻留于可回收 ALC 中的活跃 v4 按需编译副本键名（未加载时为 null）。</summary>
    public string? LoadedDutyKey => _activeDutySlot?.SlotId;

    /// <summary>最近一次单副本源码编译或缓存装载结果诊断快照。</summary>
    public TrustScriptCompileResult? LastCompileResult => _lastCompileResult;

    /// <summary>当前是否已装载用户热覆写脚本程序集。</summary>
    public bool HasLoadedUserScripts => _userScriptsSlot?.Assembly is not null;

    /// <summary>重新解析 <c>trust-index.json</c> 与 <c>pack-index.json</c> 轻量索引（目录或文件缺失时优雅置空，不抛异常）。</summary>
    public void ReloadIndex()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _sourceIndex = LoadSourceIndex(_scriptsDirectory);
        _index = LoadPackIndex(_packsDirectory);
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

    /// <summary>判断给定区域是否存在可用的 Boss 机制模块（内存、源码索引、用户覆写或 v3 索引包）。</summary>
    public bool HasEncounterForTerritory(uint territoryId)
    {
        if (territoryId == 0u)
            return false;

        for (var i = 0; i < _memoryEncounters.Count; i++)
        {
            if (_memoryEncounters[i].TerritoryId == territoryId)
                return true;
        }

        for (var i = 0; i < _sourceIndex.Duties.Length; i++)
        {
            var duty = _sourceIndex.Duties[i];
            if (duty.TerritoryId == territoryId && duty.EncounterEntries.Length > 0)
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

        for (var i = 0; i < _sourceIndex.Duties.Length; i++)
        {
            var duty = _sourceIndex.Duties[i];
            if (string.IsNullOrEmpty(duty.FlowTypeName))
                continue;
            if ((territoryId != 0u && duty.TerritoryId == territoryId)
                || (contentFinderConditionId != 0u && duty.ContentFinderConditionId == contentFinderConditionId))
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
    /// 同步按需编译或从磁盘缓存装载单个副本的源码（仅编译该副本所需的 1~N 个 <c>.cs</c> 文件）。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public TrustScriptCompileResult? CompileDutyOnDemand(
        uint territoryId,
        uint contentFinderConditionId = 0u,
        string? explicitDutyKey = null,
        string? explicitModuleKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!TryFindSourceDutyEntry(territoryId, contentFinderConditionId, explicitDutyKey, explicitModuleKey, out var duty))
            return null;

        _ = EnsureDutyAssemblyLoaded(duty, forceRecompile: false, out var compileResult);
        return compileResult;
    }

    /// <summary>
    /// 非阻塞后台预热单个副本的源码编译与磁盘缓存；完成后原子发布待提交槽，下次进战/实例化零阻塞直接接管。
    /// </summary>
    public Task<TrustScriptCompileResult?> EnsureDutyCompiledAsync(
        uint territoryId,
        uint contentFinderConditionId = 0u,
        string? explicitDutyKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!TryFindSourceDutyEntry(territoryId, contentFinderConditionId, explicitDutyKey, explicitModuleKey: null, out var duty))
            return Task.FromResult<TrustScriptCompileResult?>(null);

        if (_activeDutySlot is not null
            && string.Equals(_activeDutySlot.SlotId, duty.DutyKey, StringComparison.OrdinalIgnoreCase)
            && _activeDutySlot.Assembly is not null)
        {
            return Task.FromResult(_lastCompileResult);
        }

        if (_prewarmer.IsPrewarming(duty.DutyKey))
            return Task.FromResult<TrustScriptCompileResult?>(null);

        var sources = ReadDutySources(duty);
        if (sources.Length == 0)
            return Task.FromResult<TrustScriptCompileResult?>(null);

        return _prewarmer.StartPrewarm(
            duty.DutyKey,
            sources,
            ResolveDutyCacheDirectory(),
            _coreAssemblyDirectory,
            _computeClock);
    }

    /// <summary>
    /// 热重载指定副本：立即卸载该副本的内存缓存与可回收 ALC，重新读取磁盘 <c>.cs</c>（含用户覆写目录）；
    /// 源码改动时因哈希变化自动重编，未改动时毫秒级命中磁盘缓存。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public TrustScriptCompileResult? HotReloadDuty(
        uint territoryId,
        uint contentFinderConditionId = 0u,
        string? explicitDutyKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _prewarmer.ClearPending();
        UnloadActiveDuty();

        if (!TryFindSourceDutyEntry(territoryId, contentFinderConditionId, explicitDutyKey, explicitModuleKey: null, out var duty))
            return null;

        _ = EnsureDutyAssemblyLoaded(duty, forceRecompile: true, out var compileResult);
        return compileResult;
    }

    /// <summary>
    /// 按需解析并实例化匹配的 <see cref="EncounterModule"/>：
    /// 优先级：用户热覆写 <c>Config/Trust/Scripts/*.cs</c> &gt; 内存注册工厂 &gt;
    /// v4 源码优先（<c>TrustScripts/trust-index.json</c> + <c>Overrides/&lt;DutyKey&gt;/*.cs</c>） &gt;
    /// v3 预编译剧本包 DLL（<c>TrustPacks/pack-index.json</c>）。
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

        // 1. 优先尝试既有用户热覆写目录（Config/Trust/Scripts/*.cs）。
        if (TryCreateEncounterFromUserScripts(territoryId, primaryDataId, explicitModuleKey, out module, out resolvedModuleKey))
            return true;

        // 2. 其次尝试内存直接注册工厂。
        if (TryCreateEncounterFromMemory(territoryId, primaryDataId, explicitModuleKey, out module, out resolvedModuleKey))
            return true;

        // 3. 优先走 v4 源码模式（TrustScripts/trust-index.json + Overrides/<DutyKey>/*.cs）。
        if (TryFindSourceEncounterEntry(territoryId, primaryDataId, explicitModuleKey, out var sourceDuty, out var sourceEnc))
        {
            var assembly = EnsureDutyAssemblyLoaded(sourceDuty, forceRecompile: false, out var compileResult);
            if (assembly is not null)
            {
                if (TryInstantiateEncounterFromSourceAssembly(
                        assembly,
                        sourceEnc,
                        territoryId,
                        primaryDataId,
                        explicitModuleKey,
                        out module,
                        out resolvedModuleKey))
                {
                    CombatLog.TrustLoad(
                        resolvedModuleKey ?? sourceEnc.ModuleKey,
                        territoryId != 0u ? territoryId : sourceDuty.TerritoryId,
                        ok: true,
                        elapsedMs: compileResult?.ElapsedMs ?? 0.0,
                        kind: compileResult?.FromCache == true ? "source-cache" : "source-compile",
                        src: nameof(TrustPackLoader));
                    return true;
                }
            }

            // 源码明确编译失败（如安全扫描拦截或语法错）时，记录诊断并直接返回，不悄悄绕过安全门禁。
            if (compileResult is { Success: false })
            {
                module = null;
                resolvedModuleKey = null;
                return false;
            }
        }

        // 4. 优雅回退至既有 v3 pack-index.json DLL 加载模式。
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
    /// 优先级：用户热覆写 <c>.cs</c> &gt; 内存注册工厂 &gt; v4 源码优先 &gt; v3 索引剧本包 DLL。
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

        // 3. 优先走 v4 源码模式。
        if (TryFindSourceFlowDutyEntry(territoryId, contentFinderConditionId, explicitDutyKey, out var sourceDuty))
        {
            var assembly = EnsureDutyAssemblyLoaded(sourceDuty, forceRecompile: false, out var compileResult);
            if (assembly is not null
                && TryInstantiateFlowFromSourceAssembly(
                    assembly,
                    sourceDuty,
                    territoryId,
                    contentFinderConditionId,
                    explicitDutyKey,
                    out flowModule,
                    out resolvedDutyKey))
            {
                CombatLog.TrustLoad(
                    resolvedDutyKey ?? sourceDuty.DutyKey,
                    territoryId != 0u ? territoryId : sourceDuty.TerritoryId,
                    ok: true,
                    elapsedMs: compileResult?.ElapsedMs ?? 0.0,
                    kind: compileResult?.FromCache == true ? "flow-source-cache" : "flow-source-compile",
                    src: nameof(TrustPackLoader));
                return true;
            }

            if (compileResult is { Success: false })
            {
                flowModule = null;
                resolvedDutyKey = null;
                return false;
            }
        }

        // 4. 优雅回退至既有 v3 pack-index.json DLL 加载模式。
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

    /// <summary>创建指向当前已装载 v3 剧本包 <see cref="TrustPackLoadContext"/> 的弱引用（供卸载回收验证）。</summary>
    public WeakReference? CreateActivePackWeakReference() => _activePackSlot?.CreateWeakReference();

    /// <summary>创建指向当前已装载 v4 单副本编译 <see cref="TrustPackLoadContext"/> 的弱引用（供卸载回收验证）。</summary>
    public WeakReference? CreateActiveDutyWeakReference() => _activeDutySlot?.CreateWeakReference();

    /// <summary>创建指向当前用户热覆写脚本 <see cref="TrustPackLoadContext"/> 的弱引用（供卸载回收验证）。</summary>
    public WeakReference? CreateUserScriptsWeakReference() => _userScriptsSlot?.CreateWeakReference();

    /// <summary>卸载当前活跃 v3 剧本包与 v4 单副本的可回收 ALC。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void UnloadActivePack()
    {
        _activePackSlot?.Dispose();
        _activePackSlot = null;
        UnloadActiveDuty();
    }

    /// <summary>卸载当前活跃 v4 单副本编译的可回收 ALC 并清理待接管预热槽。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void UnloadActiveDuty()
    {
        _prewarmer.ClearPending();
        _activeDutySlot?.Dispose();
        _activeDutySlot = null;
        _lastCompileResult = null;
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
        _prewarmer.Dispose();
        UnloadActivePack();
        UnloadUserScripts();
        _memoryEncounters.Clear();
        _memoryFlows.Clear();
    }

    private TrustSourceIndex LoadSourceIndex(string? scriptsDirectory)
    {
        if (string.IsNullOrWhiteSpace(scriptsDirectory))
            return new TrustSourceIndex();

        var indexPath = Path.Combine(scriptsDirectory, SourceIndexFileName);
        if (!File.Exists(indexPath))
            return new TrustSourceIndex();

        try
        {
            var json = File.ReadAllText(indexPath, Encoding.UTF8);
            return TrustSourceIndex.FromJson(json) ?? new TrustSourceIndex();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logWarning?.Invoke($"TrustPackLoader: failed to parse '{indexPath}': {ex.Message}");
            return new TrustSourceIndex();
        }
    }

    private TrustPackIndex LoadPackIndex(string? packsDirectory)
    {
        if (string.IsNullOrWhiteSpace(packsDirectory))
            return new TrustPackIndex();

        var indexPath = Path.Combine(packsDirectory, PackIndexFileName);
        if (!File.Exists(indexPath))
            return new TrustPackIndex();

        try
        {
            var json = File.ReadAllText(indexPath, Encoding.UTF8);
            return TrustPackIndex.FromJson(json) ?? new TrustPackIndex();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logWarning?.Invoke($"TrustPackLoader: failed to parse '{indexPath}': {ex.Message}");
            return new TrustPackIndex();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Assembly? EnsureDutyAssemblyLoaded(
        TrustSourceDutyEntry duty,
        bool forceRecompile,
        out TrustScriptCompileResult? compileResult)
    {
        // 1. 若非强制热重载，优先接管后台已完成预热的原子槽。
        if (!forceRecompile && _prewarmer.TryTakePending(duty.DutyKey) is { } prewarmed)
        {
            try
            {
                compileResult = prewarmed.Result;
                _lastCompileResult = compileResult;
                if (compileResult.Success && prewarmed.DetachSlot() is { } slot && slot.Assembly is not null)
                {
                    _activeDutySlot?.Dispose();
                    _activeDutySlot = slot;
                    LogCompileOutcome(duty, compileResult);
                    return slot.Assembly;
                }

                LogCompileOutcome(duty, compileResult);
                return null;
            }
            finally
            {
                prewarmed.Dispose();
            }
        }

        // 2. 若当前内存活跃槽已是同副本，直接复用（零磁盘 IO、零重编）。
        if (!forceRecompile
            && _activeDutySlot is not null
            && string.Equals(_activeDutySlot.SlotId, duty.DutyKey, StringComparison.OrdinalIgnoreCase)
            && _activeDutySlot.Assembly is not null)
        {
            compileResult = _lastCompileResult;
            return _activeDutySlot.Assembly;
        }

        // 3. 收集仅该副本所需的 1~N 个 .cs 源码文件（含用户覆盖目录 Config/Trust/Overrides/<DutyKey>/*.cs）。
        var sources = ReadDutySources(duty);
        if (sources.Length == 0)
        {
            compileResult = null;
            return null;
        }

        var result = TrustScriptCompiler.CompileOrLoadFromCache(
            sources,
            ResolveDutyCacheDirectory(),
            _coreAssemblyDirectory,
            bypassCache: false,
            computeClock: _computeClock,
            contextNamePrefix: $"TrustDuty-{duty.DutyKey}");

        compileResult = result;
        _lastCompileResult = result;
        LogCompileOutcome(duty, result);

        if (!result.Success || result.LoadContext is null || result.Assembly is null)
            return null;

        _activeDutySlot?.Dispose();
        _activeDutySlot = new LoadedAssemblySlot(duty.DutyKey, result.LoadContext, result.Assembly, result.ContentHash);
        return result.Assembly;
    }

    private void LogCompileOutcome(TrustSourceDutyEntry duty, TrustScriptCompileResult result)
    {
        CombatLog.TrustCompile(
            duty.DutyKey,
            result.Success,
            result.ElapsedMs,
            result.Diagnostics.Count,
            result.ErrorSummary,
            nameof(TrustPackLoader));

        if (result.Success)
        {
            var mode = result.FromCache ? "cache" : "roslyn";
            _logInfo?.Invoke($"TrustPackLoader: duty '{duty.DutyKey}' ready via {mode} ({result.SourceFileCount} files, {result.ElapsedMs:F1}ms).");
        }
        else
        {
            _logWarning?.Invoke($"TrustPackLoader: duty '{duty.DutyKey}' compile rejected/failed: {result.ErrorSummary}");
        }
    }

    private TrustScriptSource[] ReadDutySources(TrustSourceDutyEntry duty)
    {
        if (string.IsNullOrWhiteSpace(_scriptsDirectory))
            return [];

        var relPaths = new List<string>(duty.EncounterEntries.Length + 2);
        var seenRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(duty.FlowSourcePath))
        {
            var normFlow = duty.FlowSourcePath.Replace('\\', '/');
            if (seenRel.Add(normFlow))
                relPaths.Add(normFlow);
        }

        for (var i = 0; i < duty.EncounterEntries.Length; i++)
        {
            var paths = duty.EncounterEntries[i].SourcePaths;
            for (var j = 0; j < paths.Length; j++)
            {
                if (string.IsNullOrWhiteSpace(paths[j]))
                    continue;
                var norm = paths[j].Replace('\\', '/');
                if (seenRel.Add(norm))
                    relPaths.Add(norm);
            }
        }

        // 收集用户覆盖目录 Config/Trust/Overrides/<DutyKey>/*.cs（按文件名优先覆写内置源码，并允许追加辅助文件）。
        var overrideByFileName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(_overridesDirectory) && !string.IsNullOrWhiteSpace(duty.DutyKey))
        {
            var dutyOverrideDir = Path.Combine(_overridesDirectory, duty.DutyKey);
            if (Directory.Exists(dutyOverrideDir))
            {
                try
                {
                    var overrideFiles = Directory.GetFiles(dutyOverrideDir, "*.cs", SearchOption.TopDirectoryOnly);
                    Array.Sort(overrideFiles, StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < overrideFiles.Length; i++)
                        overrideByFileName[Path.GetFileName(overrideFiles[i])] = overrideFiles[i];
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logWarning?.Invoke($"TrustPackLoader: failed to enumerate overrides in '{dutyOverrideDir}': {ex.Message}");
                }
            }
        }

        var sources = new List<TrustScriptSource>(relPaths.Count + overrideByFileName.Count);
        var consumedOverrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < relPaths.Count; i++)
        {
            var rel = relPaths[i];
            var fileName = Path.GetFileName(rel);
            string fullPath;
            string effectiveRel;

            if (!string.IsNullOrEmpty(fileName) && overrideByFileName.TryGetValue(fileName, out var overrideFullPath))
            {
                consumedOverrides.Add(fileName);
                fullPath = overrideFullPath;
                effectiveRel = $"overrides/{duty.DutyKey}/{fileName}";
            }
            else
            {
                fullPath = Path.Combine(_scriptsDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
                effectiveRel = rel;
            }

            if (!File.Exists(fullPath))
            {
                _logWarning?.Invoke($"TrustPackLoader: source file missing for duty '{duty.DutyKey}': '{fullPath}'.");
                continue;
            }

            try
            {
                sources.Add(new TrustScriptSource(effectiveRel, fullPath, File.ReadAllText(fullPath, Encoding.UTF8)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logWarning?.Invoke($"TrustPackLoader: failed to read '{fullPath}': {ex.Message}");
            }
        }

        // 附加用户覆盖目录中新增的额外 .cs 文件（未命中内置同名的文件）。
        foreach (var kv in overrideByFileName)
        {
            if (consumedOverrides.Contains(kv.Key))
                continue;

            try
            {
                sources.Add(new TrustScriptSource(
                    $"overrides/{duty.DutyKey}/{kv.Key}",
                    kv.Value,
                    File.ReadAllText(kv.Value, Encoding.UTF8)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logWarning?.Invoke($"TrustPackLoader: failed to read override '{kv.Value}': {ex.Message}");
            }
        }

        return sources.ToArray();
    }

    private string ResolveDutyCacheDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_scriptCacheDirectory))
            return _scriptCacheDirectory;
        if (!string.IsNullOrWhiteSpace(_scriptsDirectory))
            return Path.Combine(_scriptsDirectory, ".cache");
        if (!string.IsNullOrWhiteSpace(_userScriptsDirectory))
            return Path.Combine(_userScriptsDirectory, ".cache");
        return Path.Combine(Path.GetTempPath(), "AEAssist4", "TrustScriptsCache");
    }

    private bool TryFindSourceDutyEntry(
        uint territoryId,
        uint contentFinderConditionId,
        string? explicitDutyKey,
        string? explicitModuleKey,
        out TrustSourceDutyEntry matchedDuty)
    {
        var duties = _sourceIndex.Duties;
        for (var i = 0; i < duties.Length; i++)
        {
            var duty = duties[i];
            if (!string.IsNullOrEmpty(explicitDutyKey)
                && string.Equals(duty.DutyKey, explicitDutyKey, StringComparison.OrdinalIgnoreCase))
            {
                matchedDuty = duty;
                return true;
            }

            if (!string.IsNullOrEmpty(explicitModuleKey))
            {
                for (var j = 0; j < duty.EncounterEntries.Length; j++)
                {
                    if (string.Equals(duty.EncounterEntries[j].ModuleKey, explicitModuleKey, StringComparison.Ordinal))
                    {
                        matchedDuty = duty;
                        return true;
                    }
                }
            }
        }

        for (var i = 0; i < duties.Length; i++)
        {
            var duty = duties[i];
            if ((territoryId != 0u && duty.TerritoryId == territoryId)
                || (contentFinderConditionId != 0u && duty.ContentFinderConditionId == contentFinderConditionId))
            {
                matchedDuty = duty;
                return true;
            }
        }

        matchedDuty = null!;
        return false;
    }

    private bool TryFindSourceEncounterEntry(
        uint territoryId,
        uint primaryDataId,
        string? explicitModuleKey,
        out TrustSourceDutyEntry matchedDuty,
        out TrustSourceEncounterEntry matchedEntry)
    {
        TrustSourceDutyEntry? fallbackDuty = null;
        TrustSourceEncounterEntry? fallbackEntry = null;

        var duties = _sourceIndex.Duties;
        for (var i = 0; i < duties.Length; i++)
        {
            var duty = duties[i];
            for (var j = 0; j < duty.EncounterEntries.Length; j++)
            {
                var enc = duty.EncounterEntries[j];
                if (!string.IsNullOrEmpty(explicitModuleKey)
                    && string.Equals(enc.ModuleKey, explicitModuleKey, StringComparison.Ordinal))
                {
                    matchedDuty = duty;
                    matchedEntry = enc;
                    return true;
                }

                if (territoryId != 0u && duty.TerritoryId == territoryId)
                {
                    if (primaryDataId != 0u && enc.PrimaryDataId == primaryDataId)
                    {
                        matchedDuty = duty;
                        matchedEntry = enc;
                        return true;
                    }

                    if (fallbackEntry is null)
                    {
                        fallbackDuty = duty;
                        fallbackEntry = enc;
                    }
                }
            }
        }

        if (fallbackDuty is not null && fallbackEntry is not null && (primaryDataId == 0u || fallbackEntry.PrimaryDataId == 0u))
        {
            matchedDuty = fallbackDuty;
            matchedEntry = fallbackEntry;
            return true;
        }

        matchedDuty = null!;
        matchedEntry = null!;
        return false;
    }

    private bool TryFindSourceFlowDutyEntry(
        uint territoryId,
        uint contentFinderConditionId,
        string? explicitDutyKey,
        out TrustSourceDutyEntry matchedDuty)
    {
        var duties = _sourceIndex.Duties;
        for (var i = 0; i < duties.Length; i++)
        {
            var duty = duties[i];
            if (string.IsNullOrEmpty(duty.FlowTypeName))
                continue;

            if (!string.IsNullOrEmpty(explicitDutyKey)
                && string.Equals(duty.DutyKey, explicitDutyKey, StringComparison.OrdinalIgnoreCase))
            {
                matchedDuty = duty;
                return true;
            }

            if ((territoryId != 0u && duty.TerritoryId == territoryId)
                || (contentFinderConditionId != 0u && duty.ContentFinderConditionId == contentFinderConditionId))
            {
                matchedDuty = duty;
                return true;
            }
        }

        matchedDuty = null!;
        return false;
    }

    private static bool TryInstantiateEncounterFromSourceAssembly(
        Assembly assembly,
        TrustSourceEncounterEntry indexedEntry,
        uint territoryId,
        uint primaryDataId,
        string? explicitModuleKey,
        out EncounterModule? module,
        out string? resolvedModuleKey)
    {
        if (TryInstantiateFromAssembly<EncounterModule>(assembly, indexedEntry.TypeName, out module))
        {
            resolvedModuleKey = indexedEntry.ModuleKey;
            return true;
        }

        // 若用户覆盖文件更改了类名但保留了 [EncounterModule] 特性，按特性回退匹配。
        var types = assembly.GetExportedTypes();
        Type? fallbackType = null;
        string? fallbackKey = null;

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

            if (string.Equals(attr.ModuleKey, indexedEntry.ModuleKey, StringComparison.Ordinal))
            {
                if (TryCreateInstance<EncounterModule>(t, out module))
                {
                    resolvedModuleKey = attr.ModuleKey;
                    return true;
                }
            }

            if (territoryId != 0u && attr.TerritoryId == territoryId)
            {
                if (primaryDataId != 0u && attr.PrimaryDataId == primaryDataId
                    && TryCreateInstance<EncounterModule>(t, out module))
                {
                    resolvedModuleKey = attr.ModuleKey;
                    return true;
                }

                if (fallbackType is null)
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

    private static bool TryInstantiateFlowFromSourceAssembly(
        Assembly assembly,
        TrustSourceDutyEntry duty,
        uint territoryId,
        uint contentFinderConditionId,
        string? explicitDutyKey,
        out DungeonFlowModule? flowModule,
        out string? resolvedDutyKey)
    {
        if (TryInstantiateFromAssembly<DungeonFlowModule>(assembly, duty.FlowTypeName, out flowModule))
        {
            resolvedDutyKey = duty.DutyKey;
            return true;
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

            var matches = (!string.IsNullOrEmpty(explicitDutyKey) && string.Equals(attr.DutyKey, explicitDutyKey, StringComparison.OrdinalIgnoreCase))
                || string.Equals(attr.DutyKey, duty.DutyKey, StringComparison.OrdinalIgnoreCase)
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
            CombatLog.TrustLoad(packEntry.PackId, 0u, ok: false, kind: "pack-dll", error: "dll_not_found", src: nameof(TrustPackLoader));
            return null;
        }

        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;
        _activePackSlot?.Dispose();
        _activePackSlot = null;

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
                var elapsedMs = _computeClock is not null ? Math.Max(0L, _computeClock.ElapsedMicroseconds - startUs) * 0.001 : 0.0;
                CombatLog.TrustLoad(packEntry.PackId, 0u, ok: true, elapsedMs: elapsedMs, kind: "pack-dll", src: nameof(TrustPackLoader));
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
            CombatLog.TrustLoad(packEntry.PackId, 0u, ok: false, kind: "pack-dll", error: ex.Message, src: nameof(TrustPackLoader));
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

        var sources = new TrustScriptSource[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            var fullPath = files[i];
            var relPath = Path.GetFileName(fullPath);
            sources[i] = new TrustScriptSource(relPath, fullPath, File.ReadAllText(fullPath, Encoding.UTF8));
        }

        var contentHash = TrustScriptCompiler.ComputeSourceHash(sources);
        if (_userScriptsSlot is not null
            && string.Equals(_userScriptsSignature, contentHash, StringComparison.Ordinal)
            && _userScriptsSlot.Assembly is not null)
        {
            return _userScriptsSlot.Assembly;
        }

        UnloadUserScripts();

        var cacheDir = !string.IsNullOrWhiteSpace(_scriptCacheDirectory)
            ? _scriptCacheDirectory
            : Path.Combine(_userScriptsDirectory, ".cache");

        var result = TrustScriptCompiler.CompileOrLoadFromCache(
            sources,
            cacheDir,
            _coreAssemblyDirectory,
            bypassCache: false,
            computeClock: _computeClock,
            contextNamePrefix: "TrustUserScripts");

        CombatLog.TrustCompile(
            "user-overrides",
            result.Success,
            result.ElapsedMs,
            result.Diagnostics.Count,
            result.ErrorSummary,
            nameof(TrustPackLoader));

        if (!result.Success || result.LoadContext is null || result.Assembly is null)
        {
            _logWarning?.Invoke($"TrustPackLoader: user script compile rejected/failed: {result.ErrorSummary}");
            return null;
        }

        _userScriptsSlot = new LoadedAssemblySlot("user-overrides", result.LoadContext, result.Assembly, result.ContentHash);
        _userScriptsSignature = result.ContentHash;
        return result.Assembly;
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
}
