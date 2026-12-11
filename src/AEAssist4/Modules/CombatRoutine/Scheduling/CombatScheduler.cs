using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.Log;
using AEAssist4.Actions;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;
// 逐类型别名而非整个命名空间 using：后者会把 MemApi 的 ActionKind 引进来，与契约侧同名枚举冲突。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;
using IMemApiAction = AEAssist4.Framework.MemApi.IMemApiAction;
using ManualActionPress = AEAssist4.Framework.MemApi.ManualActionPress;

namespace AEAssist4.CombatRoutine;

// 战斗调度核心：resolver/计划/优先级请求/实用动作汇入同一调度器，帧内至多一次成功动作提交。
// 只做编排；Plan 协调、优先级请求、resolver 目录、lane 执行、attempt 记账与诊断各自独立成件。
public sealed class CombatScheduler
{
    public const float ActionQueueWindowMs = 500;
    // attempt 的确认窗口：动作等服务器回包 3 秒；道具/药水没有动作事件可等，
    // 等的是"道具自己的复唱起转"，1.5 秒还没动静就是这一口没喝成。
    private const long ActionAttemptWindowMs = 3_000;
    private const long ItemAttemptWindowMs = 1_500;
    // 倒计时走进最后一刻就算"到点"：真机的 `CountdownRemainingMs` 是毫秒读数，最后一帧读到的
    // 常是几百毫秒；判据宽到 250ms 是为了不因一帧抖动错过开怪那一发。
    private const long PullLeadMs = 250;
    // 倒计时事实消失时，"上一次读到的值还够不够近"的容忍：60fps 下最后一秒会被帧间隔整个跳过
    // （读到 349ms → 下一帧直接 null）。**只认"刚才已经快到点"**，中途取消（8 秒时消失）不开窗。
    private const long PullReacquireMs = 2_000;
    // 开怪窗口的长度：第一发要落到服务器、服务器再把 `InCombat` 翻成 true。够长但不无限——
    // 倒计时取消或拉怪失败时，ACR 必须回到"战斗外不出手"。
    private const long PullWindowMs = 3_000;
    private const int AttemptCapacity = 64;
    private const int ExecutionHistoryCapacity = 64;
    private readonly AttemptLedger _attempts;
    private readonly ResolverLaneRunner _resolvers;
    // 包侧回调共用的帧视图。调度器手里是具体 CombatFrame 结构体，而回调形参是 ICombatFrame——
    // 每传一次就装箱一个八百多字节的帧，而 resolver 每帧要问几十次。每帧就地改写这一个实例，
    // 见 Scheduling/FrameView.cs。
    private readonly FrameView _callbackFrame;
    // 状态变化回调每帧要交给 ledger 三次（关联/道具确认/超时）。方法组每转一次都会分配一个委托，
    // 缓存成字段，稳态帧才真的是零分配。
    private readonly AttemptTransitioned _onAttemptTransition;
    private readonly SchedulerDiagnostics _diagnostics;
    private readonly PlanCoordinator _plan;
    private readonly PriorityRequestFacade _priority = new();
    private readonly ManualActionQueue _manualActions = new();
    private readonly IMemApiAction? _actions;
    private readonly IncomingDamageMitigation? _mitigation;
    private readonly CombatRoutineSettings? _settings;
    private readonly FrameworkActionDecision? _frameworkActionDecision;
    private readonly DutyActionAutomation? _dutyActions;
    private readonly Func<uint, bool> _hasSubmittedAction;
    private long _epoch = 1;
    private long _executingFrame = long.MinValue;
    // 最后一次已知的帧时间；`LastFrame` 是完整包侧视图，这里只留时间戳，供帧外的
    // 暂停/停止/卸载/换 scope 使用。首帧之前为 0，表示还没有过任何一帧。
    private long _lastFrameMs;
    private bool _submittedThisFrame;
    private bool _stopped;
    /// <summary>开怪窗口还剩多少毫秒（0 = 没开）。诊断心跳与离线用例读这一个读数。</summary>
    internal long PullWindowRemainingMs => Math.Max(0, _pullWindowUntilMs - _lastFrameMs);
    private bool _entered;
    private long? _pausedAt;
    private uint? _observedTerritory;
    private ulong? _observedRuntimeSession;
    private JobId? _observedJob;
    // 倒计时归零后的开怪窗口结束时刻（帧时间轴）。倒计时归零到第一发落地之间 InCombat 仍为 false，
    // 未声明 opener 的 ACR 靠这个窗口在战斗外出手。
    private long _pullWindowUntilMs;
    // 上一帧看到的倒计时剩余（null = 这一刻没有倒计时）。只用来识别"倒计时从最后一秒内消失"。
    private long? _lastCountdownMs;
    // 结算上下文：状态变化回调需要时间戳/rotation/投递帧，逐帧传入。时间戳总有（detach 取 `_lastFrameMs`），
    // 帧体只在有活包可投递时存在，`OnAttemptTransition` 判空后再投递。
    private long _settleAtMs;
    private IRotationCallbackHost? _settleRotation;
    private CombatFrame? _settleFrame;
    private bool _settleDeliver;


    public CombatScheduler(bool diagnosticsEnabled = true) : this(diagnosticsEnabled, null) { }

    private CombatScheduler(bool diagnosticsEnabled, IMemApiAction? actions)
    {
        _actions = actions;
        _callbackFrame = new(actions);
        _diagnostics = new(diagnosticsEnabled);
        _plan = new(_diagnostics);
        _resolvers = new(_plan, _diagnostics);
        _onAttemptTransition = OnAttemptTransition;
        _attempts = new(AttemptCapacity, ExecutionHistoryCapacity, _diagnostics.Enabled ? _diagnostics.Record : null);
        _hasSubmittedAction = _attempts.HasSubmittedAction;
    }

    internal CombatScheduler(CombatRoutineSettings settings, Func<IReadOnlySet<uint>?>? aoeActions,
        bool diagnosticsEnabled = true, FrameworkActionDecision? frameworkActionDecision = null,
        Func<IReadOnlySet<uint>?>? tankBusterActions = null, DamageMarkerTracker? damageMarkers = null,
        IMemApiAction? actions = null, DutyActionAutomation? dutyActions = null)
        : this(diagnosticsEnabled, actions)
    {
        _settings = settings;
        _mitigation = new(aoeActions, tankBusterActions, damageMarkers);
        _frameworkActionDecision = frameworkActionDecision;
        _dutyActions = dutyActions;
    }

    public long Epoch => _epoch;
    public IReadOnlyList<ActionAttempt> Attempts => _attempts.Attempts;
    // 累计提交数（单调）。`Attempts.Count` 有容量上限会停在 64，别拿它当"提交了多少发"。
    public long SubmittedCount => _attempts.SubmittedCount;
    public IReadOnlyList<string> Diagnostics => _diagnostics.Diagnostics;

    // 最近一次裁决寄存器组的快照。门控关闭时为空，`DiagnosticsEnabled` 用于区分"门控关着"与"没有裁决"。
    public DebugVerdictSnapshot Verdicts => _diagnostics.Verdicts;
    public PlanState PlanState => _plan.State;
    public PlanAbortReason PlanAbortReason => _plan.AbortReason;
    public PlanActivationSnapshot? ActivePlanSnapshot => _plan.Snapshot;
    // 激活中 plan 的历史条目序号（无 plan 时为 0）。`Interrupt` 不改状态，快照标量看不出，只能靠序号。
    internal long ActivePlanTransitionSequence => _plan.ActivePlan?.TransitionSequence ?? 0;
    // 激活中 plan 的进展序号（无 plan 时为 0）：只在真有进展的状态变化上 +1，
    // `Waited` 与 `ExecuteSelected` 不算。用于断言探测器的报出频率。
    internal long ActivePlanProgressSequence => _plan.ActivePlan?.ProgressSequence ?? 0;
    public ExecutionWindow LastWindow { get; private set; }
    public PriorityRequestHistory PriorityRequestHistory => _priority.History;
    public ContractExecutionResult LastResult { get; private set; }

    // 最近一次包侧视图对应的帧（含窗口与两份历史），供帧间命名流程（UI/热键/timeline 触发）复用。
    public CombatFrame LastFrame { get; private set; }

    // 最近一帧的宿主状态（GCD/动画锁/周期号/weave 上限），供调试投影查询。
    // 调试 RPC 读到的是上一帧结束时的状态：排空优先级 0、帧协调器 5，`PackageView` 只在协调器内改写。
    public ExecutionHostState LastHostState { get; private set; }

    // 只给测试与 Benchmark 用：生产路径的 plan 来自 InstallPublication（跟着 rotation 一起装载）。
    public void RegisterPlans(IEnumerable<PlanDefinition> plans) => _plan.RegisterPlans(plans);

    public void InstallPublication(IRotationCallbackHost rotation)
    {
        var plans = rotation.Plans.ToArray();
        var namedCommands = rotation.NamedCommands.ToArray();
        ValidateUnique(plans.Select(item => item.Key), "plan key");
        ValidateUnique(namedCommands.Select(item => item.Name), "named command name");

        // 新 publication 不能继承旧包的 resolver、计划或已提交动作，避免旧 ALC 被 scheduler 持有。
        UnloadPublication();
        _priority.Session = rotation.SessionKey;
        _plan.Install(plans);
        _priority.InstallCommands(namedCommands.Select(item => item.Name));
    }

    public void UnloadPublication()
    {
        _manualActions.Reset();
        // 先使所有未确认 attempt 终止，再删除全部旧包 callback 可达的调度状态。
        BeginDetachedSettlement();
        _attempts.CancelSubmitted(_onAttemptTransition);
        // 时间一律取自帧，不引入第二个时钟：同一队列里 request 的 CreatedAtMs/ExpiresAtMs 都是
        // frame.Header.SampledAtMs（见 SubmitPriorityRequest），最终时刻时间戳必须落在同一时间轴上。
        _priority.UnloadPublication(PriorityRequestHistoryState.Cancelled, ContractErrorCode.StaleSession, LastFrame.Header.SampledAtMs);
        _resolvers.Reset();
        _attempts.Reset();
        _plan.Reset();
        _mitigation?.Reset();
        _frameworkActionDecision?.Reset();
        _dutyActions?.Reset();
        _observedTerritory = null;
        _observedRuntimeSession = null;
        _observedJob = null;
        _pullWindowUntilMs = 0;
        _lastCountdownMs = null;
        _diagnostics.ResetGates();
        _epoch++;
    }

    public PriorityRequestResult SubmitPriorityRequest(PriorityRequestTemplate template, PackageSessionKey ownerSession, long epoch, InvocationIdentity source, CombatFrame frame, IActionExecutionHost host, IRotationCallbackHost rotation)
    {
        var result = SubmitPriorityRequestCore(template, ownerSession, epoch, source, frame, host, rotation);
        // 只在没被接受时报。包在这里的入口很多（热键、时间轴、命名命令、resolver），返回点有七八处，
        // 所以包一层比逐处插桩可靠（细节见 SchedulerDiagnostics.LogRequestRejected）。
        _diagnostics.LogRequestRejected(template.SourceKey, template.ActionKey.Value, result.Outcome, result.Reason, frame.Header.SampledAtMs);

        return result;
    }

    // 这里只管两件帧管线级别的事：是否已停止、epoch（会话纪元）是否还对上。
    // 会话身份、模板、动作目录、容量这些校验都在门面里。
    private PriorityRequestResult SubmitPriorityRequestCore(PriorityRequestTemplate template, PackageSessionKey ownerSession, long epoch, InvocationIdentity source, CombatFrame frame, IActionExecutionHost host, IRotationCallbackHost rotation)
    {
        if (_stopped) return new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
        if (!ReferenceEquals(rotation, _resolvers.Owner) && _priority.Session != rotation.SessionKey)
            _priority.Session = rotation.SessionKey;
        if (epoch != _epoch)
            return new(PriorityRequestSubmitOutcome.Rejected, null, PriorityRequestReason.StaleSession);
        return _priority.SubmitCore(template, ownerSession, epoch, source, ApplyActionToggles(frame), host, rotation);
    }

    internal PriorityRequestResult CancelPriorityRequest(RequestId requestId, PackageSessionKey ownerSession, long nowMs)
        => _priority.Cancel(requestId, ownerSession, nowMs);

    public NamedCommandResult InvokeNamedCommand(string name, CombatFrame frame, IRotationCallbackHost rotation)
        => InvokeNamedCommand(name, frame, rotation, null);

    public NamedCommandResult InvokeNamedCommand(string name, CombatFrame frame, IRotationCallbackHost rotation, IReadOnlyDictionary<string, TimelineValue>? arguments)
    {
        if (_stopped || !_priority.HasCommand(name)) return NamedCommandResult.Rejected;
        // 这条路径在帧外被调（ImGui 按钮 / 热键），手里的 frame 是 LastFrame；先刷新共用视图再派发。
        PackageView(frame);
        var result = rotation.InvokeNamedCommand(_callbackFrame, name, _epoch, arguments);
        // Execute 原样返回，由调用方（CombatRoutineService）包装成 forced 请求——包装要用到会话身份，
        // 那是调用方手里才有的东西。Rejected 以外的结果都算"命令跑过了"。
        if (result.Outcome != NamedCommandOutcome.RequestPlan) return result;
        return RequestPlan(result.PlanRequest) == PlanRequestResult.Accepted ? result : NamedCommandResult.Rejected;
    }

    // 帧外入口（命名命令）：用"最后一次已知的帧时间"。热键请求一次 plan 只在按键那一帧发生，
    // 不是每帧路径，所以这个时间不需要更精确；节流判据本身是 500ms 量级的。
    public PlanRequestResult RequestPlan(PlanRequest request)
        => _stopped ? PlanRequestResult.Closing : _plan.Request(request, _lastFrameMs);

    public ContractExecutionResult RequestUtility(ActionIntent intent)
    {
        if (_stopped || _priority.PendingUtility != null) return ContractExecutionResult.Error(ContractErrorCode.CapabilityDenied);
        _priority.PendingUtility = intent;
        return new(true, ContractErrorCode.None, null);
    }

    public void SetPaused(bool paused, long nowMs)
    {
        if (paused)
        {
            _manualActions.Reset();
            _pausedAt ??= nowMs;
        }
        else if (_pausedAt is { } started)
        {
            _plan.ActivePlan?.Resume(nowMs, nowMs - started);
            _pausedAt = null;
        }
    }

    // 仅供测试/离线使用：使用 LastFrame 结算。
    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _manualActions.Reset();
        BeginDetachedSettlement();
        _attempts.CancelSubmitted(_onAttemptTransition);
        // 同上：全部取自帧。`ActivePlan` 的输入在别处也都是 frame.Header.SampledAtMs，
        // 这里灌另一个时钟会让它的步骤预算算出跨时基的差值。
        var nowMs = LastFrame.Header.SampledAtMs;
        _priority.ClearQueue(PriorityRequestHistoryState.Cancelled, ContractErrorCode.CapabilityDenied, nowMs);
        _plan.ActivePlan?.Observe(_attempts.Attempts, nowMs);
        _plan.Cancel(PlanCancellationReason.Stop, nowMs);
    }

    public void Resume()
    {
        if (!_stopped) return;
        _stopped = false;
        _pausedAt = null;
        _plan.ClearActivation();
        _diagnostics.ResetGates();
        _epoch++;
    }

    public void Enter(IRotationCallbackHost? rotation)
    {
        if (rotation == null || _entered || _stopped) return;
        // Enter 的 fault 由 registry 边界记 Warning，这里丢弃返回值：进入结果不影响本状态机。
        _ = rotation.OnEnter();
        _entered = true;
    }

    public void MarkEntered(bool entered) => _entered = entered;

    public void Stop(IRotationCallbackHost? rotation, CombatFrame frame)
    {
        if (_stopped) return;
        _stopped = true;
        _manualActions.Reset();
        _settleAtMs = frame.Header.SampledAtMs;
        _settleRotation = rotation;
        _settleFrame = frame;
        _settleDeliver = true;
        _attempts.CancelSubmitted(_onAttemptTransition);
        _priority.ClearQueue(PriorityRequestHistoryState.Cancelled, ContractErrorCode.CapabilityDenied, frame.Header.SampledAtMs);
        _plan.ActivePlan?.Observe(_attempts.Attempts, frame.Header.SampledAtMs);
        _plan.Cancel(PlanCancellationReason.Stop, frame.Header.SampledAtMs);
        _priority.PendingUtility = null;
        if (!_entered || rotation == null) return;
        // Stop 只投 Exit，不投 OnReset。Exit 的 fault 不阻塞 stop（registry 已记 Warning）。
        _ = rotation.OnExit();
        _entered = false;
    }

    public void Restart(IRotationCallbackHost? rotation)
    {
        if (!_stopped) return;
        _stopped = false;
        _pausedAt = null;
        _plan.ClearActivation();
        _attempts.Reset();
        _diagnostics.ResetGates();
        _epoch++;
        Enter(rotation);
    }

    public void CancelPlan(PlanCancellationReason reason, long nowMs) => _plan.Cancel(reason, nowMs);

    public void InterruptPlan(long nowMs) => _plan.Interrupt(nowMs);

    internal bool TryQueueManualAction(ManualActionPress press) => _manualActions.TryEnqueue(press);

    internal void ResetManualActions() => _manualActions.Reset();

    public ExecutionWindow CalculateWindow(ExecutionHostState state, long? prePullOpenMs = null)
    {
        // 复唱剩余归零 = 这一圈的排队窗口已经走到头。ledger 用它判断"排队那一发还会不会来"（见 `Summarize`）。
        var (confirmedWeaves, submittedGcd, submittedOgcd) = _attempts.Summarize(_epoch, state.GcdCycle, state.NowMs, state.GcdRemainingMs <= 0);
        // 策略上限只封顶，不参与实际容量计算。提前算因为"没有 GCD 周期"时要用它当兜底。
        var policyMaximum = state.AllowTripleWeave ? Math.Max(state.MaxWeaves, 3) : Math.Min(state.MaxWeaves, 2);
        // 没有 GCD 周期，或倒计时归零前 GCD 已就绪时，预备能力技按策略上限放开。
        // 读不到 GCD 时 remaining 报 600 哨兵，始终不放行；归零后恢复 GCD 优先。
        var noGcdCycle = state.GcdRemainingMs <= 0 && (state.GcdDurationMs <= 0 || prePullOpenMs is > 0);
        // GCD 已就绪但周期仍在跑（remaining == 0）时，`weavesThatFit` 按剩余算得 0，oGCD lane 关。
        // 这是刻意的：此刻按 oGCD 会把下一个 GCD 推后一格，起手的猛者落点与"11.5 秒开场"都依赖这一条
        // （`BardRagingStrikesCoverageTests`、`BardAiOpenerCadenceTests`、`ProcScriptDerivationTests`）。
        // 回归网：`CombatSchedulerTests.AReadyGcdInsideARunningCycleClosesTheOgcdLane`。
        // 实际可容纳插数：从动画锁清零那一刻起算，每插消耗一份锁预算，
        // 最后一插要留出"自身锁 + 延迟 + 余量"，保证 GCD 结束前放得下；预算非法视为不可插。
        // 没有可选中目标（Boss 上天/离场）时**不**特殊性放行：那时连 GCD 都排不出去，
        // 自施动作也一律不交；只有"另一个目标可选中"才算正常战斗，那种情况本来就走通用判据。
        var weavesThatFit = state.ActionsSuppressed ? 0 : noGcdCycle ? policyMaximum
            : state.WeaveLockBudgetMs <= 0 ? 0
            : Math.Max(0, (int)((state.GcdRemainingMs - state.AnimationLockMs - state.LatencyMs - state.SafetyMarginMs) / state.WeaveLockBudgetMs));
        var usedWeaves = confirmedWeaves + submittedOgcd;
        // `weavesThatFit` 是从此刻起还能插几发，已用插槽不能再从它里面扣。两者分开：
        // `RemainingWeaveCapacity` 供提交门用；`AllowedWeaves` 是本周期总容量（已用 + 还能插），供展示。
        // GCD 已预约但还没起转时，下一拍的动画锁会吃掉窗口，先按 0 算。
        var remainingWeaves = submittedGcd
            ? 0
            : Math.Min(Math.Max(0, policyMaximum - usedWeaves), weavesThatFit);
        var allowedWeaves = usedWeaves + remainingWeaves;
        // 关闸：plan 要求本 GCD 周期不再出任何动作。释放条件就是"等到下个 GCD 开始"的两个时刻之一——
        // GCD 转好进入排队窗口（可以放下一个 GCD 了），或者周期号翻页。
        // 发起关闸的那次 plan 激活必须还在进行，否则 plan 结束/被打断后会白白空一个周期。
        var closed = state.GcdRemainingMs > ActionQueueWindowMs && _plan.IsCycleClosed(state.GcdCycle);
        var canGcd = !_stopped && !state.ActionsSuppressed && !closed && !state.IsCasting && !submittedGcd && state.GcdRemainingMs <= ActionQueueWindowMs;
        // oGCD 队列事实只看"能不能发"；容量够不够由提交门按具体意图判定（plan 的第三插会放宽到物理上限）。
        // 在途 oGCD 已通过 usedWeaves（confirmedWeaves + submittedOgcd）扣减插槽容量，
        // 不再额外要求 submittedOgcd == 0，避免单发未确认动作阻塞整个 oGCD 通道。
        // 动画锁（AnimationLockMs <= 0）与提交侧校验保证不会在后摇期间出招。
        var ogcdQueueOpen = !_stopped && !state.ActionsSuppressed && !closed && !state.IsCasting && state.AnimationLockMs <= 0;
        var canOgcd = ogcdQueueOpen && remainingWeaves > 0;
        // 后半段相位：GCD 后半段开始（如 2.5s GCD 在剩 (2.5-0.5)/2 = 1.0s 时开启）。
        var secondHalfOpen = state.GcdDurationMs > 0
            && state.GcdRemainingMs >= 0
            && state.GcdRemainingMs <= (state.GcdDurationMs - state.GcdAnimLockEstimateMs) / 2f;
        return LastWindow = new(
            state.GcdCycle,
            (long)state.GcdDurationMs,
            (long)state.GcdRemainingMs,
            (long)ActionQueueWindowMs,
            (long)state.AnimationLockMs,
            (long)state.LatencyMs,
            (long)state.SafetyMarginMs,
            (long)state.WeaveLockBudgetMs,
            weavesThatFit,
            allowedWeaves,
            confirmedWeaves,
            submittedOgcd,
            submittedOgcd + (submittedGcd ? 1 : 0),
            Math.Max(0, remainingWeaves),
            canGcd,
            ogcdQueueOpen,
            canOgcd,
            secondHalfOpen,
            closed,
            prePullOpenMs);
    }

    /// <summary>
    /// 倒计时活着时返回"距离开怪还有多少毫秒"，否则 null。
    /// </summary>
    /// <remarks>
    /// 与 `playable` 不同：`playable` 决定是否跑普通决策 lane，这个读数决定预拉动作能否落地。
    /// 窗口覆盖整个倒计时，宿主只回答"还剩多久"；提前多久出手由包侧规划器根据动作前摇与落地延迟判定
    /// （`BardPlanningKernel.IsLegal` 的预拉门）。
    /// </remarks>
    private static long? PrePullOpenMsOf(in CombatFrame frame)
    {
        if (frame.Encounter.InCombat == true || FrameQuery.IsCurrentTargetInCombat(frame))
            return null;
        if (frame.Encounter.CountdownRemainingMs is not { } remaining || remaining < 0)
            return null;
        return remaining;
    }

    /// <summary>
    /// 已退出调度：预拉窗口覆盖整个倒计时，出手时机由包侧规划器按动作前摇与落地延迟判（见 <see cref="PrePullOpenMsOf"/>）。
    /// </summary>
    /// <remarks>
    /// 留着这个常量只是为了让仍写 <c>PrePullLeadMs</c> 的包源码继续编译，<c>[Obsolete]</c> 负责给出告警。
    /// </remarks>
    [Obsolete("PrePullLeadMs is no longer used by scheduler; lead gating moved to package side.")]
    public const long PrePullLeadMs = 1_500;

    /// <summary>
    /// 这一发意图是不是"作者显式声明的预拉动作"，且此刻真的在预拉窗口里。
    /// </summary>
    /// <remarks>
    /// 两条同时成立才算数：<c>intent.PrePull</c>（作者声明）与 <c>window.PrePullOpenMs is not null</c>
    /// （宿主封顶）。缺一条都按普通意图处理——**默认不许在开怪前出手**，因为那会把 Boss 拉起来。
    /// </remarks>
    private static bool IsPrePullAllowed(ActionIntent intent, in ExecutionWindow window)
        => intent.PrePull && window.PrePullOpenMs is not null;

    // ─────────────────────────── 帧管线 ───────────────────────────
    //
    // ExecuteFrame 每帧一次：结算 → 窗口 → 生命周期 → 意图选择 → 提交。
    //
    //   1. 结算（Settle）：上一帧提交的 attempt 在帧头得出结果——服务器确认/拒绝/超时。
    //      结算先于决策：被拒动作释放的队列当帧就能被决策管线重新使用（本帧内再决策一次）。
    //   2. 窗口（CalculateWindow）：GCD/插槽可用性从真实 GCD 时间轴推导。
    //   3. 生命周期（RunLifecycle）：plan 初始化/边界 + OnUpdate。
    //   4. 意图选择（SelectIntent），优先级从高到低：
    //        Forced 请求（可打断 Plan，外部强制"下一个技能是 XXX"）
    //        → 手动热栏技能
    //        → 宿主 Utility（冲刺）
    //        → 自动死刑和AoE减伤（GCD 转动时使用常规能力技插槽）
    //        → 框架共通技能（例如内丹）
    //        → 副本技能自动化
    //        → 激活中的 Plan（序列步骤）
    //        → High 请求（比常规 resolver 更优先的插队动作）
    //        → Resolver 链（Always → Gcd → Ogcd 队列，声明序即优先级）
    //   5. 提交（Commit → Submit）：窗口校验 → 锁定目标 → live 验证 → 游戏 request → attempt 记账。
    //      窗口未开放是正常等待（静默跳过）；提交失败按错误码终止本帧，不 fallback。
    public ContractExecutionResult ExecuteFrame(in CombatFrame inputFrame, ExecutionHostState hostState, IActionExecutionHost host, IRotationCallbackHost? rotation, bool enabled, bool paused)
    {
        _callbackFrame.BeginFrame();
        var burstDisabled = inputFrame.BurstDisabled || _settings?.BurstEnabled == false;
        var aoeDisabled = inputFrame.AoeDisabled || _settings?.AoeEnabled == false;
        var toggled = burstDisabled != inputFrame.BurstDisabled || aoeDisabled != inputFrame.AoeDisabled;
        var frame = toggled
            ? inputFrame with { BurstDisabled = burstDisabled, AoeDisabled = aoeDisabled }
            : inputFrame;
        paused |= hostState.ActionsSuppressed;
        LastResult = default;
        _executingFrame = frame.Header.SampledAtMs;
        _submittedThisFrame = false;
        _diagnostics.NoteFrameStart();
        ObserveScope(in frame);
        _manualActions.Observe(frame, hostState.ManualActionsEnabled && enabled && !paused && !_stopped && rotation is not null);
        ObservePullWindow(in frame);
        if (enabled && !paused && !_stopped)
            TryActivateOpener(in frame);
        Settle(in frame, hostState.NowMs, rotation, enabled && !paused && !_stopped);
        _priority.Queue.Expire(hostState.NowMs);
        LastWindow = CalculateWindow(hostState, PrePullOpenMsOf(in frame));
        // 包侧回调统一看到补齐后的帧：发布帧 + 本帧执行窗口 + scheduler 持有的两份历史。每帧只构造一次并只装箱一次。
        if (frame.BurstDisabled || frame.AoeDisabled)
            _priority.Queue.CancelDisabledActions(hostState.NowMs, frame.BurstDisabled, frame.AoeDisabled);
        var packageFrame = PackageView(in frame, hostState.HoldCasts);
        LastFrame = packageFrame;
        LastHostState = hostState;
        // 帧时间轴的"最后一次已知时间"就在这一行定下来：它是帧外入口（Stop / UnloadPublication /
        // ObserveScope 的 detach 结算）唯一的时间来源，也是 `LastFrame.Header.SampledAtMs` 的同一个值。
        _lastFrameMs = packageFrame.Header.SampledAtMs;
        _diagnostics.NoteFrame(packageFrame.Header.SampledAtMs);
        RunLifecycle(in packageFrame, hostState, rotation, enabled, paused);
        // plan 状态变化探测器放在生命周期之后：这一帧里 plan 可能被激活、推进、中止或取消，
        // 位置放到最后才能一次看全，而不必在七八个变化入口各插一条。
        if (_diagnostics.Enabled)
            _diagnostics.EmitPlanTransition(_plan.ActivePlan, packageFrame.Header.SampledAtMs);
        if (!enabled || paused || _stopped)
            return LastResult;

        var castGate = new CastSubmissionGate(hostState.HoldCasts, hostState.MaxCastTimeMs, _diagnostics, hostState.NowMs);
        var decision = SelectIntent(in frame, in packageFrame, hostState, host, rotation, castGate);
        if (decision.StopFrame || decision.Intent is not { } intent)
        {
            if (_diagnostics.Enabled && decision.Intent is null)
                _diagnostics.EmitNoDecision(frame, hostState, decision.StopFrame, LastWindow, _plan.ActivePlan, _priority.Session);
            return LastResult;
        }
        return Commit(decision, intent, in packageFrame, hostState, host, rotation, castGate);
    }

    // 帧内意图决策结果：来源决定提交后的反馈路径（仅 Plan 来源能推进/失败 plan；优先级请求需记账）。
    private readonly record struct FrameDecision(
        ActionIntent? Intent,
        DecisionSource Source,
        PendingPriorityRequest? PrioritySource,
        bool StopFrame,
        IncomingMitigation? Mitigation = null,
        FrozenSubmission? FrozenAction = null,
        bool MitigationPreparation = false);

    // 本帧意图的决策来源：决定提交后的反馈路径。
    private enum DecisionSource : byte
    {
        None,
        ForcedRequest,
        ManualAction,
        Utility,
        Mitigation,
        TankBusterMitigation,
        FrameworkAction,
        DutyAction,
        Plan,
        HighRequest,
        Resolver
    }

    private FrameDecision SelectIntent(in CombatFrame frame, in CombatFrame packageFrame, ExecutionHostState hostState,
        IActionExecutionHost host, IRotationCallbackHost? rotation, CastSubmissionGate castGate)
    {
        // 战斗相关性 gate：玩家或当前目标进战、倒计时窗口内、或倒计时归零后的开怪窗口里运行；
        // Forced 请求与宿主 utility 是显式发起，不在战斗外拦截。
        var pullWindowOpen = PullWindowOpen(frame.Header.SampledAtMs);
        var combatRelevant = CombatRelevant(frame, pullWindowOpen);
        // 让位给 GCD 的 plan 步骤意图：只在"resolver 链没给出别的动作"时才用它（见下面的出口）。
        ActionIntent? deferredPlanIntent = null;

        // Forced：外部强制动作，赢过一切（选择时已按窗口过滤）；InterruptPlan 策略下立即打断激活中的 plan。
        var forced = _priority.Queue.Select(PriorityClass.Forced, LastWindow, _callbackFrame, castGate);
        if (forced is not null)
        {
            if (forced.Template.InterruptionPolicy == PriorityInterruptionPolicy.InterruptPlan)
                InterruptPlan(hostState.NowMs);
            return new(forced.Intent, DecisionSource.ForcedRequest, forced, false);
        }

        if (host is IManualActionExecutionHost manualHost
            && _manualActions.Select(LastWindow, hostState, manualHost, _attempts, _actions, castGate) is { } manual)
            return new(manual.Intent, DecisionSource.ManualAction, null, false, FrozenAction: manual.Frozen);

        // 宿主 utility：窗口未开放 = 正常等待（静默跳过，且后续 resolver 队列不参与——显式请求等待时不让填充动作插队）。
        if (_priority.PendingUtility is { } utility && !castGate.Blocks(_callbackFrame, utility))
            return ExecutionWindowGates.Allows(utility, LastWindow)
                ? new(utility, DecisionSource.Utility, null, false)
                : default;

        // 减伤有明确截止时间；激活中的 plan 留到下一帧继续推进。
        var mitigation = SelectMitigation(packageFrame, hostState, rotation, castGate);
        if (mitigation.Intent is not null)
            return mitigation;

        if (_frameworkActionDecision is { } framework && LastWindow.PrePullOpenMs is not > 0)
        {
            var allowOgcd = ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState);
            var selection = framework.Select(packageFrame, allowOgcd, out var holdFrame, hostState.HoldCasts);
            if (selection is { } action && !castGate.Blocks(action.Intent.Kind, action.CastTimeMs, action.Intent.ActionKey, action.ActionId)
                && PrepareFrameworkAction(frame, action) is { Intent: not null } prepared)
                return prepared;
            if (holdFrame)
                return new(null, DecisionSource.FrameworkAction, null, true);
        }

        var stance = SelectTankStance(packageFrame, hostState);
        if (stance.Intent is not null)
            return stance;

        if (_dutyActions is { } duty && !LastWindow.ClosedForCycle && LastWindow.PrePullOpenMs is not > 0
            && duty.Select(packageFrame, LastWindow.CanSubmitGcd,
                 ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState), hostState.GcdRemainingMs, _hasSubmittedAction,
                 castGate: castGate) is { } dutyAction)
            return DutyDecision(dutyAction);

        // Plan：激活中的序列步骤在战斗相关时推进；已激活的 plan 即使战斗相关性消失也继续推进——
        // opener 在倒计时期间被激活，倒计时结束后 combatRelevant 变 false，但 plan 需要完成自己的序列。
        if (combatRelevant || _plan.State == PlanState.Active)
        {
            var planned = _plan.Advance(packageFrame, rotation, _callbackFrame, _epoch);
            // 步骤要求"提交前先关掉本 GCD 周期"：记下周期号与发起它的这次激活，本帧不出动作，
            // 本周期剩下的时间谁都不能提交（GCD、插槽、优先级请求、utility 全被提交门挡住）。
            if (_plan.ActivePlan is { } holdPlan && holdPlan.ConsumeCycleHoldRequest())
            {
                _plan.SetCycleHold(LastWindow.GcdCycle, holdPlan.ActivationId);
                // 重算一次窗口：关闸是刚发生的事实，本帧快照要如实反映，别让诊断和作者看到上一帧的窗口。
                LastWindow = CalculateWindow(hostState);
                return default;
            }
            if (planned is { } plannedIntent && !castGate.Blocks(_callbackFrame, plannedIntent))
            {
                if (!ExecutionWindowGates.Allows(plannedIntent, LastWindow, planStep: true))
                {
                    // 寄存器先于门控：那道门是 3 秒定时器，"现在还在被挡"与"3 秒前被挡过"是两件事。
                    _diagnostics.NotePlanWindowBlock(_plan.ActivePlan?.PlanKey ?? string.Empty, _plan.ActivePlan?.StepKey ?? string.Empty,
                        plannedIntent.ActionKey.Value, packageFrame.Header.SampledAtMs);
                    // 步骤给出了意图但提交门未放行：报出四个输入，区分"窗口没开"与"步骤在等时机"。
                    if (_diagnostics.ShouldLogPlanWindowBlock(packageFrame.Header.SampledAtMs))
                        CoreLogger.Warning($"ACR plan window-blocked: action={plannedIntent.ActionKey.Value} lane={plannedIntent.Lane} weave={plannedIntent.Weave} "
                            + $"closed={LastWindow.ClosedForCycle} ogcdOpen={LastWindow.OgcdQueueOpen} canGcd={LastWindow.CanSubmitGcd} "
                            + $"weaves={LastWindow.ConfirmedWeaveCount}+{LastWindow.SubmittedWeaveReservations}/{LastWindow.AllowedWeaves} secondHalf={LastWindow.SecondHalfOpen}");
                    // 被挡回来的是 plan 的 oGCD、而 GCD 现在就能交出去：这一帧不许连 GCD lane 一起停。
                    // 只放行 GCD：这一步是 oGCD 且 GCD 进了排队窗口时，本周期物理插槽本来就是 0
                    // （`weavesThatFit==0`，见 `CalculateWindow`），resolver 的 Gcd lane 不会挤掉它想要的插槽。
                    if (plannedIntent.Lane == ActionLane.Gcd || !LastWindow.CanSubmitGcd)
                        return default;
                }
                else
                {
                    // GCD 优先：这一帧 GCD 已经进排队窗口、而这一步是"有位置就插"（Asap）的 oGCD 时，先让 GCD lane 出招。
                    // 若先执行 oGCD，其后摇动画锁会导致那一圈 GCD 延迟起转。
                    // 让位只顺延一帧：resolver 链若未给出 GCD，本步骤后续仍会提交。
                    if (ShouldLetGcdGoFirst(plannedIntent))
                        deferredPlanIntent = plannedIntent;
                    else
                        return new(plannedIntent, DecisionSource.Plan, null, false);
                }
            }
            // 步骤回调返回 Wait（或未被调用）：plan 停在某一步。关键在于 `eligible`：
            // 声明了倒计时偏移的步骤到点前本就不该出手，eligible 为真却一直 Wait 才指向动作不可用或作者逻辑。
            else if (planned is null && _plan.ActivePlan is { State: PlanState.Active } activePlan)
            {
                // 寄存器先于门控（同上）。
                _diagnostics.NotePlanWait(activePlan.PlanKey, activePlan.StepKey, packageFrame.Header.SampledAtMs);
                if (_diagnostics.ShouldLogPlanWait(packageFrame.Header.SampledAtMs))
                    CoreLogger.Warning($"ACR plan wait: step={activePlan.StepKey} eligible={activePlan.IsEligible(packageFrame)} "
                        + $"countdown={packageFrame.Encounter.CountdownRemainingMs} inCombat={packageFrame.Encounter.InCombat} "
                        + $"{DescribeStepAction(packageFrame, activePlan.StepKey)}");
            }
        }

        // High：比常规 resolver 更优先的插队动作（选择时已按窗口过滤）。
        var high = _priority.Queue.Select(PriorityClass.High, LastWindow, _callbackFrame, castGate);
        if (high is not null)
            return new(high.Intent, DecisionSource.HighRequest, high, false);

        // 玩家与当前目标均未进战时，只开放主动开怪队列。倒计时期间改由常规队列提交显式声明的预拉动作。
        var playable = frame.Encounter.InCombat != false || FrameQuery.IsCurrentTargetInCombat(frame) || pullWindowOpen;
        var countdownRunning = frame.Encounter.CountdownRemainingMs is >= 0;
        var pullOnly = !playable && !countdownRunning;
        if (rotation is null || pullOnly && _plan.State == PlanState.Active)
            return default;
        var (intent, stopFrame) = _resolvers.Resolve(
            rotation,
            _callbackFrame,
            _epoch,
            LastWindow,
            pullOnly: pullOnly,
            prePullOnly: !playable && countdownRunning,
            castGate: castGate);
        if (stopFrame)
            return new(null, DecisionSource.None, null, true);
        if (intent is not null)
        {
            if (!playable && countdownRunning && !IsPrePullAllowed(intent.Value, LastWindow))
                return default;
            return new(intent, DecisionSource.Resolver, null, false);
        }
        // resolver 链没给出动作：把刚才给 GCD 让位的那一步交出去。这一帧它只是排在 GCD 后面，没有被丢掉。
        return deferredPlanIntent is { } deferred ? new(deferred, DecisionSource.Plan, null, false) : default;
    }

    private FrameDecision SelectMitigation(in CombatFrame frame, in ExecutionHostState hostState, IRotationCallbackHost? rotation,
        CastSubmissionGate castGate)
    {
        if (_mitigation is null)
            return default;

        var ogcdOpen = ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState);
        var allowDuty = !LastWindow.ClosedForCycle && LastWindow.PrePullOpenMs is not > 0
            && (LastWindow.CanSubmitGcd || ogcdOpen) && _dutyActions?.IsMitigationEnabled(frame) == true;
        var allowRotation = frame.AutoMitigationEnabled && frame.Encounter.DutyState == DutyState.InProgress;
        var allowAoe = allowRotation && rotation?.SupportsMitigation == true && LastWindow.CanSubmitOgcd && !LastWindow.ClosedForCycle;
        var allowTankBuster = allowRotation && rotation?.SupportsTankBusterMitigation == true && frame.Player.Role == JobRole.Tank && ogcdOpen;
        if (!allowAoe && !allowTankBuster && !allowDuty)
            return default;

        var (tankBuster, aoe, allyTankBuster) = _mitigation.Find(frame, allowAoe || allowDuty, allowTankBuster || allowDuty,
            allowDuty || rotation?.IncludePartyTankBusterTargets == true,
            allowDuty ? IncomingDamageMitigation.PhantomLeadMs : IncomingDamageMitigation.LeadMs,
            hostState.RaidwideAtMs, hostState.TankBusterAtMs);
        var aoeFirst = aoe is { } party && (tankBuster is not { } personal || party.Request.ImpactAtMs < personal.Request.ImpactAtMs);
        return ResolveIncomingDamage(frame, hostState, rotation, aoeFirst ? aoe : tankBuster, allowAoe, allowTankBuster, allowDuty, castGate)
            ?? ResolveIncomingDamage(frame, hostState, rotation, aoeFirst ? tankBuster : aoe, allowAoe, allowTankBuster, allowDuty, castGate)
            ?? ResolveIncomingDamage(frame, hostState, rotation, allyTankBuster, allowAoe, allowTankBuster, allowDuty, castGate) ?? default;
    }

    private FrameDecision? ResolveIncomingDamage(in CombatFrame frame, in ExecutionHostState state, IRotationCallbackHost? rotation,
        IncomingMitigation? candidate, bool allowAoe, bool allowTankBuster, bool allowDuty, CastSubmissionGate castGate)
    {
        if (candidate is not { } incoming)
            return null;
        var request = incoming.Request;
        var tankBuster = request.TargetObjectId != 0;
        var allowRotation = tankBuster
            ? allowTankBuster && (request.TargetObjectId == frame.Player.ObjectId || rotation?.IncludePartyTankBusterTargets == true)
            : allowAoe;
        if (allowRotation && rotation is not null && request.ImpactAtMs - frame.Header.SampledAtMs <= IncomingDamageMitigation.LeadMs
            && ResolveMitigation(frame, rotation, incoming, tankBuster ? DecisionSource.TankBusterMitigation : DecisionSource.Mitigation,
                castGate) is { } decision)
            return decision;
        if (allowDuty && _dutyActions?.Select(frame, LastWindow.CanSubmitGcd,
                 ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, state), state.GcdRemainingMs, _hasSubmittedAction, request,
                 castGate) is { } action)
            return DutyDecision(action, incoming);
        return null;
    }

    private static FrameDecision DutyDecision(DutyActionChoice action, IncomingMitigation? damage = null) =>
        new(action.Intent, DecisionSource.DutyAction, null, false, damage,
            new(ContractErrorCode.None, action.ActionId, action.Target) { ExpectedCastTimeMs = action.CastTimeMs });

    private FrameDecision? ResolveMitigation(in CombatFrame frame, IRotationCallbackHost rotation,
        IncomingMitigation incoming, DecisionSource source, CastSubmissionGate castGate)
    {
        var request = incoming.Request;
        var tankBuster = source == DecisionSource.TankBusterMitigation;
        var selection = tankBuster
            ? rotation.ResolveTankBusterMitigation(_callbackFrame, request, _epoch)
            : rotation.ResolveMitigation(_callbackFrame, request, _epoch);
        if (selection is not { } action)
            return null;

        foreach (var entry in rotation.ActionCatalog.Entries)
        {
            if (entry.Key != action.ActionKey || entry.Kind != ActionKind.Ogcd)
                continue;
            var ready = entry.TargetCompatibility == ActionTargetCompatibility.Friendly && action.Target.Kind == ActionTargetKind.ObjectId
                ? FrameQuery.ActionReadyForExplicitTarget(frame, action.ActionKey)
                : FrameQuery.ActionReady(frame, action.ActionKey);
            if (!ready)
                return null;
            var intent = new ActionIntent(action.ActionKey, ActionKind.Ogcd, ActionLane.Ogcd, action.Target,
                DeadlineMs: IncomingDamageMitigation.Deadline(request),
                Source: tankBuster ? "tank-buster-mitigation" : "mitigation");
            if (castGate.Blocks(_callbackFrame, intent))
                return null;
            return new(intent, source, null, false, incoming, MitigationPreparation: action.IsPreparation);
        }
        return null;
    }

    private FrameDecision SelectTankStance(in CombatFrame frame, in ExecutionHostState state) =>
        ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, state, allowPrePull: true)
        && _frameworkActionDecision?.SelectTankStance(frame) is { } action
            ? PrepareFrameworkAction(frame, action) : default;

    private FrameDecision PrepareFrameworkAction(in CombatFrame frame, in FrameworkActionChoice action)
    {
        if (_attempts.HasSubmittedAction(action.ActionId)
            || (action.Target ?? ActionTargetResolver.Resolve(frame, action.Intent.Target).Target) is not { } target)
            return default;
        return new(action.Intent, DecisionSource.FrameworkAction, null, false,
            FrozenAction: new(ContractErrorCode.None, action.ActionId, target) { ExpectedCastTimeMs = action.CastTimeMs });
    }

    // 这一步该不该给 GCD 让位：它是 oGCD、"有位置就插"，而本帧 GCD 已经能交出去（进排队窗口且本周期还没提交过）。
    // 条件是 `CanSubmitGcd`——它已经把"本周期已提交过 GCD"和"还没进排队窗口"两件事都算进去了。
    private bool ShouldLetGcdGoFirst(ActionIntent intent)
        => intent.Lane != ActionLane.Gcd
            && intent.Weave == WeaveTiming.Asap
            && LastWindow.CanSubmitGcd;

    // 提交与提交后反馈：优先级请求记账 → plan 推进/失败 → fire-and-forget 当帧确认。
    private ContractExecutionResult Commit(FrameDecision decision, ActionIntent intent, in CombatFrame packageFrame, ExecutionHostState hostState,
        IActionExecutionHost host, IRotationCallbackHost? rotation, CastSubmissionGate castGate)
    {
        // 有人做出了决策：no-decision 的那个"已经持续多久"从这里重新起算。
        _diagnostics.NoteCommitSuccess();
        if (decision.PrioritySource is { } priority)
            _priority.Queue.RecordSelected(priority, hostState.NowMs);
        LastResult = Submit(intent, in packageFrame, hostState, host, rotation, decision, castGate, out var castDeferred);
        if (castDeferred)
            return LastResult;
        if (decision.Mitigation is { } mitigation)
            _mitigation?.Record(mitigation.Request, LastResult.AttemptId, hostState.NowMs, decision.MitigationPreparation);
        if (decision.Source == DecisionSource.FrameworkAction && !LastResult.Succeeded)
            _frameworkActionDecision?.NoteFailure(intent.ActionKey, hostState.NowMs);
        if (decision.Source == DecisionSource.DutyAction && !LastResult.Succeeded && decision.FrozenAction is { } dutyAction)
            _dutyActions?.NoteFailure(dutyAction.ActualId, hostState.NowMs);
        if (decision.PrioritySource is { } source)
        {
            if (LastResult.Succeeded)
            {
                _priority.Queue.BindAttempt(LastResult.AttemptId!.Value, source.Id);
                _priority.Queue.RecordSubmitted(source, hostState.NowMs);
                _priority.Queue.Remove(source.Id);
            }
            else
                _priority.Queue.Terminal(source.Id, PriorityRequestHistoryState.ValidationBlocked, LastResult.ErrorCode, hostState.NowMs);
        }
        if (decision.Source == DecisionSource.Utility)
            _priority.PendingUtility = null;
        // 仅 Plan 来源的提交反馈给激活中的 plan：外来 attempt（强制请求/宿主 utility/规则动作）既不能推进它也不能失败它。
        if (decision.Source == DecisionSource.Plan)
        {
            if (!LastResult.Succeeded)
                _plan.ActivePlan?.Fail(PlanCoordinator.MapAbort(LastResult.ErrorCode), hostState.NowMs, intent.Kind);
            else
                _plan.ActivePlan?.Bind(LastResult.AttemptId!.Value, hostState.NowMs);
        }
        // 失败反馈覆盖全部来源：上面只覆盖 Plan，resolver 来源被 `ValidateLive` 挡回时作者拿不到回调，
        // 与"打了但没命中"同形。这里对任何来源都发一次只读通知。
        if (!LastResult.Succeeded && rotation is not null)
            rotation.OnSubmissionFailed(intent.ActionKey, LastResult.ErrorCode, packageFrame);
        // fire-and-forget：提交成功当帧确认（不等待服务器回包）。plan 已先行绑定 → 同帧 Observe 步进；
        // weave 预留立即转为已确认（真实节奏仍由动画锁串行化）。
        if (LastResult.Succeeded && intent.ConfirmPolicy == ConfirmPolicy.FireAndForget)
        {
            _attempts.ConfirmNow(LastResult.AttemptId!.Value, _onAttemptTransition);
            _plan.ActivePlan?.Observe(_attempts.Attempts, hostState.NowMs);
        }
        return LastResult;
    }

    private ContractExecutionResult Submit(ActionIntent intent, in CombatFrame frame, ExecutionHostState state, IActionExecutionHost host,
        IRotationCallbackHost? rotation, FrameDecision decision, CastSubmissionGate castGate, out bool castDeferred)
    {
        castDeferred = false;
        // 请求门在调用前关闭，因此 host 重入也不能在同一 frame 发起第二次游戏请求。
        if (_executingFrame != frame.Header.SampledAtMs || _submittedThisFrame)
            return Fail(ContractErrorCode.WindowUnavailable, intent);
        var manual = decision.Source == DecisionSource.ManualAction;
        var toggleRejection = manual ? ContractErrorCode.None : CombatActionToggleGate.RejectionReason(frame, intent, rotation?.ActionCatalog);
        if (toggleRejection != ContractErrorCode.None)
            return Fail(toggleRejection, intent);

        var currentWindow = CalculateWindow(state, PrePullOpenMsOf(frame));
        if (intent.DeadlineMs is { } deadline && state.NowMs > deadline)
            return Fail(ContractErrorCode.DeadlineExpired, intent);
        var allowed = decision.Source switch
        {
            DecisionSource.ManualAction => ManualActionQueue.Allows(intent, currentWindow, state),
            DecisionSource.FrameworkAction or DecisionSource.DutyAction or DecisionSource.TankBusterMitigation => ExecutionWindowGates.AllowsFrameworkAction(intent, currentWindow, state),
            _ => ExecutionWindowGates.Allows(intent, currentWindow, decision.Source == DecisionSource.Plan)
        };
        if (!allowed)
            return Fail(ContractErrorCode.WindowUnavailable, intent);
        var frozen = decision.FrozenAction ?? (decision.PrioritySource is { } source
            ? new FrozenSubmission(ContractErrorCode.None, source.ActualId, source.Frozen) : host.Freeze(intent, frame));
        if (frozen.ErrorCode != ContractErrorCode.None || frozen.Target is null)
            return Fail(frozen.ErrorCode, intent);
        if (castGate.IsRestricted && castGate.Blocks(intent.Kind,
            decision.FrozenAction?.ExpectedCastTimeMs
                ?? _actions?.GetCastTimeMs(frozen.ActualId)
                ?? FrameQuery.Action(_callbackFrame, intent.ActionKey)?.CastTimeMs, intent.ActionKey, frozen.ActualId))
        {
            castDeferred = true;
            return default;
        }
        if (!manual && frame.AoeDisabled &&
            CombatActionToggleGate.RejectionReason(frame, intent, rotation?.ActionCatalog, frozen.ActualId) == ContractErrorCode.AoeDisabled)
            return Fail(ContractErrorCode.AoeDisabled, intent);
        // 手动候选在同一调用栈内已实时验证，暂时不可用时选择器会继续看其他动作。
        var liveError = manual ? ContractErrorCode.None : host.ValidateLive(intent, frozen.ActualId, frozen.Target.Value);
        if (liveError != ContractErrorCode.None)
            return Fail(liveError, intent);
        _submittedThisFrame = true;
        if (!host.Request(intent, frozen.ActualId, frozen.Target.Value))
            return Fail(ContractErrorCode.RequestNotAccepted, intent);

        var id = new AttemptId(_epoch, _attempts.NextSequence());
        var boundary = frame.Events.Events.Length > 0 ? frame.Events.Events.Span[^1].SourceSequence : 0;
        // attempt 只保留锁定后的对象 ID；位置目标没有后续事件关联键。
        ulong? targetObjectId = frozen.Target.Value.Kind == ResolvedActionTargetKind.ObjectId
            ? frozen.Target.Value.ObjectId
            : null;
        // 地面目标把锁定下来的坐标一并记账：ObjectId 目标没有位置，报 null。
        var expiresAt = state.NowMs + AttemptWindowMs(intent.Kind) + frozen.ExpectedCastTimeMs;
        var attempt = new ActionAttempt(id, state.ActorId, intent.ActionKey, intent.Kind, frozen.ActualId, intent.Lane, targetObjectId, (long)boundary, expiresAt, ActionAttemptState.Submitted, state.GcdCycle, intent.Source)
        {
            TargetLocationYalms = frozen.Target.Value.Kind == ResolvedActionTargetKind.Location ? frozen.Target.Value.Location : null,
            // 提交时刻：GCD 预留的第二个释放判据要按"提交之后"算，见 `AttemptLedger.Summarize`。
            SubmittedAtMs = state.NowMs
        };
        _attempts.Add(attempt);
        // 执行历史记录 Submitted 起点状态。
        _attempts.RecordSubmitted(attempt, state.NowMs);
        // 完整的动作序列是复盘旋转的唯一依据，因此这一行不限流：它的出现频率等于动作频率（GCD 2.5 秒上下）。
        if (_diagnostics.Enabled)
        {
            _diagnostics.Record($"Submitted:{id.Epoch}:{id.Sequence}");
            _diagnostics.NoteSubmitOk(intent, frozen.ActualId, state, state.NowMs);
            if (decision.Mitigation is { } mitigation)
                _diagnostics.NoteMitigation(intent.ActionKey, frozen.ActualId, mitigation, decision.MitigationPreparation, state.NowMs);
            CoreLogger.Info($"ACR submit ok: action={intent.ActionKey.Value} id={frozen.ActualId} kind={intent.Kind} lane={intent.Lane} weave={intent.Weave} target={DescribeTarget(frozen.Target.Value)} source={intent.Source} cycle={state.GcdCycle} gcdRemain={state.GcdRemainingMs:F0} attempt={id.Epoch}:{id.Sequence} confirm={intent.ConfirmPolicy}");
        }
        Deliver(rotation, in frame, attempt, true);
        return ContractExecutionResult.Submitted(id);
    }

    // 目标的日志表示：对象目标报 id，位置目标报坐标（两位小数，免得刷出一串浮点噪声）。
    private static string DescribeTarget(in ResolvedActionTarget target) => target.Kind == ResolvedActionTargetKind.ObjectId
        ? $"object:{target.ObjectId}"
        : $"location:{target.Location.X:F2},{target.Location.Y:F2},{target.Location.Z:F2}";

    // 步骤在帧里的动作状态，供"plan 停在某一步"的诊断用。
    // 步骤键约定为 `"{序号}.{动作键}"`（如 `01.windbite`），按首个 `.` 拆出动作键查表。
    // 这只是诊断便利，不是语义契约；找不到就如实报，不猜、不拿首条顶替。
    private static string DescribeStepAction(in CombatFrame frame, string stepKey)
    {
        var separator = stepKey.IndexOf('.');
        var actionKey = separator >= 0 ? stepKey[(separator + 1)..] : stepKey;
        var states = frame.ActionStates.Span;
        for (var i = 0; i < states.Length; i++)
        {
            if (!string.Equals(states[i].ActionKey.Value, actionKey, StringComparison.OrdinalIgnoreCase))
                continue;
            var state = states[i];
            return $"action={state.ActionKey.Value} avail={state.Availability} usable={state.IsUsable} unlocked={state.IsUnlocked} "
                + $"offCd={state.IsOffCooldown} resource={state.IsResourceSufficient} cdRemain={state.CooldownRemainingMs} resolvedId={state.ResolvedId}";
        }
        return $"action=<none matching '{actionKey}' among {states.Length}>";
    }

    // 结算：事件关联 + 超时（状态变化副作用经 OnAttemptTransition），plan 观察随后。
    private void Settle(in CombatFrame frame, long nowMs, IRotationCallbackHost? rotation, bool deliver)
    {
        _settleAtMs = frame.Header.SampledAtMs;
        _settleRotation = rotation;
        _settleFrame = frame;
        _settleDeliver = deliver;
        _attempts.Correlate(frame.Events, _epoch, _onAttemptTransition);
        // 道具/药水没有动作事件，改看道具自己的复唱有没有起转——那是"喝下去了"的唯一证据。
        _attempts.ConfirmItems(frame, _onAttemptTransition);
        _plan.ActivePlan?.Observe(_attempts.Attempts, nowMs);
        _attempts.Expire(nowMs, _onAttemptTransition);
        _plan.ActivePlan?.Observe(_attempts.Attempts, nowMs);
    }

    // detach 场景（stop/reload/scope 变更）的结算上下文：无 rotation、不投递、时间取最后一次已知的帧时间。
    // 不能用 `default(CombatFrame)`：那会把结算时间戳写成 0，执行历史的 `CutoffMs` 随之失去意义。
    private void BeginDetachedSettlement()
    {
        _settleAtMs = _lastFrameMs;
        _settleRotation = null;
        _settleFrame = null;
        _settleDeliver = false;
    }

    // attempt 结束后的副作用（顺序即状态变化语义）：请求绑定结算 → 失败警告 → 执行历史 → 诊断 → 包侧事件投递。
    private void OnAttemptTransition(int index, ActionAttemptState state, ContractErrorCode evidence)
    {
        var attempt = _attempts.Attempts[index];
        var requestId = _priority.Queue.TakeBound(attempt.Id);
        if (requestId is { } bound)
            _priority.Queue.RecordAttemptTerminal(bound, state, _settleAtMs);
        if (state == ActionAttemptState.Confirmed)
            _mitigation?.Confirm(attempt.Id, _settleAtMs);
        // 服务器拒绝/超时 = 该次动作失败：记警告日志（含来源），队列已释放，本帧/后续帧的决策管线可再决策。
        if (state is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
        {
            _mitigation?.Reject(attempt.Id, _settleAtMs);
            if (FrameworkActionDecision.OwnsKey(attempt.ActionKey))
                _frameworkActionDecision?.NoteFailure(attempt.ActionKey, _settleAtMs);
            if (DutyActionAutomation.OwnsKey(attempt.ActionKey))
                _dutyActions?.NoteFailure(attempt.ActualId, _settleAtMs);
            CoreLogger.Warning($"Combat action attempt {state}: action={attempt.ActualId} key={attempt.ActionKey.Value} source={attempt.Source} evidence={evidence}{DescribeAttemptRecast(attempt)}");
        }
        _attempts.RecordTerminal(attempt, requestId, _settleAtMs, state);
        if (_diagnostics.Enabled)
            _diagnostics.Record($"{state}:{attempt.Id.Sequence}");
        if (_settleFrame is { } settleFrame)
            Deliver(_settleRotation, settleFrame, attempt, _settleDeliver);
    }

    // 超时/被拒诊断输出复唱状态：在复唱里（剩余 > 0）说明动作确实执行过但未关联到事件；不在复唱中说明动作未被服务端执行。
    private string DescribeAttemptRecast(ActionAttempt attempt)
    {
        if (_settleFrame is not { } frame)
            return string.Empty;
        var states = frame.ActionStates.Span;
        for (var i = 0; i < states.Length; i++)
        {
            if (!string.Equals(states[i].ActionKey.Value, attempt.ActionKey.Value, StringComparison.Ordinal))
                continue;
            var state = states[i];
            return $" recastRemaining={state.CooldownRemainingMs} offCooldown={state.IsOffCooldown} usable={state.IsUsable}";
        }
        return " recast=<unsampled>";
    }

    private void ObserveScope(in CombatFrame frame)
    {
        var runtimeChanged = _observedRuntimeSession is { } runtime && runtime != frame.Header.RuntimeSessionId;
        var territoryChanged = _observedTerritory is { } territory && territory != frame.Header.TerritoryId;
        var currentJob = frame.Player.JobId;
        var jobChanged = _observedJob is { } job && currentJob is { } nextJob && job != nextJob;
        if (runtimeChanged || territoryChanged || jobChanged)
        {
            CancelPlan(runtimeChanged ? PlanCancellationReason.RuntimeSessionChanged : PlanCancellationReason.TerritoryChanged, frame.Header.SampledAtMs);
            BeginDetachedSettlement();
            _attempts.CancelSubmitted(_onAttemptTransition);
            _priority.ClearQueue(PriorityRequestHistoryState.Cancelled, ContractErrorCode.StaleSession, frame.Header.SampledAtMs);
            _priority.PendingUtility = null;
            _plan.ClearOpenerDedup();
            _mitigation?.Reset();
            _frameworkActionDecision?.Reset();
            _dutyActions?.Reset();
            // 换 scope 也把开怪窗口作废：上一张图的倒计时不是这一张图的"马上开打"。
            _pullWindowUntilMs = 0;
            _lastCountdownMs = null;
            _diagnostics.ResetGates();
            // 换 scope 会取消 plan、清空优先级请求、终止在途 attempt，记一条 Info 留痕。
            if (_diagnostics.Enabled)
                CoreLogger.Info($"ACR scope: runtime={frame.Header.RuntimeSessionId} territory={frame.Header.TerritoryId} job={currentJob} changed[runtime:{runtimeChanged} territory:{territoryChanged} job:{jobChanged}]");
        }
        _observedRuntimeSession = frame.Header.RuntimeSessionId;
        _observedTerritory = frame.Header.TerritoryId;
        _observedJob = currentJob;
    }

    // 倒计时 → 开怪窗口。时间只取帧上的 SampledAtMs。
    //
    // 窗口只在这两种输入上打开：①倒计时走进最后一刻；②倒计时从最后一秒内直接消失（帧间隔跳过那半秒）。
    // 中途取消不开窗：这一把不拉了，ACR 应继续在战斗外保持安静。
    private void ObservePullWindow(in CombatFrame frame)
    {
        var countdown = frame.Encounter.CountdownRemainingMs;
        var now = frame.Header.SampledAtMs;
        if (countdown is { } remaining)
        {
            if (remaining <= PullLeadMs)
                _pullWindowUntilMs = now + PullWindowMs;
        }
        else if (_lastCountdownMs is { } last && last is > PullLeadMs and <= PullReacquireMs)
        {
            // 最后一秒被帧间隔整个跳过（读到 1.4 秒 → 下一帧直接没有倒计时）：上一次读到的值仍说明
            // 这是"打完倒计时"，补开一次窗口。已经进过最后一秒的不补——第一分支已开过窗口，
            // 重复开会让"窗口到期"变成"每次没倒计时都续期"。
            _pullWindowUntilMs = now + PullWindowMs;
        }

        _lastCountdownMs = countdown;
    }

    // 开怪窗口是否仍然开放：跨"倒计时归零 → 第一发落地 → 服务器把 InCombat 翻成 true"这几帧。
    private bool PullWindowOpen(long nowMs) => nowMs < _pullWindowUntilMs;

    // 战斗相关性：玩家或当前目标进战、倒计时内、或开怪窗口里。未知的玩家战斗状态沿用原有放行语义。
    private static bool CombatRelevant(in CombatFrame frame, bool pullWindowOpen) =>
        frame.Encounter.InCombat != false
        || FrameQuery.IsCurrentTargetInCombat(frame)
        || frame.Encounter.CountdownRemainingMs is >= 0
        || pullWindowOpen;

    private void TryActivateOpener(in CombatFrame frame)
    {
        var (activatedKey, policy, alreadyActivated) = _plan.TryActivateOpener(frame);
        if (activatedKey is not null)
        {
            if (_diagnostics.Enabled)
                CoreLogger.Info($"ACR opener: activated plan={activatedKey} policy={policy} territory={frame.Header.TerritoryId} runtime={frame.Header.RuntimeSessionId}");
            return;
        }
        if (policy is null || alreadyActivated) return;

        // 倒计时或战斗开始已成立，但整包没有声明对应 policy 的 opener：
        // 作者打错 policy 或没写时，表现与"时机还没到"相同。
        if (_diagnostics.ShouldLogOpenerMiss((int)policy.Value))
            CoreLogger.Info($"ACR opener: no opener plan declared for policy={policy} territory={frame.Header.TerritoryId}");
    }

    // 包侧帧视图 = 发布帧 + 当前窗口 + scheduler 持有的两份历史；resolver/plan/command/lifecycle 回调每帧共用一次构造。
    // 执行事件投递可能发生在本帧窗口计算前（Correlate 阶段），此时窗口沿用上一帧值，历史已包含刚记录的条目。
    private CombatFrame PackageView(in CombatFrame frame, bool holdCasts = false)
    {
        var view = frame with
        {
            BurstDisabled = frame.BurstDisabled || _settings?.BurstEnabled == false,
            AoeDisabled = frame.AoeDisabled || _settings?.AoeEnabled == false,
            ExecutionWindow = LastWindow,
            AutoMitigationEnabled = _settings?.AutoMitigation ?? frame.AutoMitigationEnabled,
            ExecutionHistory = _attempts.Snapshot(),
            PriorityRequestHistory = _priority.Queue.Snapshot()
        };
        // 就地刷新共用视图：所有包侧回调都用它，避免按值装箱。
        _callbackFrame.Update(in view, holdCasts);
        return view;
    }

    private CombatFrame ApplyActionToggles(in CombatFrame frame)
    {
        var burstDisabled = frame.BurstDisabled || _settings?.BurstEnabled == false;
        var aoeDisabled = frame.AoeDisabled || _settings?.AoeEnabled == false;
        return burstDisabled == frame.BurstDisabled && aoeDisabled == frame.AoeDisabled
            ? frame
            : frame with { BurstDisabled = burstDisabled, AoeDisabled = aoeDisabled };
    }

    // plan 初始化/边界 + OnUpdate：enabled 且未暂停/停止时每帧调用（与是否在战斗中无关）。
    private void RunLifecycle(in CombatFrame packageFrame, ExecutionHostState hostState, IRotationCallbackHost? rotation, bool enabled, bool paused)
    {
        if (!enabled || paused || _stopped)
            return;
        _plan.ActivePlan?.Initialize(packageFrame, hostState.NowMs);
        // 倒计时观测排在边界之前：取消倒计时会让整条 opener 结束，预算不该再多烧一帧。
        _plan.ObserveCountdown(packageFrame, hostState.NowMs);
        // canAct 只回答"物理上能不能动"；"轮到我了吗"（倒计时偏移、在途 attempt）由状态机自己在
        // CheckBoundaries 里叠加，所以这里不重复判 eligibility。
        _plan.ActivePlan?.CheckBoundaries(packageFrame, hostState.NowMs, _plan.CanStepAct(hostState, LastWindow));
        if (rotation == null)
            return;
        try { rotation.OnUpdate(_callbackFrame, _epoch); }
        catch (Exception exception)
        {
            _diagnostics.Record($"LifecycleError:Update:{exception.GetType().Name}");
            _diagnostics.EmitLifecycleFault("OnUpdate", exception, hostState.NowMs);
        }
    }

    private void Deliver(IRotationCallbackHost? rotation, in CombatFrame frame, ActionAttempt attempt, bool deliver)
    {
        if (!deliver || rotation == null) return;
        // 投递可能发生在本帧 PackageView 之前（Settle 阶段），所以要先把视图刷成这一帧的样子。
        PackageView(in frame);
        try { rotation.OnExecutionEvent(new(ExecutionEventKind.AttemptTransition, attempt.Id, attempt.State, string.Empty, ContractErrorCode.None), _callbackFrame); }
        catch (Exception exception)
        {
            _diagnostics.Record($"ExecutionEventError:{exception.GetType().Name}");
            _diagnostics.EmitExecutionEventFault(attempt.ActionKey.Value, exception, frame.Header.SampledAtMs);
        }
    }

    private static long AttemptWindowMs(ActionKind kind) => kind is ActionKind.Item or ActionKind.Potion ? ItemAttemptWindowMs : ActionAttemptWindowMs;

    private ContractExecutionResult Fail(ContractErrorCode code, ActionIntent intent)
    {
        if (_diagnostics.Enabled)
        {
            _diagnostics.Record($"Error:{code}:{intent.ActionKey.Value}:{intent.Source}");
            _diagnostics.EmitSubmitFailure(code, intent, LastFrame, LastWindow);
        }
        return ContractExecutionResult.Error(code);
    }

    private static void ValidateUnique(IEnumerable<string> names, string kind)
    {
        var values = names.ToArray();
        if (values.Any(string.IsNullOrWhiteSpace) || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw new ArgumentException($"Duplicate or empty {kind}.");
    }
}
