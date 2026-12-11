using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;

namespace AEAssist4.CombatRoutine;

// delegate-first 回调的宿主侧适配器：在边界将异常隔离为托底值，不向调度器抛异常。
// 生命周期通知返回 LifecycleNoticeResult 以传递 Enter/Exit 异常；SettingAccessException 会置位 Faulted 短路后续回调
// （仅 selection 失败后的补偿 Exit 经 OnExitForFailedSelection 穿透一次）。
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

    // Invocation key 须保持固定字面量（"Enter"/"Exit"/"update"），与诊断身份对齐。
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
    // 异常原文直接从 InvocationResult.Fault 读取，不依赖诊断缓冲。
        _faultDetail = result.Fault is { } fault ? fault.Message : "SettingFault";
        CoreLogger.Error($"ACR {Metadata.Identity} failed to read a setting; the rotation is disabled until reload. {_faultDetail}");
    }

    // 通知期无帧内 epoch，ExecutionEpoch 固定为 0。
    private LifecycleNoticeResult InvokeNotice(CallbackId? id, PackageCallbackKind kind, string key, bool attemptEvenWhenFaulted = false)
    {
        // 未声明回调或已 Faulted 短路时按成功返回（补偿 Exit 经 attemptEvenWhenFaulted 穿透一次，不清 _faulted）。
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
