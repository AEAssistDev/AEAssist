using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **两层执行面的配置快照**：每帧读一次当时的纯值，resolver 不回读策略对象；
/// 字段少——位策略不需要可训参数集。
/// </summary>
public readonly record struct BardTwoLayerConfig
{
    /// <summary>
    /// 显式无参构造：本类型有字段初始值设定项（<see cref="OpenerUsePotion"/> 默认 true），
    /// C# 要求此时必须显式声明构造函数，否则编译报 CS8983。空体即可，初始化项照常执行。
    /// </summary>
    public BardTwoLayerConfig()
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
    /// 生产每帧从设置项 `opener` 同步，训练器给固定值（见 <see cref="Decision.BardOpenerGate"/>）。
    /// </summary>
    public byte OpenerTargetBurstGcd { get; init; }

    /// <summary>这一段起手要不要喝爆发药；默认 true = 保持既有行为。</summary>
    public bool OpenerUsePotion { get; init; } = true;
}

/// <summary>
/// L2 位的来源：给定当帧投影与车道，返回这一拍要用的位图。
///
/// <para>
/// 生产实现是 <see cref="DirectiveNet"/> 读 <see cref="DirectiveFeatures"/>；训练器用它插 G0/G1 的
/// 参照实现做对照（那些实现需要参考序列，不能进包）。**签名必须按 <c>in</c> 传 <see cref="PlannerState"/>**：
/// 它是几百字节的结构体，按值传会在每一拍复制一次。
/// </para>
/// </summary>
public delegate BardDirective BardDirectiveSource(in PlannerState state, PlanActionKind lane);

/// <summary>
/// **两层架构的生产执行面**：每帧把观测投影成 <see cref="PlannerState"/>，问 L2 要一拍位图，
/// 交给 L1 的 <see cref="GreedyExecutor"/> 选动作，然后把选中的动作翻成 intent。
///
/// <para>
/// **它不做搜索**：候选由 <see cref="GreedyCandidates"/> 枚举（目录 ×
/// 可打目标），价值由 <see cref="BardExpectedGain"/> 精确算（直伤 + DoT 差分 + 灵魂之声机会成本），
/// 选谁由"最大 Gain、并列取目录序号小者"决定；"什么时候该开"这种跨几十秒的判断完全交给 L2 的十个位。
/// </para>
/// <para>
/// **它仍然要自己接的四件事**：约束集（玩家手动关闭、复活 DoT 门）、死亡边沿的
/// 爆发保持、织入预算、预拉标志。这四件都是协议与安全，不是决策，所以留在手写侧。
/// </para>
/// </summary>
public sealed class BardTwoLayerResolver
{
    // 一个 GCD 格里至多两发。
    private const int MaxWeavesPerCycle = 2;

    // 宿主没报 GCD 总时长时的兜底（毫秒）。只用在插槽预算窗的翻页判断上，不参与任何威胁/时间轴计算。
    private const long DefaultGcdMs = 2_500;

    // 零威力爆发开关（猛者/战斗之声/光明神/纷乱箭）被 L2 按住的上限：一个爆发窗的长度。
    //
    // 这几件动作功率为零（`BardExpectedGain` 只给直伤定价），L1 说不出"现在开值多少"，于是"开不开"
    // 全归 L2。L2 是学出来的，可能学出一个"只在团辅窗里开"的策略——生产上队伍窗一错位，整场就不放爆发。
    // 这条与伶牙俐齿安全冗余同类：**不是决策，是"别把循环停摆"的硬掩码**。
    // 与 `BardPolicy.NeverMs` 同一个哨兵：`long.MinValue` = "从未发生"。
    private const long NeverMs = long.MinValue;

    private readonly BardObservation _observation;
    private readonly BardControl _control;
    private readonly BardSessionMemory _memory;
    private readonly BardRecoveryController _recovery;
    private readonly BardDiagnostics _diagnostics;
    private readonly DirectiveNet _net;
    private readonly BardDirectiveSource? _directiveSource;

    // 约束生产链：每帧把控制层翻译成规划器约束，写进内核正在读的同一个集合。
    private readonly PlanConstraintSet? _constraints;
    private readonly BardConstraintSource _constraintSource;

    // 每帧重建约束时的暂存集（调用方持有、复用，避免每帧一份 256 格数组）。
    private readonly PlanConstraintSet _constraintScratch = new();

    // **内核是常驻的**：它只回答 IsLegal / Apply，不带任何跨帧状态，视界给 long.MaxValue
    // 是因为两层的候选评估只关心"这一发立刻兑现多少"，不看未来格。
    private readonly BardPlanningKernel _kernel;

    // 状态投影（world → PlannerState）是现成的公开入口，两条车道每帧共用一次。
    private readonly BardStateProjector _projector;

    // 候选与特征缓冲：容量固定，每帧复用，不分配。
    private readonly GreedyCandidate[] _candidates = new GreedyCandidate[GreedyCandidates.Capacity];

    // 安全层筛完之后的候选（非 GCD 车道的每一发都是对敌，目标数最多 8，所以与 `_candidates` 同容量）。
    private readonly GreedyCandidate[] _allowed = new GreedyCandidate[GreedyCandidates.Capacity];

    private readonly float[] _features = new float[DirectiveFeatures.Length];

    // 恢复计数的入口（方法组每帧转委托会分配，构造时缓存一份）。
    private readonly Action<long> _noteRecoveryGcd;

    // 上一帧刷新的时刻：两条车道共用同一次投影与约束重建。
    private long _refreshedAtMs = NeverMs;

    // 伶牙俐齿安全冗余（毫秒）：首帧取配置，之后每帧跟随玩家设置项。
    // 用 -1 当"还没同步过"的哨兵，0 是合法值（= 关掉这条强制）。
    private long _ironJawsSafetyMs = -1;

    // 防御类硬性规则的血量阈值（百分比）：首帧取配置，之后每帧跟随玩家设置项。
    // 用 -1 当"还没同步过"的哨兵，0 是合法值（= 关掉这条规则）。
    private int _defensiveHpPercent = -1;

    // 起手期望的目标拍（1 起算；0 = 稳态）：首帧取配置，之后每帧跟随设置项 `opener`。
    // 用 -1 当"还没同步过"的哨兵（byte 装不下它，所以用 int）。
    private int _openerTargetBurstGcd = -1;

    // 这一段起手要不要喝爆发药（设置里没有这个开关，目前恒为 true = 既有行为）。
    private bool _openerUsePotion = true;

    // 本 GCD 周期已经交出的 oGCD 数：**内核不递减** `WeaveSlotsAvailable`，宿主的
    // `RemainingWeaveCapacity` 也只在一帧一帧地走，所以这条预算必须自己记。
    private long _weaveCycle = NeverMs;
    private int _weaveSubmittedInCycle;

    // 本预算窗的起点。GCD 周期号只在真有一发 GCD 转起来时才翻页，目标不可选中的空档里它不翻——
    // 于是"每周期两插"会变成"整段空档两插"，歌这种自施动作也就跟着一起停（m2s 的 53 秒空档）。
    // 按"距离本窗第一插已经过了一个 GCD"来翻页：正常战斗里一个周期本来就短于一个 GCD，行为不变。
    private long _weaveWindowStartedAtMs = NeverMs;

    // 当帧投影出来的状态；`_projectedAtMs` 与 `_refreshedAtMs` 一致时有效。
    private PlannerState _state;
    private long _projectedAtMs = NeverMs;

    // 当帧的起手期望落点（目标拍 + 当前拍）；没有起手时是 `BardOpenerGate.None`。
    private BardOpenerGate _openerGate;

    // 本帧宿主是否处在预拉窗（倒计时在跑且还没进战斗），见 `BeforePull`。
    private bool _prePullWindow;

    // 本帧倒计时还剩多少毫秒（不在倒计时里时是 `long.MinValue`）。
    private long _countdownRemainingMs = long.MinValue;

    // 上一拍用过的位图，用来数变化次数（诊断）。
    private BardDirective _lastDirective = BardDirective.ReleaseEverything;

    // **交出意图 ≠ 提交成功**：lane 只登记"这一发交出去了"，
    // 划掉留到下一帧在 `ExecutionHistory` 里真的看见 `Submitted`。
    private PendingSubmission? _pendingSubmission;

    // 药水交出去之后的短护栏：世界的道具复唱在下一帧才刷新（同帧两个织入槽会重交一瓶）。
    private long _potionHoldUntilMs = NeverMs;

    /// <summary>药水重交护栏：交出去后这么久之内不再交第二瓶。</summary>
    public const long PotionHoldMs = 2_000;

    /// <summary>构造执行面。</summary>
    /// <param name="net">L2 位策略；不给则必须给 <paramref name="directiveSource"/>。</param>
    /// <param name="constraints">生产那份约束集（玩家控制与复活 DoT 门都灌进这里）。</param>
    /// <param name="directiveSource">位图来源的替换接缝（训练器对照用；生产传 null 走 <paramref name="net"/>）。</param>
    public BardTwoLayerResolver(
        BardObservation observation,
        BardControl control,
        BardSessionMemory memory,
        BardRecoveryController recovery,
        BardDiagnostics diagnostics,
        PlanConstraintSet? constraints,
        DirectiveNet? net = null,
        BardDirectiveSource? directiveSource = null,
        float aoeCoverageRadiusYalms = BardStateProjector.DefaultAoeCoverageRadiusYalms)
    {
        _projector = new BardStateProjector(aoeCoverageRadiusYalms);
        _observation = observation;
        _control = control;
        _memory = memory;
        _recovery = recovery;
        _diagnostics = diagnostics;
        _net = net ?? DirectiveNet.Zero;
        _directiveSource = directiveSource;
        _constraints = constraints;
        _constraintSource = new BardConstraintSource(control, recovery);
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

    /// <summary>这一拍 L2 给出的位图（诊断/影子对照用）。</summary>
    public BardDirective LastDirective => _lastDirective;

    /// <summary>位图变化次数（每帧两条车道各读一次，所以上限是决策点数的两倍）。</summary>
    public int DirectiveChanges { get; private set; }

    /// <summary>L2 决策点数（= 问过多少次位图），与训练器的 `Calls` 同口径。</summary>
    public int DirectiveCalls { get; private set; }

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

    /// <summary>最近一帧投影掉了多少类事实（诊断，与 <see cref="BardStateProjector.ProjectionGaps"/> 同一份）。</summary>
    public int ProjectionGaps => _projector.ProjectionGaps.Count;

    /// <summary>最近一帧重建后的约束条数（`null` = 本解析器没有约束集）。</summary>
    public int? LastConstraintCount { get; private set; }

    /// <summary>约束重建次数（每帧至多一次）。</summary>
    public int ConstraintRebuilds { get; private set; }

    /// <summary>最近一次因动画锁被拒的 oGCD 数（诊断；>0 说明 L1 选了一个这一帧放不出去的动作）。</summary>
    public int WeaveBudgetRejections { get; private set; }

    /// <summary>最近一次因死亡恢复的爆发保持而被剔掉的候选数（诊断）。</summary>
    public int RecoveryVetoes { get; private set; }

    /// <summary>最近一次因伶牙俐齿安全冗余而改判的次数（诊断：安全层真的生效过几次）。</summary>
    public int IronJawsOverrides { get; private set; }

    /// <summary>当前生效的伶牙俐齿安全冗余（毫秒）；0 = 关掉这条强制。</summary>
    public long IronJawsSafetyMs => _ironJawsSafetyMs < 0 ? 0 : _ironJawsSafetyMs;

    /// <summary>当前生效的防御规则血量阈值（百分比）；0 = 关掉这条规则。</summary>
    public int DefensiveHpPercent => _defensiveHpPercent < 0 ? 0 : _defensiveHpPercent;

    /// <summary>当前生效的起手期望目标拍（1 起算）；0 = 没有起手期望。</summary>
    public byte OpenerTargetBurstGcd => _openerTargetBurstGcd < 0 ? (byte)0 : (byte)_openerTargetBurstGcd;

    /// <summary>当帧的起手期望落点（诊断/测试读它）。</summary>
    public BardOpenerGate OpenerGate => _openerGate;

    /// <summary>最近一次因防御硬性规则改判的次数（诊断：规则真的生效过几次）。</summary>
    public int DefensiveOverrides { get; private set; }

    /// <summary>
    /// 让下一帧重新刷新（锚点换了但跨帧记录要留着时用）。
    /// 与 <see cref="Reset"/> 的区别：这里不清会话记忆、不丢位图与待对账的提交。
    /// </summary>
    public void InvalidateFrame()
    {
        _refreshedAtMs = NeverMs;
        _projectedAtMs = NeverMs;
    }

    /// <summary>清空跨帧状态（换场/重开）。</summary>
    public void Reset()
    {
        _refreshedAtMs = NeverMs;
        _projectedAtMs = NeverMs;
        _state = default;
        _lastDirective = BardDirective.ReleaseEverything;
        _pendingSubmission = null;
        _ironJawsSafetyMs = -1;
        _defensiveHpPercent = -1;
        _openerTargetBurstGcd = -1;
        _openerGate = BardOpenerGate.None;
        _weaveCycle = NeverMs;
        _weaveSubmittedInCycle = 0;
        _weaveWindowStartedAtMs = NeverMs;
        _projector.Reset();
        HasGcd = false;
        HasOgcd = false;
        LastGcdTarget = PlanTargetId.None;
    }

    /// <summary>GCD 车道的决策：返回 catalog-backed intent 或不出手。</summary>
    public ResolverResult ResolveGcd(ICombatFrame frame, ICallbackContext? context, in BardTwoLayerConfig config)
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

        var directive = Direct(in config, PlanActionKind.Gcd);

        // **安全门先判、再建候选域**（用户 m00247 Q3=(a)）：判据本身读世界的 DoT 剩余与 buff，
        // 所以在这里落地成局部值；传递它比让候选域自己重算一遍更不容易分叉（CS8156：属性不能按 in 传）。
        var safetyState = _observation.State;

        // 分成两句：短路 `&&` 会让 `out` 变量在安全层关掉时未赋值（CS0165）。
        var hasForcedRefresh = BardSafetyPolicy.TryGetForcedRefresh(
            in safetyState, _ironJawsSafetyMs, out var forcedRefreshAction);
        var mustRefresh = _ironJawsSafetyMs > 0 && hasForcedRefresh;

        var count = GreedyCandidates.Collect(
            _kernel, in _state, in directive, PlanActionKind.Gcd, _candidates, out _,
            mustRefresh ? forcedRefreshAction : null, in _openerGate);
        count = ApplySafetyLayer(count, PlanActionKind.Gcd);
        LastCandidateCount = count;

        // **DoT 续期安全层**：某条 DoT 快断时这一格改判续期动作，不让 L1 的即时收益投票。
        // 判据与"改判成哪一个"都在 `BardSafetyPolicy.TryGetForcedRefresh`（用户设置驱动、不训练）。
        var forced = mustRefresh ? ForcedRefresh(count, forcedRefreshAction) : -1;
        GreedyCandidate chosen;
        if (forced >= 0)
        {
            chosen = _allowed[forced];
            IronJawsOverrides++;
        }
        else if (!GreedyExecutor.Select(_allowed.AsSpan(0, count), PlanActionKind.Gcd, out chosen))
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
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
    public ResolverResult ResolveOgcd(ICombatFrame frame, ICallbackContext? context, in BardTwoLayerConfig config)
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
            WeaveBudgetRejections++;
            return ResolverResult.NoDecision;
        }

        // **爆发药**（用户 2026-11-08 第 3 条）：玩家在宿主里配了药，就在每个爆发窗头喝一瓶。
        // 药水没有威力、也不在 `<see cref="BardAction"/>` 的决策域里（`CanonicalId = 0`，哪瓶由宿主
        // 按配置解析），L1 的即时收益算术永远选不中它——所以和防御规则/到点切歌同一形状：硬规则接管。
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

        var directive = Direct(in config, PlanActionKind.Ogcd);
        var count = GreedyCandidates.Collect(
            _kernel, in _state, in directive, PlanActionKind.Ogcd, _candidates, out _, null, in _openerGate);
        count = ApplySafetyLayer(count, PlanActionKind.Ogcd);
        LastCandidateCount = count;

        // **防御类硬性规则**：与 GCD 车道的伶牙俐齿安全层同形——改判，不是加价。
        // 这五件威力为零，L1 的即时收益给不出正数，永远轮不到它们；而"血线低了该自愈"是外部意图，
        // 训练数据里没有，只能由阈值规则接管（见 `BardDefensiveRules`）。
        // 方案 §6 前置事实：「本 GCD 周期还能提交几发 oGCD」合成出来，作 L1 选择器的显式入参。
        // 阶段 0 只把事实接进链路、不改选择规则；阶段 1b 的依赖偏序才读它。
        var weave = WeaveCapacity(frame);
        GreedyCandidate choice;
        var defensive = ForcedDefensive(count);
        if (defensive >= 0)
        {
            choice = _allowed[defensive];
        }
        else if (!GreedyExecutor.Select(_allowed.AsSpan(0, count), PlanActionKind.Ogcd, out choice, in weave))
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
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

    // 安全层：把死亡恢复期不许交的爆发开关从候选里剔掉。
    //
    // 若在解析之后以 `burst-switch-held` 拒掉，那是"方案提出了但被拒"。
    // 这里没有第二决策者，所以用**候选域过滤**：L1 根本看不见这三个开关，于是不会选到它们，
    // 也不需要事后改判（事后改判会把"这一格打什么"变成两处判据）。
    private int ApplySafetyLayer(int count, PlanActionKind lane)
    {
        _ = lane;
        if (!_recovery.BurstSwitchesHeld)
        {
            _candidates.AsSpan(0, count).CopyTo(_allowed);
            return count;
        }

        var kept = 0;
        var vetoed = 0;
        for (var index = 0; index < count; index++)
        {
            if (_recovery.HeldBurstSwitch(_candidates[index].Catalog))
            {
                vetoed++;
                continue;
            }

            _allowed[kept++] = _candidates[index];
        }

        RecoveryVetoes += vetoed;
        return kept;
    }

    // DoT 续期安全层命中时返回被改判的动作在候选里的下标；不命中或这一格没有它返回 -1。
    //
    // 判据与动作用同一个方法在**建域之前**算好（`TryGetForcedRefresh`），并同时交给
    // `GreedyCandidates.Collect`：那一侧负责让它无视 L2 的 Skip 进域，这一侧只负责在域里挑出它。
    // 两处用同一个值，所以不会出现"域里放行了、这里又判成不需要"的静默半套。
    private int ForcedRefresh(int count, BardAction action)
    {
        if (_ironJawsSafetyMs <= 0)
            return -1;

        for (var index = 0; index < count; index++)
        {
            if (_allowed[index].Catalog == action)
                return index;
        }

        // 玩家禁掉 DoT、或目标不可打时这条强制不许硬来：`IsLegal` 已经把续期动作挡在候选域外，
        // 这里返回 -1 让它走正常的收益选择。
        return -1;
    }

    // 防御硬性规则命中时返回它在候选里的下标；不命中、规则关掉或这一格没有那件动作返回 -1。
    //
    // 两个来源，**外部意图优先**：
    // ① 时间轴命令的请求（`BardControl.RequestDefensive`）——副本轴知道机制什么时候落地；
    // ② 血量阈值（`BardDefensiveRules.Trigger`）——自己快死了先自愈。
    // 两者都是"改判"而不是"加价"：这五件动作威力为 0，`BardExpectedGain` 给不出正数，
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
            if (_allowed[index].Catalog == action)
                return index;
        }

        return -1;
    }

    // 方案 §6 的「本格还剩几发 oGCD」事实：宿主剩余插槽容量与 resolver 自己按周期箍住的上限取小。
    // 合成算术只在 `WeaveCapacityFact.Compose` 一处，生产与单元测试共用；`RemainingWeaveCapacity`
    // 是逐帧走的宿主读数，`_weaveSubmittedInCycle` 是"同帧被问两次、预留还没回写"时自己记的兜底，
    // 两者单独看都不是"接下来还能打几发"的权威（见 negative-results.md §104）。
    private WeaveCapacityFact WeaveCapacity(ICombatFrame frame)
    {
        var submitted = _weaveCycle == frame.ExecutionWindow.GcdCycle && !WeaveWindowExpired(frame)
            ? _weaveSubmittedInCycle
            : 0;
        return WeaveCapacityFact.Compose(
            Math.Max(0, frame.ExecutionWindow.RemainingWeaveCapacity), submitted, MaxWeavesPerCycle);
    }

    // 本 GCD 周期里已经交了几发 oGCD。宿主的 `RemainingWeaveCapacity` 是权威，这个周期计数是
    // "同一帧被问两次、而宿主的预留还没回写"时的兜底——没有它一个格能交出三发。
    private bool IsWeaveBudgetSpent(ICombatFrame frame)
    {
        var cycle = frame.ExecutionWindow.GcdCycle;
        return _weaveCycle == cycle
            && !WeaveWindowExpired(frame)
            && _weaveSubmittedInCycle >= MaxWeavesPerCycle;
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

        _weaveSubmittedInCycle++;
    }

    // 每帧一次：推进控制、同步设置、刷新观测、重建约束、识别死亡边沿、对账回执、投影状态。
    private void Refresh(ICombatFrame frame, ICallbackContext? context, in BardTwoLayerConfig config)
    {
        var now = frame.Header.SampledAtMs;
        _control.Advance(now);
        _prePullWindow = frame.ExecutionWindow.PrePullOpenMs is not null;
        _countdownRemainingMs = frame.Encounter.CountdownRemainingMs ?? long.MinValue;
        if (context is not null)
            SyncControl(context);

        // 安全冗余同期同步：`-1` 表示还没同步过，首帧取配置快照；之后每帧跟随设置项。
        // 只在值变了时写（这个字段会被 `MustRefresh` 每格读一次）。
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
        if (context is not null)
        {
            var planKey = BardAiRotationEntry.OpenerPlanKey(context.ReadOption(BardAiSettings.Opener));
            _openerTargetBurstGcd = BardOpenerExpectation.For(planKey).TargetBurstGcd;
        }

        if (now == _refreshedAtMs)
            return;
        _refreshedAtMs = now;

        _observation.Timeline = config.Timeline;
        _observation.Refresh(frame);
        // DoT 的快照倍率是跨帧事实，必须写回观测层再投影——否则投影出来的 `Potency` 用的是旧倍率。
        _memory.ProjectDotSnapshots(frame, _observation);
        var state = _observation.State;

        if (_constraints is { } constraintSet)
        {
            _constraintSource.ObserveDotGuard(state.CurrentTarget, now, _recovery.DotGuardUntilMs);
            var written = _constraintSource.ContributeMerged(now, constraintSet, _constraintScratch, out var full);
            LastConstraintCount = written;
            ConstraintRebuilds++;
            if (full > 0)
                _diagnostics.NoteConstraintOverflow(full);
        }

        _memory.DropCrossFrameStateBefore(state.ElapsedMs);

        // 死亡/复活边沿必须在投影与读提交历史之前识别：复活当帧的 GCD 要算进恢复读数，
        // 死亡当帧的任何承诺都不许留到复活后。
        if (_recovery.UpdateDeathState(
                in state,
                _observation,
                _control,
                BardSongPlan.Auto,
                config.Timeline.NowMs(in state),
                _memory.BurstWindowStartMs)
            != BardRecoveryEdge.None)
        {
            _memory.BurstWindowStartMs = null;
        }

        _memory.ObserveSubmittedGcds(frame.ExecutionHistory, now, in state, _noteRecoveryGcd);
        ReconcilePendingSubmission(frame);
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
            _openerGate = new BardOpenerGate(OpenerTargetBurstGcd, ordinal, _openerUsePotion);
        }
        else
        {
            _openerGate = BardOpenerGate.None;
        }

        _projectedAtMs = now;
    }

    // 死亡帧不特判：`BardCandidateGate.IsBurstWindowOpen` 只读 buff 剩余，死亡帧读出来就是"窗关"。
    private static bool BurstWindowOpen(in BardState state) =>
        BardCandidateGate.IsBurstWindowOpen(in state);

    // 取一拍位图。生产走模型；`directiveSource` 非空时走调用方给的参照实现（训练器对照）。
    private BardDirective Direct(in BardTwoLayerConfig config, PlanActionKind lane)
    {
        _ = config;
        if (_projectedAtMs == NeverMs)
            return BardDirective.ReleaseEverything;

        DirectiveCalls++;
        BardDirective directive;
        if (_directiveSource is { } source)
        {
            directive = source(in _state, lane);
        }
        else
        {
            // 特征用"放行全开"作 mask 构造：这样每个组那一格回答的都是"现在放行它值多少"，
            // 与训练时（`ModelDirectiveProvider`）的口径逐位一致。用当前位图当 mask 会让
            // 已被 Hold 的组读出 0，模型于是永远学不会把它们打开。
            DirectiveFeatures.Build(_kernel, in _state, lane, BardDirective.ReleaseEverything, _candidates, _features);
            directive = _net.Decide(_features);
        }

        if (directive.Bits != _lastDirective.Bits)
        {
            DirectiveChanges++;
            _lastDirective = directive;
        }

        return directive;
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

    // 开怪之前的整段（倒计时还在走，含归零那一格）：用**帧**判而不是用投影出来的 `InCountdown`。
    //
    // 两者的差别就在归零那一格：`InCountdown` 要求 `CountdownRemainingMs >= 0`，归零当帧它已经是 false，
    // 而宿主这一格仍然是"没进战斗"——用投影判会让归零当帧放出零威力的歌/爆发开关（白开）。
    // `PrePullOpenMs` 正好把整段盖住（它只在"没进战斗且倒计时在跑"时非空）。
    private bool BeforePull => _prePullWindow;

    // "还早"：倒计时严格大于 0。归零那一格已经算开怪，歌与爆发开关这时可以交。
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

