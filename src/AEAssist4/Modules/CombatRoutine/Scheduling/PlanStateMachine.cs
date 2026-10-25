using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 激活中的 plan 状态机：步骤推进、attempt 绑定观察、重试/跳过/中止策略与迁移历史。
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
    public ActivePlan(PlanDefinition definition, ActivationId activationId) { _definition = definition; ActivationId = activationId; }
    public ActivationId ActivationId { get; }
    public PlanState State { get; private set; } = PlanState.Active;
    public PlanAbortReason AbortReason { get; private set; }
    private PlanStepDeclaration Step => _definition.Steps[_stepIndex];
    public PlanInvocation Invocation => new(_definition.Key, Step.Key, ActivationId, _previousOutcome, _retryCount);
    // 本步最近一次意图的槽位：宿主用它判断"能动"要不要额外等 GCD 进排队窗口（见 CombatScheduler.CanStepAct）。
    public ActionLane? StepLane => _lastIntentLane;
    public PlanActivationSnapshot Snapshot => new(State, ActivationId, _definition.Key, State == PlanState.Active ? Step.Key : string.Empty, _stepIndex, _retryCount, _previousOutcome, _bound, _countdownBindingMs, _deadlineMs, ProjectedStepDeadlineMs, AbortReason, _cancellationReason, _history.AsReadOnly());
    // 逐帧日志要的标量读数。**特意不走 Snapshot**：那一次的 `_history.AsReadOnly()` 每帧都分配，
    // 而 Snapshot 只在心跳（3 秒一次）那种非热路径上用。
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
    /// <summary>迁移序号：每加一条历史就 +1，全程单调。**`Wait` 也 +1**，所以它不能当"有没有进展"用。</summary>
    public long TransitionSequence => _transitionSequence;
    /// <summary>
    /// 进展序号：只在**真有进展**的迁移上 +1，单调。诊断探测器比的是它。
    /// </summary>
    /// <remarks>
    /// "真有进展" = 排除了 <see cref="PlanTransitionKind.Waited"/> 与
    /// <see cref="PlanTransitionKind.ExecuteSelected"/> 的那个集合。前者是"这一帧没机会"，
    /// 后者是"这一帧选中了这一步"——两个都是**一帧一次的常态**，不是进展：
    /// <list type="bullet">
    /// <item>`Waited`：参考 ACR 在动作不可用时就是每帧返回 Wait。</item>
    /// <item>`ExecuteSelected`：步骤给出了意图，但提交门把它挡了回来（窗口没开）时，
    /// `Select` 下一帧照样再被调一次。真机实测（2026-10-17，17 分钟 4632 行日志）：
    /// `ACR plan:` 1009 行，其中同一个步骤 `08.raging-strikes#7 last=ExecuteSelected`
    /// 就占 249 行 / 2.4 秒——恰好是帧率。</item>
    /// </list>
    /// 两个都算进去的后果不是"日志长"，而是 128 条的诊断环形缓冲 1.2 秒被冲干净，
    /// 出问题时面板上永远只有最近一秒。比这个数则只在"真的发生了什么"时报
    /// （激活/绑定/确认/重试/跳过/打断/完成/中止/取消/超时）。
    /// **`TransitionSequence` 照旧 +1**：那是历史条目的序号，不是"有没有进展"。
    /// </remarks>
    public long ProgressSequence => _progressSequence;
    /// <summary>
    /// 把 <see cref="ProgressSequence"/> 推到当前值的那一次迁移的种类（**`Waited` 与 `ExecuteSelected` 都不算**）。
    /// </summary>
    /// <remarks>
    /// 它是给日志用的：`progress=27` 只说明"这一步上发生过 27 次进展"，答不出"是重试、跳过、确认，
    /// 还是被 forced 请求反复打断"。2026-10-17 真机上起手卡在某一步、`progress` 一路涨到 27，
    /// 从日志里分不出是重试耗尽还是被反复打断——只能回源码猜。
    /// **种类不参与"变没变"的比较**（比较维度仍然是 `ProgressSequence`）：`Waited` 每帧都产生一条，
    /// 拿种类去比就等于每帧一行，正是 `ProgressSequence` 存在的理由。
    /// </remarks>
    public PlanTransitionKind LastProgressKind { get; private set; }
    /// <summary>
    /// 最近一次状态迁移的时刻（帧时间轴毫秒）。plan 结束时它就是这个 plan 的结束时刻。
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
    // 以前这里只看物理条件，于是倒计时一开始就激活的 opener 会拿 13 秒的等待去烧 1 秒的步骤预算，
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
    // 以前没有这一档，`IsEligible` 把 null 一律当 0，于是**取消倒计时会让 opener 当场开打**：
    // 2026-10-18 真机取消在 6.6 秒，Demo 的 `01.windbite` 立刻提交（`source=plan.01.windbite`）。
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
    // 清 `_bound` 是这里唯一必需的副作用——`IsEligible` 的守卫就是它，不清的话这一步此后恒不 eligible，
    // plan 会卡在同一步直到 attempt 在 3 秒后超时（期间 forced 请求还在往上叠），而这正是
    // "按了应急热键之后起手就不动了"的形态。清掉之后 `_bound == null` 本身就是"下一帧可重评"。
    //
    // **所以刻意不置第二个"下帧重评"标志**：那个标志唯一的用处是让 `Advance` 跳过 `IsEligible`，
    // 而 `IsEligible` 挡的正是"上一次绑定的 attempt 还没结算"。绕过它，被打断的那次在途 attempt
    // 就仍算在这个步骤头上，`Observe`（`_bound is not { } id` 就早返回，见下方的 Observe 定义）
    // 会继续拿它推进/失败这个步骤——于是新的一次求值**之外**又多了一次旧 attempt 的推进，
    // 同一步骤可能因此被推两步。
    // 清 `_bound` 而不是绕开守卫，才是"那次 attempt 不再算在本步头上"的正确表达。
    //
    // 预算必须一起重开：`_stepElapsedMs` 不清的话，这一步会在被打断后按"已经被烧掉的时间"算账，
    // 下一帧就跑进 `Fail(StepTimedOut)`。**`_lastIntentKind` / `_lastIntentLane` 必须按重置前的值
    // 装回去**：`ResetStepBudget` 会把它们清成 null，而那一对决定 `CanStepAct` 里
    // "GCD 步骤要等 GCD 进排队窗口"这条豁免——清掉就等于让一个被打断的 GCD 步骤在等排队窗口时
    // 照常烧预算（`PlanCoordinator.CanStepAct` 的 `StepLane != ActionLane.Gcd` 分支），
    // 一秒后 `Fail(StepTimedOut)` 中止 plan，与 spec 的 plans:55"窗口关闭属于等待、不 Abort"相悖。
    // （这里曾经只写了"重置不清"这句话，而它其实会清——注释写着的行为不等于代码的行为。）
    //
    // `_heldCycleThisStep` 与 `AdvanceStep` 一样清掉：本步已经重新求值了，它声明的那次
    // "提交前先关本 GCD 周期"的一次性机会就该重新可用，否则被打断后的本步会在周期翻页时
    // **不带关闸**地把动作发出去——那是作者没声明过的行为。
    //
    // `_previousOutcome = Interrupted` 与历史条目保持原样：作者的回调靠它区分"这次是被抢了"，
    // spec 的 plans:44 要求的就是"对着新帧重新评估，不复用旧目标或窗口"。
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
    // 迁移入历史。`LastTransitionMs` 每条都更新（宿主的重触发节流要的是"最后一次迁移"），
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
