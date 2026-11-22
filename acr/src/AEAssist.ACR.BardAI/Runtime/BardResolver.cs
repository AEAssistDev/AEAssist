using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Policy;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **执行面的配置快照**：每帧读一次当时的纯值，resolver 不回读策略对象；字段少——决策层没有可训参数集。
/// </summary>
public readonly record struct BardResolverConfig
{
    /// <summary>
    /// 显式无参构造：本类型有字段初始值设定项（<see cref="OpenerUsePotion"/> 默认 true），
    /// C# 要求此时必须显式声明构造函数，否则编译报 CS8983。空体即可，初始化项照常执行。
    /// </summary>
    public BardResolverConfig()
    {
        Timeline = BardTimeline.Empty;
    }

    /// <summary>外部时间轴；`FightEndMs` 与 DoT 黑名单从这里读。</summary>
    public BardTimeline Timeline { get; init; }

    /// <summary>伶牙俐齿安全冗余（毫秒）的入口值；玩家设置项 `iron_jaws_safety` 同步过来。</summary>
    public long IronJawsSafetyMs { get; init; }

    /// <summary>
    /// 防御类硬性规则的血量阈值（百分比）；玩家设置项 `defensive_hp` 同步过来。
    /// 0 = 关掉这条规则（见 <see cref="BardDefensiveRules"/>）。
    /// </summary>
    public int DefensiveHpPercent { get; init; }

    /// <summary>
    /// 起手的**期望落点**：双团辅落在第几个 GCD（1 起算），0 = 稳态。
    /// 生产每帧从设置项 `opener` 同步，训练器给固定值（见 <see cref="BardOpenerGate"/>）。
    /// </summary>
    public byte OpenerTargetBurstGcd { get; init; }

    /// <summary>这一段起手要不要喝爆发药；默认 true = 保持既有行为。</summary>
    public bool OpenerUsePotion { get; init; } = true;

    /// <summary>本场是否整场禁用爆发药（训练器 `--potion=off`）；默认 false = 保持既有行为。</summary>
    public bool SuppressPotion { get; init; }

    /// <summary>
    /// 队伍支援窗在本周期内的起点（毫秒）的**入口值**；生产每帧从设置项 `burst_start_gcd` 同步，
    /// 训练器与测试给固定值。默认契约基线的 5 000。
    /// </summary>
    public long PartyWindowStartMs { get; init; } = BardObservation.DefaultPartyBuffStartMs;
}

/// <summary>
/// **执行面**：每帧把观测投影成 <see cref="PlannerState"/>，按约束集生成候选，
/// 交给 <see cref="IPolicyProvider"/> 选动作，然后把选中的动作翻成 intent。
///
/// <para>
/// **它不做搜索、也没有第二个决策者**：候选由 <see cref="GreedyCandidates"/> 从
/// <see cref="BardCatalog"/> 的**全部动作**展开（目录 × 可打目标，只过协议与合法性），
/// 该不该考虑由约束集与裁剪 ledger（<see cref="BardConstraintScope"/>）回答，
/// 价值由 <see cref="BardExpectedGain"/> 精确算（直伤 + DoT 差分 + 灵魂之声机会成本），
/// 选谁由注入的 <see cref="IPolicyProvider"/> 回答。
/// </para>
/// <para>
/// **选择规则不是这里的结构**：默认实现是即时收益贪心（<see cref="GreedyPolicy"/>），
/// 换一个策略实现不需要碰候选生成、也不需要碰约束集——这是"argmax 降级成策略实现"的验收形式。
/// </para>
/// <para>
/// **它仍然要自己接的四件事**：约束集（玩家手动关闭、复活 DoT 门、启发式裁剪）、死亡边沿的
/// 爆发保持、织入预算、预拉标志。这四件都是协议与安全，不是决策，所以留在手写侧。
/// </para>
/// </summary>
public sealed class BardResolver
{
    // 一个 GCD 格里至多两发。
    private const int MaxWeavesPerCycle = 2;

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

    // **内核是常驻的**：它只回答 IsLegal / Apply，不带任何跨帧状态，视界给 long.MaxValue
    // 是因为执行面的候选评估只关心"这一发立刻兑现多少"，不看未来格。
    private readonly BardPlanningKernel _kernel;

    // 状态投影（world → PlannerState）是现成的公开入口，两条车道每帧共用一次。
    private readonly BardStateProjector _projector;

    // 候选缓冲：容量固定，每帧复用，不分配。
    private readonly GreedyCandidate[] _candidates = new GreedyCandidate[GreedyCandidates.Capacity];

    // 选择规则：**只是一个可替换的实现**。架构里没有"选择规则"的固定位置——
    // 换成别的 `IPolicyProvider` 不需要碰候选生成，也不需要碰约束集（见 `GreedyPolicy`）。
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

    // 伶牙俐齿安全冗余（毫秒）：首帧取配置，之后每帧跟随玩家设置项。
    // 用 -1 当"还没同步过"的哨兵，0 是合法值（= 关掉这条强制）。
    private long _ironJawsSafetyMs = -1;

    // 本帧安全层的强制续期动作（null = 这一拍不强制）。**每帧只算一次**：
    // 裁剪的豁免（`ObservePrune`）与 GCD 车道的改判（`ResolveGcd`）读同一个值，
    // 否则会出现"扣留以为安全层不要、安全层以为扣留会放"的静默丢弃。
    private BardAction? _forcedRefresh;

    // 防御类硬性规则的血量阈值（百分比）：首帧取配置，之后每帧跟随玩家设置项。
    // 用 -1 当"还没同步过"的哨兵，0 是合法值（= 关掉这条规则）。
    private int _defensiveHpPercent = -1;

    // 起手期望的目标拍（1 起算；0 = 稳态）：首帧取配置，之后每帧跟随设置项 `opener`。
    // 用 -1 当"还没同步过"的哨兵（byte 装不下它，所以用 int）。
    private int _openerTargetBurstGcd = -1;

    // 队伍支援窗起点（毫秒）：首帧取配置，之后每帧跟随设置项 `burst_start_gcd`（N × 2500）。
    // 用 -1 当"还没同步过"的哨兵（0 是合法起点）。
    private long _partyWindowStartMs = -1;

    // 这一段起手要不要喝爆发药（设置里没有这个开关，目前恒为 true = 既有行为）。
    private bool _openerUsePotion = true;

    // 整场禁用爆发药（训练器 `--potion=off`）：首帧取配置，之后不变。
    private bool _suppressPotion;

    // 本 GCD 周期已经交出的 oGCD 数：**内核不递减** `WeaveSlotsAvailable`，宿主的
    // `RemainingWeaveCapacity` 也只在一帧一帧地走，所以这条预算必须自己记。
    private long _weaveCycle = NeverMs;
    private int _weaveSubmittedInCycle;

    // 本预算窗的起点。GCD 周期号只在真有一发 GCD 转起来时才翻页，目标不可选中的空档里它不翻——
    // 于是"每周期两插"会变成"整段空档两插"，歌这种自施动作也就跟着一起停（m2s 的 53 秒空档）。
    // 按"距离本窗第一插已经过了一个 GCD"来翻页：正常战斗里一个周期本来就短于一个 GCD，行为不变。
    private long _weaveWindowStartedAtMs = NeverMs;

    // 本预算窗里最后一发 hand-out 的时刻。它把"同一帧被问两次"的守卫限在一帧之内：
    // 到了新的一帧，宿主对本周期报"没有保留、也没有确认"就说明前面那几发根本没落地
    //（目标不可选中 / 锁行动拒掉），计数器不能再把后面几帧挡在门外。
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

    // **交出意图 ≠ 提交成功**：lane 只登记"这一发交出去了"，
    // 划掉留到下一帧在 `ExecutionHistory` 里真的看见 `Submitted`。
    private PendingSubmission? _pendingSubmission;

    // 药水交出去之后的短护栏：世界的道具复唱在下一帧才刷新（同帧两个织入槽会重交一瓶）。
    private long _potionHoldUntilMs = NeverMs;

    /// <summary>药水重交护栏：交出去后这么久之内不再交第二瓶。</summary>
    public const long PotionHoldMs = 2_000;

    /// <summary>构造执行面。</summary>
    /// <param name="constraints">生产那份约束集（玩家控制与复活 DoT 门都灌进这里）。</param>
    /// <param name="aoeCoverageRadiusYalms">群体技能覆盖判定的半径（雅尔；0 = 不放大）。</param>
    /// <param name="schedule">排班表；null = 没人排班（歌与开关交回逐拍估值）。</param>
    /// <param name="parameters">排班参数；null = 默认。</param>
    /// <param name="policy">选择规则；null = 默认的即时收益贪心（<see cref="GreedyPolicy"/>）。</param>
    /// <param name="constraintProfile">三种约束作用的开关；null = 三档全开。</param>
    /// <param name="audit">决策面审计；null = 不审计。</param>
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

    /// <summary>最近一次 oGCD lane 交出的动作。</summary>
    public BardAction LastOgcd { get; private set; }

    /// <summary>这一帧 GCD lane 是否交出了动作。</summary>
    public bool HasGcd { get; private set; }

    /// <summary>这一帧 oGCD lane 是否交出了动作（药水不算：它不在目录的动作域里）。</summary>
    public bool HasOgcd { get; private set; }

    /// <summary>这一帧是否交出了爆发药（见 <see cref="BardPotionRule"/>）。</summary>
    public bool HasPotion { get; private set; }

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

    /// <summary>决策面审计（null = 没接审计）。</summary>
    public BardDecisionAudit? Audit => _audit;

    /// <summary>当前生效的三种约束作用开关。</summary>
    public BardConstraintProfile ConstraintProfile => _constraintProfile;

    /// <summary>当前注入的选择规则（诊断：换策略实现时能看出换成了谁）。</summary>
    public IPolicyProvider Policy => _policy;

    /// <summary>最近一帧投影掉了多少类事实（诊断，与 <see cref="BardStateProjector.ProjectionGaps"/> 同一份）。</summary>
    public int ProjectionGaps => _projector.ProjectionGaps.Count;

    /// <summary>最近一帧重建后的约束条数（`null` = 本解析器没有约束集）。</summary>
    public int? LastConstraintCount { get; private set; }

    /// <summary>约束重建次数（每帧至多一次）。</summary>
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
    /// 最近一次因安全层强制续期、把窗头扣留让开的条数（诊断：两道门撞上过几次）。
    ///
    /// <para>
    /// 它与 <see cref="IronJawsOverrides"/> 一起读才说明问题：豁免发生而改判没发生，
    /// 说明安全层要的那一发因为别的原因（玩家禁了 DoT、目标不可打）进不了域；
    /// 豁免恒 0 而改判发生，说明扣留从来没盖住安全层（或者扣留没生效）。
    /// "收益读不出来（`NaN`）"不再是这些原因之一：点名的那一发由 `GreedyCandidates.Emit` 以
    /// `Gain = 0` 收进域并记 `BardDecisionAudit.UnknownGain`，改判照样找得到它。
    /// </para>
    /// </summary>
    public int SafetyHoldExemptions { get; private set; }

    /// <summary>当前生效的伶牙俐齿安全冗余（毫秒）；0 = 关掉这条强制。</summary>
    public long IronJawsSafetyMs => _ironJawsSafetyMs < 0 ? 0 : _ironJawsSafetyMs;

    /// <summary>当前生效的防御规则血量阈值（百分比）；0 = 关掉这条规则。</summary>
    public int DefensiveHpPercent => _defensiveHpPercent < 0 ? 0 : _defensiveHpPercent;

    /// <summary>当前生效的起手期望目标拍（1 起算）；0 = 没有起手期望。</summary>
    public byte OpenerTargetBurstGcd => _openerTargetBurstGcd < 0 ? (byte)0 : (byte)_openerTargetBurstGcd;

    /// <summary>最近一次因防御硬性规则改判的次数（诊断：规则真的生效过几次）。</summary>
    public int DefensiveOverrides { get; private set; }

    /// <summary>
    /// 让下一帧重新刷新（锚点换了但跨帧记录要留着时用）。
    /// 与 <see cref="Reset"/> 的区别：这里不清会话记忆、不丢待对账的提交。
    /// </summary>
    public void InvalidateFrame()
    {
        _refreshedAtMs = NeverMs;
        _projectedAtMs = NeverMs;
    }

    /// <summary>
    /// 换排班表与两个容差（应对轴命中、换轴时用）。下一帧生效：本帧缓存作废，
    /// 排班进度按新表重算；已交出去的动作不受影响。
    /// </summary>
    /// <param name="plan">新的排班表。</param>
    /// <param name="parameters">新的容差。</param>
    public void ReplaceSchedule(SchedulePlan plan, BardPolicyParameters parameters)
    {
        _scheduler.Replace(plan, parameters);
        InvalidateFrame();
    }

    /// <summary>当前排班表（诊断与测试读）。</summary>
    public SchedulePlan Schedule => _scheduler.Plan;

    /// <summary>当前两个容差（诊断与测试读）。</summary>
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
        _defensiveHpPercent = -1;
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

        // 死亡期间不排任何 GCD：复唱照常走，但玩家不能出手。
        if (_observation.State.IsDead)
            return ResolverResult.NoDecision;

        // GCD lane 的每一条都对敌：没有任何**被准入**的目标就一律不出手（倒计时只允许当前选中目标；
        // 其余时间只允许敌对列表成员或当前目标）。判据与宿主共用 `TargetSelection`，不另写一份——
        // 各写一份就会出现"包想打、宿主每帧拒"的静默空转（倒计时归零后的开怪窗口尤其明显）。
        Span<ulong> admitted = stackalloc ulong[1];
        if (TargetSelection.Collect(frame, admitted) == 0)
            return ResolverResult.NoDecision;

        // 安全门的判决在 `Refresh` 里已经算过一次（裁剪的豁免读的是同一个值），这里只取用，
        // 不重算：重算就有两处判据，而两处判据分歧时的表现正是"静默丢一次续期"。
        var count = GreedyCandidates.Collect(
            _kernel, in _state, PlanActionKind.Gcd, in _scope, _candidates, out _);
        LastCandidateCount = count;

        // **DoT 续期安全层**：某条 DoT 快断时这一格改判续期动作，不让即时收益投票。
        // 判据与"改判成哪一个"都在 `BardSafetyPolicy.TryGetForcedRefresh`（用户设置驱动、不训练）。
        // 扣留不再能把它挡在域外：`BardPruneRules` 收到同一个 `_forcedRefresh` 时不会登记那一发。
        var forced = _forcedRefresh is { } forcedAction ? BardSafetyPolicy.IndexOf(_candidates.AsSpan(0, count), forcedAction) : -1;
        GreedyCandidate chosen;
        if (forced >= 0)
        {
            chosen = _candidates[forced];
            IronJawsOverrides++;
            _audit?.NoteSelected(chosen.Catalog, forced: true);
        }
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

        if (_observation.State.IsDead)
            return ResolverResult.NoDecision;

        // 织入预算：内核只判"这一帧还有没有槽"（`WeaveSlotsAvailable`），它**不随本格已交出的发数递减**，
        // 所以这里与宿主算出来的剩余容量取小，同时按 GCD 周期自己再箍一道上限。
        if (frame.ExecutionWindow.RemainingWeaveCapacity is { } remaining && remaining <= 0
            || IsWeaveBudgetSpent(frame))
        {
            TraceWeaveDenial(frame);
            WeaveBudgetRejections++;
            return ResolverResult.NoDecision;
        }

        // **爆发药**：玩家在宿主里配了药，就在每个爆发窗头喝一瓶。
        // 药水没有威力、也不在 `<see cref="BardAction"/>` 的决策域里（`CanonicalId = 0`，哪瓶由宿主
        // 按配置解析），即时收益算术永远选不中它——所以和防御规则同一形状：硬规则接管。
        // 判据全在 `BardPotionRule`（没配药 = 不喝；猛者落地且双团辅刚开/没开才喝）。
        if (frame.Header.SampledAtMs >= _potionHoldUntilMs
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

        // **排班**：歌轴的切歌点与爆发窗头的开关由 `SchedulePlan` 给出，到点就交，不参与收益排序。
        // 这两类动作收益算术都给不出正确答案：开关与纷乱箭威力是 0（策略的 oGCD 车道要求 `Gain > 0`，
        // 直接拒掉），换歌则是"旧歌剩余几跳 vs 新歌满几跳"的有限三阶段周期问题——
        // 那个差值恒为正，于是三首会在 3 秒内全按掉，然后剩下 80 秒无歌。
        // 数据在 `SchedulePlan`、到点判定在 `BardScheduler`、翻译与合法性在 `BardScheduleArbiter`；
        // 这里只负责把意图交出去并记账。
        //
        // 「刚开完爆发就死」的恢复门（`_recovery.HeldBurstSwitch`）必须在这里也拦一刀：
        // 排班强交发生在候选域与裁剪 ledger 之前，光靠候选剔除挡不住它（实测复活后 0.6 秒仍交出了
        // 战斗之声）。拦下时**不**通知调度器记账，排班项原样留在队列里，解禁后按到期规则再交。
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

        // **防御类硬性规则**：与 GCD 车道的伶牙俐齿安全层同形——改判，不是加价。
        // 这五件威力为零，即时收益给不出正数，永远轮不到它们；而"血线低了该自愈"是外部意图，
        // 训练数据里没有，只能由阈值规则接管（见 `BardDefensiveRules`）。
        // 前置事实：「本 GCD 周期还能提交几发 oGCD」合成出来，作选择器的显式入参。
        // 依赖偏序会读它；选择规则本身不变。
        var weave = WeaveCapacity(frame);
        GreedyCandidate choice;
        var defensive = ForcedDefensive(count);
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

        // 倒计时里只放"会命中目标"的 oGCD（威力 > 0）。零威力的歌与爆发开关在开怪前交出去等于白开：
        // 它们只在自己落地之后才计价，而那时战斗还没开始。这条边界必须写在这里：没有起手 plan
        // 来天然避开这一格。判据放在记账之前：被这条挡下的一发不占织入预算。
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
    // 改造前这里有两件手写剔除：① 死亡恢复期不许交的爆发开关；② 排班覆盖时的换歌动作。
    // 它们现在都是**约束集里的软禁令**（`BardConstraintTag.RecoveryBurstHold` / `ScheduledSongSwitch`），
    // 由 `BardConstraintSource` 每帧从恢复控制器与排班问出名单、写进裁剪 ledger，
    // 再由 `BardCandidateGate` 在候选门上按ledger剔除。名单的出处没有搬家（仍在
    // `BardRecoveryController.CollectHeldBurstSwitches` / `BardScheduler.CollectBlockedSongSwitches`），
    // 所以"哪三件算爆发开关""哪些动作算换歌"依旧只有一处答案；
    // 但它们现在可以被 `BardConstraintProfile.HeuristicPrune` 整体关掉，而不再是一段无法证伪的 if。

    // DoT 续期安全层的域内查找：`BardSafetyPolicy.IndexOf` 是**裁剪路径上**挑出它的唯一实现
    // （两个宿主共用），这里不再留一份循环——两份循环就是两份"域里有没有它"的答案，而那正是 B1 的形态。
    // 限定在裁剪路径上：裁剪之后还有两处会改变"这一发还在不在域里"——候选生成对点名那一件的
    // `UnknownGain` 豁免（`GreedyCandidates.Emit`，它只核点名，不查找）、以及机制侧的拒绝
    // （例如 `<4` 跳地板）。所以"IndexOf 唯一"说的是查找只有一处，不是"域外的丢法只有一种"。

    // 防御硬性规则命中时返回它在候选里的下标；不命中、规则关掉或这一格没有那件动作返回 -1。
    //
    // 两个来源，**外部意图优先**：
    // ① 时间轴命令的请求（`BardControl.RequestDefensive`）——副本轴知道机制什么时候落地；
    // ② 血量阈值（`BardDefensiveRules.Trigger`）——自己快死了先自愈。
    // 两者都是"改判"而不是"加价"：这五件动作威力为 0，即时收益给不出正数，
    // 加价会让它们在收益上仍然排不到第一。
    private int ForcedDefensive(int count)
    {
        // 时间轴请求的有效窗口由控制层自己倒计时（用帧时基），这里只问"这一格有没有"。
        if (_control.TryTakeRequestedDefensive(_control.NowMs, out var requested))
        {
            var index = IndexOfCandidate(count, requested);
            if (index >= 0)
            {
                DefensiveOverrides++;
                return index;
            }
        }

        if (_defensiveHpPercent <= 0)
            return -1;

        // 属性不能按 `in` 传（CS8156）：先落地成局部变量再交给判据（与 `ForcedIronJaws` 同一个坑）。
        var state = _observation.State;
        if (BardDefensiveRules.Trigger(in state, _defensiveHpPercent) is not { } action)
            return -1;

        var hit = IndexOfCandidate(count, action);
        if (hit < 0)
        {
            // 还在复唱里、或被玩家禁掉：`IsLegal` / 禁用名单已经把它挡在候选域外。
            // 规则不许硬来——没有候选就是"这一发交不出去"，走正常的收益选择。
            return -1;
        }

        DefensiveOverrides++;
        return hit;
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

    // 「本格还剩几发 oGCD」事实：宿主剩余插槽容量与 resolver 自己按周期箍住的上限取小。
    // 合成算术只在 `WeaveCapacityFact.Compose` 一处，生产与单元测试共用；`RemainingWeaveCapacity`
    // 是逐帧走的宿主读数，`_weaveSubmittedInCycle` 是"同帧被问两次、预留还没回写"时自己记的兜底，
    // 两者单独看都不是"接下来还能打几发"的权威。
    private WeaveCapacityFact WeaveCapacity(ICombatFrame frame)
    {
        var submitted = _weaveCycle == frame.ExecutionWindow.GcdCycle && !WeaveWindowExpired(frame)
            ? _weaveSubmittedInCycle
            : 0;
        return WeaveCapacityFact.Compose(
            Math.Max(0, frame.ExecutionWindow.RemainingWeaveCapacity), submitted, MaxWeavesPerCycle);
    }

    // 窗尾 DoT 排班：到期就返回那一发在**当帧候选域**里的下标。
    // 域里找不到就不改判（玩家禁了 DoT、目标不可打、或这一拍正好被别的裁剪挡着）——
    // 排班只回答"什么时候值得续"，不回答"该不该有这一发"。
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

    // 本 GCD 周期里已经交了几发 oGCD。宿主的 `RemainingWeaveCapacity` 是权威，这个周期计数是
    // "同一帧被问两次、而宿主的预留还没回写"时的兜底——没有它一个格能交出三发。
    //
    // 但兜底只该活在那**一帧**里：到了下一帧，宿主若报本周期既没有保留、也没有确认，说明那几发
    // hand-out 根本没落地（目标不可选中 / 锁行动拒掉，`death-song` 的 100.6 秒就是这一格）。
    // 那时若还按计数器拒绝，后面几帧都会被记成 `weaveDenied`，读数是假的——预算没被花掉。
    private bool IsWeaveBudgetSpent(ICombatFrame frame)
    {
        var cycle = frame.ExecutionWindow.GcdCycle;
        if (_weaveCycle != cycle
            || WeaveWindowExpired(frame)
            || _weaveSubmittedInCycle < MaxWeavesPerCycle)
            return false;

        if (frame.Header.SampledAtMs <= _weaveLastSubmitAtMs)
            return true;

        // 跨帧：宿主报的「本周期已落地 + 还在排队的预留」才是花掉的发数。只要求「有一发落地过」
        // 就把整格记成已花，会把另一发被世界拒掉的 hand-out 也算进去——`death-g-pull` 的
        // 70.4 秒正是这一格：一发落地、一发撞上不可选中，剩下的槽位于是被一个假的预算门挡掉。
        var window = frame.ExecutionWindow;
        return window.ConfirmedWeaveCount + window.SubmittedWeaveReservations >= MaxWeavesPerCycle;
    }

    // 拒绝点的触发标签（只有 env `BARD_TRACE_WEAVE_DENIED` 打开时才打一行到 stderr）。
    // 两种来源在读数上都是 `weaveDenied` 加一，但处置完全不同：`capacity` 是宿主说这一格放不下，
    // `cycle` 是本解析器按"一格里两发"箍住的上限。没有标签就只能靠猜。
    private void TraceWeaveDenial(ICombatFrame frame)
    {
        if (Environment.GetEnvironmentVariable("BARD_TRACE_WEAVE_DENIED") is null)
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

    // 这一格距离本预算窗的第一插是否已经超过一个 GCD。超过就当作新的一窗：正常战斗里一个 GCD 周期
    // 短于一个 GCD，所以这条只在"GCD 不再转"的空档里生效（见 `_weaveWindowStartedAtMs`）。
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
        _control.Advance(now);
        _prePullWindow = frame.ExecutionWindow.PrePullOpenMs is not null;
        _countdownRemainingMs = frame.Encounter.CountdownRemainingMs ?? long.MinValue;
        if (context is not null)
            SyncControl(context);

        // 安全冗余同期同步：`-1` 表示还没同步过，首帧取配置快照；之后每帧跟随设置项。
        // 只在值变了时写（这个字段每格被安全层读一次）。
        if (_ironJawsSafetyMs < 0)
            _ironJawsSafetyMs = config.IronJawsSafetyMs;
        if (context is not null)
            _ironJawsSafetyMs = BardSafetyPolicy.ClampSafetyMs(context.ReadFloat(BardAiSettings.IronJawsSafety));

        // 防御规则的阈值同期同步：同一种形状（首帧取配置快照，之后每帧跟随设置项）。
        if (_defensiveHpPercent < 0)
            _defensiveHpPercent = config.DefensiveHpPercent;
        if (context is not null)
            _defensiveHpPercent = BardDefensiveRules.ClampPlayerHpPercent(context.ReadFloat(BardAiSettings.DefensiveHp));

        // 起手期望的目标拍同期同步：首帧取配置快照，之后跟随设置项 `opener`（短名 → 第几拍）。
        // 设置项存的是短名（`3g100`），映射到拍数的唯一出处是 `BardOpenerExpectation.For`。
        if (_openerTargetBurstGcd < 0)
            _openerTargetBurstGcd = config.OpenerTargetBurstGcd;
        _openerUsePotion = config.OpenerUsePotion;
        _suppressPotion = config.SuppressPotion;
        if (context is not null)
        {
            var planKey = BardAiRotationEntry.OpenerPlanKey(context.ReadOption(BardAiSettings.Opener));
            _openerTargetBurstGcd = BardOpenerExpectation.For(planKey).TargetBurstGcd;
        }

        // 队伍支援窗起点同期同步：设置项存的是"起手打几发 GCD"，换成毫秒只走 `BardPartyWindow`。
        // 首帧取配置快照（训练器按 episode 的起手拍给），之后每帧跟随设置项。
        if (_partyWindowStartMs < 0)
            ApplyPartyWindowStart(config.PartyWindowStartMs);
        if (context is not null)
            ApplyPartyWindowStart(BardPartyWindow.StartMsFor(
                (long)Math.Round(context.ReadFloat(BardAiSettings.BurstStartGcd))));

        if (now == _refreshedAtMs)
            return;
        _refreshedAtMs = now;

        _observation.Timeline = config.Timeline;
        _observation.Refresh(frame);
        // DoT 的快照倍率是跨帧事实，必须写回观测层再投影——否则投影出来的 `Potency` 用的是旧倍率。
        _memory.ProjectDotSnapshots(frame, _observation);
        var state = _observation.State;

        // **安全层判决在这一帧只算一次**，且必须早于裁剪：窗头扣留要知道"安全层这一拍是不是非要续期"，
        // 命中就让开（`BardPruneRules` 不登记那一发）。判据本身仍只有 `BardSafetyPolicy` 一份实现。
        _forcedRefresh = _ironJawsSafetyMs > 0
                         && BardSafetyPolicy.TryGetForcedRefresh(in state, _ironJawsSafetyMs, out var forced)
            ? forced
            : null;

        // **启发式裁剪先算**：ledger按当帧在场的那首歌判（此刻还没有当帧的 `PlannerState`——投影在重建之后，
        // 而观测层已经给出了当帧的歌），紧接着重建约束集把同一批事实镜像成软禁令，两处读同一个答案。
        // 这一段**不能**放进下面的 `if (_constraints is { })`：ledger是门上裁剪的唯一依据，
        // 没有约束集的宿主也必须有裁剪，否则它会静默地失去一档作用。
        // PP 持层事实只认观测层的 `BardObservation.State`（训练器 `RoutineHost` 同一处来源），
        // 不读投影后的 `PlannerState`：事实面要的是同一份原始观测，两处不许各读一份。
        _constraintSource.ObservePrune(
            state.Song,
            state.RagingRemainingMs,
            (long)_observation.View(BardAction.RagingStrikes).CooldownRemainingMs,
            _forcedRefresh,
            new PitchPerfectHoldFacts(state.Repertoire, state.SongRemainingMs, state.GcdRemainingMs));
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

        // 当帧的约束上下文：约束集 + 本帧ledger + 三档开关 + 审计 + 安全层点名的那一发。
        // `_forcedRefresh` 让候选生成知道"这一发是安全层的判决"，读数未知时也把它收进域
        // （Gain 记 0 + 审计 UnknownGain），免得改判在剔完的域里找不到人。
        _scope = new BardConstraintScope(
            _constraints, _constraintSource.Ledger, _constraintProfile, _audit, _forcedRefresh);

        _memory.DropCrossFrameStateBefore(state.ElapsedMs);

        // 死亡/复活边沿必须在投影与读提交历史之前识别：复活当帧的 GCD 要算进恢复读数，
        // 死亡当帧的任何承诺都不许留到复活后。
        //
        // 但**窗起点不清**：死亡不清 buff（DoT 还在、复唱照走），这一窗的起点在复活帧仍然有效；
        // 在边沿清掉会立刻被复活帧的 `TrackBurstWindow` 重盖成"复活时刻"，补交判据要的
        // "窗已开多久"就被抹平了。交回 `TrackBurstWindow`：buff 自然消失（窗关）或进入下一窗时它自己清/换。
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
            _memory.TrackBurstWindow(BurstWindowOpen(in state), state.ElapsedMs);

        if (!_recovery.IsDead)
            _recovery.RecordLiveState(in state);

        // 投影放在最后：它读的是这一帧已经完成控制同步、快照写回与边沿识别之后的观测。
        if (!state.IsDead)
            _state = _projector.Project(_kernel, _observation, frame);
        else
            _state = default;

        // 起手期望的当帧落点：目标拍来自设置（首帧取配置），当前拍来自 GCD 周期计数减起手基址。
        // 死亡帧不推进基址——复活后的第一拍仍然算"接着打"，不重新从 1 数。
        if (!state.IsDead)
        {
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
            _scheduler.AnchorAtCombatFirstBeat(in _state, FirstCombatBeat(in _state));

        // 排班每帧观察一次（帧内去重）：歌轴的周期锚点与爆发窗头的锚点都在这里推进。
        if (!state.IsDead)
            _scheduler.Observe(in _state);

        // 重锚必须在 `Observe` 之后：WM 起唱那一帧 `Observe` 会把周期锚点重置成落地瞬间，
        // 恢复控制器判"差在 1 GCD 内"时要用网格目标时刻盖掉它（不在控制器里直接写排班，
        // 是为了让"歌轴锚点只有排班自己写"这条不变量继续成立）。
        if (!state.IsDead && _recovery.TryTakeCycleAnchor(out var cycleAnchorMs))
            _scheduler.AlignCycleAnchor(in _state, cycleAnchorMs);

        _projectedAtMs = now;
    }

    // 死亡帧不特判：`BardCandidateGate.IsBurstWindowOpen` 只读 buff 剩余，死亡帧读出来就是"窗关"。
    private static bool BurstWindowOpen(in BardState state) =>
        BardCandidateGate.IsBurstWindowOpen(in state);

    /// <summary>
    /// 把队伍支援窗起点**同时**下发到三处：观测相位、排班锚点、估值模板。
    ///
    /// <para>
    /// 三处必须同一个数，所以只有这一个写入口；起点没变就什么都不做（模板要算内容哈希，
    /// 每帧重建纯属浪费）。模板是派生出来的，不是改 <see cref="PlanPartyProfile.Baseline"/>：
    /// 那一份是契约冻结的。
    /// </para>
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

    /// <summary>
    /// 开打第一拍的 GCD 槽起点：`NowMs − 已经过去的这一段 GCD`。没有 GCD 在转时夹到 0
    /// （倒计时里预拉的那一发会让槽起点落到负数，而"第一拍"的语义是开打那一刻）。
    /// </summary>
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

    // 预拉窗：整个倒计时都是预拉窗口（`PrePullOpenMs` 只在"没进战斗且倒计时在跑"时非空）。
    // 是否"太早"由内核 `IsLegal` 判（它按 `PullAtMs - PrePullLandingGuardMs` 卡落点）。
    private static bool IsPrePullWindow(in ICombatFrame frame) =>
        frame.ExecutionWindow.PrePullOpenMs is not null;

    // "还早"：倒计时严格大于 0。用帧上的预拉窗判而不是投影的 `InCountdown`，
    // 因为归零当帧 `InCountdown` 已经是 false，而宿主仍算"没进战斗"。
    private bool BeforePullInstant => _prePullWindow && _countdownRemainingMs > 0;

    private void SyncControl(ICallbackContext context) =>
        _control.ApplySettings(
            burstDisabled: !context.ReadBool(BardAiSettings.BurstEnabled),
            dotDisabled: !context.ReadBool(BardAiSettings.DotEnabled),
            banned: BardControl.ParseBannedActions(context.ReadStringList(BardAiSettings.BannedActions)));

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
