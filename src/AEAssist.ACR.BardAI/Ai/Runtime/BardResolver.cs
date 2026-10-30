using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **执行面配置快照**：<see cref="BardPolicy"/> 每次调用前把当时的值折成一份纯值交给
/// <see cref="BardResolver"/>，resolver 不回读策略对象。`IronJawsSafetyMs` 与
/// <see cref="BardDecisionConfig.IronJawsSafetyMs"/> 是同一份值（唯一持有者仍是决策循环），
/// 快照只用来判断"本帧设置同步有没有改变它"。
/// </summary>
internal readonly record struct BardResolverConfig
{
    /// <summary>唯一一份收益类参数集；决策循环从这份快照读。</summary>
    public BardTuning Tuning { get; init; }

    /// <summary>外部时间轴；窗口查询与 `FightEndMs` 都从这里读。</summary>
    public BardTimeline Timeline { get; init; }

    /// <summary>伶牙俐齿安全冗余（毫秒）的入口值；与 <see cref="BardDecisionConfig"/> 同一份。</summary>
    public long IronJawsSafetyMs { get; init; }
}

/// <summary>
/// **两条 lane 的执行 / 提交面**：每帧刷新（控制推进、设置同步、观测刷新、时间轴投影、会话记忆/恢复
/// 推进、死亡边沿清理）、`ResolveGcd` / `ResolveOgcd` 的落地判据与所有 lane 读数。
/// **不持有 <see cref="BardPolicy"/>**：构造注入 <see cref="BardObservation"/> / <see cref="BardControl"/> /
/// <see cref="BardSessionMemory"/> / <see cref="BardRecoveryController"/> / <see cref="BardDiagnostics"/> 与
/// <see cref="BardDecisionLoop"/>；时间轴、可训参数集与安全冗余按 <see cref="BardResolverConfig"/> 传入。
/// 判据顺序、求值时机与提交时刻与搬家前逐位相同：本类每个方法返回**一个** <see cref="ResolverResult"/>，
/// 真正的帧内提交上限由宿主的 `CombatScheduler.Submit` 把关。
/// </summary>
internal sealed class BardResolver
{
    private readonly BardObservation _observation;
    private readonly BardControl _control;
    private readonly BardSessionMemory _memory;
    private readonly BardRecoveryController _recovery;
    private readonly BardDiagnostics _diagnostics;
    private readonly BardDecisionLoop _decision;

    // 约束生产链：每帧把控制层翻译成规划器约束，写进决策循环正在读的同一个集合。
    private readonly PlanConstraintSet? _constraints;
    private readonly BardConstraintSource _constraintSource;

    // **规划器在真实帧上的唯一实例**（P2 阶段评审头条的落点）。
    //
    // 它此前不存在：`BardPlanningKernel` 在 `src/` 里零构造点，整条 P0–P2 的链
    // 只在测试与 oracle 里跑过。现在它每帧走一步机制推进，读数是只读的。
    private readonly BardPlannerBridge _planning;

    // 恢复计数的入口（`BardRecoveryController.NoteRecoveryGcd`）：`RecordGcd` 每帧都走，
    // 方法组每帧转一次委托会白白分配，所以构造时缓存一份。
    private readonly Action<long> _noteRecoveryGcd;

    // 本帧的首动作 token 与它的版本（计划 §5.2 ①②）。
    //
    // **它是值副本，不是引用**：每帧由 `SignFirstIntent` 重签一次，所以"上一帧的意图还在"
    // 这件事只可能由忘记重签造成——那正是 `Reset`/`InvalidateFirstIntent` 要防住的。
    private PlanFirstIntentToken _firstIntent;

    // 版本每帧 +1：token 里的 `PlanVersion` 于是永远只等于**签发那一帧**的版本，
    // 而上一帧的 token 在下一帧必然版本不符。这是"不跨帧沿用"的机械保证。
    private long _intentVersion;

    // 签发那一帧的时刻；`UnknownMs` = 本帧没有签发过（死亡期间）。
    private long _intentFrameMs = PlannerClock.UnknownMs;

    /// <summary>构造。六个依赖都是同一个 <see cref="BardPolicy"/> 持有的实例，本类只读它们、不重建。</summary>
    public BardResolver(
        BardObservation observation,
        BardControl control,
        BardSessionMemory memory,
        BardRecoveryController recovery,
        BardDiagnostics diagnostics,
        BardDecisionLoop decision,
        PlanConstraintSet? constraints,
        ICombatRoutineClock? clock = null)
    {
        _observation = observation;
        _control = control;
        _memory = memory;
        _recovery = recovery;
        _diagnostics = diagnostics;
        _decision = decision;
        _constraints = constraints;
        _constraintSource = new BardConstraintSource(control);
        _noteRecoveryGcd = recovery.NoteRecoveryGcd;
        _planning = new BardPlannerBridge(constraints, clock);
    }

    /// <summary>最近一帧第二层选中的 GCD（没有时为 <see cref="BardAction.BurstShot"/>，看 <see cref="HasGcd"/>）。</summary>
    public BardAction LastGcd { get; private set; }

    /// <summary>
    /// 最近一帧 GCD 实际提交的目标；null = 走宿主默认（当前目标）。只有两个焦点里**另一个**
    /// 需要补 DoT 时才会带显式 object id。
    /// </summary>
    public BardTarget? LastGcdTarget { get; private set; }

    /// <summary>本场到目前为止，为"另一个焦点"提交的 DoT GCD 数（诊断；不参与决策）。</summary>
    public int TargetedDotGcds { get; private set; }

    public BardAction LastOgcd { get; private set; }

    public bool HasGcd { get; private set; }

    public bool HasOgcd { get; private set; }

    public float LastGcdScore { get; private set; } = float.NegativeInfinity;

    public float LastOgcdScore { get; private set; } = float.NegativeInfinity;

    public BardAction? LastGcdCandidate { get; private set; }

    public BardAction? LastOgcdCandidate { get; private set; }

    /// <summary>最近一帧 GCD lane 是不是**因为首动作 token 让了路**而返回的不决策。</summary>
    public bool LastGcdYieldedToFirstIntent { get; private set; }

    /// <summary>本帧的首动作 token（只读诊断面）。两条 lane 各自按它路由。</summary>
    public PlanFirstIntentToken FirstIntent => _firstIntent;

    /// <summary>本帧签发的计划版本（与 <see cref="FirstIntent"/> 一起读；每帧递增）。</summary>
    public long IntentVersion => _intentVersion;

    /// <summary>
    /// **本帧 GCD 这一发是不是首动作 token 决定的**（计划 §5.2 ①②，R4.3）。
    ///
    /// <para>
    /// 单列一个读数而不让调用方去比 `LastGcdCandidate` 与 token：两者可能恰好相等
    /// （方案首动作同时也是搜索的首选），而"方案真的决定了它"与"两边碰巧一致"是两件事。
    /// </para>
    /// <para>
    /// 与之配对的是 <see cref="LastGcdScore"/> 报 `NaN`：那一发没有经过搜索，
    /// 报一个分数会让"这一发是搜出来的"这个前提在读数上悄悄成立。
    /// </para>
    /// </summary>
    public bool LastGcdFromFirstIntent { get; private set; }

    /// <summary>本帧 oGCD 这一发是不是首动作 token 决定的；语义与 <see cref="LastGcdFromFirstIntent"/> 相同。</summary>
    public bool LastOgcdFromFirstIntent { get; private set; }

    /// <summary>
    /// 本帧首动作 token **被拒的理由**；`null` = 没有被拒（没 token、或 token 被采纳）。
    ///
    /// <para>
    /// 为什么要有这个读数：首动作被拒时，两条 lane 都会静默退回搜索，于是症状是
    /// "方案明明说先打 X，实际打了 Y"——而"为什么没照方案打"在动作、目标、安全门三类原因下
    /// 处置完全不同。没有这个读数就只能靠打断点猜。
    /// </para>
    /// </summary>
    public string? LastIntentRejectReason { get; private set; }

    /// <summary>采用一条方案：交给桥的缓存（唯一的方案写入路径）。</summary>
    public void AdoptPlan(in PlanCacheEntry entry) => _planning.AdoptPlan(in entry);

    /// <summary>规划器执行回路是否接线（= 有没有拿到预算时钟）。</summary>
    public bool PlannerLoopEnabled => _planning.PlannerLoopEnabled;

    /// <summary>本场回路尝试过多少次搜索。</summary>
    public int PlanAttempts => _planning.PlanAttempts;

    /// <summary>被接受进缓存的方案数。</summary>
    public int PlansAdopted => _planning.PlansAdopted;

    /// <summary>预算内一条完整轨迹都没交出来的次数。</summary>
    public int EmptyPlanAttempts => _planning.EmptyPlanAttempts;

    /// <summary>
    /// 执行回路真正执行了多少步。
    ///
    /// <para>
    /// "回路跑起来"与"方案真的驱动了执行"是两件事：前者只要 `PlanAttempts > 0`，
    /// 而把一个丢弃 `next` 的回路接上去同样满足它。这个数是后者的直接读数。
    /// </para>
    /// </summary>
    public int LoopStepsExecuted => _planning.LoopStepsExecuted;

    /// <summary>回路执行过多少格未证方案的步。</summary>
    public int LoopProvisionalExecutions => _planning.LoopProvisionalExecutions;

    /// <summary>回路执行过多少格已证方案的步。</summary>
    public int LoopConclusiveExecutions => _planning.LoopConclusiveExecutions;

    /// <summary>回路最近一帧的出口档。</summary>
    public PlanLoopOutcome LastLoopOutcome => _planning.LastLoopOutcome;

    /// <summary>回路最近一次请求重算的理由。</summary>
    public PlanReplanReason LastLoopReplanReason => _planning.LastLoopReplanReason;

    /// <summary>`true` = 最近一次搜索是**因为预算到期**才停的；这是"预算真的生效过"的唯一直接读数。</summary>
    public bool LastPlanBudgetExercised => _planning.LastPlanBudgetExercised;

    /// <summary>本场累计被预算挡下过几次。</summary>
    public int DeadlineStops => _planning.DeadlineStops;

    /// <summary>只有穷尽且域收全才算"已证"；`false` 时方案只是 incumbent。</summary>
    public bool LastPlanIsComplete => _planning.LastPlanIsComplete;

    /// <summary>
    /// 新一场清空：目标读数与 DoT 计数归零；`LastGcd` 不清（它只描述最近一次求值）。
    ///
    /// <para>
    /// **token 必须当帧作废**（计划 §5.2 ⑥）。它是值副本，不清的话在下一帧重签之前仍然挂着
    /// 上一场的动作与版本号，而"新一场的第一发按上一场的计划走"正是那一格点名的事。
    /// 版本号也推进——作废本身是一次可观测的签发事件，不是"什么都没发生"。
    /// </para>
    /// </summary>
    public void Reset()
    {
        LastGcdTarget = null;
        TargetedDotGcds = 0;
        InvalidateFirstIntent();
        LastGcdYieldedToFirstIntent = false;
        LastGcdFromFirstIntent = false;
        LastOgcdFromFirstIntent = false;
        // 规划器的生命周期序号跨场作废：不重置的话，上一场见过的 ObjectId 会带着旧序号
        // 跨到下一场，而序号正是"旧 DoT 快照作废"的依据。
        _planning.Reset();
    }

    /// <summary>GCD lane 的决策：返回 catalog-backed intent 或不出手。</summary>
    /// <param name="frame">当帧。</param>
    /// <param name="context">
    /// resolver 上下文（生产路径传入）。**传了才同步手动控制的设置**；训练器传 null，
    /// 由场景直接写 <see cref="BardPolicy.Control"/>，这样训练不会把玩家设置当成策略的一部分。
    /// </param>
    /// <param name="config">执行面配置快照（时间轴 / 参数集 / 安全冗余的入口值）。</param>
    public ResolverResult ResolveGcd(ICombatFrame frame, ICallbackContext? context, in BardResolverConfig config)
    {
        Refresh(frame, context, in config);
        HasGcd = false;
        LastGcdTarget = null;
        LastGcdFromFirstIntent = false;
        var nowMs = frame.Header.SampledAtMs;
        // **首动作让路**（计划 §5.2 ②）：本格唯一的首动作是 oGCD 时，GCD 这一发不许抢。
        //
        // 为什么必须在决策**之前**：GCD 一发会占掉 GCD 槽与动画锁，那一格里本来能插的那发 oGCD
        // 就没了。而宿主永远先问 GCD lane——不在这里让，这条协议根本表达不出来。
        if (PlanFirstIntentGate.MustYield(in _firstIntent, PlanIntentLane.Gcd, nowMs, _intentVersion))
        {
            LastGcdYieldedToFirstIntent = true;
            return ResolverResult.NoDecision;
        }
        LastGcdYieldedToFirstIntent = false;
        // 死亡期间不排任何 GCD：复唱照常走，但玩家不能出手。这里挡在决策之前，避免把
        // "排了但被宿主拒绝"记成一次提交（`RecordGcd` 会推进 DoT/窗内计数）。
        if (_observation.State.IsDead)
            return ResolverResult.NoDecision;
        // GCD lane 的每一条都对敌：没有可攻击目标（没选中/已死/不可选中）就一律不出手。
        // 以前 resolver 在战斗外不跑，这条不显眼；**倒计时归零后的开怪窗口**会让 resolver 在
        // 战斗外跑起来，那时没选中目标就只剩一串 `InvalidTarget` 拒绝，而真正的开怪一发都发不出。
        if (!FrameQuery.HasAttackableTarget(frame))
            return ResolverResult.NoDecision;

        // 恢复期的 DoT 优先：死亡后目标身上的 DoT 可能还在（不重上），也可能已经掉了（先补）。
        // 搜索的 GCD 贪心会把刚转好的爆发开关排在缺 DoT 之前；这里只覆盖"恢复尚未完成且
        // 焦点缺一条 DoT"的几帧，缺口补完就回正常搜索。
        if (_recovery.TryRecoveryDot(
                _observation.State,
                _observation,
                _control,
                out var recoveryDot,
                out var recoveryTarget))
        {
            HasGcd = true;
            LastGcd = recoveryDot;
            LastGcdTarget = recoveryTarget;
            LastGcdCandidate = recoveryDot;
            LastGcdScore = float.PositiveInfinity;
            TargetedDotGcds++;
            RecordGcd(recoveryDot, _observation.State.ElapsedMs);
            return IntentBuild.Gcd(BardActions.Of(recoveryDot).Key, recoveryTarget.ToActionTarget());
        }

        // **首动作归本 lane：token 决定这一发**（计划 §5.2 ①②，R4.3）。
        //
        // 这一段是 R4.3 之前缺的那一环。之前 token 只影响"要不要让路"——让路是**否定式**的
        // （本 lane 不出手），而"该出哪一手"仍由束搜索各算一次。于是协议只在那条 oGCD
        // 首动作是 oGCD 的情形下看得见效果，反过来（首动作是 GCD）与"让路之后由谁接手"
        // 两头都没有落点。
        //
        // 位置：让路门之后、恢复扫描之后。让路在前是"这一格不归我"，恢复在后是为了让
        // 死亡恢复的硬门优先于任何方案——恢复期补 DoT 是安全动作，方案不能顶掉它。
        // 归属分支自己也要过同一组硬门（见 `TryResolveFirstIntent`）。
        if (PlanFirstIntentGate.IsDueFor(in _firstIntent, PlanIntentLane.Gcd, nowMs, _intentVersion)
            && TryResolveFirstIntent(BardActionTag.Gcd, nowMs, in config, out var intentGcd, out var intentGcdTarget))
        {
            HasGcd = true;
            LastGcd = intentGcd;
            LastGcdTarget = intentGcdTarget;
            LastGcdCandidate = intentGcd;
            // 这一发没经过搜索：报 `NaN` 而不是 0 或正无穷——后两者都会被读成"搜索给的分"。
            LastGcdScore = float.NaN;
            LastGcdFromFirstIntent = true;
            // **交出去就把这一步划掉**：不推进的话，同一条方案会在它的整个视界里每帧重签
            // 同一发（视界两秒 = 三到四发 GCD，症状是"方案说先补伶仃、连补三次"）。
            _planning.ConsumeFirstIntent();
            if (intentGcdTarget is not null && BardCandidateGate.IsDotAction(intentGcd))
                TargetedDotGcds++;
            RecordGcd(intentGcd, _observation.State.ElapsedMs);
            return IntentBuild.Gcd(
                BardActions.Of(intentGcd).Key,
                BardActions.Of(intentGcd).Target == ActionTargetCompatibility.Hostile
                    ? intentGcdTarget?.ToActionTarget() ?? ActionTarget.CurrentTarget
                    : ActionTarget.Self);
        }

        // 两个焦点时，决策循环的 `EnsureSequenceDecision` 会分别以当前目标与另一个焦点为根各跑一次
        // 短视界，选分数更高的一条；这里只负责把决策上的目标落到返回值。
        var state = _observation.State;
        var best = _decision.Select(BardActionTag.Gcd, in state, config.Timeline, _diagnostics, out var score);
        // 本帧的搜索决策（`Select` 之后读，本方法内不再重算）：目标与"这一发是不是搜索选的那一发"都从它来。
        var decision = _decision.SequenceDecision;
        LastGcdCandidate = best;
        LastGcdScore = score;
        // 出手阈值：`score <= 0` 时不出手。0 分的候选（防御 oGCD 等）在 `0 <= 0` 下本来就不出手。
        if (best is not { } action || score <= 0f)
            return ResolverResult.NoDecision;
        // 死亡恢复的两条硬门：刚开完爆发就死时不许把没交的开关单独补开；复活后 10 秒内
        // 目标身上已有的 DoT 不重上（"掉了才补"）。搜索的第一槽已经 mask 过，这里是执行侧兜底。
        if (HeldBurstSwitch(action)
            || _recovery.BlocksDotAfterResurrection(
                action,
                decision.Target ?? state.CurrentTarget,
                TimelineNow(in state, in config)))
        {
            return ResolverResult.NoDecision;
        }

        HasGcd = true;
        LastGcd = action;
        var target = decision.Gcd == action
            ? decision.Target
            : null;
        LastGcdTarget = target;
        if (target is not null && BardCandidateGate.IsDotAction(action))
            TargetedDotGcds++;
        RecordGcd(action, _observation.State.ElapsedMs);
        return IntentBuild.Gcd(BardActions.Of(action).Key, target?.ToActionTarget());
    }

    /// <summary>oGCD lane 的决策：返回 catalog-backed intent 或不出手。</summary>
    /// <param name="context">resolver 上下文；语义与 <see cref="ResolveGcd"/> 相同。</param>
    public ResolverResult ResolveOgcd(ICombatFrame frame, ICallbackContext? context, in BardResolverConfig config)
    {
        Refresh(frame, context, in config);
        HasOgcd = false;
        LastOgcdFromFirstIntent = false;
        var state = _observation.State;
        if (state.IsDead)
            return ResolverResult.NoDecision;
        // 复活后先补歌：搜索的 oGCD 贪心会先抢刚转好的爆发开关。只覆盖"恢复尚未完成且没有歌"
        // 的几帧，歌一起来就回正常搜索。
        if (_recovery.TryRecoverSong(
                _observation.State,
                _observation,
                _control,
                _decision.SongPlan,
                out var recoverySong))
        {
            HasOgcd = true;
            LastOgcd = recoverySong;
            ref readonly var songDef = ref BardActions.Of(recoverySong);
            // P4 只读测量：这也是 oGCD lane 真的交出去的一发（恢复期补歌绕过了搜索，
            // 对当前周期的计划来说它是"计划之外的动作"）。
            NoteOgcdCommit(recoverySong);
            return IntentBuild.Ogcd(songDef.Key, WeaveTiming.Asap, ActionTarget.Self);
        }
        // 本帧的 oGCD 选择在 `BardDecisionLoop` 里，lane 只负责把它落到返回值。第二发不进任何跨帧
        // 通道（S4：周期承诺已删除，实测是冗余通道）——它由下一帧的正常选择重新算出。
        //
        // **首动作归本 lane 时，token 决定这一发**（计划 §5.2 ①②，R4.3）。判据与 GCD lane
        // 同一份 `IsDueFor`；oGCD 那一侧不需要让路门——机制上不对称，见 `PlanFirstIntentGate`。
        if (PlanFirstIntentGate.IsDueFor(in _firstIntent, PlanIntentLane.Ogcd, frame.Header.SampledAtMs, _intentVersion)
            && TryResolveFirstIntent(BardActionTag.Ogcd, frame.Header.SampledAtMs, in config, out var intentOgcd, out var intentOgcdTarget))
        {
            HasOgcd = true;
            LastOgcd = intentOgcd;
            ref readonly var intentDef = ref BardActions.Of(intentOgcd);
            LastOgcdCandidate = intentOgcd;
            // 与 GCD 同一口径：没经过搜索就不报搜索分。
            LastOgcdScore = float.NaN;
            LastOgcdFromFirstIntent = true;
            // 与 GCD 同一口径：交出去就把这一步划掉，否则视界内每帧重签同一发。
            _planning.ConsumeFirstIntent();
            NoteOgcdCommit(intentOgcd);
            return IntentBuild.Ogcd(
                intentDef.Key,
                WeaveTiming.Asap,
                intentDef.Target == ActionTargetCompatibility.Hostile
                    ? intentOgcdTarget?.ToActionTarget() ?? ActionTarget.CurrentTarget
                    : ActionTarget.Self);
        }

        var best = _decision.Select(BardActionTag.Ogcd, in state, config.Timeline, _diagnostics, out var score);
        var decision = _decision.SequenceDecision;
        LastOgcdCandidate = best;
        LastOgcdScore = score;
        // 爆发开关是**瞬发 oGCD，越早插越好**。旧实现要求"本 GCD 后半段"才让它们参与，于是每格第一个
        // 插槽永远被九天/碎心拿走，猛者等整体延后一拍（起手爆发错位、120 秒窗跟着漂）；提交门对 `Asap`
        // 在任何相位都放行，这个自加的相位门没有收益。B 的歌轴是**结构动作**：单格 `SwitchValue` 会把
        // 当前歌的剩余覆盖全额记成机会成本，所以这一发不过出手阈值，只在搜索确实从那一档选中时生效。
        var structuralSongPlan = _decision.SongPlan == BardSongPlan.Auto
                                 && decision.SongPlanPick
                                 && best is BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon;
        if (best is not { } action
            || (score <= 0f && !structuralSongPlan))
            return ResolverResult.NoDecision;
        if (HeldBurstSwitch(action))
            return ResolverResult.NoDecision;

        HasOgcd = true;
        LastOgcd = action;
        ref readonly var def = ref BardActions.Of(action);
        // 两条 lane 的插槽都是 Asap：有位置就放，相位由调度器的窗口与动作自身的复唱决定。
        // 第二个焦点的搜索若选中了敌对 oGCD，也要跟同一条序列的目标；自身 buff 仍打自己。
        var sequenceTarget = decision.FirstOgcd == action
            ? decision.Target
            : null;
        var target = def.Target == ActionTargetCompatibility.Hostile
            ? sequenceTarget?.ToActionTarget() ?? ActionTarget.CurrentTarget
            : ActionTarget.Self;

        // P4 只读测量：这一发就是 oGCD lane 交出去的候选。宿主每帧至多一次提交；GCD 优先时
        // 这一发会在下一帧再返回，诊断侧按帧去重且对重复动作幂等。
        NoteOgcdCommit(action);
        return IntentBuild.Ogcd(def.Key, WeaveTiming.Asap, target);
    }

    // 第二发提交计数入口：生产恒记账；观察者默认 `null`（训练器 `ogcd-loss` 才挂实现）。
    private void NoteOgcdCommit(BardAction action)
    {
        var state = _observation.State;
        _diagnostics.NoteSubmit(action, in state);
    }

    // 两条 lane 共用：推进手动控制、刷新观测、维护爆发窗起点、在指定 tag 的动作里取最高分。
    private void Refresh(ICombatFrame frame, ICallbackContext? context, in BardResolverConfig config)
    {
        // 先推进倒计时再同步设置：同一帧两条 lane 各调一次 `Advance`，内部按帧时刻去重。
        _control.Advance(frame.Header.SampledAtMs);
        if (context is not null)
        {
            SyncControl(context);
            SyncIronJawsSafety(context, config.IronJawsSafetyMs);
        }

        // **设置 → 约束**：控制层刚同步完，立刻把它翻译成规划器约束。
        //
        // 这一步放在 `TryBeginRefresh` 之前是有意的：约束必须**在搜索之前**就是最新的，
        // 否则玩家按下"停爆发"的那一帧里，规划器会拿着上一帧的空约束选出爆发——
        // 而那一发已经提交出去了。先清过期的再重新贡献，于是同一个窗口不会被记两遍。
        if (_constraints is { } constraintSet)
        {
            // 时基必须是**同一个**：`BardControl.Advance` 用的就是这个 `SampledAtMs`，
            // 于是约束的写与读共用一个时钟（P2-WP1 评审 B2：之前写用 `CombatElapsedMs`、
            // 读用 `SampledAtMs`，真机上相差"启动到开怪"，按一次热键就是空操作）。
            var nowMs = frame.Header.SampledAtMs;

            // 每帧重建，但**由全部来源重建**，不是先清空再只喂控制层那一份。
            //
            // 这里踩过一次：第一版写成 `ReplaceAll([])` + 只 `Contribute` 控制层，
            // 于是任何**外部持有**的约束集（玩家控制之外的生产者：时间轴窗口、P2 的义务、
            // 别的系统塞进来的硬禁令）在下一帧就被抹掉，而"被抹掉"没有任何读数可见。
            // 现在先把外部持有者留下的那些取出来，清空，再把它们与本次贡献一起写回。
            // 判据：约束集是"此刻该有哪些约束"的投影，投影的输入是**全部来源**，不是一个来源。
            var external = new PlanConstraint[PlanCapacity.Constraints];
            var externalCount = 0;
            foreach (var existing in constraintSet.Constraints)
            {
                // 只保留非控制层写的那些（控制层每帧自己会重新贡献，重复写会让容量白占）。
                if (!string.Equals(existing.Source, _constraintSource.SourceName, StringComparison.Ordinal)
                    && !existing.Source.StartsWith("ai.bard:", StringComparison.Ordinal))
                {
                    external[externalCount++] = existing;
                }
            }

            constraintSet.ReplaceAll([]);
            for (var index = 0; index < externalCount; index++)
                constraintSet.TryAdd(external[index], nowMs);

            _constraintSource.Contribute(nowMs, constraintSet, out var full);
            if (full > 0)
            {
                // "满了"必须在生产上可观测：静默丢弃的症状是"某个限制忽然不生效"。
                _diagnostics.NoteConstraintOverflow(full);
            }
        }

        // 同一个时刻只刷新一次：门在决策循环里（`BardDecisionLoop.TryBeginRefresh` / `EndRefresh`），
        // `ResolveGcd` 里刚记下的"这一发"绝不能让同一帧的 `ResolveOgcd` 又算一遍。写入时刻不变，
        // 仍在刷新段的末尾（`RecordLiveState` 之前）。
        var now = frame.Header.SampledAtMs;
        if (!_decision.TryBeginRefresh(now))
            return;
        // 目标表与窗口用同一份快照：先投影再刷新，观测层才能把 `despawnMs`/黑名单与 live actor 绑在一起。
        _observation.Timeline = config.Timeline;
        _observation.Refresh(frame);
        // W1：DoT 的快照倍率是跨帧事实（观测层按帧重建），由会话记忆写回去——三条 DoT 的 `Potency`
        // 在 `SetDotSnapshotMultipliers` 里按新倍率重算。**必须在读 `state` 之前**：后面所有打分
        // 都读这一帧的 `View(...)`。
        _memory.ProjectDotSnapshots(frame, _observation);
        var state = _observation.State;
        // 战斗时刻倒着走 = 观测层重锚了（倒计时开始/结束、进战斗、新一场）：跨帧记录全部作废
        // （相等也作废，见 `BardDecisionLoop.DropCrossFrameStateBefore`）。
        _decision.DropCrossFrameStateBefore(state.ElapsedMs, TimelineNow(in state, in config));
        // P2.5：死亡/复活边沿必须在读提交历史之前识别——复活当帧的 GCD 要算进恢复读数，
        // 死亡当帧的任何计划都不许留到复活后。窗起点按值传入（控制器只读它），
        // 归零由本类在识别到边沿当帧完成，与搬家前 `EnterDeath` / `EnterResurrection` 内部置空逐位一致。
        if (_recovery.UpdateDeathState(
                in state,
                _observation,
                _control,
                _decision.SongPlan,
                TimelineNow(in state, in config),
                _memory.BurstWindowStartMs)
            != BardRecoveryEdge.None)
        {
            _memory.BurstWindowStartMs = null;
            // 死亡 / 复活边沿：计划与搜索缓存全部作废，复活后按当时的帧重新求值。
            _decision.ClearOnRecoveryEdge();
        }
        // 起手 plan 的 GCD 走宿主提交，不经过 `ResolveGcd`；它们只出现在帧的执行历史里。
        // 必须在 `TrackBurstWindow` 之前读：起手交回策略的第一帧就该看见那几发。
        _memory.ObserveSubmittedGcds(frame.ExecutionHistory, frame.Header.SampledAtMs, in state, _noteRecoveryGcd);
        // 爆发窗起点是跨帧事实（死前相位分类与爆发保持门要它），不是特征——随特征一起删会改变
        // `death-recovery` 的相位门。进入/离开边沿在这里写进会话记忆，判据是
        // `BardCandidateGate.IsBurstWindowOpen`（与恢复状态机同一份）。
        _memory.TrackBurstWindow(BardCandidateGate.IsBurstWindowOpen(in state), state.ElapsedMs);
        _decision.EndRefresh(now);
        // 死前事实只取**还活着**的帧：死亡帧的 buff/量谱已经被世界清空，不能拿来分类。
        if (!_recovery.IsDead)
            _recovery.RecordLiveState(in state);

        // **让规划器每帧从当帧事实出发走一步**（P2 阶段评审的头条）。
        //
        // P0–P2 建起来的整条链（状态机 / 机制模型 / 事件全序 / 义务推进 / 非法性判定）
        // 在接通当时**从未在战斗路径上执行过一次**。这句话在第 84 轮之后要改口径：
        // `BardPlanningKernel` 今天在 `src/` 里**有**构造点（`BardPlannerBridge.cs:91`，
        // 以及同一文件里可选回路路径的那几处），所以"零构造点"是过时的说法，已删。
        // 这里做的是**最小接通**：每帧把观测投影成规划起点，跑一次「推进到下一个事件」。
        //
        // 它今天**不参与选招**（选招仍由束搜索做）——把规划器接进选招是 P3/P5 的工作，
        // 而那需要先有"规划器给的方案优于束搜索"的证据。这里是那条证据链的第一环：
        // 先让它在真实帧上跑起来，再看它算出什么。
        //
        // 为什么不在这里 `PlanOracle.Solve`：完整 oracle 是离线/短时域工具
        // （实测 h=2400 需 25 秒），每帧跑会把帧预算烧穿。推进步是 O(状态) 的。
        if (!state.IsDead)
        {
            _planning.AdvanceThroughOneEvent(_observation, frame);
            // 投影与回路都走完之后才签首动作：它读的是**当帧**已采用的方案与已投影的状态。
            // 签在推进之前会拿到上一帧的游标位置，签在投影之前会拿到上一帧的状态。
            SignFirstIntent(now);
        }
        else
        {
            // 死亡期间没有"这一格该出什么"：旧 token 必须当帧作废（§5.2 ⑥）。
            InvalidateFirstIntent();
        }
    }

    /// <summary>
    /// 每帧重签首动作 token（计划 §5.2 ①②）。
    ///
    /// <para>
    /// **每帧都重签，不跨帧沿用。** §5.2 ⑨ 要求前沿复用只在观测/控制/义务/目标/模型版本仍匹配时成立；
    /// 把"计划变了"、"目标重生了"、"控制被按下去了"逐个判一遍，不如每帧按当帧事实重读一次——
    /// 前者漏一项就是静默沿用旧意图，后者遗漏项由 <see cref="BardPlannerBridge.TryReadFirstIntent"/>
    /// 的合法性门兜住。重读的代价是 O(步数)，不是一次搜索。
    /// </para>
    /// <para>
    /// 版本每帧 +1：token 里的 <c>PlanVersion</c> 于是永远只等于**签发那一帧**的版本，
    /// 而上一帧的 token 在下一帧必然版本不符。这正是"不跨帧沿用"的机械保证——
    /// 不依赖任何调用方记得把旧 token 清掉。
    /// </para>
    /// </summary>
    private void SignFirstIntent(long nowMs)
    {
        _intentFrameMs = nowMs;
        _intentVersion++;
        _firstIntent = _planning.TryReadFirstIntent(nowMs, _intentVersion, out var signed)
            ? signed
            : PlanFirstIntentToken.None;
    }

    /// <summary>作废本帧的 token：两条 lane 回到各自的判据（§5.2 ⑥ 的"当帧即撤销"）。</summary>
    private void InvalidateFirstIntent()
    {
        _intentFrameMs = PlannerClock.UnknownMs;
        _intentVersion++;
        _firstIntent = PlanFirstIntentToken.None;
    }

    private bool HeldBurstSwitch(BardAction action) => _recovery.HeldBurstSwitch(action);

    /// <summary>
    /// **把首动作 token 落成一个真的能提交的动作**（计划 §5.2 ①②，R4.3）。
    ///
    /// <para>
    /// token 里拿的是机制侧动作 id（见 <see cref="PlanFirstIntentToken"/> 的注释：共享命名空间
    /// 不认识 catalog key），而两条 lane 交出去的是 <see cref="BardAction"/> + 目标。这一步就是
    /// 那个唯一的翻译点。
    /// </para>
    /// <para>
    /// <b>四道递进的拒绝</b>，每一道都在旧路径上有对应的形状：
    /// </para>
    /// <list type="bullet">
    /// <item><description>动作 id 不在本包的动作表里 ⇒ 拒。共享内核可以合法地产生包不认识的动作
    /// （将来别的职业的 id、或者一条坏方案），那时"退回搜索"是对的，"硬塞进 lane"会让宿主拒一发
    /// 它看不懂的动作。</description></item>
    /// <item><description>tag 不匹配（本 lane 收 GCD，而 token 里是 oGCD 动作）⇒ 拒。这不该发生，
    /// 但发生了必须退回搜索而不是交出去——静默改派会让"这一发是谁决定的"从读数上消失。</description></item>
    /// <item><description>目标当帧不可打 ⇒ 拒。目标带的是生命周期身份，而序号的意义就是"这是第几次
    /// 出现"；一个已经不在的身份不许被改派到当前目标，那会让"方案说打 A、实际打了 B"悄悄发生。</description></item>
    /// <item><description>安全门（爆发保持 / 复活后不重上 DoT）⇒ 拒。判据与搜索选出来的动作**同一份**：
    /// 方案不能绕过玩家控制、DoT 黑名单与复活保护。</description></item>
    /// </list>
    /// <para>
    /// 被拒之后两条 lane 都退回各自的搜索——那是改动前的行为，不是第四个"尽力而为"分支。
    /// </para>
    /// </summary>
    /// <param name="tag">本 lane 的动作种类。</param>
    /// <param name="nowMs">当帧时刻。</param>
    /// <param name="config">本帧的配置快照（时间轴与安全冗余）。</param>
    /// <param name="action">解析出的动作。</param>
    /// <param name="target">解析出的目标；自身动作是 `null`。</param>
    private bool TryResolveFirstIntent(
        BardActionTag tag,
        long nowMs,
        in BardResolverConfig config,
        out BardAction action,
        out BardTarget? target)
    {
        action = default;
        target = null;
        LastIntentRejectReason = null;

        if (_firstIntent.ActionId <= 0
            || !BardActions.TryFindByCanonicalId((uint)_firstIntent.ActionId, out var resolved))
        {
            LastIntentRejectReason = "unknown-action";
            return false;
        }

        // lane 与 tag 必须对得上：token 的 lane 决定"谁负责交"，而 tag 决定"这条 lane 收哪一类"。
        var def = BardActions.Of(resolved);
        var expectedKind = tag == BardActionTag.Gcd ? ActionKind.Gcd : ActionKind.Ogcd;
        if (def.Kind != expectedKind)
        {
            LastIntentRejectReason = "wrong-lane-kind";
            return false;
        }

        if (HeldBurstSwitch(resolved))
        {
            LastIntentRejectReason = "burst-switch-held";
            return false;
        }

        var state = _observation.State;
        var hostile = def.Target == ActionTargetCompatibility.Hostile;

        // 目标：**只有当方案真的指定了敌人时才用它**，而它必须当帧仍然可打。
        //
        // 不能退到"当前目标"：那会让"方案说打 A、实际打了 B"悄悄发生。方案没指定敌人的情形
        // （自身动作、以及 `Enemy == None` 的敌对动作）由下面的分支处理——那里退到当前目标
        // 是与搜索同一条口径，不是猜。
        if (!_firstIntent.Target.IsNone)
        {
            if (!_planning.TryResolveTarget(_firstIntent.Target, out var objectId))
                return false;
            target = FindTarget(in state, objectId);
            if (target is not { IsValid: true })
                return false;
        }
        else if (hostile)
        {
            target = state.CurrentTarget;
        }

        if (_recovery.BlocksDotAfterResurrection(resolved, target ?? state.CurrentTarget, TimelineNow(in state, in config)))
            return false;

        action = resolved;
        return true;
    }

    /// <summary>
    /// 在**本帧观测的三个目标槽**里按 <c>ObjectId</c> 找一个真目标。
    ///
    /// <para>
    /// 只在这三个槽里找，不去帧的实体表里扫：策略眼里的目标集合就是"当前 + 两个焦点"，
    /// DoT 与距离读数也只对这三个有意义。用它的是首动作 token 的落地——**必须拿到观测层的
    /// 真 `BardTarget`**，而不是凭规划投影重建一个：DoT 剩余只存在于观测层，凭投影造出来的目标
    /// 会让"复活后不重上 DoT"那道门读到 0 剩余而失效。
    /// </para>
    /// </summary>
    private static BardTarget? FindTarget(in BardState state, ulong objectId)
    {
        if (objectId == 0)
            return null;
        if (state.CurrentTarget.IsValid && state.CurrentTarget.ObjectId == objectId)
            return state.CurrentTarget;
        if (state.FocusTargetA.IsValid && state.FocusTargetA.ObjectId == objectId)
            return state.FocusTargetA;
        if (state.FocusTargetB.IsValid && state.FocusTargetB.ObjectId == objectId)
            return state.FocusTargetB;
        return null;
    }

    // 只有**这一帧真的提交了一发 GCD**才记（被 mask 或出手阈值挡掉的帧不改变"上一发"）。
    // `(action, elapsedMs)` 与上一条相同 = 同一发（策略返回后又在下一帧的历史里见到它），直接忽略。
    // 去重在会话记忆里；恢复读数（复活后到"歌 + 两条 DoT"齐之前提交的 GCD 数）在去重通过后、
    // 写字段之前调，顺序与搬家前一致。
    private void RecordGcd(BardAction action, long elapsedMs) =>
        _memory.RecordGcd(action, elapsedMs, _noteRecoveryGcd);

    // 设置 → 控制状态。读错 key 会抛 SettingAccessException（宿主会停用这个 rotation），
    // 所以这里不做 try/catch：写错声明就该当场看见，而不是静默当"没关"。
    private void SyncControl(ICallbackContext context) =>
        _control.ApplySettings(
            burstDisabled: !context.ReadBool(BardAiSettings.BurstEnabled),
            dotDisabled: !context.ReadBool(BardAiSettings.DotEnabled),
            banned: BardControl.ParseBannedActions(context.ReadStringList(BardAiSettings.BannedActions)));

    // 设置 → 伶牙俐齿安全冗余。单独读一次：它不在 `BardControl` 里（那个是"玩家按下的开关"，
    // 这个是一个数值旋钮），而且训练器/单测不走回调上下文，所以走公开属性注入、默认 2 秒。
    // 秒数 → 毫秒的夹取（0–5 秒、非有限值按 0）在 `BardSafetyPolicy.ClampSafetyMs`，与旧三元逐位相同。
    private void SyncIronJawsSafety(ICallbackContext context, long currentSafetyMs)
    {
        var safetyMs = BardSafetyPolicy.ClampSafetyMs(context.ReadFloat(BardAiSettings.IronJawsSafety));
        // 值没变就不重写决策快照：同一份值的写入；变了才写回唯一持有者 `BardDecisionConfig`。
        if (safetyMs != currentSafetyMs)
            _decision.IronJawsSafetyMs = safetyMs;
    }

    // 时间轴查询的当前时刻：有时间轴时用战斗开始起算的 `TimelineElapsedMs`；没有时间轴时
    // `BardTimeline.NowMs` 故意退回 `ElapsedMs`，所以无轴路径逐位不变。
    private static long TimelineNow(in BardState state, in BardResolverConfig config) =>
        config.Timeline.NowMs(in state);
}
