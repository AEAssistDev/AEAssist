using System.Globalization;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;

using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Policy;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 执行面的配置快照：每帧读一次的纯值，resolver 不回读策略对象。
/// </summary>
public readonly record struct BardResolverConfig
{
    /// <summary>显式无参构造：有字段初始值时必须声明，否则 CS8983。</summary>
    public BardResolverConfig()
    {
        Timeline = BardTimeline.Empty;
    }

    /// <summary>外部时间轴；`FightEndMs` 与 DoT 黑名单从这里读。</summary>
    public BardTimeline Timeline { get; init; }

    /// <summary>伶牙俐齿安全冗余（毫秒）的入口值；玩家设置项 `iron_jaws_safety` 同步过来。</summary>
    public long IronJawsSafetyMs { get; init; }

    /// <summary>
    /// 起手期望落点：双团辅落在第几个 GCD（1 起算），0 = 稳态；生产每帧从设置项 `opener` 同步。
    /// </summary>
    public byte OpenerTargetBurstGcd { get; init; }

    /// <summary>这一段起手要不要喝爆发药；默认 true。</summary>
    public bool OpenerUsePotion { get; init; } = true;

    /// <summary>本场是否整场禁用爆发药（训练器 `--potion=off`）；默认 false。</summary>
    public bool SuppressPotion { get; init; }

    /// <summary>队伍支援窗在本周期内的起点（毫秒）入口值；默认契约基线的 5 000，生产每帧从设置项 `burst_start_gcd` 同步。</summary>
    public long PartyWindowStartMs { get; init; } = BardObservation.DefaultPartyBuffStartMs;
}

/// <summary>
/// 执行面：每帧把观测投影成 <see cref="PlannerState"/>，按约束集生成候选，交给 <see cref="IPolicyProvider"/> 选动作，
/// 再把选中的动作翻成 intent。不做搜索、没有第二个决策者：候选由 <see cref="GreedyCandidates"/> 从目录 × 可打目标展开，
/// 该不该考虑由约束集与裁剪 ledger 回答，价值由 <see cref="BardExpectedGain"/> 算，选谁由注入的策略回答。
/// 手写侧只留四件协议与安全的事：约束集、死亡边沿的爆发保持、织入预算、预拉标志。
/// </summary>
public sealed class BardResolver
{
    // 一格里至多两发：读执行层的 `BardScheduler.MaxOgcdsPerGcdSlot`（宿主插槽策略默认值，不是 FFXIV 规则），诊断侧读同一常量。
    private const int MaxWeavesPerCycle = BardScheduler.MaxOgcdsPerGcdSlot;

    // 宿主没报 GCD 总时长时的兜底（毫秒）。只用在插槽预算窗的翻页判断上，不参与任何威胁/时间轴计算。
    private const long DefaultGcdMs = 2_500;

    // "从未发生"的哨兵：时刻字段一律用 long.MinValue。
    private const long NeverMs = long.MinValue;

    private readonly BardObservation _observation;
    private readonly BardControl _control;
    private readonly BardSessionMemory _memory;
    private readonly BardRecoveryController _recovery;
    private readonly BardDiagnostics _diagnostics;

    // 约束生产链：每帧把控制层翻译成规划器约束，写进内核正在读的同一个集合。
    private readonly PlanConstraintSet? _constraints;
    private readonly BardConstraintSource _constraintSource;

    // 每帧重建约束时的暂存集（调用方持有、复用，避免每帧一份 256 格数组）。
    private readonly PlanConstraintSet _constraintScratch = new();

    // 内核常驻：只回答 IsLegal / Apply，不带跨帧状态，视界 long.MaxValue（候选只关心这一发立刻兑现多少）。
    private readonly BardPlanningKernel _kernel;

    // 状态投影（world → PlannerState）是现成的公开入口，两条车道每帧共用一次。
    private readonly BardStateProjector _projector;

    // 候选缓冲：容量固定，每帧复用，不分配。
    private readonly GreedyCandidate[] _candidates = new GreedyCandidate[GreedyCandidates.Capacity];

    // 选择规则只是一个可替换实现：换 `IPolicyProvider` 不必碰候选生成，也不必碰约束集。
    private readonly IPolicyProvider _policy;

    // 三种约束作用的开关：硬过滤 / 搜索排序 / 启发式裁剪，各自可关（见 `BardConstraintProfile`）。
    private readonly BardConstraintProfile _constraintProfile;

    // 决策面审计（null = 不审计）：逐目录动作记进域次数、选中次数、被哪一族挡住的次数。
    private readonly BardDecisionAudit? _audit;

    // 当帧的约束上下文：每帧重建一次（只读结构，不分配）。
    private BardConstraintScope _scope;

    // 排班：歌轴与爆发窗头的开关什么时候交（数据在 `SchedulePlan`，判定在 `BardScheduler`）。
    private readonly BardScheduler _scheduler;

    // 恢复计数的入口（方法组每帧转委托会分配，构造时缓存一份）。
    private readonly Action<long> _noteRecoveryGcd;

    // 上一帧刷新的时刻：两条车道共用同一次投影与约束重建。
    private long _refreshedAtMs = NeverMs;

    // 伶牙俐齿安全冗余（毫秒）：首帧取配置，之后每帧跟随设置项。0 是合法值（关掉这条强制），-1 = 还没同步过。
    private long _ironJawsSafetyMs = -1;

    // 本帧安全层的强制续期动作（null = 这一拍不强制）。每帧只算一次：裁剪豁免与 GCD 改判读同一个值，
    // 分两次算就会出现"扣留以为安全层不要、安全层以为扣留会放"的静默丢弃。
    private BardAction? _forcedRefresh;

    // 起手期望的目标拍（1 起算；0 = 稳态）：-1 是"还没同步"的哨兵（byte 装不下，所以用 int）。
    private int _openerTargetBurstGcd = -1;

    // 队伍支援窗起点（毫秒）：-1 是"还没同步"的哨兵（0 是合法起点）。
    private long _partyWindowStartMs = -1;

    // 这一段起手要不要喝爆发药（设置里没有这个开关，恒为 true）。
    private bool _openerUsePotion = true;

    // 整场禁用爆发药（训练器 `--potion=off`）：首帧取配置，之后不变。
    private bool _suppressPotion;

    // 本 GCD 周期已交出的 oGCD 数：内核不递减 `WeaveSlotsAvailable`，宿主的 `RemainingWeaveCapacity` 也只逐帧才走，
    // 这条预算必须自己记。
    private long _weaveCycle = NeverMs;
    private int _weaveSubmittedInCycle;

    // 本预算窗起点。GCD 周期号只在真有 GCD 转起来时翻页，空档里不翻——于是"每周期两插"会变成"整段空档两插"，
    // 所以按"距本窗第一插已过一个 GCD"翻页（正常战斗一个周期本就短于一个 GCD，行为不变）。
    private long _weaveWindowStartedAtMs = NeverMs;

    // 本窗最后一发 hand-out 的时刻：同帧被问两次的守卫只限一帧。新的一帧宿主若报本周期既无保留也无确认，
    // 说明那几发没落地，计数器不能再把后面几帧挡在门外。
    private long _weaveLastSubmitAtMs = NeverMs;

    // 当帧投影出来的状态；`_projectedAtMs` 与 `_refreshedAtMs` 一致时有效。
    private PlannerState _state;
    private long _projectedAtMs = NeverMs;

    // 当帧的起手期望落点（目标拍 + 当前拍）；没有起手时是 `BardOpenerGate.None`。
    private BardOpenerGate _openerGate;

    // 本帧宿主是否处在预拉窗（倒计时在跑且还没进战斗）。
    private bool _prePullWindow;

    // 本帧倒计时还剩多少毫秒（不在倒计时里时是 `long.MinValue`）。
    private long _countdownRemainingMs = long.MinValue;

    // 交出意图 ≠ 提交成功：lane 只登记"这一发交出去了"，划掉留到下一帧在 `ExecutionHistory` 里真看见 `Submitted`。
    private PendingSubmission? _pendingSubmission;

    // 药水交出去之后的短护栏：世界的道具复唱在下一帧才刷新（同帧两个织入槽会重交一瓶）。
    private long _potionHoldUntilMs = NeverMs;

    /// <summary>药水重交护栏：交出去后这么久之内不再交第二瓶。</summary>
    public const long PotionHoldMs = 2_000;

    /// <summary>
    /// 构造执行面。可选依赖为 null 时：没有约束集、排班用默认、策略用 <see cref="GreedyPolicy"/>、三档约束全开、不审计。
    /// </summary>
    public BardResolver(
        BardObservation observation,
        BardControl control,
        BardSessionMemory memory,
        BardRecoveryController recovery,
        BardDiagnostics diagnostics,
        PlanConstraintSet? constraints,
        float aoeCoverageRadiusYalms = BardStateProjector.DefaultAoeCoverageRadiusYalms,
        SchedulePlan? schedule = null,
        BardPolicyParameters? parameters = null,
        IPolicyProvider? policy = null,
        BardConstraintProfile? constraintProfile = null,
        BardDecisionAudit? audit = null)
    {
        _constraintProfile = constraintProfile ?? BardConstraintProfile.Default;
        _audit = audit;
        _policy = policy ?? new GreedyPolicy(constraints, _constraintProfile);
        _scope = new BardConstraintScope(constraints, null, _constraintProfile, audit);
        _scheduler = new BardScheduler(schedule ?? SchedulePlan.Empty, parameters ?? BardPolicyParameters.Default);
        _projector = new BardStateProjector(aoeCoverageRadiusYalms);
        _observation = observation;
        _control = control;
        _memory = memory;
        _recovery = recovery;
        _diagnostics = diagnostics;
        _constraints = constraints;
        _constraintSource = new BardConstraintSource(control, recovery, _scheduler);
        _noteRecoveryGcd = recovery.NoteRecoveryGcd;
        _kernel = new BardPlanningKernel(long.MaxValue, constraints: constraints);
    }

    /// <summary>最近一次 GCD lane 交出的动作（没有时是目录首项，看 <see cref="HasGcd"/>）。</summary>
    public BardAction LastGcd { get; private set; }

    public BardAction LastOgcd { get; private set; }

    public bool HasGcd { get; private set; }

    /// <summary>这一帧 oGCD lane 是否交出了动作（药水不算：它不在目录的动作域里）。</summary>
    public bool HasOgcd { get; private set; }

    /// <summary>这一帧是否交出了爆发药（见 <see cref="BardPotionRule"/>）。</summary>
    public bool HasPotion { get; private set; }

    /// <summary>这一帧观测到的药水状态是否还挂着（与 <see cref="BardState.HasPotionBuff"/> 同一口径）；DoT 的「此刻」倍率读它。</summary>
    public bool HasPotionBuff => _kernel.PotionActive;

    /// <summary>最近一发 GCD 的目标（宿主对象身份；自身动作为 null）。</summary>
    public PlanTargetId LastGcdTarget { get; private set; }

    /// <summary>这一帧投影出来的状态（诊断用；未投影时是默认值）。</summary>
    public PlannerState CurrentState => _state;

    /// <summary>交出去的动作数（分母）。</summary>
    public int SubmissionHandedOut { get; private set; }

    /// <summary>拿到回执因而确认落地的动作数（分子）。</summary>
    public int SubmissionConsumed { get; private set; }

    /// <summary>两条车道都没选出动作的帧数（oGCD 车道最优 ≤ 0 时是正常现象）。</summary>
    public int NoneChoices { get; private set; }

    /// <summary>最近一帧候选枚举出来的条数（诊断：掉到 0 说明合法性判据把整条车道掐死了）。</summary>
    public int LastCandidateCount { get; private set; }

    public BardDecisionAudit? Audit => _audit;

    public BardConstraintProfile ConstraintProfile => _constraintProfile;

    /// <summary>当前注入的选择规则（诊断：换策略实现时能看出换成了谁）。</summary>
    public IPolicyProvider Policy => _policy;

    /// <summary>最近一帧投影掉了多少类事实（诊断，与 <see cref="BardStateProjector.ProjectionGaps"/> 同一份）。</summary>
    public int ProjectionGaps => _projector.ProjectionGaps.Count;

    /// <summary>最近一帧重建后的约束条数（`null` = 本解析器没有约束集）。</summary>
    public int? LastConstraintCount { get; private set; }

    public int ConstraintRebuilds { get; private set; }

    /// <summary>最近一次因动画锁被拒的 oGCD 数（诊断；>0 说明执行面选了一个这一帧放不出去的动作）。</summary>
    public int WeaveBudgetRejections { get; private set; }

    /// <summary>歌被整条搁置过几次（只读诊断，转发 <see cref="BardScheduler.SongBlockCount"/>）。</summary>
    public int SongBlockCount => _scheduler.SongBlockCount;

    /// <summary>爆发排班项被搁置过几次（只读诊断，转发 <see cref="BardScheduler.BurstStepSkipCount"/>）。</summary>
    public int BurstStepSkipCount => _scheduler.BurstStepSkipCount;

    /// <summary>本帧被恢复期按住、因而被裁掉的爆发开关条数（诊断）。</summary>
    public int RecoveryVetoes { get; private set; }

    /// <summary>最近一次因伶牙俐齿安全冗余而改判的次数（诊断：安全层真的生效过几次）。</summary>
    public int IronJawsOverrides { get; private set; }

    /// <summary>
    /// 最近一次因安全层强制续期、把窗头扣留让开的条数。与 <see cref="IronJawsOverrides"/> 一起读才有意义：
    /// 豁免而没改判 ⇒ 安全层要的那一发因别的原因（玩家禁了 DoT、目标不可打）进不了域；豁免恒 0 而改判 ⇒ 扣留没盖住它。
    /// </summary>
    public int SafetyHoldExemptions { get; private set; }

    /// <summary>当前生效的伶牙俐齿安全冗余（毫秒）；0 = 关掉这条强制。</summary>
    public long IronJawsSafetyMs => _ironJawsSafetyMs < 0 ? 0 : _ironJawsSafetyMs;

    /// <summary>当前生效的起手期望目标拍（1 起算）；0 = 没有起手期望。</summary>
    public byte OpenerTargetBurstGcd => _openerTargetBurstGcd < 0 ? (byte)0 : (byte)_openerTargetBurstGcd;

    /// <summary>最近一次因防御硬性规则改判的次数（诊断：规则真的生效过几次）。</summary>
    public int DefensiveOverrides { get; private set; }

    /// <summary>让下一帧重新刷新（锚点换了但跨帧记录要留着时用）；不清会话记忆、不丢待对账的提交。</summary>
    public void InvalidateFrame()
    {
        _refreshedAtMs = NeverMs;
        _projectedAtMs = NeverMs;
    }

    /// <summary>换排班表与两个容差（应对轴命中、换轴时用）。下一帧生效：本帧缓存作废，已交出去的动作不受影响。</summary>
    public void ReplaceSchedule(SchedulePlan plan, BardPolicyParameters parameters)
    {
        _scheduler.Replace(plan, parameters);
        InvalidateFrame();
    }

    public SchedulePlan Schedule => _scheduler.Plan;

    public BardPolicyParameters Parameters => _scheduler.Parameters;

    /// <summary>清空跨帧状态（换场/重开）。</summary>
    public void Reset()
    {
        _refreshedAtMs = NeverMs;
        _projectedAtMs = NeverMs;
        _state = default;
        _pendingSubmission = null;
        _ironJawsSafetyMs = -1;
        _forcedRefresh = null;
        _openerTargetBurstGcd = -1;
        _openerGate = BardOpenerGate.None;
        _weaveCycle = NeverMs;
        _weaveSubmittedInCycle = 0;
        _weaveWindowStartedAtMs = NeverMs;
        _weaveLastSubmitAtMs = NeverMs;
        _scheduler.Reset();
        _projector.Reset();
        HasGcd = false;
        HasOgcd = false;
        LastGcdTarget = PlanTargetId.None;
    }

    /// <summary>GCD 车道的决策：返回 catalog-backed intent 或不出手。</summary>
    public ResolverResult ResolveGcd(ICombatFrame frame, ICallbackContext? context, in BardResolverConfig config)
    {
        Refresh(frame, context, in config);
        HasGcd = false;
        LastGcdTarget = PlanTargetId.None;

        // 死亡期间、PvP 或非诗人/有效等级越界时不排任何 GCD：复唱照常走，但玩家不能出手。
        if (_observation.State.IsDead || !RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return ResolverResult.NoDecision;

        // GCD lane 每一条都对敌：没有被准入的目标就一律不出手。判据与宿主共用 `TargetSelection`——各写一份就会出现
        // "包想打、宿主每帧拒"的静默空转（倒计时归零后的开怪窗口尤其明显）。
        Span<ulong> admitted = stackalloc ulong[1];
        if (TargetSelection.Collect(frame, admitted) == 0)
            return ResolverResult.NoDecision;

        // 安全门的判决在 `Refresh` 里已经算过一次（裁剪豁免读的是同一个值），这里只取用、不重算。
        var count = GreedyCandidates.Collect(
            _kernel, in _state, PlanActionKind.Gcd, in _scope, _candidates, out _);
        LastCandidateCount = count;

        // **DoT 续期安全层**：某条 DoT 快断时这一格改判续期动作、不让收益投票（判据在 `BardSafetyPolicy.TryGetForcedRefresh`）；
        // 扣留挡不住它——`BardPruneRules` 收到同一个 `_forcedRefresh` 时不登记那一发。
        var forced = _forcedRefresh is { } forcedAction ? BardSafetyPolicy.IndexOf(_candidates.AsSpan(0, count), forcedAction) : -1;
        GreedyCandidate chosen;
        if (forced >= 0)
        {
            chosen = _candidates[forced];
            IronJawsOverrides++;
            _audit?.NoteSelected(chosen.Catalog, forced: true);
        }
            // **窗尾 DoT 排班**：安全层没要续期时，排班可以在窗尾点一发续期，把快照锁进团辅那一档。
            // 顺序在安全层之后、收益排序之前：前者是"再不续就断"的硬事实，后者只是"现在续更值钱"。
        else if (TryWindowTail(count, out var tailIndex, out var tailStep))
        {
            // **窗尾 DoT 排班**：安全层没要续期时，排班可以在窗尾点一发续期，把快照锁进团辅那一档。
            // 它在安全层之后、收益排序之前：安全层是"再不续就断"的硬事实，排班只是"现在续更值钱"。
            chosen = _candidates[tailIndex];
            _scheduler.NoteSubmitted(in tailStep);
            _audit?.NoteSelected(chosen.Catalog, forced: true);
        }
        else if (!_policy.TrySelect(in _state, _candidates.AsSpan(0, count), PlanActionKind.Gcd, default, out chosen))
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }
        else
        {
            _audit?.NoteSelected(chosen.Catalog, forced: false);
        }

        var definition = BardActions.Of(chosen.Catalog);
        HasGcd = true;
        LastGcd = chosen.Catalog;
        var target = chosen.Action.Target;
        LastGcdTarget = target.IsEnemy ? target.Enemy : PlanTargetId.None;
        _pendingSubmission = new PendingSubmission(chosen.Catalog, definition.Key, frame.Header.SampledAtMs, IsGcd: true);
        _projector.NoteActionUse((int)definition.CanonicalId);
        SubmissionHandedOut++;

        return IntentBuild.Gcd(
            definition.Key,
            definition.Target == ActionTargetCompatibility.Hostile ? HostileTarget(in target) : ActionTarget.Self,
            prePull: IsPrePullWindow(in frame));
    }

    /// <summary>oGCD 车道的决策：返回 catalog-backed intent 或不出手。</summary>
    public ResolverResult ResolveOgcd(ICombatFrame frame, ICallbackContext? context, in BardResolverConfig config)
    {
        Refresh(frame, context, in config);
        HasOgcd = false;
        HasPotion = false;

        if (_observation.State.IsDead || !RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return ResolverResult.NoDecision;

        // 织入预算：内核只判"这一帧还有没有槽"、不随本格已交发数递减，所以与宿主剩余容量取小，再按 GCD 周期自己箍一道。
        if (frame.ExecutionWindow.RemainingWeaveCapacity is { } remaining && remaining <= 0
            || IsWeaveBudgetSpent(frame))
        {
            TraceWeaveDenial(frame);
            WeaveBudgetRejections++;
            return ResolverResult.NoDecision;
        }

        // **爆发药**：玩家配了药就在每个爆发窗头喝一瓶。药水没有威力、`CanonicalId = 0`、不在决策域里，收益算术永远
        // 选不中它——所以硬规则接管，判据全在 `BardPotionRule`。
        if (!frame.BurstDisabled && !_control.BurstBlocked && frame.Header.SampledAtMs >= _potionHoldUntilMs
            && _openerGate.AllowsPotion
            && BardPotionRule.ShouldDrink(_observation.State, FrameQuery.Action(frame, BardActions.PotionKey)))
        {
            // 同帧两发织入槽：药刚交出去时世界的道具复唱还没刷新，靠这个短护栏防重交。
            _potionHoldUntilMs = frame.Header.SampledAtMs + PotionHoldMs;
            NoteWeaveSubmitted(frame);
            HasPotion = true;
            SubmissionHandedOut++;
            return IntentBuild.Potion(BardActions.PotionKey);
        }

        // **排班**：切歌点与爆发窗头的开关到点就交，不参与收益排序（开关与纷乱箭威力 0，换歌的差值恒正会把三首按光）。
        // 「刚开完爆发就死」的恢复门必须在这里也拦一刀：强交发生在候选域与裁剪 ledger 之前。拦下时不通知调度器记账。
        if (BardScheduleArbiter.TryForce(
                _scheduler, _kernel, in _state, out var scheduled, out var scheduledWeave, out var scheduledStep)
            && !_recovery.HeldBurstSwitch(scheduled))
        {
            var scheduledDefinition = BardActions.Of(scheduled);
            if (!(BeforePullInstant && scheduledDefinition.BasePotency <= 0f))
            {
                _scheduler.NoteSubmitted(in scheduledStep);
                NoteWeaveSubmitted(frame);
                HasOgcd = true;
                LastOgcd = scheduled;
                _audit?.NoteSelected(scheduled, forced: true);
                _pendingSubmission = new PendingSubmission(
                    scheduled, scheduledDefinition.Key, frame.Header.SampledAtMs, IsGcd: false);
                _projector.NoteActionUse((int)scheduledDefinition.CanonicalId);
                SubmissionHandedOut++;

                return IntentBuild.Ogcd(
                    scheduledDefinition.Key,
                    scheduledWeave,
                    scheduledDefinition.Target == ActionTargetCompatibility.Hostile
                        ? ActionTarget.CurrentTarget
                        : ActionTarget.Self,
                    prePull: IsPrePullWindow(in frame));
            }
        }

        var count = GreedyCandidates.Collect(
            _kernel, in _state, PlanActionKind.Ogcd, in _scope, _candidates, out _);
        LastCandidateCount = count;

        // 防御类命令可指定本次插入的能力技；「本 GCD 周期还能提交几发 oGCD」合成出来作选择器的显式入参（依赖偏序会读它）。
        var weave = WeaveCapacity(frame);
        GreedyCandidate choice;
        var defensive = RequestedDefensive(count);
        if (defensive >= 0)
        {
            choice = _candidates[defensive];
            _audit?.NoteSelected(choice.Catalog, forced: true);
        }
        else if (!_policy.TrySelect(in _state, _candidates.AsSpan(0, count), PlanActionKind.Ogcd, in weave, out choice))
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }
        else
        {
            _audit?.NoteSelected(choice.Catalog, forced: false);
        }

        var definition = BardActions.Of(choice.Catalog);

        // 倒计时里只放会命中目标的 oGCD（威力 > 0）：零威力的歌与开关开怪前交出去等于白开。判据放在记账之前——
        // 被挡下的一发不占织入预算。
        if (BeforePullInstant && definition.BasePotency <= 0f)
            return ResolverResult.NoDecision;

        NoteWeaveSubmitted(frame);

        HasOgcd = true;
        LastOgcd = choice.Catalog;
        var target = choice.Action.Target;
        _pendingSubmission = new PendingSubmission(choice.Catalog, definition.Key, frame.Header.SampledAtMs, IsGcd: false);
        _projector.NoteActionUse((int)definition.CanonicalId);
        SubmissionHandedOut++;

        return IntentBuild.Ogcd(
            definition.Key,
            WeaveTiming.Asap,
            definition.Target == ActionTargetCompatibility.Hostile ? HostileTarget(in target) : ActionTarget.Self,
            prePull: IsPrePullWindow(in frame));
    }

    // 候选域过滤**不在这里**。
    //
    // 死亡恢复期不许交的爆发开关、排班覆盖时的换歌动作，都是**约束集里的软禁令**
    // （`BardConstraintTag.RecoveryBurstHold` / `ScheduledSongSwitch`）：`BardConstraintSource`
    // 每帧从恢复控制器与排班问出名单、写进裁剪 ledger，再由 `BardCandidateGate` 在候选门上按 ledger 剔除。
    // 名单的出处只有一处（`BardRecoveryController.CollectHeldBurstSwitches` /
    // `BardScheduler.CollectBlockedSongSwitches`），所以"哪三件算爆发开关""哪些动作算换歌"
    // 依旧只有一份答案；它们又能被 `BardConstraintProfile.HeuristicPrune` 整体关掉，
    // 而不是一段无法证伪的 if。

    // 候选域过滤不在这里：恢复期不许交的爆发开关、排班覆盖时的换歌，都是约束集里的软禁令（`BardConstraintTag` 的
    // `RecoveryBurstHold` / `ScheduledSongSwitch`）——名单由恢复控制器与排班各出一份，写进 ledger，再由
    // `BardCandidateGate` 按 ledger 剔除；也能被 `BardConstraintProfile.HeuristicPrune` 整体关掉。
    // DoT 续期安全层的域内查找只有 `BardSafetyPolicy.IndexOf` 一处：它只保证"查找"唯一，域外还有 `UnknownGain` 豁免与机制侧拒绝。

    private int RequestedDefensive(int count)
    {
        if (!_control.TryTakeRequestedDefensive(_control.NowMs, out var requested))
            return -1;

        var index = IndexOfCandidate(count, requested);
        if (index >= 0)
            DefensiveOverrides++;
        return index;
    }

    private int IndexOfCandidate(int count, BardAction action)
    {
        for (var index = 0; index < count; index++)
        {
            if (_candidates[index].Catalog == action)
                return index;
        }

        return -1;
    }

    // 「本格还剩几发 oGCD」：宿主剩余容量与本解析器按周期箍住的上限取小；合成算术只在 `WeaveCapacityFact.Compose` 一处。
    private WeaveCapacityFact WeaveCapacity(ICombatFrame frame)
    {
        var submitted = _weaveCycle == frame.ExecutionWindow.GcdCycle && !WeaveWindowExpired(frame)
            ? _weaveSubmittedInCycle
            : 0;
        return WeaveCapacityFact.Compose(
            Math.Max(0, frame.ExecutionWindow.RemainingWeaveCapacity), submitted, MaxWeavesPerCycle);
    }

    // 窗尾 DoT 排班：到期就返回那一发在当帧候选域里的下标；域里找不到就不改判——排班只回答"什么时候值得续"。
    private bool TryWindowTail(int count, out int index, out ScheduledStep step)
    {
        index = -1;
        if (!_scheduler.TryDueWindowTail(in _state, out step))
            return false;

        if (!BardActions.TryFindByCanonicalId(step.ActionId, out var action))
            return false;

        index = BardSafetyPolicy.IndexOf(_candidates.AsSpan(0, count), action);
        return index >= 0;
    }

    // 本周期已交发数：宿主读数权威，这个计数是"同帧被问两次、预留还没回写"时的兜底，且只该活在那**一帧**里
    // ——下一帧宿主若报本周期既无保留也无确认，说明那几发没落地，再按计数器拒绝会把后面几帧记成假的 `weaveDenied`。
    private bool IsWeaveBudgetSpent(ICombatFrame frame)
    {
        var cycle = frame.ExecutionWindow.GcdCycle;
        if (_weaveCycle != cycle
            || WeaveWindowExpired(frame)
            || _weaveSubmittedInCycle < MaxWeavesPerCycle)
            return false;

        if (frame.Header.SampledAtMs <= _weaveLastSubmitAtMs)
            return true;

        // 跨帧：宿主报的「本周期已落地 + 还在排队的预留」才是花掉的发数。只要求「有一发落地过」就把整格记成已花，
        // 会把另一发被世界拒掉的 hand-out 也算进去。
        var window = frame.ExecutionWindow;
        return window.ConfirmedWeaveCount + window.SubmittedWeaveReservations >= MaxWeavesPerCycle;
    }

    // 织入拒绝诊断开关：启动时读取一次环境变量，避免热路径反复 P/Invoke 读进程环境块。
    private static readonly bool TraceWeaveDeniedEnabled =
        Environment.GetEnvironmentVariable("BARD_TRACE_WEAVE_DENIED") is not null;

    // 拒绝点的触发标签（env `BARD_TRACE_WEAVE_DENIED` 打开时才打一行到 stderr）：`capacity` 是宿主说这一格放不下，
    // `cycle` 是本解析器按"一格里两发"箍住的上限。
    private void TraceWeaveDenial(ICombatFrame frame)
    {
        if (!TraceWeaveDeniedEnabled)
            return;

        var window = frame.ExecutionWindow;
        var trigger = window.RemainingWeaveCapacity <= 0 ? "capacity" : "cycle";
        var plan = _recovery.RecoverySongPlan;
        Console.Error.WriteLine(
            "[weave-denied] now=" + frame.Header.SampledAtMs.ToString(CultureInfo.InvariantCulture)
            + " trigger=" + trigger
            + " capacity=" + window.RemainingWeaveCapacity.ToString(CultureInfo.InvariantCulture)
            + " cycle=" + window.GcdCycle.ToString(CultureInfo.InvariantCulture)
            + " submittedInCycle=" + _weaveSubmittedInCycle.ToString(CultureInfo.InvariantCulture)
            + " windowStart=" + _weaveWindowStartedAtMs.ToString(CultureInfo.InvariantCulture)
            + " gcdRemaining=" + window.GcdRemainingMs?.ToString(CultureInfo.InvariantCulture)
            + " elapsed=" + _state.NowMs.ToString(CultureInfo.InvariantCulture)
            + " dead=" + _state.IsDead
            + " allowed=" + window.AllowedWeaves.ToString(CultureInfo.InvariantCulture)
            + " confirmed=" + window.ConfirmedWeaveCount.ToString(CultureInfo.InvariantCulture)
            + " reservations=" + window.SubmittedWeaveReservations.ToString(CultureInfo.InvariantCulture)
            + " fits=" + window.WeavesThatFit.ToString(CultureInfo.InvariantCulture)
            + " closed=" + window.ClosedForCycle
            + " ogcdOpen=" + window.OgcdQueueOpen
            + " song=" + plan.FirstSong
            + " startDelay=" + plan.StartDelayMs.ToString(CultureInfo.InvariantCulture));
    }

    // 距本预算窗第一插是否已超过一个 GCD：超过就当作新的一窗（见 `_weaveWindowStartedAtMs`）。
    private bool WeaveWindowExpired(ICombatFrame frame)
    {
        if (_weaveWindowStartedAtMs == NeverMs)
            return false;

        var gcdMs = frame.ExecutionWindow.GcdDurationMs > 0 ? frame.ExecutionWindow.GcdDurationMs : DefaultGcdMs;
        return frame.Header.SampledAtMs - _weaveWindowStartedAtMs >= gcdMs;
    }

    private void NoteWeaveSubmitted(ICombatFrame frame)
    {
        var cycle = frame.ExecutionWindow.GcdCycle;
        if (_weaveCycle != cycle || WeaveWindowExpired(frame))
        {
            _weaveCycle = cycle;
            _weaveSubmittedInCycle = 0;
            _weaveWindowStartedAtMs = frame.Header.SampledAtMs;
        }

        _weaveLastSubmitAtMs = frame.Header.SampledAtMs;
        _weaveSubmittedInCycle++;
    }

    // 每帧一次：推进控制、同步设置、刷新观测、重建约束、识别死亡边沿、对账回执、投影状态。
    private void Refresh(ICombatFrame frame, ICallbackContext? context, in BardResolverConfig config)
    {
        var now = frame.Header.SampledAtMs;
        if (now == _refreshedAtMs)
            return;
        _refreshedAtMs = now;

        _control.Advance(now);
        _prePullWindow = frame.ExecutionWindow.PrePullOpenMs is not null;
        _countdownRemainingMs = frame.Encounter.CountdownRemainingMs ?? long.MinValue;
        if (context is not null)
            SyncControl(frame, context);

        // 安全冗余同期同步：-1 = 还没同步过（首帧取配置快照），之后每帧跟随设置项。只在值变了时写（安全层每格读它）。
        if (_ironJawsSafetyMs < 0)
            _ironJawsSafetyMs = config.IronJawsSafetyMs;
        if (context is not null)
            _ironJawsSafetyMs = BardSafetyPolicy.ClampSafetyMs(context.ReadFloat(BardAiSettings.IronJawsSafety));

        // 起手目标拍同期同步：首帧取配置快照，之后跟随设置项 `opener`（短名 → 第几拍，唯一映射是 `BardOpenerExpectation.For`）。
        if (_openerTargetBurstGcd < 0)
            _openerTargetBurstGcd = config.OpenerTargetBurstGcd;
        _openerUsePotion = config.OpenerUsePotion;
        _suppressPotion = config.SuppressPotion;
        if (context is not null)
        {
            var planKey = BardAiRotationEntry.OpenerPlanKey(context.ReadOption(BardAiSettings.Opener));
            _openerTargetBurstGcd = BardOpenerExpectation.For(planKey).TargetBurstGcd;
        }

        // 支援窗起点同期同步：设置项存的是"起手打几发 GCD"，换成毫秒只走 `BardPartyWindow`。
        if (_partyWindowStartMs < 0)
            ApplyPartyWindowStart(config.PartyWindowStartMs);
        if (context is not null)
            ApplyPartyWindowStart(BardPartyWindow.StartMsFor(
                (long)Math.Round(context.ReadFloat(BardAiSettings.BurstStartGcd))));

        _observation.Timeline = config.Timeline;
        _observation.Refresh(frame);
        // DoT 的快照倍率是跨帧事实，必须写回观测层再投影——否则投影出来的 `Potency` 用的是旧倍率。
        _memory.ProjectDotSnapshots(frame, _observation);
        var state = _observation.State;

        // 药水是运行时事实而不是规划状态字段：把它推进内核，候选择优看的「此刻」倍率才与观测层那份快照同一把尺子。
        _kernel.PotionActive = state.HasPotionBuff;

        // **安全层判决每帧只算一次**，且必须早于裁剪：窗头扣留要知道"这一拍是不是非要续期"，命中就让开
        // （`BardPruneRules` 不登记那一发）。判据本身仍只有 `BardSafetyPolicy` 一份实现。
        _forcedRefresh = _ironJawsSafetyMs > 0
                         && BardSafetyPolicy.TryGetForcedRefresh(in state, _ironJawsSafetyMs, out var forced)
            ? forced
            : null;

        // **启发式裁剪先算**：ledger 按当帧在场的那首歌判（此刻还没有 `PlannerState`——投影在重建之后）。这一段不能放进
        // 下面的 `if (_constraints is { })`：没有约束集的宿主也必须有裁剪。
        _constraintSource.ObservePrune(
            state.Song,
            state.RagingRemainingMs,
            (long)_observation.View(BardAction.RagingStrikes).CooldownRemainingMs,
            _forcedRefresh);
        RecoveryVetoes = _constraintSource.Ledger.CountOf(BardConstraintTag.RecoveryBurstHold);
        SafetyHoldExemptions = _constraintSource.LastPruneExemptions;

        if (_constraints is { } constraintSet)
        {
            _constraintSource.ObserveDotGuard(
                state.CurrentTarget, now, _recovery.DotGuardUntilMs, _recovery.DotGuardRefreshBelowMs);
            var written = _constraintSource.ContributeMerged(now, constraintSet, _constraintScratch, out var full);
            LastConstraintCount = written;
            ConstraintRebuilds++;
            if (full > 0)
                _diagnostics.NoteConstraintOverflow(full);
        }

        // 当帧的约束上下文：约束集 + 本帧 ledger + 三档开关 + 审计 + 安全层点名的那一发。
        // `_forcedRefresh` 让候选生成知道"这一发是安全层的判决"，读数未知时也把它收进域
        // （Gain 记 0 + 审计 UnknownGain），免得改判在剔完的域里找不到人。
        _scope = new BardConstraintScope(
        // 当帧的约束上下文：`_forcedRefresh` 让候选生成在读数未知时也把点名那一发收进域（Gain 0 + 审计 UnknownGain）。
            _constraints, _constraintSource.Ledger, _constraintProfile, _audit, _forcedRefresh);

        _memory.DropCrossFrameStateBefore(state.ElapsedMs);

        // 死亡/复活边沿必须在投影与读提交历史之前识别：复活当帧的 GCD 要算进恢复读数，死亡当帧的承诺不许留到复活后。
        // 但**窗起点不清**：死亡不清 buff，这一窗的起点在复活帧仍有效；在边沿清掉会被复活帧重盖成"复活时刻"，
        // 补交判据要的"窗已开多久"就被抹平。
        _recovery.UpdateDeathState(
            in state,
            _observation,
            _control,
            BardSongPlan.Auto,
            config.Timeline.NowMs(in state),
            _memory.BurstWindowStartMs);

        _memory.ObserveSubmittedGcds(frame.ExecutionHistory, now, in state, _noteRecoveryGcd);
        ReconcilePendingSubmission(frame);
        // 死亡期间**冻结**窗起点：死亡帧的 buff 已经被游戏清掉，照常跟踪会把窗判成"已关"，
        // 复活帧再重盖成复活时刻，补交判据要的"窗已开多久"就没了。冻结到复活后，
        // 由 buff 自然消失（窗关）或下一窗的打开边沿自己清/换。
        if (!_recovery.IsDead)
        // 死亡期间冻结窗起点：死亡帧的 buff 已被游戏清掉，照常跟踪会把窗判成"已关"。
            _memory.TrackBurstWindow(BurstWindowOpen(in state), state.ElapsedMs);

        if (!_recovery.IsDead)
            _recovery.RecordLiveState(in state);

        // 投影放在最后：直接写入 _state，消除按值返回 7 KB 拷贝。
        if (!state.IsDead)
            _projector.Project(_kernel, _observation, frame, ref _state);
        else
            _state = default;

        // 起手期望的当帧落点：目标拍来自设置（首帧取配置），当前拍来自 GCD 周期计数减起手基址。
        // 死亡帧不推进基址——复活后的第一拍仍然算"接着打"，不重新从 1 数。
        if (!state.IsDead)
        {
            // 起手期望的当帧落点：目标拍来自设置（首帧取配置），当前拍来自 GCD 周期计数减起手基址。
            // 死亡帧不推进基址——复活后的第一拍仍然算"接着打"，不重新从 1 数。
            _memory.NoteOpenerBaseCycle(frame.ExecutionWindow.GcdCycle);
            var ordinal = BardOpenerExpectation.OrdinalOf(
                frame.ExecutionWindow.GcdCycle, _memory.OpenerBaseCycle);
            _openerGate = new BardOpenerGate(OpenerTargetBurstGcd, ordinal, _openerUsePotion, _suppressPotion);
        }
        else
        {
            _openerGate = BardOpenerGate.None;
        }

        // 爆发窗头的锚点 = **开打第一拍**（战斗里那一帧的 GCD 槽起点）。整场只锚一次：
        // `AnchorAtCombatFirstBeat` 自己守卫，所以这里每帧问一次也不会重复锚。
        if (!state.IsDead && state.InCombat)
        // 爆发窗头的锚点 = **开打第一拍**（战斗里那一帧的 GCD 槽起点）。整场只锚一次：
        // `AnchorAtCombatFirstBeat` 自己守卫，所以这里每帧问一次也不会重复锚。
            _scheduler.AnchorAtCombatFirstBeat(in _state, FirstCombatBeat(in _state));

        // 排班每帧观察一次（帧内去重）：歌轴的周期锚点与爆发窗头的锚点都在这里推进。
        if (!state.IsDead)
            _scheduler.Observe(in _state);

        // 重锚必须在 `Observe` 之后：WM 起唱那一帧 `Observe` 会把周期锚点重置成落地瞬间，这里用网格目标时刻盖掉它
        //（不在控制器里直接写排班，是为了让"歌轴锚点只有排班自己写"这条不变量继续成立）。
        if (!state.IsDead && _recovery.TryTakeCycleAnchor(out var cycleAnchorMs))
        // 重锚必须在 `Observe` 之后：WM 起唱那一帧 `Observe` 会把周期锚点重置成落地瞬间，恢复控制器判"差在 1 GCD 内"时
        // 要用网格目标时刻盖掉它（不在控制器里直接写排班，是为了让"歌轴锚点只有排班自己写"这条不变量继续成立）。
            _scheduler.AlignCycleAnchor(in _state, cycleAnchorMs);

        _projectedAtMs = now;
    }

    // 死亡帧不特判：`BardCandidateGate.IsBurstWindowOpen` 只读 buff 剩余，死亡帧读出来就是"窗关"。
    private static bool BurstWindowOpen(in BardState state) =>
        BardCandidateGate.IsBurstWindowOpen(in state);

    /// <summary>
    /// 把队伍支援窗起点**同时**下发到三处：观测相位、排班锚点、估值模板（三处必须同一个数）。起点没变就什么都不做
    /// （模板要算内容哈希）；模板是派生出来的，不改契约冻结的 <see cref="PlanPartyProfile.Baseline"/>。
    /// </summary>
    private void ApplyPartyWindowStart(long startMs)
    {
        var start = BardPartyWindow.ClampStartMs(startMs);
        if (start == _partyWindowStartMs)
            return;

        _partyWindowStartMs = start;
        _observation.PartyWindowStartMs = start;
        _scheduler.PartyWindowStartMs = start;
        _kernel.PartyProfile = BardPartyWindow.ProfileFor(start);
    }

    /// <summary>开打第一拍的 GCD 槽起点：<c>NowMs − 已经过去的那段 GCD</c>，夹到 0（预拉那一发会让槽起点落到负数）。</summary>
    private static long FirstCombatBeat(in PlannerState state)
    {
        var gcdDuration = state.GcdDurationMs > 0 ? state.GcdDurationMs : BardJobFacts.GcdSlotMs;
        var spent = Math.Max(0, gcdDuration - state.GcdRemainingMs);
        return Math.Max(0, state.NowMs - spent);
    }

    // 目标反解：`PlanTarget` 带的是 (生命周期序号, ObjectId)，宿主只认 ObjectId。
    private static ActionTarget HostileTarget(in PlanTarget target) =>
        target.IsEnemy && target.Enemy.ObjectId != 0
            ? ActionTarget.ForObjectId(target.Enemy.ObjectId)
            : ActionTarget.CurrentTarget;

    // 预拉窗：整个倒计时都是预拉窗口；是否"太早"由内核 `IsLegal` 判（按 `PullAtMs - PrePullLandingGuardMs` 卡落点）。
    private static bool IsPrePullWindow(in ICombatFrame frame) =>
        frame.ExecutionWindow.PrePullOpenMs is not null;

    // "还早" = 倒计时严格大于 0。不用投影的 `InCountdown`：归零当帧它已是 false，而宿主仍算"没进战斗"。
    private bool BeforePullInstant => _prePullWindow && _countdownRemainingMs > 0;

    private void SyncControl(ICombatFrame frame, ICallbackContext context) =>
        _control.ApplySettings(
            burstDisabled: frame.BurstDisabled,
            dotDisabled: !context.ReadBool(BardAiSettings.DotEnabled),
            banned: BardControl.ParseBannedActions(context.ReadStringList(BardAiSettings.BannedActions))
                | (frame.AoeDisabled ? BardActions.OffensiveAoeMask : 0));

    // 回执对账：上一帧交出去的那一发，在 `ExecutionHistory` 里真的出现 `Submitted` 才算落地。
    private void ReconcilePendingSubmission(ICombatFrame frame)
    {
        if (_pendingSubmission is not { } pending)
            return;

        foreach (var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.ActionKey != pending.Key
                || entry.State != ExecutionHistoryState.Submitted
                || entry.OccurredAtMs < pending.FrameMs)
            {
                continue;
            }

            _pendingSubmission = null;
            SubmissionConsumed++;
            if (!pending.IsGcd)
            {
                var state = _observation.State;
                _diagnostics.NoteSubmit(pending.Action, in state);
            }

            return;
        }
    }

    // 交出去的那一发：动作、目录键、帧时刻、车道。
    private readonly record struct PendingSubmission(BardAction Action, ActionCatalogKey Key, long FrameMs, bool IsGcd);
}
