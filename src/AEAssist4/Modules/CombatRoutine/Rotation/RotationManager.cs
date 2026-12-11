using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using IMemApiClient = AEAssist4.Framework.MemApi.IMemApiClient;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Log;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Reflection;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

// ACR 包生命周期管理者：发现/加载 ACR 包、管理每个包会话与回调注册表、按容量校验候选并驱动重载。
[Service]
public sealed class RotationManager : IDisposable
{
    public const int ActionStateCapacity = 256;
    public const int ResolverCapacity = 256;
    public const int PlanCapacity = 64;
    public const int PlanStepCapacity = 512;
    public const int CommandCapacity = 128;
    public const int FactCapacity = 32;
    private readonly ICombatRoutineService _combatRoutine;
    private readonly ICombatRoutineHost _combatRoutineHost;
    private readonly IMemApiClient _client;
    private readonly IRotationUiService _uiService;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    // 命名事实表要能读到时间轴变量，所以这里握着解释器。
    private readonly TimelineInterpreter _timeline;
    private readonly IChatGui _chatGui;
    private readonly IToastGui _toastGui;
    private static readonly IReadOnlyDictionary<string, PackageSession> EmptySessions = new Dictionary<string, PackageSession>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, PackageSession> _sessions = EmptySessions;

    // 会话表的只读派生：面板每帧要读它，不能每帧 `SelectMany(...).ToArray()`。
    // 与 `_sessions` 同时发布——先写数组再写表，读者最多早一帧看到少几个 rotation。
    private LoadedRotation[] _rotations = [];

    // 诊断记录表：**整体替换，不就地改**。与 `_sessions` 同一套发布方式。
    //
    // 为什么不能用 `List<T>`：`Snapshot` 会在读者线程上读它，而 `AddRecord` 在重载线程上写它。
    // `List<T>.ToArray()` 的实现在分配之后会**再读一次 `_size`**（`new T[_size]` → `Array.Copy(_items, array, _size)`），
    // 两次读之间只要挤进一次写，拷贝长度就超过刚分配的数组长度，抛
    // `ArgumentException: Destination array was not long enough`；即便没抛到，读者也可能读到
    // `Add` 之后、`RemoveAt` 之前的 201 条——两者都是"观察到一半的更新"，
    // 而 `Reload cleans active rotation state` 要求 reader 不得观察中间状态。
    // 契约：这一份数组发布之后不再被本类修改（`AddRecord` 只构造新的）。
    private RotationLoadRecord[] _records = [];
    private readonly PackageInvocationRegistry _registry = new();
    private readonly ILocalization _localization;
    private readonly IServiceProvider _services;
    private LoadedRotation? _currentRotation;
    private JobId? _observedJob;
    private bool _disposed;

    public RotationManager(ICombatRoutineService combatRoutine, IMemApiClient client, IRotationUiService uiService, ILocalization localization, IDalamudPluginInterface pluginInterface, ICommandManager commandManager, IChatGui chatGui, IToastGui toastGui, Configuration configuration, IServiceProvider services, TimelineInterpreter timeline)
    {
        _combatRoutine = combatRoutine;
        _combatRoutineHost = (ICombatRoutineHost)combatRoutine;
        _client = client;
        _uiService = uiService;
        _localization = localization;
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _chatGui = chatGui;
        _toastGui = toastGui;
        _configuration = configuration;
        _services = services;
        _timeline = timeline;
        AcrRootDirectory = ResolveAcrRootDirectory(pluginInterface);
    }

    public string AcrRootDirectory { get; private set; }

    /// <summary>覆写 ACR 根目录（供无头验收工具与模拟器 <c>--acr=&lt;dir&gt;</c> 指定包目录，保证首帧自动重载扫同一目录）。</summary>
    public void SetAcrRootDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        AcrRootDirectory = Path.GetFullPath(directory);
    }
    public WeakReference? LastFailedCandidateContext { get; private set; }
    public RotationManagerSnapshot Snapshot
    {
        get
        {
            var rotations = Volatile.Read(ref _rotations);
            return new() { AcrRootDirectory = AcrRootDirectory, LoadedFolderCount = Volatile.Read(ref _sessions).Count, LoadedRotationCount = rotations.Length, CurrentRotation = _currentRotation, LoadedRotations = rotations, Records = Volatile.Read(ref _records) };
        }
    }

    // 会话表整体换新；派生数组在同一次调用里发布，避免读者自己重算。
    private void PublishSessions(IReadOnlyDictionary<string, PackageSession> sessions)
    {
        Volatile.Write(ref _rotations, [.. sessions.Values.SelectMany(session => session.Rotations)]);
        Volatile.Write(ref _sessions, sessions);
    }
    public void ProcessFrameRequests()
    {
        UpdateRotationForJob();
        ExitWhenFaulted();
    }

    // 设置读取出错（作者写错 key 或 reader）时停手。proxy 已经把该 rotation 标成故障，
    // 这里把它从当前选中上摘掉并提示作者。不覆盖持久化的选择 key，跟切职退出保持一致——
    // 重载之后同一个 rotation 就能恢复。
    private void ExitWhenFaulted()
    {
        var rotation = _currentRotation;
        if (rotation == null || !rotation.Rotation.Faulted)
            return;
        var detail = rotation.Rotation.FaultDetail ?? string.Empty;
        CoreLogger.Error($"Rotation {rotation.Key} failed to read a setting; exiting. {detail}");
        _chatGui.PrintError(App.Loc("combat.acr_setting_fault", rotation.Key, detail)); // ACR {0} 读设置出错，已停用；修正后请重载。{1}
        SetCurrentRotation(null);
    }

    // 未知职业保留当前选择；切回有已加载 ACR 的职业时，即使之前没有运行中的 ACR 也恢复选择。
    private void UpdateRotationForJob()
    {
        var job = _client.CurrentJob;
        var jobChanged = job != _observedJob;
        _observedJob = job;
        if (job is not { } current)
            return;

        if (_currentRotation is { } rotation)
        {
            if (SupportsJob(rotation, current))
                return;
            CoreLogger.Warning($"Rotation {rotation.Key} no longer supports current job {current}; exiting rotation.");
            InvokeLifecycle(rotation, PackageCallbackKind.Exit, rotation.Rotation.OnExit);
            SetCurrentRotation(null);
        }
        else if (!jobChanged)
        {
            return;
        }

        RestoreOrSelectFallbackRotation(current);
    }

    private static bool SupportsJob(LoadedRotation rotation, JobId job)
        => rotation.SupportedJobs.Contains(job);

    public void ReloadAll()
    {
        Directory.CreateDirectory(AcrRootDirectory);
        ReloadAll(Directory.EnumerateDirectories(AcrRootDirectory));
    }

    // 全量重载：全局先断后建（入口包与职业包成对原子卸载与重载）。
    //
    // 快照语义是三种：完整旧 / 空 / 完整新。中间那个空窗口是严格 break-before-make 的必然代价
    // （旧的全关掉、新的还没建起来），也就是"这期间没有 ACR"。这是预期行为，不是缺陷。
    public void ReloadAll(IEnumerable<string> scannedFolders)
    {
        var preferred = _currentRotation?.Identity;

        // 第一段：先断。一次性把字典摘空再逐个关——不能原地清字典，Snapshot 属性里
        // sessions.Values.SelectMany(...) 会枚举它，原地改会抛 InvalidOperationException。
        var previous = Interlocked.Exchange(ref _sessions, EmptySessions);
        Volatile.Write(ref _rotations, []);
        foreach (var session in previous.Values)
        {
            CloseSession(session);
            if (!_registry.HasActiveSessionForFolder(session.SessionKey.FolderName)
                && Path.GetDirectoryName(session.AssemblyPath) is { } previousFolder)
            {
                AEAssist4.Framework.JobPackCatalog.UnloadFolder(previousFolder);
            }
        }

        // 同步卸载本 ACR 根目录下其余已关闭/无入口的旧职业包可回收 ALC，确保热重载无旧代次残留。
        AEAssist4.Framework.JobPackCatalog.UnloadDirectory(AcrRootDirectory, _registry.HasActiveSessionForFolder);

        // 第二段：后建。每个目录先用新代次可回收 ALC 加载职业包，再加载入口包（入口 ALC 按目录复用新版职业包）。
        // 加载失败的目录这轮就是缺席，不再保留它的旧加载。
        var next = new Dictionary<string, PackageSession>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in scannedFolders.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            if (_registry.HasActiveSessionForFolder(folderName))
            {
                CoreLogger.Warning($"RotationManager skipped reloading {folderName}: previous session is still closing.");
                AddRecord(folderName, folder, null, RotationLoadState.Failed, "previous session is still closing", default, PackageResultReason.Closing);
                continue;
            }

            if (Directory.Exists(folder))
                AEAssist4.Framework.JobPackCatalog.RegisterFolder(folder, message => CoreLogger.Warning(message));

            if (TryCreateCandidate(folderName, folder) is { } candidate)
                next.Add(folderName, candidate);
        }

        PublishSessions(next);
        RestoreOrSelectFallbackRotation(_client.CurrentJob, preferred);
    }

    public void Reload(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return;
        // 关旧之前先把身份记下来：ReloadFolder 第一段就会把 _currentRotation 清空。
        var preferred = _currentRotation?.Identity;
        var loaded = ReloadFolder(Path.Combine(AcrRootDirectory, folderName));
        // 点谁重载就只认谁：这个目录没加载成功，那就是"没有当前 ACR"，不要悄悄跳到别的目录去。
        RestoreOrSelectFallbackRotation(_client.CurrentJob, preferred, allowCrossFolderFallback: loaded);
    }

    /// <summary>
    /// 卸载指定目录的 ACR 与同目录职业包（用于外部 ACR 删除/卸载前释放 ALC 文件句柄与会话）。
    /// 返回 true 表示该目录当前已无活跃会话或已成功卸载；若旧回调租约未排空则返回 false。
    /// </summary>
    public bool Unload(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            return true;

        if (_currentRotation is { } active &&
            string.Equals(active.FolderName, folderName, StringComparison.OrdinalIgnoreCase))
        {
            InvokeLifecycle(active, PackageCallbackKind.Exit, active.Rotation.OnExit);
            SetCurrentRotation(null);
        }

        var folderLeases = _registry.GetActiveLeasesForFolder(folderName);
        if (folderLeases > 0)
        {
            CoreLogger.Warning($"RotationManager deferred unload of {folderName}: {folderLeases} callback lease(s) are still active.");
            return false;
        }

        var folderPath = Path.Combine(AcrRootDirectory, folderName);
        var previousSnapshot = Volatile.Read(ref _sessions);
        if (previousSnapshot.TryGetValue(folderName, out var previous))
        {
            var withoutPrevious = new Dictionary<string, PackageSession>(previousSnapshot, StringComparer.OrdinalIgnoreCase);
            withoutPrevious.Remove(folderName);
            PublishSessions(withoutPrevious);
            CloseSession(previous);
        }

        if (_registry.HasActiveSessionForFolder(folderName))
        {
            CoreLogger.Warning($"RotationManager deferred unload of {folderName}: previous session has not finished closing.");
            return false;
        }

        AEAssist4.Framework.JobPackCatalog.UnloadFolder(folderPath);
        return true;
    }

    // 单个目录的严格 break-before-make：先把旧会话彻底关掉（拒新回调 → drain → Exit →
    // 注销翻译表和聊天指令 → 释放 package root → 入口 ALC Unload → 职业包注销与 ALC Unload），
    // 再从磁盘流式读新版职业包与新版入口 DLL。
    //
    // 两段的顺序不能反：旧会话是按**名字**反注册翻译 overlay 和聊天指令的，一旦它晚于新会话
    // 注册才关，就会把新会话刚装上的同名资源一起抹掉——make-before-break 正是这样把新包
    // 的翻译整片抹掉的。先关完再建，这个冲突才从根上不存在。
    //
    // 返回 true 表示这一次确实加载成功了。
    private bool ReloadFolder(string folderPath)
    {
        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));

        // 严格 break-before-make：若该目录旧会话仍有在途回调租约（Active > 0），
        // 关闭会被延后到外层回调返回后才跑 CompleteClose；如果现在就建新会话，
        // 旧会话延迟清理时会按目录名误注销新会话的翻译表与聊天指令。
        // 生产侧单线程下同栈等待会死锁，因此拒绝本次竞态覆盖并记诊断。
        var folderLeases = _registry.GetActiveLeasesForFolder(folderName);
        if (folderLeases > 0)
        {
            CoreLogger.Warning($"RotationManager rejected reload of {folderName}: {folderLeases} callback lease(s) are still active on the previous session.");
            AddRecord(folderName, folderPath, null, RotationLoadState.Failed, "previous session still has active callback leases", default, PackageResultReason.Closing);
            return false;
        }

        // 第一段：关旧。先卸载旧入口会话，再卸载同目录旧职业包可回收 ALC。
        var previousSnapshot = Volatile.Read(ref _sessions);
        if (previousSnapshot.TryGetValue(folderName, out var previous))
        {
            var withoutPrevious = new Dictionary<string, PackageSession>(previousSnapshot, StringComparer.OrdinalIgnoreCase);
            withoutPrevious.Remove(folderName);
            PublishSessions(withoutPrevious);
            // Active == 0 时同步跑完 CompleteClose。
            CloseSession(previous);
        }

        // 双重保险：确认旧会话已同步完成 CompleteClose 并从注册表移除，再卸载职业包并建新候选。
        if (_registry.HasActiveSessionForFolder(folderName))
        {
            CoreLogger.Warning($"RotationManager deferred reload of {folderName}: previous session has not finished closing.");
            AddRecord(folderName, folderPath, null, RotationLoadState.Failed, "previous session is still closing", default, PackageResultReason.Closing);
            return false;
        }

        AEAssist4.Framework.JobPackCatalog.UnloadFolder(folderPath);

        // 第二段：建新。先以新代次可回收 ALC 加载同目录职业包，再加载入口包；入口失败就到此为止。
        if (Directory.Exists(folderPath))
            AEAssist4.Framework.JobPackCatalog.RegisterFolder(folderPath, message => CoreLogger.Warning(message));

        var candidate = TryCreateCandidate(folderName, folderPath);
        if (candidate == null)
            return false;

        var current = Volatile.Read(ref _sessions);
        PublishSessions(new Dictionary<string, PackageSession>(current, StringComparer.OrdinalIgnoreCase) { [folderName] = candidate });
        return true;
    }

    private PackageSession? TryCreateCandidate(string folderName, string folderPath)
    {
        var assemblyPath = Path.Combine(folderPath, folderName + ".dll");
        if (!File.Exists(assemblyPath))
        {
            AddRecord(folderName, folderPath, assemblyPath, RotationLoadState.Failed, "entry assembly is missing", default, PackageResultReason.PrepareFailed);
            return null;
        }
        var sessionKey = PackageSessionKey.Create(folderName);
        PackageAssemblyLoadContext? context = null;
        var sessionRegistered = false;
        // entry / hostAbilities 必须声明在 try 外面：注册进 registry 的那个清理闭包要在注册那一刻
        // 就捕获它们。若把 entry 放在 `is not IRoutinePackage entry` 的模式变量里，作用域
        // 困在 try 内，于是"Start 调过了但 Stop 没调"——失败清理会漏掉 Stop/Dispose/翻译注销。
        IRoutinePackage? entry = null;
        CombatRoutineHostAbilitiesFacade? hostAbilities = null;
        var rotations = new List<(Rotation Fluent, FrozenRotation Frozen)>();
        var uiSessions = new List<IRotationUiSession>();
        try
        {
            context = new(assemblyPath, sessionKey);
            // 先把 session 注册进 registry，再碰任何 package 代码。RegisterSession 只往 _sessions 加
            // 一条并记住 release 闭包，不执行 ACR 代码，提前注册是安全的；好处是从这一刻起，后面
            // 无论哪一步抛都走同一条 Close → CompleteClose → release 清理路径，不会留半成品。
            //
            // 释放闭包的硬要求：**`context.Unload()` 一定执行**。这一步不是"闭包里的最后一步"，
            // 它是收尾本身——没执行的话这个包的程序集不会被卸载（`Unloading` 从不抬起），
            // 而每次重载都会再走一遍这条闭包。
            //
            // 每一步的失败语义分开处理，不是一个 blanket catch：
            //   - ACR 自己的代码（`Stop` / rotation 的 `Dispose` / UI session 的释放）失败 = 这个包
            //     自己的 bug。可恢复：记 Error 后继续放下一步——这些资源本来就得在这里清干净，
            //     一步失败不该连累其余几步；
            //   - 翻译表注销是宿主自己的表（坏文案会让整表重建失败），同样可恢复、同样记 Error；
            //   - `Unload` 不在这条链里排队：放 `finally`。它自己再抛就让它抛出去——那时已经无事可做，
            //     注册表那层会记一条并打 Error（见 `PackageInvocationRegistry.CompleteClose`）。
            _registry.RegisterSession(sessionKey, () =>
            {
                // 每一步各自接住异常：失败的**是什么**要能从日志里认出来（步骤名 + 目录名），
                // 而"继续下一步"和"最后一定 Unload"由结构保证，不靠每个 catch 自己记得。
                void Release(string step, Action action)
                {
                    try { action(); }
                    catch (Exception exception) { CoreLogger.Error($"ACR release step {step} failed for {folderName}; continuing so the ALC still unloads. {exception}"); }
                }

                try
                {
                    if (entry is ICombatRoutinePackageHost lifecycle)
                        Release("lifecycle Stop", lifecycle.Stop);
                    Release("host abilities dispose", () => hostAbilities?.Dispose());
                    Release("translation unregister", () => _localization.UnregisterTranslations(folderName));
                    foreach (var rotation in rotations)
                    {
                        Release("rotation dispose", () => rotation.Frozen.Dispose?.Invoke());
                        Release("rotation delegate clear", () => { rotation.Frozen.ClearDelegates(); rotation.Fluent.ClearDelegates(); });
                    }
                    // 卸载路径上等一次 UI 会话排空：会话内只有一个落盘 future，写循环本身有超时。
#pragma warning disable AEAS0010
                    foreach (var session in uiSessions)
                        Release("ui session dispose", () => session.DisposeAsync().AsTask().GetAwaiter().GetResult());
#pragma warning restore AEAS0010
                    rotations.Clear(); uiSessions.Clear();
                }
                finally
                {
                    context.Unload();
                }
            });
            sessionRegistered = true;

            var assembly = context.LoadManagedFile(assemblyPath);
            _localization.RegisterTranslations(folderName, assembly);
            var packageAttribute = assembly.GetCustomAttributesData().SingleOrDefault(attribute => attribute.AttributeType == typeof(CombatRoutinePackageAttribute));
            string? declaredPackageId = null;
            if (packageAttribute is not null)
            {
                if (packageAttribute.ConstructorArguments.Count >= 1
                    && packageAttribute.ConstructorArguments[0].Value is string packageIdValue
                    && !string.IsNullOrWhiteSpace(packageIdValue))
                {
                    declaredPackageId = packageIdValue;
                }

                // 显式 ABI 版本握手：在构造任何包入口类型前校验契约版本，不兼容立即拒绝并释放 ALC。
                var contractVersion = CombatRoutineContractVersion.Current;
                foreach (var named in packageAttribute.NamedArguments)
                {
                    if (string.Equals(named.MemberName, nameof(CombatRoutinePackageAttribute.ContractVersion), StringComparison.Ordinal)
                        && named.TypedValue.Value is int declaredVersion)
                    {
                        contractVersion = declaredVersion;
                        break;
                    }
                }

                if (contractVersion < CombatRoutineContractVersion.MinSupported
                    || contractVersion > CombatRoutineContractVersion.Current)
                {
                    throw new CandidateException(
                        PackageResultReason.IncompatibleContractVersion,
                        $"Incompatible ContractVersion {contractVersion}: supported range is [{CombatRoutineContractVersion.MinSupported}, {CombatRoutineContractVersion.Current}]");
                }
            }
            var entryTypes = assembly.GetTypes().Where(type => !type.IsAbstract && !type.IsInterface && typeof(IRoutinePackage).IsAssignableFrom(type)).ToArray();
            entry = entryTypes.Length == 1 ? Activator.CreateInstance(entryTypes[0]) as IRoutinePackage : null;
            if (entry is null)
                throw new CandidateException(PackageResultReason.InvalidEntry);
            if (entry is ICombatRoutinePackageHost lifecycle)
            {
                hostAbilities = new(folderName, _commandManager, _chatGui, _toastGui, _pluginInterface, _services);
                lifecycle.Start(hostAbilities);
            }
            var definitions = entry.GetRotations();
            ValidateDefinitions(definitions);
            var loaded = new List<LoadedRotation>(definitions.Count);
            var packageId = entry.PackageId;
            if (string.IsNullOrWhiteSpace(packageId.Value)
                || declaredPackageId is not null && !string.Equals(packageId.Value, declaredPackageId, StringComparison.Ordinal))
                throw new CandidateException(PackageResultReason.InvalidDefinition);
            foreach (var definition in definitions)
            {
                var rotation = entry.CreateRotation(definition.RotationId);
                if (rotation == null)
                    throw new CandidateException(PackageResultReason.InvalidDefinition);
                // Freeze 校验跨引用（hotkey→binding、timeline→mutation/variable）与每个声明的 handler 非空；
                // 任一失败抛 InvalidOperationException，这里统一映射为 InvalidDefinition 整目录回滚。
                FrozenRotation frozen;
                try { frozen = rotation.Freeze(); }
                catch (InvalidOperationException) { throw new CandidateException(PackageResultReason.InvalidDefinition); }
                rotations.Add((rotation, frozen));
                var resolverRegistrations = frozen.Resolvers.ToArray();
                var plans = frozen.Plans.ToArray();
                var namedCommands = frozen.Commands.ToArray();
                ValidateRegistrations(resolverRegistrations, plans, namedCommands);
                var identity = new RotationIdentity(packageId, definition.RotationId);
                var settingsDirectory = ResolveSettingsDirectory(identity);
                Directory.CreateDirectory(settingsDirectory);
                var standalonePanelDescriptors = new StandalonePanelDescriptor[frozen.StandalonePanels.Count];
                for (var panelIdx = 0; panelIdx < frozen.StandalonePanels.Count; panelIdx++)
                {
                    var panel = frozen.StandalonePanels[panelIdx];
                    standalonePanelDescriptors[panelIdx] = new StandalonePanelDescriptor(panel.PanelKey, panel.TitleKey, panel.DefaultOpen, panel.DefaultPoppedOut);
                }
                var uiSession = _uiService.CreateSession(identity, sessionKey, settingsDirectory, frozen.Ui ?? RotationUi.Empty, namedCommands.Select(x => x.Name).ToHashSet(StringComparer.Ordinal), frozen.ActionCatalog, standalonePanelDescriptors);
                uiSessions.Add(uiSession);
                ValidateFacts(frozen.Facts);
                var callbacks = RegisterCallbacks(sessionKey, frozen);
                var factStore = new RotationFactStore(frozen.Facts, _timeline);
                // 不把 frozen.CustomUiTabs 实例传进 RotationMetadata：自定义页签通过 registry 租约回调派发，
                // 避免元数据长期持有旧包 ALC 中的 ICustomUiTab 实例引用阻塞卸载。
                var metadata = new RotationMetadata(identity, definition.Name, definition.Author, definition.SupportedJobs.ToArray(), definition.MinLevel, definition.MaxLevel, definition.Kind, resolverRegistrations, plans, namedCommands, frozen.ActionCatalog);
                // 构造时就把设置值塞进去：OnEnter 可能早于第一帧 RunFrame，那时候读设置不能是空的。
                var proxy = new PackageRotationProxy(_registry, sessionKey, metadata, callbacks, factStore) { SettingsValues = uiSession.ContractSettings };
                loaded.Add(new LoadedRotation(folderName, assemblyPath, proxy, uiSession, identity, sessionKey));
            }
            ValidateDeclaredActions(loaded);
            // 成功路径和失败路径都要留痕：ACR 没加载起来是最常见的"什么都没发生"之一。
            CoreLogger.Info($"ACR package loaded: folder={folderName} rotations=[{string.Join(",", loaded.Select(rotation => rotation.Key))}] entries={loaded.Count} session={sessionKey}");
            // 记录同理：成功也是 outcome，规格要求留的就是 candidate 的 outcome；放在这里而不是
            // 各个调用方，全量重载（ReloadAll）才不会漏。
            AddRecord(folderName, folderPath, assemblyPath, RotationLoadState.Loaded, $"loaded {loaded.Count} definitions", sessionKey, PackageResultReason.None);
            return new PackageSession(sessionKey, assemblyPath, loaded, _registry);
        }
        catch (Exception ex)
        {
            var reason = ex is CandidateException candidate ? candidate.Reason : PackageResultReason.PrepareFailed;
            var detail = ex is CandidateException detailed ? detailed.Detail : reason.ToString();
            if (context != null)
                LastFailedCandidateContext = new WeakReference(context);
            // 统一清理：session 已注册就走完整的 Close 协议。afterDrain 传 null——失败候选从没进过
            // Enter，不该投 Exit——但 release 闭包里的 Stop / Dispose / UnregisterTranslations /
            // UI 释放 / ALC.Unload 一个都不会漏。
            if (sessionRegistered) _registry.Close(sessionKey); else context?.Unload();
            AddRecord(folderName, folderPath, assemblyPath, RotationLoadState.Failed, detail, sessionKey, reason);
            CoreLogger.Error($"RotationManager candidate failed {folderName}: {reason} ({detail}). {ex}");
            return null;
        }
    }


    private void CloseSession(PackageSession session)
    {
        var selected = session.Rotations.FirstOrDefault(rotation => ReferenceEquals(rotation, _currentRotation));
        if (selected != null)
            SetCurrentRotation(null);
        session.Close(() =>
        {
            // revoke/drain 后才能投递 Exit；release callback 最后释放 package roots 和 ALC。
            if (selected != null)
                InvokeLifecycle(selected, PackageCallbackKind.Exit, selected.Rotation.OnExit);
        });
    }

    private PackageCallbackMap RegisterCallbacks(PackageSessionKey sessionKey, FrozenRotation rotation)
    {
        // delegate-first：每个 resolver key / command name / plan key 各注册一个 cell；
        // 三个生命周期时机各一个 cell（作者没声明的时机就是 null），execution-event 仍是单 cell。
        // 所有 cell 的 owner 是本 session。
        var resolvers = new Dictionary<string, CallbackId>(StringComparer.Ordinal);
        foreach (var kv in rotation.ResolverHandlers)
            resolvers[kv.Key] = _registry.Register(sessionKey, PackageCallbackKind.Resolve, kv.Value);
        var commands = new Dictionary<string, CallbackId>(StringComparer.Ordinal);
        foreach (var kv in rotation.CommandHandlers)
            commands[kv.Key] = _registry.Register(sessionKey, PackageCallbackKind.NamedCommand, kv.Value);
        var plans = new Dictionary<string, CallbackId>(StringComparer.Ordinal);
        foreach (var plan in rotation.Plans)
        {
            if (plan.Callback is { } callback)
                plans[plan.Key] = _registry.Register(sessionKey, PackageCallbackKind.PlanStep, callback);
        }
        // 三个时机的 kind 必须与注册的这个 cell 一一对应：PackageInvocationRegistry 用 kind 复核
        // 接线，注册错了不会报错，只会让对应回调静默不派发（Enter/Exit 的 kind 还是关闭期的放行凭据）。
        CallbackId? enter = rotation.Enter is null ? null : _registry.Register(sessionKey, PackageCallbackKind.Enter, rotation.Enter);
        CallbackId? exit = rotation.Exit is null ? null : _registry.Register(sessionKey, PackageCallbackKind.Exit, rotation.Exit);
        CallbackId? update = rotation.Update is null ? null : _registry.Register(sessionKey, PackageCallbackKind.Update, rotation.Update);
        CallbackId? executionEvent = rotation.Events is null ? null : _registry.Register(sessionKey, PackageCallbackKind.ExecutionEvent, rotation.Events);
        CallbackId? targeting = rotation.AoeTargeting is null ? null : _registry.Register(sessionKey, PackageCallbackKind.AoeTargeting, rotation.AoeTargeting);
        CallbackId? mitigation = rotation.Mitigation is null ? null : _registry.Register(sessionKey, PackageCallbackKind.Mitigation, rotation.Mitigation);
        CallbackId? tankBusterMitigation = rotation.TankBusterMitigation is null ? null
            : _registry.Register(sessionKey, PackageCallbackKind.Mitigation, rotation.TankBusterMitigation);
        var customUiTabKeys = new string[rotation.CustomUiTabs.Count];
        Dictionary<string, CallbackId>? customUiTabs = rotation.CustomUiTabs.Count > 0
            ? new Dictionary<string, CallbackId>(rotation.CustomUiTabs.Count, StringComparer.Ordinal)
            : null;
        for (var index = 0; index < rotation.CustomUiTabs.Count; index++)
        {
            var tab = rotation.CustomUiTabs[index];
            customUiTabKeys[index] = tab.TabNameKey;
            Action<ICustomUiTabContext> draw = tab.Draw;
            customUiTabs![tab.TabNameKey] = _registry.Register(sessionKey, PackageCallbackKind.CustomUiTab, draw);
        }
        var standalonePanels = new StandalonePanelDescriptor[rotation.StandalonePanels.Count];
        Dictionary<string, CallbackId>? standalonePanelCallbacks = rotation.StandalonePanels.Count > 0
            ? new Dictionary<string, CallbackId>(rotation.StandalonePanels.Count, StringComparer.Ordinal)
            : null;
        for (var index = 0; index < rotation.StandalonePanels.Count; index++)
        {
            var panel = rotation.StandalonePanels[index];
            standalonePanels[index] = new StandalonePanelDescriptor(panel.PanelKey, panel.TitleKey, panel.DefaultOpen, panel.DefaultPoppedOut);
            Action<IAcrPanelContext> draw = panel.Draw;
            standalonePanelCallbacks![panel.PanelKey] = _registry.Register(sessionKey, PackageCallbackKind.StandalonePanel, draw);
        }
        return new PackageCallbackMap { Resolvers = resolvers, Commands = commands, Plans = plans, Enter = enter, Exit = exit, Update = update,
            ExecutionEvent = executionEvent, AoeTargeting = targeting, Mitigation = mitigation, TankBusterMitigation = tankBusterMitigation,
            IncludePartyTankBusterTargets = rotation.IncludePartyTankBusterTargets,
            CustomUiTabKeys = customUiTabKeys, CustomUiTabs = customUiTabs,
            StandalonePanels = standalonePanels, StandalonePanelCallbacks = standalonePanelCallbacks };
    }

    private static void ValidateDefinitions(IReadOnlyList<RotationInfo> definitions)
    {
        if (definitions is null) throw new CandidateException(PackageResultReason.InvalidDefinition);
        var actual = definitions.Select(item => item.RotationId.Value).Order().ToArray();
        if (definitions.Count == 0 || actual.Any(string.IsNullOrWhiteSpace) || actual.Distinct(StringComparer.Ordinal).Count() != actual.Length || definitions.Any(item => string.IsNullOrWhiteSpace(item.Name) || item.SupportedJobs is null || item.MinLevel < 1 || item.MaxLevel < item.MinLevel))
            throw new CandidateException(PackageResultReason.InvalidDefinition);
    }

    private static void ValidateRegistrations(IReadOnlyList<ResolverRegistration> resolvers, IReadOnlyList<PlanDefinition> plans, IReadOnlyList<Command> commands)
    {
        if (resolvers.Count == 0 || resolvers.Count > ResolverCapacity || plans.Count > PlanCapacity || plans.Sum(item => item.Steps.Count) > PlanStepCapacity || commands.Count > CommandCapacity
            || HasInvalidOrDuplicate(resolvers.Select(item => item.Key)) || HasInvalidOrDuplicate(plans.Select(item => item.Key)) || HasInvalidOrDuplicate(commands.Select(item => item.Name))
            || plans.Any(item => item.Steps.Count == 0 || HasInvalidOrDuplicate(item.Steps.Select(step => step.Key))))
            throw new CandidateException(PackageResultReason.InvalidDefinition);
    }

    // 命名事实：名字必须唯一非空，且总条数在容量内。结构（非空/唯一/kind 合法）在 Contracts 的 Freeze 已经查过一遍，
    // 这里只管容量——按本仓的分层，结构在 Contracts、容量在宿主。
    private static void ValidateFacts(IReadOnlyList<RotationFactDeclaration> facts)
    {
        if (facts.Count > FactCapacity || HasInvalidOrDuplicate(facts.Select(item => item.Name)))
            throw new CandidateException(PackageResultReason.InvalidDefinition);
    }

    private static bool HasInvalidOrDuplicate(IEnumerable<string> keys)
    {
        var values = keys.ToArray();
        return values.Any(string.IsNullOrWhiteSpace) || values.Distinct(StringComparer.Ordinal).Count() != values.Length;
    }

    public static uint[] CollectDeclaredActionIds(IEnumerable<RotationMetadata> rotations)
    {
        // 只收"作者确知的具体动作 id"。Virtual 没有 id；Potion 声明 0 时物品 id 由宿主按用户配置解析，
        // 作者侧同样没有确定 id，故一并滤掉。两者都仍然占条目配额（见 InvalidCatalog 的 entries.Count 检查），
        // 这里少算的只是"同一实体去重"的 id 数，不是容量。
        return rotations.SelectMany(rotation => rotation.ActionCatalog.Entries)
            .Where(entry => entry.Kind is not ActionKind.Virtual)
            .Select(entry => entry.CanonicalId)
            .Where(id => id != 0)
            .Distinct()
            .Order()
            .ToArray();
    }

    private static void ValidateDeclaredActions(IEnumerable<LoadedRotation> rotations)
    {
        var metadata = rotations.Select(rotation => ((PackageRotationProxy)rotation.Rotation).Metadata).ToArray();
        var ids = CollectDeclaredActionIds(metadata);
        if (ids.Length > ActionStateCapacity || metadata.Any(item => InvalidCatalog(item.ActionCatalog) || item.Commands.Count > CommandCapacity))
            throw new CandidateException(PackageResultReason.InvalidDefinition);
    }
    private static bool InvalidCatalog(ActionCatalog catalog)
    {
        var entries = catalog.Entries;
        return entries.Count > ActionStateCapacity || HasInvalidOrDuplicate(entries.Select(item => item.Key.Value))
            // 非 Virtual 条目必须有具体 id——Potion 例外：它声明 0 表示"物品 id 由宿主按用户配置解析"。
            || entries.Any(item => !Enum.IsDefined(item.Kind) || !Enum.IsDefined(item.TargetCompatibility) || item.Kind is not (ActionKind.Virtual or ActionKind.Potion) && item.CanonicalId == 0 || item.Kind == ActionKind.Virtual && item.CanonicalId != 0 || item.Kind is ActionKind.Item or ActionKind.Potion && item.RequiresReplacementResolution)
            // 同一个 CanonicalId 必须描述同一个实体。Potion 的 0 不是真实 id，多个待解析条目之间没有
            // "是不是同一个实体"可言，所以整组跳过，不能被并成一组互相牵连。
            || entries.Where(item => item.Kind != ActionKind.Virtual && item.CanonicalId != 0).GroupBy(item => item.CanonicalId).Any(group => group.Select(item => (item.Kind, item.TargetCompatibility, item.RequiresReplacementResolution)).Distinct().Count() != 1);
    }

    public bool SelectRotation(string folderName, string rotationName) => SelectRotation(rotation => string.Equals(rotation.FolderName, folderName, StringComparison.OrdinalIgnoreCase) && string.Equals(rotation.DisplayName, rotationName, StringComparison.OrdinalIgnoreCase));
    public bool SelectRotationByKey(string key) => SelectRotation(rotation => string.Equals(rotation.Key, key, StringComparison.OrdinalIgnoreCase));
    public bool SelectRotation(Func<LoadedRotation, bool> predicate) { var rotation = Volatile.Read(ref _rotations).FirstOrDefault(predicate); return rotation != null && SelectRotation(rotation, true); }

    private bool SelectRotation(LoadedRotation? rotation, bool persist)
    {
        if (rotation == null)
        {
            SetCurrentRotation(null);
            return false;
        }
        if (ReferenceEquals(rotation, _currentRotation))
            return true;

        // 选择校验：设置读取出错停用的 rotation 不允许再选中，必须重载才能恢复。
        if (rotation.Rotation.Faulted)
        {
            CoreLogger.Warning($"Rotation {rotation.Key} is faulted by a settings read error; selection rejected until reload.");
            return false;
        }
        // 选择校验：职业已知且不匹配时拒绝激活，保证"激活的 rotation 一定支持当前职业"这一宿主不变量。
        var job = _client.CurrentJob;
        if (job is { } current && !SupportsJob(rotation, current))
        {
            CoreLogger.Warning($"Rotation {rotation.Key} does not support current job {current}; selection rejected.");
            return false;
        }
        var previous = _currentRotation;
        // spec: combat-routine-rotation-loading:152 —— Enter fault 使 selection 失败：不选中、不写持久化，并补一次 Exit。
        //
        // 这里**故意没有 try/catch**：作者的异常在 registry 的调用边界就被隔离成结果
        // （`PackageInvocationRegistry.Invoke` 的职责 1，`InvocationResult.Fault`），
        // `PackageRotationProxy.OnEnter` 把它透出来。catch 看起来是道网，实际永远不执行
        // ——除了掩盖"fault 传不出来"这件事之外没有任何作用，所以这里只消费结果分支。
        var entered = rotation.Rotation.OnEnter();
        if (!entered.Succeeded)
        {
            CoreLogger.Warning($"ACR rotation selection failed: key={rotation.Key} folder={rotation.FolderName}; the OnEnter lifecycle callback did not succeed and the rotation was not selected. {entered.FaultDetail}");
            // 清理义务：进不去也要给作者一次退出机会（他可能在 OnEnter 里已经分配了东西）。
            // 这一次 Exit 自己的失败由 `InvokeLifecycle` 记 Warning——不许它顶掉或掩盖上面那条。
            //
            // 这里必须走 `OnExitForFailedSelection`（不是普通 `OnExit`）：作者 fault 的真实形状就是
            // Enter 里抛 `SettingAccessException`（读设置写错），而那个异常恰好是唯一会置 `Faulted`
            // 的一种——走普通那次，faulted 短路会把这次 Exit 整个吃掉，spec 的 "attempt one Exit"
            // 当场落空，而且清理被跳过这件事一个字的痕迹都不留。rotation 照旧停用到重载为止（不动 `_faulted`）。
            InvokeLifecycle(rotation, PackageCallbackKind.Exit, rotation.Rotation.OnExitForFailedSelection);
            return false;
        }
        if (previous != null)
            InvokeLifecycle(previous, PackageCallbackKind.Exit, previous.Rotation.OnExit);
        SetCurrentRotation(rotation);
        if (persist)
            SaveSelectedRotation(rotation.Key);
        CoreLogger.Info($"ACR rotation selected: key={rotation.Key} folder={rotation.FolderName} job={job?.ToString() ?? "<unknown>"} persisted={persist}");
        return true;
    }
    // 挑一个 rotation 顶上（只在当前没有选中时动手）。
    // preferred：关旧之前记下来的身份，重载完尽量选中同一个 rotation。
    // allowCrossFolderFallback：false 表示"只认 preferred 和持久化的选择 key"，挑不到就干脆不选。
    //   单目录重载传这个——点谁重载就只认谁，那个目录坏了就是没有当前 ACR，不该悄悄跳到别的目录去。
    private void RestoreOrSelectFallbackRotation(JobId? job, RotationIdentity? preferred = null, bool allowCrossFolderFallback = true)
    {
        if (_currentRotation != null)
            return;
        // 重载已对这个职业做过选择；下一帧只在职业变化时重新尝试。
        _observedJob = job;
        IEnumerable<LoadedRotation> all = Volatile.Read(ref _rotations);
        // 恢复/回退只在支持当前职业的 rotation 里挑；职业未知（未登录）时不过滤，保持登录前行为不变。
        if (job is { } current)
            all = all.Where(rotation => SupportsJob(rotation, current));
        var candidates = all.ToArray();
        var selected =
            (preferred is { } identity ? candidates.FirstOrDefault(rotation => rotation.Identity == identity) : null)
            ?? candidates.FirstOrDefault(rotation => string.Equals(rotation.Key, _configuration.CombatRoutine.SelectedRotationKey, StringComparison.OrdinalIgnoreCase))
            ?? (allowCrossFolderFallback ? candidates.FirstOrDefault() : null);
        if (selected != null)
            SelectRotation(selected, false);
    }
    private void SetCurrentRotation(LoadedRotation? rotation) { _currentRotation = rotation; _combatRoutineHost.SetCurrentRotation(rotation); _uiService.SetCurrent(rotation?.Ui); }
    private void SaveSelectedRotation(string key) { if (_configuration.CombatRoutine.SelectedRotationKey == key) return; _configuration.CombatRoutine.SelectedRotationKey = key; _configuration.Save(_pluginInterface); }

    // 生命周期通知的统一投递点（退出与释放路径）。
    //
    // 作者回调的异常在 registry 边界已经被隔离成结果，这里只消费结果：失败记一条 Warning，**绝不抛**
    // ——spec 要求 Exit fault 继续 stop/close，抛出会打断调用方的清理顺序（那套顺序是 break-before-make
    // 的一部分，见 `ReloadAll` 与 `CloseSession`）。这里不包 try/catch：`PackageRotationProxy`
    // 根本不抛，包起来也永远不执行。
    private static void InvokeLifecycle(LoadedRotation rotation, PackageCallbackKind kind, Func<LifecycleNoticeResult> callback)
    {
        var result = callback();
        if (result.Succeeded)
            return;
        CoreLogger.Warning($"Rotation lifecycle callback failed ({kind}): {rotation.Key}. {result.FaultDetail}");
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        var current = _currentRotation;
        if (current != null)
            InvokeLifecycle(current, PackageCallbackKind.Exit, current.Rotation.OnExit);
        SetCurrentRotation(null);
        var sessions = Interlocked.Exchange(ref _sessions, EmptySessions);
        Volatile.Write(ref _rotations, []);
        foreach (var session in sessions.Values)
        {
            CloseSession(session);
            if (Path.GetDirectoryName(session.AssemblyPath) is { } sessionFolder)
                AEAssist4.Framework.JobPackCatalog.UnloadFolder(sessionFolder);
        }

        AEAssist4.Framework.JobPackCatalog.UnloadDirectory(AcrRootDirectory);
    }
    // 追加一条诊断记录：构造一份新的、整体换上去（见 `_records` 的注释）。
    // 容量与"挤掉最旧的"语义：上限 200，满了丢最旧的；与"整体替换、不就地改"的发布方式配套。
    private void AddRecord(string folder, string path, string? assembly, RotationLoadState state, string message, PackageSessionKey sessionKey, PackageResultReason reason)
    {
        var records = Volatile.Read(ref _records);
        var kept = records.Length < MaxRecords ? records.Length : MaxRecords - 1;
        var next = new RotationLoadRecord[kept + 1];
        Array.Copy(records, records.Length - kept, next, 0, kept);
        next[kept] = new(folder, path, assembly, state, message, sessionKey, reason);
        Volatile.Write(ref _records, next);
    }

    private const int MaxRecords = 200;
    private string ResolveSettingsDirectory(RotationIdentity identity) => Path.Combine(_pluginInterface.GetPluginConfigDirectory(), "CombatRoutine", "Settings", identity.PackageId.Value, identity.RotationId.Value);
    // 宿主启动时的职业包目录与 `RotationManager` 的 ACR 根统一委托给 `RuntimePathLayout`。
    // 公开它是为了让 Core 的启动链（`CoreEntry`）能装载 `*.jobpack.dll`；装载口径本身没有第二个版本。
    public static string ResolveAcrRootDirectory(IDalamudPluginInterface pluginInterface)
    {
        var directory = pluginInterface.AssemblyLocation.Directory?.FullName
            ?? Path.GetDirectoryName(typeof(RotationManager).Assembly.Location)
            ?? AppContext.BaseDirectory;
        return RuntimePathLayout.ResolveAcrRootDirectory(directory);
    }
    // 内部结构：候选包校验失败的异常载体。
    private sealed class CandidateException(PackageResultReason reason, string? detail = null) : Exception(detail ?? reason.ToString())
    {
        public PackageResultReason Reason { get; } = reason;
        public string Detail { get; } = detail ?? reason.ToString();
    }
    // 内部结构：一个已加载包会话（assembly 路径 + rotations）。
    private sealed class PackageSession(PackageSessionKey sessionKey, string assemblyPath, IReadOnlyList<LoadedRotation> rotations, PackageInvocationRegistry registry) { public PackageSessionKey SessionKey { get; } = sessionKey; public string AssemblyPath { get; } = assemblyPath; public IReadOnlyList<LoadedRotation> Rotations { get; } = rotations; public void Close(Action afterDrain) => registry.Close(SessionKey, afterDrain); }
}
