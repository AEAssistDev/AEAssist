using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Modules;

namespace AEAssist4.CombatRoutine;

// 生命周期**通知**（Enter/Exit）的调用结果。
//
// 为什么不是 `void` + "失败就算成功"：Enter 的 fault 是一条独立的宿主行为（spec: combat-routine-rotation-loading:152
// 要求它使 selection 失败并补一次 Exit），调用方必须拿得到"没进去"这个事实；而"为什么没进去"
// （异常类型 + 原文）必须能出现在那条 Warning 里，否则作者看到的还是"点了没反应"。
// 失败详情由 `PackageInvocationRegistry.Invoke` 随 `InvocationResult.Fault` 交出来。
public readonly record struct LifecycleNoticeResult(
    // 回调是否成功执行；作者没声明这个时机、或 rotation 已被设置故障停用时也为 true（见 FaultDetail 的说明）。
    bool Succeeded,
    // 失败详情（"异常类型: 原文"）；成功时为 null。
    string? FaultDetail)
{
    /// <summary>成功。也用于"没有作者代码要跑"的两种短路：作者没声明该时机、rotation 已被设置故障停用。</summary>
    public static LifecycleNoticeResult Success => new(true, null);
    /// <summary>失败，附作者异常的详情（异常类型 + 原文）。</summary>
    public static LifecycleNoticeResult Faulted(string detail) => new(false, detail);
}

// 调度器消费的宿主侧 rotation 回调面（internal facade，仅 Core 与测试可见）。
// 生产实现是 `PackageRotationProxy`。这不是对外 ABI——ACR 作者只实现 IRoutinePackage + Rotation。
// 除 identity 成员外的行为成员一律提供安全默认实现，便于测试/基准最小化 fake。
//
// **`OnEnter`/`OnExit` 的契约是"不抛，用返回值报失败"**：作者的异常在 `PackageInvocationRegistry.Invoke`
// 的调用边界被隔离成 `InvocationResult.Fault`，实现方把它翻译成 `LifecycleNoticeResult`。
// 调用方（`RotationManager.SelectRotation` / `InvokeLifecycle`）因此只消费结果、不再包 try/catch——
// 留一个"理论上可能抛"的 catch 就是留一条永不执行的失败路径。
public interface IRotationCallbackHost : IDisposable, IAoeTargetingProvider
{
    AoeTargetingDecision IAoeTargetingProvider.SelectAoeTarget(in CombatFrame frame, AoeTargetingContext targets, long epoch) => default;
    bool SupportsMitigation => false;
    MitigationAction? ResolveMitigation(ICombatFrame frame, MitigationRequest request, long epoch) => null;
    bool SupportsTankBusterMitigation => false;
    bool IncludePartyTankBusterTargets => false;
    MitigationAction? ResolveTankBusterMitigation(ICombatFrame frame, MitigationRequest request, long epoch) => null;
    string Name { get; }
    string Author { get; }
    IReadOnlyList<JobId> SupportedJobs => [];
    int MinLevel => 1;
    int MaxLevel => 100;
    string Kind => "Combat";
    IReadOnlyList<ResolverRegistration> ResolverRegistrations => [];
    IReadOnlyList<PlanDefinition> Plans => [];
    IReadOnlyList<Command> NamedCommands => [];
    PackageSessionKey SessionKey => default;
    ActionCatalog ActionCatalog => ActionCatalog.Empty;
    IReadOnlyList<ICustomUiTab> CustomUiTabs => [];
    /// <summary>本 rotation 声明的自定义 UI 页签名称键（按声明顺序；只存纯字符串，不持有包对象引用）。</summary>
    IReadOnlyList<string> CustomUiTabKeys => [];
    /// <summary>在租约与异常限流保护下绘制指定的自定义 UI 页签。</summary>
    void DrawCustomUiTab(string tabNameKey, ICustomUiTabContext context) { }
    /// <summary>本 rotation 声明的独立工具面板元数据（只存纯值与字符串，不持有包对象引用）。</summary>
    IReadOnlyList<StandalonePanelDescriptor> StandalonePanels => [];
    /// <summary>在租约与异常限流保护下绘制指定的独立工具面板。</summary>
    void DrawStandalonePanel(string panelKey, IAcrPanelContext context) { }
    /// <summary>本 rotation 声明的命名事实；时间轴条件按名字读它们。</summary>
    IReadOnlyList<RotationFactDeclaration> FactDeclarations => [];
    /// <summary>本 rotation 当前的命名事实值；时间轴 Tick 时读它。</summary>
    ITimelineFactSource? FactSource => null;
    IReadOnlyDictionary<string, SettingValue>? SettingsValues { get => null; set { } }
    /// <summary>设置读取出错（读了没声明的 key 或类型不符）后置位；置位后宿主不再给这个 rotation 派发回调，重载才能恢复。</summary>
    bool Faulted => false;
    /// <summary>故障详情，供 UI 显示。</summary>
    string? FaultDetail => null;
    ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch);
    PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) => PlanStepResult.Wait;
    NamedCommandResult InvokeNamedCommand(ICombatFrame frame, string commandName, long epoch) => NamedCommandResult.Rejected;
    /// <summary>调用命名命令并传入可选时间轴参数。</summary>
    NamedCommandResult InvokeNamedCommand(ICombatFrame frame, string commandName, long epoch, IReadOnlyDictionary<string, TimelineValue>? arguments)
        => InvokeNamedCommand(frame, commandName, epoch);
    /// <summary>"进入"通知：rotation 被选中时调用一次。失败时返回 <see cref="LifecycleNoticeResult.Faulted"/>，不抛。</summary>
    LifecycleNoticeResult OnEnter() => LifecycleNoticeResult.Success;
    /// <summary>"退出"通知：停手、切职、被替换或会话关闭前调用一次。失败时返回 <see cref="LifecycleNoticeResult.Faulted"/>，不抛。</summary>
    LifecycleNoticeResult OnExit() => LifecycleNoticeResult.Success;
    /// <summary>
    /// "Enter 没成功、selection 失败"之后那一次**补偿 Exit**（spec: combat-routine-rotation-loading:152 的 "SHALL attempt one Exit"）。
    /// 与 <see cref="OnExit"/> 的唯一区别是它**穿透 faulted 短路**：那个短路挡的是"继续给一个已停用的 rotation
    /// 派发回调"，而补偿 Exit 是一次性清理义务——rotation 已经因设置读取出错停用（正是 Enter 自己抛的
    /// <see cref="SettingAccessException"/> 置的位），不穿透就永远不会被投递。
    /// </summary>
    /// <remarks>
    /// 它**故意不是** `OnExit(bool)`：带默认值的参数会让"只重写了 `OnExit()` 的实现"静默失效
    /// （调用 `OnExit(false)` 命中默认实现、绕开重写），那个失手既不报错也没有测试能看见。
    /// 所以覆盖点只有一个：
    /// **`OnExit()`**；这个方法自带具体实现，转发（或穿透短路）由实现方在这里做，
    /// 不要把它改成第二个可重写的虚成员。
    /// </remarks>
    LifecycleNoticeResult OnExitForFailedSelection()
        => OnExit();
    void OnUpdate(ICombatFrame frame, long epoch) { }
    /// <summary>
    /// **一次提交在真正发出去之前被拒**：作者能观测到失败事实。
    ///
    /// <para>
    /// `DecisionSource.Plan` 的失败会直接回灌激活中的 plan（<c>CombatScheduler</c> 的
    /// <c>_plan.ActivePlan?.Fail(...)</c>）；**resolver 来源的提交**（AI 包绝大部分动作）
    /// 被 <c>ValidateLive</c> 挡回时没有那条回路，作者只能靠这个回调才知道。
    /// </para>
    /// <para>
    /// <b>它与 <see cref="OnExecutionEvent"/> 不是一件事</b>：那条边说的是已经提交出去了、
    /// 随后有过一个执行事件；这条说的是**从来没提交出去**。没有这个观测面时，
    /// "我以为打了、其实被宿主挡了"在读数上与"打了但没命中"完全同形。
    /// </para>
    /// <para>
    /// 默认空实现：既有包不改也照常工作。它是**只读通知**，作者不能在里改决策
    /// （此时这一帧已经过去了）。
    /// </para>
    /// </summary>
    /// <param name="actionKey">被拒的动作声明键。</param>
    /// <param name="errorCode">宿主给出的拒绝码（`ValidateLive` / 请求门 / 冻结失败等）。</param>
    /// <param name="frame">当帧；只在本次回调内有效。</param>
    void OnSubmissionFailed(ActionCatalogKey actionKey, AEAssist4.CombatRoutine.Contracts.ErrorCode errorCode, ICombatFrame frame) { }    void OnExecutionEvent(ExecutionEvent executionEvent, ICombatFrame frame) { }
}
