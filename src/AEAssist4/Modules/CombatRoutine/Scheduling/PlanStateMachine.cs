using AEAssist4.CombatRoutine.Contracts;

using System.Collections.ObjectModel;

namespace AEAssist4.CombatRoutine;

// 激活中的 plan 状态机：步骤推进、attempt 绑定观察、重试/跳过/中止策略与状态变化历史。
// 纯值状态机——不持有调度器引用，所有输入由编排层（CombatScheduler）传入。
internal sealed class ActivePlan
{
    private const int HistoryCapacity = 64;
    // 步骤预算：宿主按动作种类给，作者不声明。药水多出来的半秒是它自己的复唱起转需要的余量。
    private const long ActionStepBudgetMs = 1_000;
    private const long PotionStepBudgetMs = 1_500;
    // 倒计时事实消失时，"消失前最后读到多少"高于这个值就判成**取消**而不是归零。
    // 60fps 下自然归零前一定会读到远小于 1 秒的读数；一千毫秒既留了帧间隔的余量，
    // 又不会把"取消在 1.5 秒"当成发车（那 1.5 秒本身仍在正常倒计时的抖动量级里）。
    private const long CountdownCancelledAboveMs = 1_000;
    private readonly PlanDefinition _definition;
    private readonly List<PlanTransition> _history = [];
    // 历史的只读视图：`AsReadOnly()` 每次调用都会新建包装对象，而 `Snapshot` 每帧都被面板读一次。
    // 包装对象共享同一个 List，历史变化自动可见，所以只建一次。
    private readonly ReadOnlyCollection<PlanTransition> _historyView;
    private AttemptId? _bound;
    private int _stepIndex;
    private int _retryCount;
    private long? _deadlineMs;
    // 倒计时观测：上一帧读到的剩余毫秒（null = 这一刻没有倒计时事实）与"是被取消"的判定。
    // 判据只有一条：消失前最后读到多少——归零前一定接近 0，取消则停在任意值（`CountdownCancelledAboveMs`）。
    private long? _lastCountdownMs;
    private bool _countdownCancelled;
    // 是否已经初始化过。不能拿 _deadlineMs 判：没声明截止时间的 plan 永远留着 null，
    // 那样 Initialize 会每帧重跑一次——步骤预算被反复清零，Activated 也会每帧记一条。
    private bool _initialized;
    // 本步预算的使用情况：_stepElapsedMs 只在"这一步能动"的帧里累加（见 CheckBoundaries），
    // _stepTickMs 是上一帧的时间戳（算帧间隔），_stepBudgetArmed 记预算是否已经起算过。
    private long _stepBudgetMs = ActionStepBudgetMs;
    private long _stepElapsedMs;
    private long _stepTickMs;
    private bool _stepBudgetArmed;
    // 本步最近一次给出的意图的种类与槽位：种类决定预算，槽位决定"能动"要不要等 GCD。
    private ActionKind? _lastIntentKind;
    private ActionLane? _lastIntentLane;
    private long? _countdownBindingMs;
    // 本步是否已经用掉"提交前先关本 GCD 周期"的那次机会：关闸只做一次，否则每帧都关会永远等不到下个周期。
    private bool _heldCycleThisStep;
    // 待调度器取走的关闸请求：Select 置位，宿主 ConsumeCycleHoldRequest 取一次即清。
    private bool _holdRequested;
    private long _transitionSequence;
    private long _progressSequence;
    private PlanPreviousOutcome _previousOutcome;
    private PlanCancellationReason _cancellationReason;
    public ActivePlan(PlanDefinition definition, ActivationId activationId) { _definition = definition; ActivationId = activationId; _historyView = _history.AsReadOnly(); }
    public ActivationId ActivationId { get; }
    public PlanState State { get; private set; } = PlanState.Active;
    public PlanAbortReason AbortReason { get; private set; }
    private PlanStepDeclaration Step => _definition.Steps[_stepIndex];
    public PlanInvocation Invocation => new(_definition.Key, Step.Key, ActivationId, _previousOutcome, _retryCount);
    // 本步最近一次意图的槽位：宿主用它判断"能动"要不要额外等 GCD 进排队窗口（见 CombatScheduler.CanStepAct）。
    public ActionLane? StepLane => _lastIntentLane;
    public PlanActivationSnapshot Snapshot => new(State, ActivationId, _definition.Key, State == PlanState.Active ? Step.Key : string.Empty, _stepIndex, _retryCount, _previousOutcome, _bound, _countdownBindingMs, _deadlineMs, ProjectedStepDeadlineMs, AbortReason, _cancellationReason, _historyView);
    // 逐帧日志要的标量读数：不走 Snapshot 只是为了少一次结构体拷贝，历史视图本身已经缓存。
    /// <summary>plan 声明键。</summary>
    public string PlanKey => _definition.Key;
    /// <summary>当前步骤键；plan 已结束时为空串（那时步骤下标已经越界，不能读 Step）。</summary>
    public string StepKey => State == PlanState.Active ? Step.Key : string.Empty;
    /// <summary>当前步骤下标。</summary>
    public int StepIndex => _stepIndex;
    /// <summary>当前步骤的重试次数。</summary>
    public int RetryCount => _retryCount;
    /// <summary>取消原因（非取消结束为默认值）。</summary>
    public PlanCancellationReason CancellationReason => _cancellationReason;
    /// <summary>历史条目序号：每加一条历史就 +1，全程单调。`Wait` 也 +1，所以它不能当"有没有进展"用。</summary>
    public long TransitionSequence => _transitionSequence;
    /// <summary>
    /// 进展序号：只在**真有进展**的状态变化上 +1，单调。诊断探测器比的是它。
    /// </summary>
    /// <remarks>
    /// 排除 <see cref="PlanTransitionKind.Waited"/> 与 <see cref="PlanTransitionKind.ExecuteSelected"/>：
    /// 前者是"这一帧没机会"，后者是"这一帧选中了这一步"，两者都是一帧一次的常态。
    /// 若计入，诊断环形缓冲一秒内就被常态条目刷满，出问题时面板上看不到真正的进展。
    /// </remarks>
    public long ProgressSequence => _progressSequence;
    /// <summary>
    /// 把 <see cref="ProgressSequence"/> 推到当前值的那一次状态变化的种类（**`Waited` 与 `ExecuteSelected` 都不算**）。
    /// </summary>
    /// <remarks>
    /// 只给日志用，供诊断区分是重试、跳过、确认还是被 forced 请求打断。
    /// **种类不参与"变没变"的比较**（比较维度是 `ProgressSequence`）：拿种类去比就等于每帧一行。
    /// </remarks>
    public PlanTransitionKind LastProgressKind { get; private set; }
    /// <summary>
    /// 最近一次状态变化的时刻（帧时间轴毫秒）。plan 结束时它就是这个 plan 的结束时刻。
    /// 给宿主的重触发节流用（`PlanCoordinator.Request`）：一个刚中止的 plan 不让立刻原样重来，
    /// 见那里的注释。**直接读字段而不是翻 `_history`**：`Snapshot` 的那次 `AsReadOnly()` 会分配，
    /// 而这条路径在每帧的触发规则上。
    /// </summary>
    public long LastTransitionMs { get; private set; }
    // 预算还没起算就不报（null）；起算后按"剩余预算 + 上一帧时刻"推算，让诊断看到的是当前节奏下的用尽时刻。
    private long? ProjectedStepDeadlineMs => State != PlanState.Active || !_stepBudgetArmed ? null : _stepTickMs + (_stepBudgetMs - _stepElapsedMs);
    public void Initialize(CombatFrame frame, long nowMs)
    {
        if (_initialized || State != PlanState.Active) return;
        _initialized = true;
        _deadlineMs = _definition.DeadlineMs is { } duration ? nowMs + duration : null;
        ResetStepBudget(nowMs);
        if (Step.CountdownOffsetMs != null)
            _countdownBindingMs = frame.Encounter.CountdownRemainingMs;
        Add(PlanTransitionKind.Activated, nowMs);
    }
    // canAct 由编排层给：这一步此刻能不能真的动（动画锁清零、没读条、本周期没被关闸，GCD 步骤还要 GCD 进排队窗口）。
    // 预算只在这些帧里走——不然一个刚进最前面的 GCD 步骤会把 1 秒全烧在等 GCD 转好上，永远等不到自己那一拍。
    //
    // **还要叠加本状态机自己的"轮到我了没有"（`IsEligible`）**：声明了倒计时偏移的步骤（opener 的第一步）
    // 在倒计时到点之前本来就不该出手，那段时间不是"等不到机会"，而是"时机没到"。
    // 只看物理条件的话，倒计时一开始就激活的 opener 会拿 13 秒的等待去烧 1 秒的步骤预算，
    // 到点时 plan 早就 StepTimedOut 中止了——**技能一次都放不出去**。
    public void CheckBoundaries(CombatFrame frame, long nowMs, bool canAct)
    {
        if (State != PlanState.Active) return;
        if (_deadlineMs is { } deadline && nowMs >= deadline) { Abort(PlanAbortReason.DeadlineExpired, nowMs); return; }
        canAct = canAct && IsEligible(frame);
        var delta = nowMs - _stepTickMs;
        _stepTickMs = nowMs;
        if (!canAct || delta <= 0)
            return;
        _stepBudgetArmed = true;
        _stepElapsedMs += delta;
        if (_stepElapsedMs >= _stepBudgetMs)
            Fail(PlanAbortReason.StepTimedOut, nowMs, _lastIntentKind);
    }
    public bool IsEligible(CombatFrame frame)
    {
        if (State != PlanState.Active || _bound != null) return false;
        if (Step.CountdownOffsetMs is { } offset)
        {
            // 倒计时事实消失有两种原因：**打完了**（归零）与**被取消**。只有前者算"到点"；
            // 取消必须等 `PlanCoordinator` 把这个 plan 取消掉（见 `ObserveCountdown`）。
            // 这里只读状态、不改状态：`IsEligible` 会被日志判定与编排层各调一次，副作用会重复。
            if (_countdownCancelled) return false;
            // 消失且没被判成取消 = 归零，满足 `<= offset`。
            var countdown = _lastCountdownMs ?? 0;
            if (countdown > offset) return false;
        }
        return true;
    }

    // 倒计时事实的逐帧观测。**取消与归零必须分开**：`CountdownRemainingMs` 消失本身不说明是哪一种，
    // 唯一可用的证据是"消失前最后读到多少"——归零前一定会读数掉到接近 0，取消则停在任意值。
    //
    // 没有这一档的话，`IsEligible` 把 null 一律当 0，若倒计时中途被取消会导致 opener 误开怪。
    public void ObserveCountdown(in CombatFrame frame)
    {
        if (State != PlanState.Active || Step.CountdownOffsetMs is null)
            return;
        if (frame.Encounter.CountdownRemainingMs is { } remaining)
        {
            _lastCountdownMs = remaining;
            return;
        }
        if (_lastCountdownMs is { } last && last > CountdownCancelledAboveMs)
            _countdownCancelled = true;
    }

    /// <summary>倒计时在这条 plan 的等待期间被取消（由 <see cref="ObserveCountdown"/> 观测到）。</summary>
    public bool CountdownCancelled => _countdownCancelled;
    public ActionIntent? Wait(long nowMs) { _previousOutcome = PlanPreviousOutcome.Waited; Add(PlanTransitionKind.Waited, nowMs); return null; }
    // 步骤给出意图后，若它要求"提交前先关掉本 GCD 周期"，本步就交回 null 让宿主去关闸，等下个周期再谈。
    // 只做一次：关闸生效期间调度器本来也不会提交任何东西，重复关就没意义了。
    public ActionIntent? Select(ActionIntent intent, long nowMs)
    {
        Add(PlanTransitionKind.ExecuteSelected, nowMs);
        // 意图的种类和槽位在这里第一次暴露出来：种类决定本步预算（药水 1.5 秒、动作 1 秒），
        // 槽位告诉宿主"能动"要不要等 GCD。
        _lastIntentKind = intent.Kind;
        _lastIntentLane = intent.Lane;
        _stepBudgetMs = intent.Kind is ActionKind.Item or ActionKind.Potion ? PotionStepBudgetMs : ActionStepBudgetMs;
        if (!intent.HoldGcdCycle || _heldCycleThisStep)
            return intent;
        _heldCycleThisStep = true;
        _holdRequested = true;
        _previousOutcome = PlanPreviousOutcome.Waited;
        Add(PlanTransitionKind.Waited, nowMs);
        return null;
    }
    // 取走关闸请求：取一次就清，保证只关当前这一个 GCD 周期。
    public bool ConsumeCycleHoldRequest() { if (!_holdRequested) return false; _holdRequested = false; return true; }
    public void Bind(AttemptId id, long nowMs) { _bound = id; Add(PlanTransitionKind.AttemptBound, nowMs, id); }
    public void Observe(IReadOnlyList<ActionAttempt> attempts, long nowMs)
    {
        if (_bound is not { } id)
            return;

        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            if (attempt.Id != id)
                continue;

            if (attempt.State == ActionAttemptState.Confirmed)
            {
                _bound = null;
                _previousOutcome = PlanPreviousOutcome.Confirmed;
                Add(PlanTransitionKind.Confirmed, nowMs, id);
                AdvanceStep(nowMs);
            }
            else if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut or ActionAttemptState.Cancelled)
            { _bound = null; Fail(attempt.State switch { ActionAttemptState.Rejected => PlanAbortReason.AttemptRejected, ActionAttemptState.TimedOut => PlanAbortReason.AttemptTimedOut, _ => PlanAbortReason.AttemptCancelled }, nowMs, attempt.ActionKind); }

            return;
        }
    }
    public void Fail(PlanAbortReason reason, long nowMs, ActionKind? kind)
    {
        if (State != PlanState.Active) return;
        // 道具/药水：失败原因作者分不出来（背包里没有、正在复唱、服务器没认），处理方式却都一样——
        // 跳过本步、plan 继续。所以这类失败由宿主兜底，作者声明的 FailurePolicy/MaxRetries 对它们不生效。
        if (kind is ActionKind.Item or ActionKind.Potion) { Skip(nowMs); return; }
        if (Step.FailurePolicy == PlanFailurePolicy.Retry && _retryCount < Step.MaxRetries) { _retryCount++; _previousOutcome = PlanPreviousOutcome.Retrying; ResetStepBudget(nowMs); Add(PlanTransitionKind.Retry, nowMs); return; }
        if (Step.FailurePolicy == PlanFailurePolicy.Skip) { Skip(nowMs); return; }
        Abort(reason, nowMs);
    }
    public void Skip(long nowMs) { _previousOutcome = PlanPreviousOutcome.Skipped; Add(PlanTransitionKind.Skipped, nowMs); AdvanceStep(nowMs); }
    public void CompleteStep(long nowMs) => AdvanceStep(nowMs);
    private void AdvanceStep(long nowMs) { if (++_stepIndex >= _definition.Steps.Count) { State = PlanState.Completed; Add(PlanTransitionKind.Completed, nowMs); return; } _retryCount = 0; _bound = null; ResetStepBudget(nowMs); _countdownBindingMs = null; _lastCountdownMs = null; _countdownCancelled = false; _heldCycleThisStep = false; }
    // 重开一次步骤预算：刚换步/重试时还没给出意图，所以先按动作预算算，给出意图后再按种类修正。
    private void ResetStepBudget(long nowMs) { _stepBudgetMs = ActionStepBudgetMs; _stepElapsedMs = 0; _stepBudgetArmed = false; _stepTickMs = nowMs; _lastIntentKind = null; _lastIntentLane = null; }
    public void Abort(PlanAbortReason reason, long nowMs) { if (State != PlanState.Active) return; AbortReason = reason; State = PlanState.Aborted; Add(PlanTransitionKind.Aborted, nowMs); }
    public void Cancel(PlanCancellationReason reason, long nowMs) { if (State != PlanState.Active) return; _cancellationReason = reason; _bound = null; State = PlanState.Cancelled; Add(PlanTransitionKind.Cancelled, nowMs); }
    // 打断：本步不再等那次 attempt 的结算，把当前步骤交回求值。
    //
    // 清 `_bound` 是唯一必需的副作用——`IsEligible` 的守卫就是它，不清的话这一步此后恒不 eligible，
    // plan 会卡在同一步直到 attempt 三秒后超时（"按了应急热键之后起手就不动了"就是这个形态）。
    // 刻意不置"下帧重评"标志：那会绕过 `IsEligible`，让在途的旧 attempt 继续推进同一个步骤，
    // 同一步骤可能被推两步。
    //
    // 预算必须一起重开，否则按已烧掉的时间算账，下一帧就跑进 `Fail(StepTimedOut)`；
    // `_lastIntentKind` / `_lastIntentLane` 要在重置后装回去——它们决定 `CanStepAct` 里
    // "GCD 步骤要等 GCD 进排队窗口"那条豁免，清掉会让等窗口的时间照烧预算（与 spec plans:55
    // "窗口关闭属于等待、不 Abort"相悖）。`_heldCycleThisStep` 与 `AdvanceStep` 一样清掉。
    public void Interrupt(long nowMs)
    {
        if (State != PlanState.Active) return;
        _bound = null;
        _previousOutcome = PlanPreviousOutcome.Interrupted;
        var intentKind = _lastIntentKind;
        var intentLane = _lastIntentLane;
        ResetStepBudget(nowMs);
        // 预算按当前帧重算，但本步"最近给出的意图"那对读数要装回去（见上方注释）。
        _lastIntentKind = intentKind;
        _lastIntentLane = intentLane;
        _heldCycleThisStep = false;
        Add(PlanTransitionKind.Interrupted, nowMs);
    }
    // 恢复：plan 截止要整体后移，步骤预算的帧间隔从恢复这一刻重新起算（暂停期间不能算进预算）。
    public void Resume(long nowMs, long delta) { if (_deadlineMs != null) _deadlineMs += delta; _stepTickMs = nowMs; }
    // 状态变化入历史。`LastTransitionMs` 每条都更新（宿主的重触发节流要的是"最后一次变化"），
    // 但 `ProgressSequence` 只认**真有进展**的那些——`Waited` 与 `ExecuteSelected` 是一帧一次的常态，
    // 见 `ProgressSequence` 的注释。`_history` 与 `TransitionSequence` 不受影响：那是历史条目的编号。
    private void Add(PlanTransitionKind kind, long nowMs, AttemptId? attemptId = null)
    {
        if (_history.Count == HistoryCapacity)
            _history.RemoveAt(0);
        _history.Add(new(++_transitionSequence, nowMs, ActivationId, _definition.Key, State == PlanState.Active ? Step.Key : string.Empty, kind, _retryCount, attemptId, AbortReason, _cancellationReason));
        if (kind is not PlanTransitionKind.Waited and not PlanTransitionKind.ExecuteSelected)
        {
            _progressSequence++;
            LastProgressKind = kind;
        }
        LastTransitionMs = nowMs;
    }
}
