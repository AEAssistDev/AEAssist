using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine;

// 调度器的诊断口：诊断环形缓冲、全部日志门控、以及各发射点。
//
// 从 CombatScheduler 拆出来是因为这一组只写自己的字段；它读的主类状态（帧、窗口、
// plan、会话）一律经显式参数传进来，所以搬走不必拆任何共享状态。
//
// 全部成员只在 `enabled` 为真时才真正干活。门控类型与用法见 Framework/Log/LogGates.cs。
internal sealed class SchedulerDiagnostics(bool enabled)
{
    private const int DiagnosticCapacity = 128;
    // `ACR diag:` 那个 Debug 镜像的节拍：同一个诊断键 250ms 最多一行（= 每秒最多 4 行/键）。
    // 取 250ms 而不是"每帧一次"或"每秒一次"：这是**镜像**，不是记录——环形缓冲里那条一条不少，
    // 而落盘的那一份只需要证明"这段状态还在"，不需要复刻帧率。
    private const int DiagnosticMirrorPeriodMs = 250;

    private readonly List<string> _diagnostics = [];
    // 帧时间：`NoteFrame` 每帧写一次（调度链上只有一个时间来源——帧戳）。
    // 它只给 `Record` 的 Debug 镜像门控用；那个入口的调用方（resolver 扫描、attempt 迁移、
    // plan 迁移探测）手里没有帧时间，硬塞一个形参就得改九处调用点和一个 `Action<string>` 委托，
    // 换来的只是"把同一个数搬两遍"。
    private long _nowMs;
    // `ACR diag:` Debug 镜像的按 (诊断键) 限流。环形缓冲**不**受限——面板要的是最近 128 条事实，
    // 而那 128 条正是被 `ACR plan:` 的刷屏冲掉的那一份（本任务修的是刷屏本身，不是把它藏起来）。
    private LogKeyPeriodicGate _diagMirrorGate;

    // 「最近一次裁决」寄存器。**它先于本类内的每一道门控写**——门控正是把重复事件压掉的东西，
    // 写在门控之后等于继承了要绕开的盲区。理由与各写入点见 DebugVerdicts.cs 的文件头，
    // 以及 Modules/CombatRoutine/Scheduling/AGENTS.md 的「裁决寄存器」一节。
    private readonly DebugVerdictRegisters _verdicts = new(enabled);
    // 门控不进 readonly：EmitFault 要把它们按 ref 传给共用的发射器。
    private LogChangeGate _failGate;
    private LogPeriodicGate _noDecisionGate;
    private LogKeyChangeGate _requestRejectGate;
    private LogOnceSet _openerMissGate;
    private LogOnceSet _resolverFaultGate;
    private LogPeriodicGate _resolverFaultRepeat;
    private LogOnceSet _lifecycleFaultGate;
    private LogPeriodicGate _lifecycleFaultRepeat;
    private LogOnceSet _planCallbackFaultGate;
    private LogPeriodicGate _planCallbackFaultRepeat;
    private LogOnceSet _executionEventFaultGate;
    private LogPeriodicGate _executionEventFaultRepeat;
    // 无决策区间：从上次真的提交了动作算起。"这个状态持续了多久"比"现在是什么状态"有用得多。
    private long? _noDecisionSinceMs;
    // 本帧 resolver 链走过几条规则、其中几条给出了决策。用来区分"规则跑了但都说 no"
    // 和"规则根本没跑"——这两者在只有窗口读数时长得一模一样。
    private int _rulesEvaluated;
    private int _rulesDecided;
    // plan 迁移探测器的观测值：状态机自己的迁移历史是热路径上不该读的（AsReadOnly 会分配），
    // 所以由编排层每帧比一次标量。**`ProgressSequence` 必须在比较集里**：前四个标量只回答
    // "plan 现在是什么状态"，而 `Interrupt` 一个都不改（plan 仍然是 Active、仍然在同一个步骤上），
    // 于是"按了应急热键之后起手就不动了"在日志与面板上都完全不存在。序号才是"刚刚发生过一次迁移"。
    //
    // **比的是 `ProgressSequence`，不是 `TransitionSequence`**：后者连 `Waited` 也 +1，而等待型步骤
    // 每帧都给一条 `Waited`（参考 ACR 在动作不可用时就是每帧返回 Wait），于是这个探测器的输出频率
    // 会等于帧率——实测 30 个连续 Wait 帧发 30 条 `ACR plan:`，128 条的诊断环形缓冲几秒内被冲干净，
    // 面板上别的行全被挤掉。`ProgressSequence` 只在非 `Waited` 的迁移上走。
    //
    // **比 `ProgressSequence` 还不够：`ExecuteSelected` 也得排除**（2026-10-18）。
    // 一个 GCD 步骤的意图在它还没进排队窗口时会被提交门挡回来，而 `Select` 在提交门**之前**——
    // 于是这个步骤每帧都被"选中"一次、每帧记一条 `ExecuteSelected`，步骤本身一步没动。
    // 真机实测（`Log-2026101715.log`，17 分钟）：`ACR plan:` 1009 行，其中同一个步骤
    // `08.raging-strikes#7 last=ExecuteSelected` 占 249 行 / 2.4 秒——恰好是帧率。
    // 所以判据落在 `ActivePlan.ProgressSequence` 里（那里排除了两种"一帧一次的常态"），
    // **这里刻意一行都不改**：缺陷在"什么算进展"，不在"在哪探测"。
    private PlanState _observedPlanState = PlanState.Idle;
    private PlanAbortReason _observedPlanAbort = PlanAbortReason.None;
    private PlanCancellationReason _observedPlanCancel = PlanCancellationReason.None;
    private long _observedPlanActivation;
    private long _observedPlanProgress;

    public bool Enabled => enabled;

    public IReadOnlyList<string> Diagnostics => _diagnostics;

    // 全部「最近一次裁决」寄存器的一次性快照。**按需构造**，不是每帧——调试取数只在有人问的时候读它。
    public DebugVerdictSnapshot Verdicts => _verdicts.Capture();

    // 每帧一次（由调度器在刷新 `LastFrame` 那一行旁边调）：序号与时刻，用来分辨"状态如此"与"帧循环根本没跑"。
    // `_nowMs` 是同一个帧时间戳，供 `Record` 的 Debug 镜像门控用（见字段声明处）。
    public void NoteFrame(long sampledAtMs)
    {
        _nowMs = sampledAtMs;
        _verdicts.NoteFrame(sampledAtMs);
    }

    // 提交成功。
    public void NoteSubmitOk(in ActionIntent intent, uint actualId, in ExecutionHostState state, long atMs)
        => _verdicts.NoteSubmitOk(intent, actualId, state, atMs);

    // plan 卡住的两种形态（寄存器版；日志那两条各有 3 秒门控，写在门控之内会让读数最长陈旧 3 秒）。
    public void NotePlanWait(string planKey, string stepKey, long atMs) => _verdicts.NotePlanWait(planKey, stepKey, atMs);

    public void NotePlanWindowBlock(string planKey, string stepKey, string actionKey, long atMs)
        => _verdicts.NotePlanWindowBlock(planKey, stepKey, actionKey, atMs);

    // 每帧起点复位本帧的规则计数。
    public void NoteFrameStart()
    {
        _rulesEvaluated = 0;
        _rulesDecided = 0;
    }

    public void NoteRuleEvaluated()
    {
        if (enabled) _rulesEvaluated++;
    }

    public void NoteRuleDecided()
    {
        if (enabled) _rulesDecided++;
    }

    // 有人做出了决策：no-decision 的"已经持续多久"从这里重新起算。
    public void NoteCommitSuccess() => _noDecisionSinceMs = null;

    // 整包没有声明对应 policy 的 opener 时要不要报一条（同一个 policy 只报一次）。
    public bool ShouldLogOpenerMiss(int policy) => enabled && _openerMissGate.ShouldLog(policy);

    // plan 卡住的两条诊断（各 3 秒最多一条）。
    //
    // 存在的理由是一次真实的排障：真机上"倒计时结束了一个技能都没放"，而整份日志里既没有
    // `no-decision`（那是 resolver 链的），也没有 `submit failed`（提交根本没走到）——
    // plan 路径的"停在某一步等"**当时是完全静默的**，只能靠面板上那个不动的 `plan=` 读数猜。
    // 现在两种卡法各有一条：产出了意图但被提交门挡住（window-blocked），以及步骤回调一直给 Wait。
    private LogPeriodicGate _planWindowBlockGate;
    private LogPeriodicGate _planWaitGate;
    public bool ShouldLogPlanWindowBlock(long nowMs) => enabled && _planWindowBlockGate.ShouldLog(nowMs, 3_000);
    public bool ShouldLogPlanWait(long nowMs) => enabled && _planWaitGate.ShouldLog(nowMs, 3_000);

    // 优先级请求被拒的日志。包在这里的入口很多（热键、时间轴、命名命令、resolver），返回点有七八处，
    // 所以包一层比逐处插桩可靠。热键/时间轴级联过来的 forced 请求被静默丢掉，
    // 正是"我按了但没出技能"的常见原因——而它以前在日志里完全不存在。
    public void LogRequestRejected(string sourceKey, string actionKey, PriorityRequestSubmitOutcome outcome, PriorityRequestReason reason, long nowMs)
    {
        if (!enabled || outcome == PriorityRequestSubmitOutcome.Accepted)
            return;
        // 寄存器在门控之前：`_requestRejectGate` 按 (来源) 2 秒压一次，被压掉的那些同样是"发生过"。
        _verdicts.NoteRequestRejected(sourceKey, actionKey, outcome, reason, nowMs);
        if (!_requestRejectGate.ShouldLog(sourceKey, nowMs, 2_000, out var suppressed))
            return;
        CoreLogger.Info($"ACR request rejected: source={sourceKey} action={actionKey} outcome={outcome} reason={reason} suppressed={suppressed}");
    }

    public void Record(string value)
    {
        if (!enabled)
            return;
        // 顺带把这条结构化 trace 写进日志：一个 if 就把那个 128 条的环形缓冲（此前没有任何 UI 读它）
        // 变成 Debug 构建下真实可见的输出。先判级别再插值——Release 里 Serilog 也会过滤掉，
        // 但那时字符串已经白拼了一遍。
        //
        // **镜像按 (诊断键) 250ms 限流，环形缓冲不限**。理由是一次真机实测（2026-10-17，17 分钟）：
        // 全场 2602 行 DBG 里有一大截是同一句 `ACR diag: Resolver:Always:target-guard:StopForFrame`
        // ——没目标时它每帧一条，约 104 行/秒。镜像的用途是"这段状态还在不在"，不是"复刻帧率"。
        //
        // 键取**整行的哈希**：诊断行的形状是 `Kind:subject:outcome`（`Resolver:{key}:{outcome}`、
        // `Error:{code}:{action}:{source}`、`ACR plan: ...`），同一段状态每帧产生的行逐字相同，
        // 所以行哈希就是那一类诊断的稳定键，而且不分配、不需要第二个形参。取整行而不是前缀是刻意的：
        // `StopForFrame` 与 `NoIntent` 是**两条**诊断，各该有各的 250ms，不该互相压掉。
        // 哈希碰撞只会让两条不同的行共用一次放行额度——对日志无害（与 `LogOnceSet` 同一条取舍）。
        if (CoreLogger.IsDebugEnabled && _diagMirrorGate.ShouldLog(value.GetHashCode(), _nowMs, DiagnosticMirrorPeriodMs))
            CoreLogger.Debug($"ACR diag: {value}");
        if (_diagnostics.Count == DiagnosticCapacity)
            _diagnostics.RemoveAt(0);

        _diagnostics.Add(value);
    }

    // 提交失败的统一出口。Submit 里有六个静默的 Fail 返回点（帧重入、截止过期、窗口未开、锁定失败、
    // live 校验不过、游戏没接受），全部汇到这里——所以一处插桩就能回答"想动但没动成"里的那个为什么。
    //
    // 分级别：窗口/截止/会话过期是"时机没到"，属于正常等待，Info；其余都是"想动但动不了"，Warning。
    public void EmitSubmitFailure(ContractErrorCode code, ActionIntent intent, in CombatFrame lastFrame, in ExecutionWindow window)
    {
        // **寄存器先于门控写**：下面那道 `_failGate` 正是把重复事件压掉的东西——同一个动作反复栽在
        // 同一个码上时它只在 2 秒里放行一条，而那恰好是最需要看见"它还在栽"的时候。这一行是整个
        // 「最近一次裁决」寄存器存在的理由。
        _verdicts.NoteSubmitFailure(code, intent, window, lastFrame.Header.SampledAtMs);
        // 门控吃 (动作, 错误码) 的合成哈希：同一个动作反复栽在同一个码上才是"没有新信息"，
        // 换了动作或换了错误码就该立刻再报一条。合成哈希不分配。
        var key = (intent.ActionKey.Value.GetHashCode() * 397) ^ (int)code;
        if (!_failGate.ShouldLog(key, lastFrame.Header.SampledAtMs, 2_000, out var suppressed))
            return;

        var message = $"ACR submit failed: code={code} action={intent.ActionKey.Value} lane={intent.Lane} source={intent.Source} "
            + $"window[gcd:{window.CanSubmitGcd} ogcd:{window.CanSubmitOgcd} closed:{window.ClosedForCycle} remain:{window.GcdRemainingMs}] "
            + $"suppressed={suppressed}";
        if (code is ContractErrorCode.WindowUnavailable or ContractErrorCode.DeadlineExpired or ContractErrorCode.StaleSession)
            CoreLogger.Info(message);
        else
            CoreLogger.Warning(message);
    }

    // plan 迁移探测器：每帧比一次标量，变了才报。一个探测器覆盖全部迁移入口
    // （RequestPlan / Complete / Skip / Abort / Interrupt / Cancel / opener 激活 / 步骤超时），
    // 不必在七八处各插一条，也就不会漏掉任何一条路径。
    //
    // 特意不读 `ActivePlan.Snapshot`：那一次的 `_history.AsReadOnly()` 每帧都分配。
    //
    // 比的是**进展序号**（见上方字段注释）：等待型步骤每帧都产生一条 `Waited`，
    // 若拿 `TransitionSequence` 去比，这个探测器就退化成每帧一条。
    //
    // 报出去的地方有两处、判据是同一个：日志那份 `ACR plan:`，以及诊断环形缓冲（面板读的就是它）。
    // 两处都写是刻意的——用户会把日志交回来，而面板是现场唯一能看的东西，两者不该有各自的判据。
    //
    // 两处都写也意味着**测试只钉得住环形缓冲那一半**：日志那一半要钉就得装
    // `CoreLogger.SetDalamudLog`（进程级静态），那要求本测试类加入
    // `[Collection("CoreLogger Dalamud sink")]`。这里刻意不付那个代价——判据是同一个，
    // 钉住 `Record` 就等于钉住了"什么时候报"，而"报什么"由 `message` 一处构造。
    public void EmitPlanTransition(ActivePlan? plan, long nowMs)
    {
        var state = plan?.State ?? PlanState.Idle;
        var abort = plan?.AbortReason ?? PlanAbortReason.None;
        var cancel = plan?.CancellationReason ?? PlanCancellationReason.None;
        var activation = plan?.ActivationId.Value ?? 0;
        var progress = plan?.ProgressSequence ?? 0;
        if (state == _observedPlanState && abort == _observedPlanAbort
            && cancel == _observedPlanCancel && activation == _observedPlanActivation
            && progress == _observedPlanProgress)
            return;

        _observedPlanState = state;
        _observedPlanAbort = abort;
        _observedPlanCancel = cancel;
        _observedPlanActivation = activation;
        _observedPlanProgress = progress;
        // 寄存器写在"确实变了"之后：没变就不算一次裁决，写它等于把它退化成每帧一条。
        _verdicts.NotePlanTransition(plan, nowMs);
        // 回到"没有 plan"本身不算事件——结束的那一条（Completed / Aborted / …）上一帧已经报过了。
        if (plan is null)
            return;

        // `last=` 是"让 progress 走到这个值的那一次迁移"。它**不参与上面那道变化比较**（比较维度仍是
        // ProgressSequence）：`Waited` 每帧一条，把种类算进"变没变"就是每帧一行。
        // 种类集合跟着 `ProgressSequence` 收紧：`Waited` 与 `ExecuteSelected` 都不在里面，
        // 所以 `last=` 现在是"最近一次**真**进展的种类"（它答不出"每帧都被选中"，
        // 那个形态由 3 秒一条的 `ACR plan window-blocked:` 负责报）。
        // 这里用 `ToString()` 是安全的——它在变化检查**之后**才求值，而真正的迁移是稀有事件（每帧至多一次、
        // 通常几秒一次）；被门控挡在门外的那些帧连这行字符串都不会拼。
        // **别写成 `plan?.…`**：上面那道 `plan is null` 早返回已经把流分析收窄成非空，
        // 这里再补一个 `?.` 会把它**退回"可能为空"**，于是下一行拼消息时 CS8602 说 `plan` 可能为空。
        // `LastProgressKind` 是**非可空**的 `PlanTransitionKind`（`PlanStateMachine.cs:93`），所以这里直接
        // `ToString()`。以前写的是 `last?.ToString() ?? "-"`，那个 `"-"` 分支从来没有值走过——
        // 它看起来像"还没进展时报个横线"，实际永远打的是枚举的第一个成员。
        var last = plan.LastProgressKind;
        var message = $"ACR plan: key={plan.PlanKey} activation={activation} state={state} abort={abort} cancel={cancel} step={plan.StepKey}#{plan.StepIndex} retry={plan.RetryCount} progress={progress} last={last}";
        CoreLogger.Info(message);
        Record(message);
    }

    // "为什么没出技能"的主line：只在"本来能动、但没人给出意图"时报，且按固定节奏。
    // 战斗外、等 GCD 这类正常静止不该刷屏，但也不能完全静默——卡住时它就是唯一的线索。
    //
    // `stopFrame` 区分两种"没有意图"：规则自己叫停本帧（`StopForFrame` / plan 请求被接受）是**决策**，
    // 不是没人决策。这两者要分得开——一个 ACR 的停止条件永远不清零时，作者的 bug 只在这里看得见，
    // 所以不排除它，而是如实标出来。
    public void EmitNoDecision(in CombatFrame frame, in ExecutionHostState state, bool stopFrame, in ExecutionWindow window, ActivePlan? plan, PackageSessionKey session)
    {
        if (frame.Encounter.InCombat == false)
            return;
        // 窗口本来就关着说明时机未到（在等 GCD、动画锁没清零、本周期已经出过动作），那是正常节奏。
        if (!window.CanSubmitGcd && !window.CanSubmitOgcd)
            return;
        // 区间起算点必须在门控**之前**落，否则它会被钉在"第一次真的打日志"的时刻，
        // 而那句话报的是"已经僵了多久"——门控的 3 秒窗口会让它每次少数 3 秒。
        _noDecisionSinceMs ??= state.NowMs;
        // 寄存器同样在门控之前：那道 3 秒定时器是为日志的节奏设的，不是为"现在还在不在僵"设的。
        _verdicts.NoteNoDecision(state.NowMs - _noDecisionSinceMs.Value, stopFrame, _rulesDecided, _rulesEvaluated, state.NowMs);
        if (!_noDecisionGate.ShouldLog(state.NowMs, 3_000))
            return;

        var planText = plan is null ? "Idle" : $"{plan.PlanKey}/{plan.State}/{plan.StepKey}";
        CoreLogger.Info($"ACR no-decision: forMs={state.NowMs - _noDecisionSinceMs} stopped={stopFrame} inCombat={frame.Encounter.InCombat} countdown={frame.Encounter.CountdownRemainingMs} "
            + $"gcd={state.GcdRemainingMs:F0}/{state.GcdDurationMs:F0} lock={state.AnimationLockMs:F0} casting={state.IsCasting} cycle={state.GcdCycle} "
            + $"weave={window.RemainingWeaveCapacity}/{window.AllowedWeaves} used={window.ConfirmedWeaveCount}+{window.SubmittedWeaveReservations} secondHalf={window.SecondHalfOpen} closed={window.ClosedForCycle} "
            + $"plan={planText} rules={_rulesDecided}/{_rulesEvaluated} session={session}");
    }

    public void EmitResolverFault(string detail, Exception exception, long nowMs)
        => EmitFault(ref _resolverFaultGate, ref _resolverFaultRepeat, "resolver", detail, exception, nowMs);

    public void EmitLifecycleFault(string detail, Exception exception, long nowMs)
        => EmitFault(ref _lifecycleFaultGate, ref _lifecycleFaultRepeat, "lifecycle", detail, exception, nowMs);

    public void EmitPlanCallbackFault(string detail, Exception exception, long nowMs)
        => EmitFault(ref _planCallbackFaultGate, ref _planCallbackFaultRepeat, "plan callback", detail, exception, nowMs);

    public void EmitExecutionEventFault(string detail, Exception exception, long nowMs)
        => EmitFault(ref _executionEventFaultGate, ref _executionEventFaultRepeat, "execution event", detail, exception, nowMs);

    // 异常隔离点的统一日志：首次打完整异常（堆栈是定位作者代码的唯一线索），之后只在固定节奏上
    // 确认"还在抛"，不再重复堆栈。
    //
    // 寄存器在**每次**都写（不进门控）：堆栈折叠成计数是给日志的，而"最近一次故障是什么"不该被折叠掉。
    private void EmitFault(ref LogOnceSet seen, ref LogPeriodicGate repeat, string kind, string detail, Exception exception, long nowMs)
    {
        var type = exception.GetType().Name;
        _verdicts.NoteFault(kind, detail, type, nowMs);
        if (seen.ShouldLog(type.GetHashCode()))
        {
            CoreLogger.Warning($"ACR {kind} fault in '{detail}': {exception}");
            return;
        }

        if (repeat.ShouldLog(nowMs, 3_000))
            CoreLogger.Warning($"ACR {kind} fault in '{detail}': still throwing {type}.");
    }

    // 会话边界清门控。不清的话"每个 key 只报一次"会退化成"每个进程只报一次"——
    // 重载之后同一个 resolver 再抛异常就再也看不见了。
    //
    // **清的是"带 key / 带状态"的那些**（`LogOnceSet` 与 `LogChangeGate`）。纯时间型的
    // `LogPeriodicGate` 不清：它自己按时间恢复，清了只会让重载后立刻多出一条。
    //
    // plan 迁移的观测值也**不清**：`ActivePlan` 的激活序号是全程单调、永不重用的，
    // 清了反而会把一个已经报过的终态（如 Aborted）在边界之后重报一遍。
    public void ResetGates()
    {
        _failGate.Reset();
        _requestRejectGate.Reset();
        _openerMissGate.Reset();
        _resolverFaultGate.Reset();
        _resolverFaultRepeat.Reset();
        _lifecycleFaultGate.Reset();
        _lifecycleFaultRepeat.Reset();
        _planCallbackFaultGate.Reset();
        _planCallbackFaultRepeat.Reset();
        _executionEventFaultGate.Reset();
        _executionEventFaultRepeat.Reset();
        _noDecisionSinceMs = null;
    }
}
