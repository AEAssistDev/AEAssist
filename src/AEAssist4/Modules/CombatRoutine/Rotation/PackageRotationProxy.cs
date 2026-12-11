using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;

namespace AEAssist4.CombatRoutine;

// 生产 delegate-first 回调的宿主侧 rotation 适配器：直接把 Contracts 帧按回调映射分派给 resolver/plan/command/lifecycle/event。
// 帧本身就是 Contracts 类型，无需任何拷贝转换；回调失败由 PackageInvocationRegistry.Invoke 边界隔离成失败结果，
// 本类直接返回各自托底值，不向调用方抛异常。
//
// **生命周期通知（Enter/Exit）是那条"托底值"规则的例外**：它们把调用结果交回调用方——"作者的 OnEnter
// 炸了"是宿主必须据以让 selection 失败的事实（spec: combat-routine-rotation-loading:152），
// 而那条 Warning 还要写出异常类型与原文，一个 bool 表达不了这些。
//
// 另一个例外是设置读取出错（SettingAccessException）：那是作者写错了 key 或 reader，静默吞掉会表现为
// "开关点了没反应"，很难查。这类错误会把本 rotation 标成 Faulted，之后所有回调直接短路，
// 由 RotationManager 停掉它并提示作者重载。
//
// 这条短路有**唯一一个例外**：selection 失败之后那次**补偿 Exit**（`OnExitForFailedSelection`）。
// 它是唯一一次穿透——理由是那个 Failed selection 的成因往往就是这个 fault 本身，而 spec 要求
// "Enter fault 使 selection 失败并尝试一次 Exit"（`openspec/specs/combat-routine-rotation-loading/spec.md:152`）。
// 不穿透的后果是短路按"成功"返回，调用方分不出"没投递"和"投递成功"，清理被跳过且不留日志。
public sealed class PackageRotationProxy : IRotationCallbackHost
{
    private readonly PackageInvocationRegistry _registry;
    private readonly PackageSessionKey _sessionKey;
    private readonly PackageCallbackMap _callbacks;
    private readonly IReadOnlyList<ResolverRegistration> _resolverRegistrations;
    private readonly RotationFactStore _facts;
    private bool _faulted;
    private readonly FrameView _targetingFrame = new();
    private string? _faultDetail;

    public PackageRotationProxy(PackageInvocationRegistry registry, PackageSessionKey sessionKey, RotationMetadata metadata, PackageCallbackMap callbacks, RotationFactStore facts)
    {
        _registry = registry;
        _sessionKey = sessionKey;
        Metadata = metadata;
        _callbacks = callbacks;
        _resolverRegistrations = metadata.ResolverRegistrations;
        _facts = facts;
    }

    public RotationMetadata Metadata { get; }
    public string Name => Metadata.Name;
    public string Author => Metadata.Author;
    public IReadOnlyList<JobId> SupportedJobs => Metadata.SupportedJobs;
    public int MinLevel => Metadata.MinLevel;
    public int MaxLevel => Metadata.MaxLevel;
    public string Kind => Metadata.Kind;
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => _resolverRegistrations;
    public IReadOnlyList<PlanDefinition> Plans => Metadata.Plans;
    public IReadOnlyList<Command> NamedCommands => Metadata.Commands;
    public PackageSessionKey SessionKey => _sessionKey;
    public ActionCatalog ActionCatalog => Metadata.ActionCatalog;
    public IReadOnlyList<ICustomUiTab> CustomUiTabs => Metadata.CustomUiTabs;
    public IReadOnlyList<string> CustomUiTabKeys => _callbacks.CustomUiTabKeys;
    public IReadOnlyList<StandalonePanelDescriptor> StandalonePanels => _callbacks.StandalonePanels;
    public IReadOnlyList<RotationFactDeclaration> FactDeclarations => _facts.Declarations;
    public ITimelineFactSource? FactSource => _facts;
    public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }
    public bool Faulted => Volatile.Read(ref _faulted);
    public string? FaultDetail => _faultDetail;

    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        // delegate-first：按 resolverKey 查表找到该声明的 handler cell；未命中或回调失败一律 NoDecision。
        if (Faulted || !_callbacks.Resolvers.TryGetValue(resolverKey, out var id))
            return ResolverResult.NoDecision;
        var state = (Frame: frame, Context: new ResolverContext(epoch, Invocation(InvocationKind.Resolver, resolverKey), SettingsValues, _facts));
        var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.Resolve, in state,
            static (callback, s) => ((ResolverCallback)callback)(s.Frame, s.Context));
        Observe(result);
        return result.Succeeded ? result.Value : ResolverResult.NoDecision;
    }

    public bool SupportsMitigation => !Faulted && _callbacks.Mitigation is not null;
    public bool SupportsTankBusterMitigation => !Faulted && _callbacks.TankBusterMitigation is not null;
    public bool IncludePartyTankBusterTargets => _callbacks.IncludePartyTankBusterTargets;

    public MitigationAction? ResolveMitigation(ICombatFrame frame, MitigationRequest request, long epoch)
        => ResolveMitigation(frame, request, epoch, _callbacks.Mitigation, "mitigation");

    public MitigationAction? ResolveTankBusterMitigation(ICombatFrame frame, MitigationRequest request, long epoch)
        => ResolveMitigation(frame, request, epoch, _callbacks.TankBusterMitigation, "tank-buster-mitigation");

    private MitigationAction? ResolveMitigation(ICombatFrame frame, MitigationRequest request, long epoch, CallbackId? callbackId, string source)
    {
        if (Faulted || callbackId is not { } id)
            return null;
        var state = (Frame: frame, Context: new ResolverContext(epoch, Invocation(InvocationKind.Resolver, source), SettingsValues, _facts), Request: request);
        var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.Mitigation, in state,
            static (callback, s) => ((MitigationCallback)callback)(s.Frame, s.Context, s.Request));
        Observe(result);
        return result.Succeeded ? result.Value : null;
    }

    public AoeTargetingDecision SelectAoeTarget(in CombatFrame frame, AoeTargetingContext targets, long epoch)
    {
        if (Faulted || _callbacks.AoeTargeting is not { } id)
            return default;
        _targetingFrame.Update(frame);
        try
        {
            var state = (Frame: (ICombatFrame)_targetingFrame, Context: new ResolverContext(epoch, Invocation(InvocationKind.Resolver, "aoe-targeting"), SettingsValues), Targets: targets);
            var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.AoeTargeting, in state,
                static (callback, s) => ((AoeTargetingCallback)callback)(s.Frame, s.Context, s.Targets));
            Observe(result);
            return result.Succeeded ? result.Value : default;
        }
        finally
        {
            _targetingFrame.Update(default);
        }
    }

    public NamedCommandResult InvokeNamedCommand(ICombatFrame frame, string commandName, long epoch)
        => InvokeNamedCommand(frame, commandName, epoch, null);

    public NamedCommandResult InvokeNamedCommand(ICombatFrame frame, string commandName, long epoch, IReadOnlyDictionary<string, TimelineValue>? arguments)
    {
        // 未命中表示无此 command；回调失败保守 Rejected。
        if (Faulted || !_callbacks.Commands.TryGetValue(commandName, out var id))
            return NamedCommandResult.Rejected;
        var state = (Frame: frame, Context: new NamedCommandContext(epoch, Invocation(InvocationKind.NamedCommand, commandName), SettingsValues, _facts, arguments));
        var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.NamedCommand, in state,
            static (callback, s) => ((NamedCommandCallback)callback)(s.Frame, s.Context));
        Observe(result);
        return result.Succeeded ? result.Value : NamedCommandResult.Rejected;
    }

    public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
    {
        // 未命中或回调失败视为 callback 故障 Abort。
        if (Faulted || !_callbacks.Plans.TryGetValue(invocation.PlanKey, out var id))
            return PlanStepResult.Abort(PlanAbortReason.CallbackFault);
        var state = (Frame: frame, Context: new PlanContext(epoch, Invocation(InvocationKind.PlanStep, $"{invocation.PlanKey}:{invocation.StepKey}"), invocation.ActivationId, invocation.StepKey, invocation.PreviousOutcome, invocation.RetryCount, SettingsValues, _facts));
        var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.PlanStep, in state,
            static (callback, s) => ((PlanStepCallback)callback)(s.Frame, s.Context));
        Observe(result);
        return result.Succeeded ? result.Value : PlanStepResult.Abort(PlanAbortReason.CallbackFault);
    }

    // Invocation 的 key 是诊断身份的一部分，必须与拆分前逐字一致（"Enter"/"Exit"/"update"），
    // 别改成 nameof(OnEnter) 之类——那会让历史诊断对不上。
    // 返回结果而不是 `void`：Enter 的 fault 是宿主的一条独立行为（selection 失败 + 补一次 Exit），
    // 调用方必须拿得到它，否则 `RotationManager` 里那条 catch 又变成死代码。
    public LifecycleNoticeResult OnEnter() => InvokeNotice(_callbacks.Enter, PackageCallbackKind.Enter, "Enter");
    public LifecycleNoticeResult OnExit() => InvokeNotice(_callbacks.Exit, PackageCallbackKind.Exit, "Exit");
    // 补偿 Exit（selection 失败之后那次）穿透 faulted 短路，理由写在 `InvokeNotice` 与
    // `IRotationCallbackHost.OnExitForFailedSelection` 上；它是这条短路唯一的例外。
    public LifecycleNoticeResult OnExitForFailedSelection() => InvokeNotice(_callbacks.Exit, PackageCallbackKind.Exit, "Exit", attemptEvenWhenFaulted: true);

    public void OnUpdate(ICombatFrame frame, long epoch)
    {
        if (Faulted || _callbacks.Update is not { } updateId) return;
        var state = (Frame: frame, Context: new LifecycleContext(epoch, Invocation(InvocationKind.Update, "update"), SettingsValues, _facts));
        var result = _registry.Invoke(updateId, _sessionKey, PackageCallbackKind.Update, in state, static (callback, s) =>
        {
            ((LifecycleUpdateCallback)callback)(s.Frame, s.Context);
            return 0;
        });
        Observe(result);
        // 失败已被 registry 边界吞掉；Update 每帧继续尝试，不因异常停用。
    }

    public void OnExecutionEvent(ExecutionEvent executionEvent, ICombatFrame frame)
    {
        if (Faulted || _callbacks.ExecutionEvent is not { } eventId) return;
        var state = (Event: executionEvent, Frame: frame, Context: new ExecutionEventContext(executionEvent.AttemptId?.Epoch ?? 0, Invocation(InvocationKind.ExecutionEvent, "execution-event"), SettingsValues, _facts));
        var result = _registry.Invoke(eventId, _sessionKey, PackageCallbackKind.ExecutionEvent, in state, static (callback, s) =>
        {
            ((ExecutionEventCallback)callback)(s.Event, s.Frame, s.Context);
            return 0;
        });
        Observe(result);
    }

    public void DrawCustomUiTab(string tabNameKey, ICustomUiTabContext context)
    {
        if (Faulted || _callbacks.CustomUiTabs is null || !_callbacks.CustomUiTabs.TryGetValue(tabNameKey, out var id))
            return;
        var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.CustomUiTab, in context, static (callback, ctx) =>
        {
            ((Action<ICustomUiTabContext>)callback)(ctx);
            return 0;
        });
        Observe(result);
    }

    public void DrawStandalonePanel(string panelKey, IAcrPanelContext context)
    {
        if (Faulted || _callbacks.StandalonePanelCallbacks is null || !_callbacks.StandalonePanelCallbacks.TryGetValue(panelKey, out var id))
            return;
        var result = _registry.Invoke(id, _sessionKey, PackageCallbackKind.StandalonePanel, in context, static (callback, ctx) =>
        {
            ((Action<IAcrPanelContext>)callback)(ctx);
            return 0;
        });
        Observe(result);
    }

    public void Dispose() { }

    // 设置读取出错的处理：把 rotation 标成故障并记一条 Error。只置位一次，避免每帧刷屏。
    private void Observe<T>(InvocationResult<T> result)
    {
        if (result.Reason != PackageResultReason.SettingFault || Interlocked.Exchange(ref _faulted, true))
            return;
        // 异常原文与结果一起回来（`InvocationResult.Fault`），不再回头去 `Diagnostics` 里按
        // `SettingFault:` 前缀捞最近一条——那条路依赖一个字符串前缀，缓冲里挤进别的条目就捞错。
        _faultDetail = result.Fault is { } fault ? fault.Message : "SettingFault";
        CoreLogger.Error($"ACR {Metadata.Identity} failed to read a setting; the rotation is disabled until reload. {_faultDetail}");
    }

    // 通知期没有帧内 epoch，context 的 ExecutionEpoch 固定为 0（与拆分前逐字一致）。
    private LifecycleNoticeResult InvokeNotice(CallbackId? id, PackageCallbackKind kind, string key, bool attemptEvenWhenFaulted = false)
    {
        // 两种短路按"成功"返回，因为这两种情况都没有作者的代码执行、也就不存在"这次通知失败了"：
        //   - rotation 已被设置读取出错停用（`Faulted`）：后续回调一律短路是**预期行为**，
        //     把它报成失败会让关闭路径对每个已停用的 rotation 都告警一次；
        //   - 作者没声明这个时机（cell 为 null）。
        //
        // 唯一的例外是**补偿 Exit**（`attemptEvenWhenFaulted`，只由 `OnExitForFailedSelection` 传 true）：
        // 那种 failure 恰恰是 Enter 自己抛 `SettingAccessException` 置的 `Faulted`，
        // 于是"短路"会把 spec 要求的那次 Exit 投递整个吃掉，作者看不到任何清理被跳过的痕迹。
        // 这里只放行**这一次**投递——`_faulted` 不清，rotation 照旧停用到重载为止。
        if (id is not { } callbackId || (Faulted && !attemptEvenWhenFaulted))
            return LifecycleNoticeResult.Success;
        var context = new LifecycleContext(0, Invocation(InvocationKind.Lifecycle, key), SettingsValues, _facts);
        var result = _registry.Invoke(callbackId, _sessionKey, kind, in context, static (callback, ctx) =>
        {
            ((LifecycleNoticeCallback)callback)(ctx);
            return 0;
        });
        Observe(result);
        return result.Succeeded ? LifecycleNoticeResult.Success : LifecycleNoticeResult.Faulted(DescribeFault(result));
    }

    // 失败详情："异常类型: 原文"。拿不到异常时（如 lease 被拒——那种情况根本没跑作者代码）退回原因枚举名。
    private static string DescribeFault<T>(InvocationResult<T> result) =>
        result.Fault is { } fault ? $"{fault.GetType().Name}: {fault.Message}" : result.Reason.ToString();

    private InvocationIdentity Invocation(InvocationKind kind, string key) => new(Metadata.Identity, kind, key);
}

/// <summary>
/// delegate-first 回调映射：每个 resolver key / command name / plan key 各有自己的 registry cell；
/// 三个生命周期时机各占一个 cell（作者没声明那个时机就是 null），execution-event 仍是单 cell。
/// 由 RotationManager.RegisterCallbacks 构造，PackageRotationProxy 消费。
/// </summary>
public sealed class PackageCallbackMap
{
    public CallbackId? AoeTargeting { get; init; }
    public CallbackId? Mitigation { get; init; }
    public CallbackId? TankBusterMitigation { get; init; }
    public bool IncludePartyTankBusterTargets { get; init; }
    public required Dictionary<string, CallbackId> Resolvers { get; init; }
    public required Dictionary<string, CallbackId> Commands { get; init; }
    public required Dictionary<string, CallbackId> Plans { get; init; }
    /// <summary>"进入"通知 cell；作者没声明 OnEnter 时为 null。</summary>
    public CallbackId? Enter { get; init; }
    /// <summary>"退出"通知 cell；作者没声明 OnExit 时为 null。它是关闭阶段唯一被放行的 cell。</summary>
    public CallbackId? Exit { get; init; }
    /// <summary>每帧更新 cell；作者没声明 OnUpdate 时为 null。</summary>
    public CallbackId? Update { get; init; }
    public CallbackId? ExecutionEvent { get; init; }
    /// <summary>自定义 UI 页签名称键（声明顺序；纯字符串，不持有包对象引用）。</summary>
    public IReadOnlyList<string> CustomUiTabKeys { get; init; } = [];
    /// <summary>自定义 UI 页签绘制 cell 映射。</summary>
    public Dictionary<string, CallbackId>? CustomUiTabs { get; init; }
    /// <summary>独立工具面板元数据（声明顺序；纯值与字符串，不持有包对象引用）。</summary>
    public IReadOnlyList<StandalonePanelDescriptor> StandalonePanels { get; init; } = [];
    /// <summary>独立工具面板绘制 cell 映射。</summary>
    public Dictionary<string, CallbackId>? StandalonePanelCallbacks { get; init; }
}
