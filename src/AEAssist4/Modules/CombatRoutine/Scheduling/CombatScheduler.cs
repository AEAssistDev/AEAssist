using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;
// ResolvedActionTarget 现在住在 Framework 层，需显式引用。这里用逐类型别名而非整个命名空间 using：
// 后者会把 MemApi 的 ActionKind 引进来，与本文件依赖的契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine;

// 战斗调度核心：resolver/计划/优先级请求/实用动作汇入同一调度器，帧内至多一次成功动作提交。
// 职责只有编排——attempt 记账（AttemptLedger）、优先级请求（PriorityRequestQueue）、
// plan 状态机（ActivePlan）、resolver 目录（ResolverDirectory）各自独立成件。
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
    private readonly FrameView _callbackFrame = new();
    // 迁移回调每帧要交给 ledger 三次（关联/道具确认/超时）。方法组每转一次都会分配一个委托，
    // 缓存成字段，稳态帧才真的是零分配。
    private readonly AttemptTransitioned _onAttemptTransition;
    private readonly SchedulerDiagnostics _diagnostics;
    private readonly PlanCoordinator _plan;
    private readonly PriorityRequestFacade _priority = new();
    private long _epoch = 1;
    private long _executingFrame = long.MinValue;
    // 最后一次已知的帧时间。`LastFrame` 是"最近一次包侧视图"（含窗口与两份历史），而这里是它的
    // 时间戳单值——帧外的暂停/停止/卸载/换 scope 只需要时间，不需要帧体，也免得再拷一次那个 840 字节的帧。
    // 站点在 `ExecuteFrame` 里紧挨 `LastFrame` 那一行：执行门与 `RunLifecycle` 都在它之后才可能早返回，
    // 所以"跑过任何一帧"就等于"这里已经有值"，而跳帧（`TryPublish` 返回 false）根本进不来这里——
    // 跳帧没有可采样的时刻，那时候"最后一次已知的帧时间"本就该保持不动。首帧之前它是 0：
    // 那是"还没有过任何一帧"的哨兵，不是被当成真实时刻用的 0。
    private long _lastFrameMs;
    private bool _submittedThisFrame;
    private bool _stopped;
    /// <summary>本帧 opener 是否刚被激活（倒计时/战斗开始）。每帧开头清零，供 service 层读取后自动启用。</summary>
    internal bool OpenerJustActivated { get; private set; }
    /// <summary>开怪窗口还剩多少毫秒（0 = 没开）。诊断心跳与离线用例读这一个读数。</summary>
    internal long PullWindowRemainingMs => Math.Max(0, _pullWindowUntilMs - _lastFrameMs);
    private bool _entered;
    private long? _pausedAt;
    private uint? _observedTerritory;
    private ulong? _observedRuntimeSession;
    private JobId? _observedJob;
    // 倒计时归零后的"开怪窗口"结束时刻（帧时间轴）。**这是宿主唯一能从战斗外把 ACR 拉进决策的信号。**
    //
    // 2026-10-18 真机故障：`SelectIntent` 的 resolver 分支在 `InCombat == false` 时直接返回，
    // 而倒计时归零到第一发动作落地之间游戏仍然报"不在战斗"。于是**没有脚本化 opener 的 ACR**
    // （AI 诗人包、Demo2）在倒计时结束后一发都不出手，日志里只剩一行
    // `ACR opener: no opener plan declared for policy=Countdown`，随后 `countdown=-`、`inCombat=0`、
    // `attempts=+0`。倒计时是**外部给的"马上开打"承诺**，不是某个 ACR 的实现细节，不该要求
    // 每个包都写一个 opener 才能开工。
    private long _pullWindowUntilMs;
    // 上一帧看到的倒计时剩余（null = 这一刻没有倒计时）。只用来识别"倒计时从最后一秒内消失"。
    private long? _lastCountdownMs;
    // 结算上下文：迁移回调需要时间戳 / rotation / 投递用帧，逐帧随调用传入（见 Settle/BeginDetachedSettlement）。
    // 时间戳与帧体分开持有是刻意的：**时间戳永远有**（detach 场景取 `_lastFrameMs`），帧体只在
    // "有活着的包可以收这一发的事件"时才在——detach 场景没有人收，`Settle` 与帧外的 `Stop(rotation, frame)`
    // 才写帧体，所以 `OnAttemptTransition` 判空后再投递。
    private long _settleAtMs;
    private IRotationCallbackHost? _settleRotation;
    private CombatFrame? _settleFrame;
    private bool _settleDeliver;


    public CombatScheduler(bool diagnosticsEnabled = true)
    {
        _diagnostics = new(diagnosticsEnabled);
        _plan = new(_diagnostics);
        _resolvers = new(_plan, _diagnostics);
        _onAttemptTransition = OnAttemptTransition;
        _attempts = new(AttemptCapacity, ExecutionHistoryCapacity, _diagnostics.Record);
    }

    public long Epoch => _epoch;
    public IReadOnlyList<ActionAttempt> Attempts => _attempts.Attempts;
    // 累计提交数（单调）。`Attempts.Count` 有容量上限会停在 64，别拿它当"提交了多少发"。
    public long SubmittedCount => _attempts.SubmittedCount;
    public IReadOnlyList<string> Diagnostics => _diagnostics.Diagnostics;

    // 「最近一次裁决」寄存器组的快照。**那道调用侧 `if (_diagnostics.Enabled)` 刻意不动**：
    // 它同时门着四条最要紧的日志行（含 `ACR submit ok:`），挪掉它是在调度热路径上动条件、
    // 还会改变 benchmark 基线的成立条件。代价是门控关着时这里全空——快照里的
    // `DiagnosticsEnabled` 就是为了让"空"能自解释成"门控关着"而不是"什么都没发生"。
    public DebugVerdictSnapshot Verdicts => _diagnostics.Verdicts;
    public PlanState PlanState => _plan.State;
    public PlanAbortReason PlanAbortReason => _plan.AbortReason;
    public PlanActivationSnapshot? ActivePlanSnapshot => _plan.Snapshot;
    // 激活中 plan 的迁移序号（无 plan 时为 0）。`Interrupt` 这种"不改状态、只交回求值"的迁移
    // 在快照的四个标量上一个都看不出来，序号是唯一读得起的形状。
    internal long ActivePlanTransitionSequence => _plan.ActivePlan?.TransitionSequence ?? 0;
    // 激活中 plan 的**进展**序号（无 plan 时为 0）：只在真有进展的迁移上走——
    // `Waited`（这一帧没机会）与 `ExecuteSelected`（这一帧选中了这一步）**都不算**。
    // 今天没有生产读者（面板读的是 `Snapshot` 的历史）：它的用途是给"探测器的报出频率"做断言——
    // 等待型步骤每帧产生 `Waited`、被提交门挡回来的步骤每帧产生 `ExecuteSelected`，
    // 有它才能把"每帧一条"与"只在真有进展时一条"分开。
    internal long ActivePlanProgressSequence => _plan.ActivePlan?.ProgressSequence ?? 0;
    public ExecutionWindow LastWindow { get; private set; }
    public PriorityRequestHistory PriorityRequestHistory => _priority.History;
    public ContractExecutionResult LastResult { get; private set; }

    // 最近一次包侧视图对应的帧（含窗口与两份历史），供帧间命名流程（UI/热键/timeline 触发）复用。
    public CombatFrame LastFrame { get; private set; }

    // 最近一帧的宿主状态（GCD / 动画锁 / 周期号 / weave 上限），供调试投影按点查询读取。
    //
    // **它是一次 64 字节的栈拷贝，与旁边 `LastFrame` 那行同性质**，所以没有门控——"为了调试加的一行
    // 会不会拖慢热路径"在这里的答案是"与既有那行一样不拖"。
    //
    // **新旧度**：`FrameworkDispatcher` 的排空优先级是 0、帧协调器是 5，所以从调试 RPC 读到的永远是
    // **上一帧结束时**的状态。这是良性的而不是缺陷——`PackageView` 只在协调器内改写，排空期间没有人
    // 动那份缓冲，因此读不到半更新的帧。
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
        // 先使所有未确认 attempt 终止，再删除全部旧包 callback 可达的调度状态。
        BeginDetachedSettlement();
        _attempts.CancelSubmitted(_onAttemptTransition);
        // 时间一律取自帧，不引入第二个时钟：同一队列里 request 的 CreatedAtMs/ExpiresAtMs 都是
        // frame.Header.SampledAtMs（见 SubmitPriorityRequest），最终时刻时间戳必须落在同一时间轴上。
        _priority.UnloadPublication(PriorityRequestHistoryState.Cancelled, ContractErrorCode.StaleSession, LastFrame.Header.SampledAtMs);
        _resolvers.Reset();
        _attempts.Reset();
        _plan.Reset();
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
        return _priority.SubmitCore(template, ownerSession, epoch, source, frame, host, rotation);
    }

    internal PriorityRequestResult CancelPriorityRequest(RequestId requestId, PackageSessionKey ownerSession, long nowMs)
        => _priority.Cancel(requestId, ownerSession, nowMs);

    public NamedCommandResult InvokeNamedCommand(string name, CombatFrame frame, IRotationCallbackHost rotation)
    {
        if (_stopped || !_priority.HasCommand(name)) return NamedCommandResult.Rejected;
        // 这条路径在帧外被调（ImGui 按钮 / 热键），手里的 frame 是 LastFrame；先刷新共用视图再派发。
        PackageView(frame);
        var result = rotation.InvokeNamedCommand(_callbackFrame, name, _epoch);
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
        if (paused) _pausedAt ??= nowMs;
        else if (_pausedAt is { } started)
        {
            _plan.ActivePlan?.Resume(nowMs, nowMs - started);
            _pausedAt = null;
        }
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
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
        // 这条是 stop/restart 路径的投递；**选择路径**（`RotationManager.SelectRotation`）才会消费返回值
        // 并据此让 selection 失败。这里丢掉结果是有意的：Enter 的 fault 已经由 registry 边界记了 Warning，
        // 而"进没进去"不影响本状态机（`Restart` 之后照常进入，跟 Exit fault 继续 stop 是同一条纪律）。
        _ = rotation.OnEnter();
        _entered = true;
    }

    public void MarkEntered(bool entered) => _entered = entered;

    public void Stop(IRotationCallbackHost? rotation, CombatFrame frame)
    {
        if (_stopped) return;
        _stopped = true;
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
        // Reset 不再是独立时机（v12）：Stop 只投这一次 Exit。留这一行是为了记下"这里少了一个 OnReset"。
        // 结果丢掉同上：Exit 的 fault 不许挡住 stop（spec: rotation-loading:156），registry 已经记了 Warning。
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

    public ExecutionWindow CalculateWindow(ExecutionHostState state, long? prePullOpenMs = null)
    {
        // 复唱剩余归零 = 这一圈的排队窗口已经走到头。ledger 用它判断"排队那一发还会不会来"（见 `Summarize`）。
        var (confirmedWeaves, submittedGcd, submittedOgcd) = _attempts.Summarize(_epoch, state.GcdCycle, state.NowMs, state.GcdRemainingMs <= 0);
        // 策略上限只封顶，不参与实际容量计算。提前算因为"没有 GCD 周期"时要用它当兜底。
        var policyMaximum = state.AllowTripleWeave ? Math.Max(state.MaxWeaves, 3) : Math.Min(state.MaxWeaves, 2);
        // GCD 复唱组**从未起转过**（总时长与剩余同时为 0）：此刻没有 GCD 周期可插，oGCD 不受插槽容量约束，
        // 按策略上限放开。非战斗/开场前就是这一档，也是"没 GCD 说明现在 GCD 随便用"的同一件事的另一面。
        //
        // **两个 0 必须同时成立，这个"与"是安全边界**：读不到 GCD 时 `GetGCDDurationMs()` 也报 0，
        // 但 `GetRemainingGCDMs()` 报的是 600 哨兵，于是这里为假、走下面的物理公式得到 0 插槽——
        // "读不到"仍然落在两条 lane 都关的那一段（守恒区间见 Framework/MemApi/AGENTS.md）。
        // 只判 duration 一个 0 会把"读不到"错当成"没有周期"，oGCD lane 会在读不到 GCD 时敞开，
        // 比原来返回 0（只放行 GCD lane）更糟。回归网：`AnUnreadableGcdDoesNotReportTheGcdAsReady`。
        var noGcdCycle = state.GcdDurationMs <= 0 && state.GcdRemainingMs <= 0;
        // **GCD 已就绪、周期还在跑的那个瞬间，oGCD 是"独立一发"，不是"织入"。**
        //
        // 织入的物理含义是"要塞进这一段 GCD 剩余时间里"：分子 `GcdRemainingMs - 锁 - 延迟 - 余量`
        // 在 `GcdRemainingMs == 0` 时必然为负 ⇒ 容量 0。但 `GcdRemainingMs == 0` 意味着
        // **GCD 已经转好、只是还没交下一发**，这一段根本没有 GCD 在走，oGCD 打出去不挤占任何东西
        // ——它就是"下一发 GCD 之前顺手交的那一发"，与 `noGcdCycle` 是同一件事的两种到达方式。
        //
        // 按 0 算会造成一个真实的死锁（`DeathRecoveryPolicyTests` 的死亡场景实测）：复活后规划器
        // 把 oGCD 排在首步（内核认为合法），宿主容量 0 恒拒，GCD lane 又因首动作归 oGCD lane 而
        // 让路 ⇒ **两边加起来整整 10 秒零动作**，且每帧重算仍排同一发（世界没变）。
        //
        // 修在宿主这一层而不是内核的 `IsLegal` 里：这是**装配的窗口算术**，不是职业的合法性事实。
        // 一度把它写成内核判据（"GCD 就绪时 oGCD 非法"），代价是候选域在最常见的时刻失去 oGCD，
        // 一次跑出 29 条红（`CandidateDomainCoversEveryActionKind` 看不到 `Ogcd`、
        // `BardWorldParityTests` 在"歌 116"上与世界分叉）。细节见那条撤掉的注释。
        var standaloneOgcd = state.GcdDurationMs > 0 && state.GcdRemainingMs <= 0;
        // 实际可容纳插数：从动画锁清零那一刻起算，每插消耗一份锁预算，
        // 最后一插要留出"自身锁 + 延迟 + 余量"，保证 GCD 结束前放得下；预算非法视为不可插。
        var weavesThatFit = noGcdCycle ? policyMaximum
            : state.WeaveLockBudgetMs <= 0 ? 0
            : Math.Max(0, (int)((state.GcdRemainingMs - state.AnimationLockMs - state.LatencyMs - state.SafetyMarginMs) / state.WeaveLockBudgetMs));
        var usedWeaves = confirmedWeaves + submittedOgcd;
        // `weavesThatFit` 是**从此刻起**还能插几发；已经用掉的插槽不能再从它里面扣一次。
        // 旧写法把"整周期容量"和"从此刻起容量"混在一起，第一发之后必然判 0——真机"双插窗口
        // 只打一发、九天/碎心被拖"就是这么来的。现在把两者分开：
        //   * `RemainingWeaveCapacity` = 从现在起还能插几发（给提交门用）；
        //   * `AllowedWeaves`         = 本周期总容量（= 已用 + 还能插，给旧读数/展示用）。
        // GCD 已经预约但还没起转时，下一拍的动画锁会吃掉窗口，先按 0 算，等下一帧锁真的起来再重算。
        var remainingWeaves = submittedGcd
            ? 0
            : Math.Min(Math.Max(0, policyMaximum - usedWeaves), weavesThatFit);
        var allowedWeaves = usedWeaves + remainingWeaves;
        // 关闸：plan 要求本 GCD 周期不再出任何动作。释放条件就是"等到下个 GCD 开始"的两个时刻之一——
        // GCD 转好进入排队窗口（可以放下一个 GCD 了），或者周期号翻页。
        // 发起关闸的那次 plan 激活必须还在进行，否则 plan 结束/被打断后会白白空一个周期。
        var closed = state.GcdRemainingMs > ActionQueueWindowMs && _plan.IsCycleClosed(state.GcdCycle);
        var canGcd = !_stopped && !closed && !state.IsCasting && !submittedGcd && state.GcdRemainingMs <= ActionQueueWindowMs;
        // oGCD 队列事实只看"能不能发"；容量够不够由提交门按具体意图判定（plan 的第三插会放宽到物理上限）。
        // **不在途就整条关**（原来的 `submittedOgcd == 0` 已被删掉，2026-10-17 真机故障）：
        // 一个在途的 oGCD 本来就通过 `usedWeaves`（`confirmedWeaves + submittedOgcd`）占着一个插槽，
        // 再叠一道"在途就整条 lane 关"只会把"游戏那边认不出这一发、要等 3000ms 超时"变成
        // 三秒里一发 oGCD 都插不进去——真机上就是"充能满了的 Empyreal Arrow / Sidewinder 很少用"。
        // 动画锁那道门（`AnimationLockMs <= 0`）仍然保证不会在锁里硬插：实测诗人 20 条动作的锁都是
        // 588–593ms（`WORLD lock` 的 `peak`，见 `docs/combat-routine-release-baseline.md` 的
        // "动画锁实测"），而提交侧的 `MemApiAction.IsReady` 也把锁算进"不就绪"——所以这里放开只会让
        // 意图在 `ValidateLive` 里被拒，不会多插一发。
        var ogcdQueueOpen = !_stopped && !closed && !state.IsCasting && state.AnimationLockMs <= 0;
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
    /// 这个读数与 `playable` 是两个不同的东西，别合并：`playable` 说的是"战斗已经开始了"，
    /// 它决定要不要跑普通决策 lane；而这个读数说的是"外部承诺再过多少毫秒就开打"，
    /// 它决定**预拉动作能不能落地**。合并起来就回到"倒计时里只允许请求固定 plan"。
    /// <para>
    /// **窗口从"最后一刻"改成"整个倒计时"**：以前这里写的是 `remaining &lt;= PrePullLeadMs`，
    /// 于是"能提前多久出手"由宿主用 1.5 秒一刀切。可"提前多久"本来就该由**动作自己的落地延迟**
    /// 与"会不会提前把 Boss 拉起来"决定——爆发药可以提前几秒喝，武器技能只能压到最后一刻。
    /// 那件事只有规划器算得出来（它知道每个候选的读条与目标需求），宿主不该替它决定。
    /// 现在宿主只回答"还在倒计时吗、还剩多久"，判据在
    /// `BardPlanningKernel.IsLegal` 的预拉门上。
    /// </para>
    /// </remarks>
    private static long? PrePullOpenMsOf(in CombatFrame frame)
    {
        if (frame.Encounter.InCombat == true)
            return null;
        if (frame.Encounter.CountdownRemainingMs is not { } remaining || remaining < 0)
            return null;
        return remaining;
    }

    /// <summary>
    /// 预拉窗口的**命名保留位**。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 以前这里是"预拉窗口的长度"（1 500 ms），现在窗口是"整个倒计时"，
    /// 这个常量不再封顶任何东西。保留它是因为它是**对外可见的读数**（`ContractsSurface.txt`
    /// 与测试读它），而删掉一个公开常量会连带改契约快照；留着并如实说明它已经不封顶，
    /// 比让读者从"常量还在、语义没了"里猜要好。
    /// </para>
    /// <para>
    /// 真正的判据在包侧：<see cref="ActionIntent.PrePull"/> 由作者声明，
    /// 而"提前这么久会不会把 Boss 拉起来"由规划内核按动作的落地延迟算。
    /// </para>
    /// </remarks>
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
    //        → 宿主 Utility（冲刺/药水/物品）
    //        → 激活中的 Plan（序列步骤）
    //        → High 请求（比常规 resolver 更优先的插队动作）
    //        → Resolver 链（Always → Gcd → Ogcd 队列，声明序即优先级）
    //   5. 提交（Commit → Submit）：窗口校验 → 锁定目标 → live 验证 → 游戏 request → attempt 记账。
    //      窗口未开放是正常等待（静默跳过）；提交失败按错误码终止本帧，不 fallback。
    public ContractExecutionResult ExecuteFrame(CombatFrame frame, ExecutionHostState hostState, IActionExecutionHost host, IRotationCallbackHost? rotation, bool enabled, bool paused)
    {
        LastResult = default;
        _executingFrame = frame.Header.SampledAtMs;
        _submittedThisFrame = false;
        OpenerJustActivated = false;
        _diagnostics.NoteFrameStart();
        ObserveScope(frame);
        ObservePullWindow(frame);
        TryActivateOpener(frame);
        Settle(frame, hostState.NowMs, rotation, enabled && !paused && !_stopped);
        _priority.Queue.Expire(hostState.NowMs);
        LastWindow = CalculateWindow(hostState, PrePullOpenMsOf(frame));
        // 包侧回调统一看到补齐后的帧：发布帧 + 本帧执行窗口 + scheduler 持有的两份历史。每帧只构造一次并只装箱一次。
        var packageFrame = PackageView(frame);
        LastFrame = packageFrame;
        LastHostState = hostState;
        // 帧时间轴的"最后一次已知时间"就在这一行定下来：它是帧外入口（Stop / UnloadPublication /
        // ObserveScope 的 detach 结算）唯一的时间来源，也是 `LastFrame.Header.SampledAtMs` 的同一个值。
        _lastFrameMs = packageFrame.Header.SampledAtMs;
        _diagnostics.NoteFrame(packageFrame.Header.SampledAtMs);
        RunLifecycle(packageFrame, hostState, rotation, enabled, paused);
        // plan 迁移探测器放在生命周期之后：这一帧里 plan 可能被激活、推进、中止或取消，
        // 位置放到最后才能一次看全，而不必在七八个迁移入口各插一条。
        if (_diagnostics.Enabled)
            _diagnostics.EmitPlanTransition(_plan.ActivePlan, packageFrame.Header.SampledAtMs);
        if (!enabled || paused || _stopped)
            return LastResult;

        var decision = SelectIntent(frame, packageFrame, hostState, rotation);
        if (decision.StopFrame || decision.Intent is not { } intent)
        {
            if (_diagnostics.Enabled && decision.Intent is null)
                _diagnostics.EmitNoDecision(frame, hostState, decision.StopFrame, LastWindow, _plan.ActivePlan, _priority.Session);
            return LastResult;
        }
        return Commit(decision, intent, packageFrame, hostState, host, rotation);
    }

    // 帧内意图决策结果：来源决定提交后的反馈路径（仅 Plan 来源能推进/失败 plan；优先级请求需记账）。
    private readonly record struct FrameDecision(
        ActionIntent? Intent,
        DecisionSource Source,
        PendingPriorityRequest? PrioritySource,
        bool StopFrame);

    // 本帧意图的决策来源：决定提交后的反馈路径。
    private enum DecisionSource : byte
    {
        None,
        ForcedRequest,
        Utility,
        Plan,
        HighRequest,
        Resolver
    }

    private FrameDecision SelectIntent(CombatFrame frame, CombatFrame packageFrame, ExecutionHostState hostState, IRotationCallbackHost? rotation)
    {
        // 战斗相关性 gate：Plan 推进与 Resolver 只在战斗中、倒计时窗口内、或倒计时归零后的开怪窗口里运行；
        // Forced 请求与宿主 utility（冲刺/药水/物品）是显式发起，不在战斗外拦截。
        var pullWindowOpen = PullWindowOpen(frame.Header.SampledAtMs);
        var combatRelevant = CombatRelevant(frame, pullWindowOpen);
        // 让位给 GCD 的 plan 步骤意图：只在"resolver 链没给出别的动作"时才用它（见下面的出口）。
        ActionIntent? deferredPlanIntent = null;

        // Forced：外部强制动作，赢过一切（选择时已按窗口过滤）；InterruptPlan 策略下立即打断激活中的 plan。
        var forced = _priority.Queue.Select(PriorityClass.Forced, LastWindow);
        if (forced is not null)
        {
            if (forced.Template.InterruptionPolicy == PriorityInterruptionPolicy.InterruptPlan)
                InterruptPlan(hostState.NowMs);
            return new(forced.Intent, DecisionSource.ForcedRequest, forced, false);
        }

        // 宿主 utility：窗口未开放 = 正常等待（静默跳过，且后续 resolver 队列不参与——显式请求等待时不让填充动作插队）。
        if (_priority.PendingUtility is { } utility)
            return ExecutionWindowGates.Allows(utility, LastWindow)
                ? new(utility, DecisionSource.Utility, null, false)
                : default;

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
            if (planned is { } plannedIntent)
            {
                if (!ExecutionWindowGates.Allows(plannedIntent, LastWindow, planStep: true))
                {
                    // 寄存器先于门控：那道门是 3 秒定时器，"现在还在被挡"与"3 秒前被挡过"是两件事。
                    _diagnostics.NotePlanWindowBlock(_plan.ActivePlan?.PlanKey ?? string.Empty, _plan.ActivePlan?.StepKey ?? string.Empty,
                        plannedIntent.ActionKey.Value, packageFrame.Header.SampledAtMs);
                    // 步骤给出了意图，但提交门没放行。这条以前完全不存在：作者只看到"plan 停在某一步"，
                    // 分不出"窗口没开"和"步骤在等时机"。门的四个输入一起报出来才判得动。
                    if (_diagnostics.ShouldLogPlanWindowBlock(packageFrame.Header.SampledAtMs))
                        CoreLogger.Warning($"ACR plan window-blocked: action={plannedIntent.ActionKey.Value} lane={plannedIntent.Lane} weave={plannedIntent.Weave} "
                            + $"closed={LastWindow.ClosedForCycle} ogcdOpen={LastWindow.OgcdQueueOpen} canGcd={LastWindow.CanSubmitGcd} "
                            + $"weaves={LastWindow.ConfirmedWeaveCount}+{LastWindow.SubmittedWeaveReservations}/{LastWindow.AllowedWeaves} secondHalf={LastWindow.SecondHalfOpen}");
                    // 被挡回来的是 plan 的 oGCD、而 GCD 现在就能交出去：这一帧不许连 GCD lane 一起停。
                    // 钉的缺陷（D1，2026-10-21）：3G100 的 09.radiant-finale（插槽 0）与 11.empyreal-arrow
                    // 被提交门挡回后这里直接返回，resolver 的 GCD 一直没机会，直到步骤预算耗尽（StepTimedOut
                    // → Skip）才在 8.2s / 11.2s 补上——两拍各晚 500ms。
                    // 只放行 GCD：这一步是 oGCD 且 GCD 进了排队窗口时，本周期物理插槽本来就是 0
                    // （`weavesThatFit==0`，见 `CalculateWindow`），resolver 的 Gcd lane 不会挤掉它想要的插槽。
                    if (plannedIntent.Lane == ActionLane.Gcd || !LastWindow.CanSubmitGcd)
                        return default;
                }
                else
                {
                    // GCD 优先：这一帧 GCD 已经进排队窗口、而这一步是"有位置就插"的 oGCD 时，先让 GCD lane 出招。
                    //
                    // 真机故障（2026-10-17）：起手的 Asap oGCD 与 19ms 后的 GCD 落在同一个 GCD 边界上，
                    // 游戏按顺序先执行 oGCD，它的动画锁让那一圈 GCD 晚 638ms 才起转——日志里就是 3.058s 那条间隔。
                    // 让位只顺延一帧：resolver 链没给出 GCD 时（下面那个分支）这一步仍会被交出去，所以不会卡住。
                    if (ShouldLetGcdGoFirst(plannedIntent))
                        deferredPlanIntent = plannedIntent;
                    else
                        return new(plannedIntent, DecisionSource.Plan, null, false);
                }
            }
            // 步骤回调返回了 Wait（或压根没被调到）：plan 停在某一步上不动，而这在日志里曾经一个字都没有。
            // 判据里最要紧的是 `eligible`——**声明了倒计时偏移的步骤在到点前本来就不该出手**，
            // 那种等待不是故障；而"eligible 为真却一直 Wait"才指向动作不可用或作者逻辑。
            else if (_plan.ActivePlan is { State: PlanState.Active } activePlan)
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
        var high = _priority.Queue.Select(PriorityClass.High, LastWindow);
        if (high is not null)
            return new(high.Intent, DecisionSource.HighRequest, high, false);

        // Resolver 链：InCombat 明确为 false（战斗外）时不开放，**开怪窗口与倒计时里除外**——倒计时归零是
        // 外部给的"马上开打"，第一发本来就落在服务器把 InCombat 翻成 true 之前。没有这条例外，
        // 任何"没有脚本化 opener"的 ACR（AI 诗人包、Demo2）在倒计时结束后都一发不出（2026-10-18 真机）。
        //
        // **倒计时里不是"完全不许出手"，而是"只许出手那一发显式声明的预拉动作"。**
        // 旧实现是"倒计时里只跑 Always 守卫、只接受请求 plan"（见 `planRequestsOnly`），
        // 那等于把倒计时的选招权交给一份写死的序列：能预铺 DoT，是因为有人在 `BardOpeners` 里
        // 抄了一条 `countdown: 1_500` 的步骤；换一个别的"该在开打前做的事"就得再抄一条。
        // W2 把这件事翻过来：倒计时进到最后 `PrePullLeadMs` 之内时，两条决策 lane 照常跑，
        // 但它们交出的意图只有 `ActionIntent.PrePull == true` 的才会被接受（`IsPrePullAllowed`）。
        // 谁该预拉、预拉哪一发，由 owner 自己从当帧事实决定；宿主只负责封顶时间窗——
        // 猜错也不会把 Boss 提前拉起来，因为窗口在倒计时取消时立刻消失。
        var playable = frame.Encounter.InCombat != false || pullWindowOpen;
        var countdownRunning = frame.Encounter.CountdownRemainingMs is >= 0;
        if (rotation == null || (!playable && !countdownRunning))
            return default;
        var (intent, stopFrame) = _resolvers.Resolve(
            rotation,
            _callbackFrame,
            _epoch,
            LastWindow,
            planRequestsOnly: !playable && !countdownRunning,
            prePullOnly: !playable && countdownRunning);
        if (stopFrame)
            return new(null, DecisionSource.None, null, true);
        if (intent is not null)
        {
            // 战斗还没开始：只有作者显式声明的预拉动作能落地，其余一律当"这一帧没有决定"。
            if (!playable && !IsPrePullAllowed(intent.Value, LastWindow))
                return default;
            return new(intent, DecisionSource.Resolver, null, false);
        }
        // resolver 链没给出动作：把刚才给 GCD 让位的那一步交出去。这一帧它只是排在 GCD 后面，没有被丢掉。
        return deferredPlanIntent is { } deferred ? new(deferred, DecisionSource.Plan, null, false) : default;
    }

    // 这一步该不该给 GCD 让位：它是 oGCD、"有位置就插"，而本帧 GCD 已经能交出去（进排队窗口且本周期还没提交过）。
    // 条件是 `CanSubmitGcd`——它已经把"本周期已提交过 GCD"和"还没进排队窗口"两件事都算进去了。
    private bool ShouldLetGcdGoFirst(ActionIntent intent)
        => intent.Lane != ActionLane.Gcd
            && intent.Weave == WeaveTiming.Asap
            && LastWindow.CanSubmitGcd;

    // 提交与提交后反馈：优先级请求记账 → plan 推进/失败 → fire-and-forget 当帧确认。
    private ContractExecutionResult Commit(FrameDecision decision, ActionIntent intent, CombatFrame packageFrame, ExecutionHostState hostState, IActionExecutionHost host, IRotationCallbackHost? rotation)
    {
        // 有人做出了决策：no-decision 的那个"已经持续多久"从这里重新起算。
        _diagnostics.NoteCommitSuccess();
        if (decision.PrioritySource is { } priority)
            _priority.Queue.RecordSelected(priority, hostState.NowMs);
        LastResult = Submit(intent, packageFrame, hostState, host, rotation, decision.PrioritySource, decision.Source == DecisionSource.Plan);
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
        // **失败反馈覆盖全部来源**（P2-WP5 的 `ResolverSubmissionFailureIsObservable`）。
        //
        // 上面那一格只覆盖 `Plan`：resolver 来源的提交（AI 包绝大部分动作）被
        // `ValidateLive` 挡回时，作者**拿不到任何回调**。于是"我以为打了、其实被宿主挡了"
        // 在读数上与"打了但没命中"完全同形——而那是最难归因的一类。
        //
        // 这里对**任何**来源都发一次只读通知；`planStep` 不影响：作者要的是
        // "这一发有没有出去"。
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

    private ContractExecutionResult Submit(ActionIntent intent, CombatFrame frame, ExecutionHostState state, IActionExecutionHost host, IRotationCallbackHost? rotation, PendingPriorityRequest? prioritySource, bool planStep)
    {
        // 请求门在调用前关闭，因此 host 重入也不能在同一 frame 发起第二次游戏请求。
        if (_executingFrame != frame.Header.SampledAtMs || _submittedThisFrame)
            return Fail(ContractErrorCode.WindowUnavailable, intent);

        var currentWindow = CalculateWindow(state);
        if (intent.DeadlineMs is { } deadline && state.NowMs > deadline)
            return Fail(ContractErrorCode.DeadlineExpired, intent);
        if (!ExecutionWindowGates.Allows(intent, currentWindow, planStep))
            return Fail(ContractErrorCode.WindowUnavailable, intent);
        var frozen = prioritySource is { } source ? new FrozenSubmission(ContractErrorCode.None, source.ActualId, source.Frozen) : host.Freeze(intent, frame);
        if (frozen.ErrorCode != ContractErrorCode.None || frozen.Target is null)
            return Fail(frozen.ErrorCode, intent);
        var liveError = host.ValidateLive(intent, frozen.ActualId, frozen.Target.Value);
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
        var attempt = new ActionAttempt(id, state.ActorId, intent.ActionKey, intent.Kind, frozen.ActualId, intent.Lane, targetObjectId, (long)boundary, state.NowMs + AttemptWindowMs(intent.Kind), ActionAttemptState.Submitted, state.GcdCycle, intent.Source)
        {
            TargetLocationYalms = frozen.Target.Value.Kind == ResolvedActionTargetKind.Location ? frozen.Target.Value.Location : null,
            // 提交时刻：GCD 预留的第二个释放判据要按"提交之后"算，见 `AttemptLedger.Summarize`。
            SubmittedAtMs = state.NowMs
        };
        _attempts.Add(attempt);
        // 执行历史记录 Submitted 起点状态。
        _attempts.RecordSubmitted(attempt, state.NowMs);
        _diagnostics.Record($"Submitted:{id.Epoch}:{id.Sequence}");
        // 这条是整份日志里最该有的一行：到底出了什么、什么顺序、打给谁。
        // 不做限流——它的出现频率本来就等于动作频率（GCD 2.5 秒上下，每秒 1~3 次），
        // 而"完整的动作序列"恰恰是复盘旋转对不对时唯一不能缺的东西。
        if (_diagnostics.Enabled)
        {
            _diagnostics.NoteSubmitOk(intent, frozen.ActualId, state, state.NowMs);
            CoreLogger.Info($"ACR submit ok: action={intent.ActionKey.Value} id={frozen.ActualId} kind={intent.Kind} lane={intent.Lane} weave={intent.Weave} target={DescribeTarget(frozen.Target.Value)} source={intent.Source} cycle={state.GcdCycle} gcdRemain={state.GcdRemainingMs:F0} attempt={id.Epoch}:{id.Sequence} confirm={intent.ConfirmPolicy}");
        }
        Deliver(rotation, frame, attempt, true);
        return ContractExecutionResult.Submitted(id);
    }

    // 目标的日志表示：对象目标报 id，位置目标报坐标（两位小数，免得刷出一串浮点噪声）。
    private static string DescribeTarget(in ResolvedActionTarget target) => target.Kind == ResolvedActionTargetKind.ObjectId
        ? $"object:{target.ObjectId}"
        : $"location:{target.Location.X:F2},{target.Location.Y:F2},{target.Location.Z:F2}";

    // 步骤在帧里的动作状态，供"plan 停在某一步"的诊断用。
    //
    // 步骤键的约定是 `SequenceStep.Number` 编出来的 `"{序号}.{动作键}"`（如 `01.windbite`），
    // 所以按首个 `.` 拆出动作键再去动作表里找同名条目。**这只是诊断的方便法门，不是语义契约**：
    // 作者完全可以不走 `Number` 命名（自定义起手的步骤键就是纯序号），这时它老实报"没找到"，
    // 不猜、也不拿第一个条目顶替——诊断给错线索比不给更坏。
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

    // 结算：事件关联 + 超时（迁移副作用经 OnAttemptTransition），plan 观察随后。
    private void Settle(CombatFrame frame, long nowMs, IRotationCallbackHost? rotation, bool deliver)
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

    // detach 场景（stop/reload/scope 变更）的迁移上下文：无 rotation、不投递、时间取最后一次已知的帧时间。
    // 以前这里把帧设成 `default(CombatFrame)`，于是结算时间戳是 0——不是"没有时间"，而是"插件启动那一刻"，
    // 于是 attempt ledger 写下 OccurredAtMs = 0。执行历史里那些 0 时刻的条目会长期留在窗口里（每次被挤掉的
    // 都是常规提交），而 CutoffMs 是"已被挤掉的最旧时刻"，于是一路被拖到真实时间之前；停在 0 只是
    // "整段历史里一条带真实时刻的记录都没被挤掉"那个更极端的情形。两条口径都让 CutoffMs 失去它唯一的用途：
    // 表达"这段区间查不到 ≠ 这段区间没发生"。
    private void BeginDetachedSettlement()
    {
        _settleAtMs = _lastFrameMs;
        _settleRotation = null;
        _settleFrame = null;
        _settleDeliver = false;
    }

    // attempt 结束后的副作用（顺序与迁移语义一致）：请求绑定结算 → 失败警告 → 执行历史 → 诊断 → 包侧事件投递。
    private void OnAttemptTransition(int index, ActionAttemptState state, ContractErrorCode evidence)
    {
        var attempt = _attempts.Attempts[index];
        var requestId = _priority.Queue.TakeBound(attempt.Id);
        if (requestId is { } bound)
            _priority.Queue.RecordAttemptTerminal(bound, state, _settleAtMs);
        // 服务器拒绝/超时 = 该次动作失败：记警告日志（含来源），队列已释放，本帧/后续帧的决策管线可再决策。
        if (state is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
            CoreLogger.Warning($"Combat action attempt {state}: action={attempt.ActualId} key={attempt.ActionKey.Value} source={attempt.Source} evidence={evidence}{DescribeAttemptRecast(attempt)}");
        _attempts.RecordTerminal(attempt, requestId, _settleAtMs, state);
        _diagnostics.Record($"{state}:{attempt.Id.Sequence}");
        if (_settleFrame is { } settleFrame)
            Deliver(_settleRotation, settleFrame, attempt, _settleDeliver);
    }

    // 超时/被拒那一行以前只有一个 `evidence=None` 常量，等于没写判据。这里补一条**能分病因**的读数：
    // 这一发此刻在不在复唱里。在复唱里（剩余 > 0）说明它确实执行过，那么病因是"动作序号推进了但反查不出
    // 是哪个动作"（少报，见 `MemApiCombatFrameSnapshotSource` 的 identity miss）；不在复唱里说明
    // 游戏压根没执行它。两者的排查方向完全不同，而在此之前它们长得一模一样——
    // 2026-10-17 真机 10 条超时只能靠人肉对复唱组才分清。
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

    private void ObserveScope(CombatFrame frame)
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
            // 换 scope 也把开怪窗口作废：上一张图的倒计时不是这一张图的"马上开打"。
            _pullWindowUntilMs = 0;
            _lastCountdownMs = null;
            _diagnostics.ResetGates();
            // 换 scope 会静默取消 plan、清空优先级请求、终止在途 attempt——今天这些副作用
            // 在日志里完全不可见，事后只会看到"动作序列断了一截"。
            if (_diagnostics.Enabled)
                CoreLogger.Info($"ACR scope: runtime={frame.Header.RuntimeSessionId} territory={frame.Header.TerritoryId} job={currentJob} changed[runtime:{runtimeChanged} territory:{territoryChanged} job:{jobChanged}]");
        }
        _observedRuntimeSession = frame.Header.RuntimeSessionId;
        _observedTerritory = frame.Header.TerritoryId;
        _observedJob = currentJob;
    }

    // 倒计时 → 开怪窗口。只吃帧上的事实，不引入第二个时钟（这条链上时间只有一个来源）。
    //
    // 窗口只在两种输入上打开：①倒计时走进最后一刻；②倒计时从"最后一秒内"直接消失（帧间隔跳过了
    // 那半秒）。中途取消不开窗——那说明这一把不拉了，ACR 应当继续在战斗外保持安静。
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
            // 最后一秒被帧间隔整个跳过（读到 1.4 秒 → 下一帧直接没有倒计时）：上一次读到的值仍然
            // 说明这是"打完倒计时"，补开一次窗口。**已经进过最后一秒的不再补**——那一条在第一分支
            // 里已经开过，重复开会把"窗口到期"变成"每次没倒计时都续期"。
            _pullWindowUntilMs = now + PullWindowMs;
        }

        _lastCountdownMs = countdown;
    }

    // 开怪窗口是否仍然开放：跨"倒计时归零 → 第一发落地 → 服务器把 InCombat 翻成 true"这几帧。
    private bool PullWindowOpen(long nowMs) => nowMs < _pullWindowUntilMs;

    // 战斗相关性：战斗中、倒计时内、或开怪窗口里。Plan 与 resolver 共用这一个判据。
    private static bool CombatRelevant(in CombatFrame frame, bool pullWindowOpen) =>
        frame.Encounter.InCombat != false
        || frame.Encounter.CountdownRemainingMs is >= 0
        || pullWindowOpen;

    private void TryActivateOpener(CombatFrame frame)
    {
        var (activatedKey, policy, alreadyActivated) = _plan.TryActivateOpener(frame);
        if (activatedKey is not null)
        {
            OpenerJustActivated = true;
            if (_diagnostics.Enabled)
                CoreLogger.Info($"ACR opener: activated plan={activatedKey} policy={policy} territory={frame.Header.TerritoryId} runtime={frame.Header.RuntimeSessionId}");
            return;
        }
        if (policy is null || alreadyActivated) return;

        // 倒计时或战斗开始已经成立，但整包没有声明对应 policy 的 opener。这以前是完全静默的：
        // 作者写了 opener 却打错 policy（或压根没写），表现和"时机还没到"一模一样。
        if (_diagnostics.ShouldLogOpenerMiss((int)policy.Value))
            CoreLogger.Info($"ACR opener: no opener plan declared for policy={policy} territory={frame.Header.TerritoryId}");
    }

    // 包侧帧视图 = 发布帧 + 当前窗口 + scheduler 持有的两份历史；resolver/plan/command/lifecycle 回调每帧共用一次构造。
    // 执行事件投递可能发生在本帧窗口计算前（Correlate 阶段），此时窗口沿用上一帧值，历史已包含刚记录的条目。
    private CombatFrame PackageView(CombatFrame frame)
    {
        var view = frame with
        {
            ExecutionWindow = LastWindow,
            ExecutionHistory = _attempts.Snapshot(),
            PriorityRequestHistory = _priority.Queue.Snapshot()
        };
        // 就地刷新共用视图：所有包侧回调都用它，避免按值装箱。
        _callbackFrame.Update(view);
        return view;
    }

    // plan 初始化/边界 + OnUpdate：enabled 且未暂停/停止时每帧调用（与是否在战斗中无关）。
    private void RunLifecycle(CombatFrame packageFrame, ExecutionHostState hostState, IRotationCallbackHost? rotation, bool enabled, bool paused)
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

    private void Deliver(IRotationCallbackHost? rotation, CombatFrame frame, ActionAttempt attempt, bool deliver)
    {
        if (!deliver || rotation == null) return;
        // 投递可能发生在本帧 PackageView 之前（Settle 阶段），所以要先把视图刷成这一帧的样子。
        PackageView(frame);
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
        _diagnostics.Record($"Error:{code}:{intent.ActionKey.Value}:{intent.Source}");
        if (_diagnostics.Enabled)
            _diagnostics.EmitSubmitFailure(code, intent, LastFrame, LastWindow);
        return ContractExecutionResult.Error(code);
    }

    private static void ValidateUnique(IEnumerable<string> names, string kind)
    {
        var values = names.ToArray();
        if (values.Any(string.IsNullOrWhiteSpace) || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw new ArgumentException($"Duplicate or empty {kind}.");
    }
}
