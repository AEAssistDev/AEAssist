using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 场景闭环的动作层宿主：世界帧 → <see cref="BardStateProjector"/> → 候选 → 意图。
/// 它跑的就是生产那条决策面：候选由 <see cref="BardCatalog"/> 全动作展开、按 <see cref="BardConstraintSource"/>
/// 每帧发布的约束集过滤，选谁由注入的 <see cref="IPolicyProvider"/> 回答（默认即时收益贪心，与生产同一个类）。
/// 宿主不记决策历史：唯一的跨帧东西是 <see cref="BardScheduler"/> 的锚点与审计计数，两者都只观察、不参与判定。
/// </summary>
public sealed class RoutineHost : IRotationCallbackHost
{
    /// <summary>GCD 车道的解析键。</summary>
    public const string GcdKey = "Gcd:scenario";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:scenario";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly SimulatedCombatWorld _world;
    private readonly BardObservation _observation = new();
    private readonly BardStateProjector _projector = new();

    /// <summary>宿主实际用的排班表：生产默认那一份（报告里的排班指纹也取自这里）。</summary>
    public static SchedulePlan Schedule { get; } = SchedulePlan.Default;

    /// <summary>宿主实际用的排班容差：生产默认那一份。</summary>
    public static BardPolicyParameters Parameters { get; } = BardPolicyParameters.Default;

    /// <summary>排班指纹：把 <see cref="Schedule"/> 与 <see cref="Parameters"/> 压成 SHA-256，报告带着它自证"用的是哪版排班"。</summary>
    public static string ScheduleHash { get; } = ScheduleFingerprint.Of(Schedule, Parameters);

    // 约束面：与生产同一个生产者、同一份集合形状。没有恢复期（场景不模拟死亡）与玩家控制输入，
    // 但裁剪照样要跑——排班覆盖时的换歌就是靠它剔出候选域的。
    private readonly PlanConstraintSet _constraints = new();
    private readonly PlanConstraintSet _scratch = new();
    private readonly BardConstraintSource _constraintSource;
    private readonly BardConstraintProfile _constraintProfile;

    // 内核拿着同一份约束集：机制合法性由它判，硬禁令由候选门判（两者分开才能各自关掉）。
    private readonly BardPlanningKernel _kernel;

    private readonly GreedyCandidate[] _buffer = new GreedyCandidate[GreedyCandidates.Capacity];
    private readonly Dictionary<uint, int> _castsByGameId = new();
    private readonly Dictionary<(uint GameId, ulong ObjectId), int> _hostileCasts = new();
    private readonly BardScheduler _scheduler;

    // 轴读数（诊断，不进判定）：跨帧峰值、战斗终点事件、爆发窗沿。
    private const int BurstEdgeCapacity = 8;
    private readonly List<ScenarioBurstEdge> _burstEdges = new(BurstEdgeCapacity);
    private bool _burstSampled;
    private bool _burstOpen;

    private PlannerState _state;
    private BardConstraintScope _scope;
    private long _projectedAtMs = long.MinValue;

    // 伶牙俐齿安全冗余：取生产默认值。安全层是生产决策面上的一条规则而不是可选装饰——不接它，
    // 扣留把安全续期剔出域之后就没有东西能把那一发要回来，读数会看到 DoT 掉却看不到是谁弄掉的。
    private const long IronJawsSafetyMs = BardSafetyPolicy.DefaultIronJawsSafetyMs;

    // 本帧安全层的强制续期动作（null = 不强制）：与生产同一个判据、同样每帧只算一次。
    private BardAction? _forcedRefresh;

    /// <summary>构造：world 为本场世界。</summary>
    /// <param name="world">本场世界。</param>
    /// <param name="constraintProfile">三种约束作用的开关；null = 三档全开（生产行为）。</param>
    /// <param name="audit">决策面审计的落点；null = 不审计。</param>
    /// <param name="plan">排班表；null = <see cref="SchedulePlan.Default"/>（生产排班）。</param>
    /// <param name="parameters">两个排班容差；null = <see cref="BardPolicyParameters.Default"/>。</param>
    public RoutineHost(
        SimulatedCombatWorld world,
        BardConstraintProfile? constraintProfile = null,
        BardDecisionAudit? audit = null,
        SchedulePlan? plan = null,
        BardPolicyParameters? parameters = null)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _constraintProfile = constraintProfile ?? BardConstraintProfile.Default;
        Plan = plan ?? SchedulePlan.Default;
        Tuning = parameters ?? BardPolicyParameters.Default;
        Audit = audit;
        _scheduler = new BardScheduler(Plan, Tuning);
        _constraintSource = new BardConstraintSource(new BardControl(), recovery: null, _scheduler);
        _kernel = new BardPlanningKernel(long.MaxValue, constraints: _constraints);
        Policy = new GreedyPolicy(_constraints, _constraintProfile);
    }

    /// <summary>
    /// 本场实际用的排班表。默认等于 <see cref="Schedule"/>（生产那份）；配对评估要换排班时从这里换，
    /// 而不是改静态属性——静态属性是"生产默认"，一改就会把同一进程里的另一侧也带着变。
    /// </summary>
    public SchedulePlan Plan { get; }

    /// <summary>本场实际用的两个排班容差；默认等于 <see cref="Parameters"/>。</summary>
    public BardPolicyParameters Tuning { get; }

    /// <summary>
    /// 选择规则（**唯一的策略接缝**）：默认即时收益贪心。换实现不需要碰候选生成与约束面。
    /// </summary>
    public IPolicyProvider Policy { get; set; }

    /// <summary>
    /// 宿主发布的时间轴：策略侧唯一的轴入口，与生产 `BardResolver` 每帧写 <c>_observation.Timeline</c> 同一口径。
    /// 世界侧的 <c>SetSchedule</c> 只管世界去拦动作，一个字都不会进策略；两件事都得喂，读数才是"接了轴"的读数。
    /// 赋值必须让帧门失效（归到 <see cref="long.MinValue"/> 而不是 <c>-1</c>：帧时刻可以是 0），否则同一毫秒里
    /// 第二条车道会拿到按旧轴算出来的状态。默认 <see cref="BardTimeline.Empty"/>：不喂轴时投影一格不写，读数逐位不变。
    /// </summary>
    public BardTimeline Timeline
    {
        get => _observation.Timeline;
        set
        {
            _observation.Timeline = value ?? BardTimeline.Empty;
            _projectedAtMs = long.MinValue;
        }
    }

    /// <summary>
    /// 投影进状态的轴事件条数的**跨帧峰值**。逐帧条数只收"严格在未来"的事件，末尾必然回落，
    /// 所以峰值才是"轴接上没有"的读数：0 = 一格都没写。
    /// </summary>
    public int TimelineEventPeak { get; private set; }

    /// <summary>
    /// 窗口库存账的采样器：非 null 时每帧记一份只读库存快照（充能层数、量谱层数、DoT 剩余）。
    /// null 是默认值也是唯一的生产形态：只有研究命令 <c>analyze inventory</c> 会装它，其余路径这里都是 null。
    /// 它读的是本帧已算好的观测面，不触发新投影、不写决策输入，装它之后唯一变化是内存里多一份快照表。
    /// </summary>
    internal InventoryRecorder? InventoryRecorder { get; set; }

    /// <summary>末帧的轴事件条数（末尾回落是正常的，不能当成没接上；判据看 <see cref="TimelineEventPeak"/>）。</summary>
    public int TimelineEventsAtEnd => _state.TimelineEventCount;

    /// <summary>
    /// 轴声明的战斗终点在规划时基上的落点（状态里的 <see cref="PlanTimelineEventKind.CombatEnd"/> 事件）；
    /// null = 表里没有这条事件（无轴、轴没写总长、或终点已经过去）。
    /// </summary>
    public long? CombatEndEventMs { get; private set; }

    /// <summary>
    /// <see cref="PlannerState.CombatEndMs"/> 这个标量：无轴、轴没写总长、或重放已越过声明终点时为 null。
    /// 与事件表的分工：事件给推进边界，标量给估值与终局判定。
    /// </summary>
    public long? CombatEndMs => PlannerClock.IsKnown(_state.CombatEndMs) ? _state.CombatEndMs : null;

    /// <summary>
    /// 爆发窗沿：时间轴把 <see cref="PlannerState.InBurstWindow"/> 翻到另一侧的时刻（上限 8 条）。
    /// 只在轴声明了爆发时段时记：没声明时按"窗开着"处理，混进来会让"轴驱动"与"没声明"看起来一样。
    /// </summary>
    public IReadOnlyList<ScenarioBurstEdge> BurstEdges => _burstEdges;

    /// <summary>三种约束作用的开关（构造时定，场景评测用它在三档之间切换做归因）。</summary>
    public BardConstraintProfile ConstraintProfile => _constraintProfile;

    /// <summary>决策面审计的落点；null = 不审计。</summary>
    public BardDecisionAudit? Audit { get; }

    /// <summary>宿主使用的规划内核（策略侧枚举候选时要靠它）。</summary>
    public BardPlanningKernel Kernel => _kernel;

    /// <summary>本场世界：只读出口，给离线分析（前缀威力等）在跑完后取伤害日志用。</summary>
    public SimulatedCombatWorld World => _world;

    /// <summary>排班表：歌轴与爆发窗头的开关到点由宿主直接交出（与生产执行面同一份数据与判定）。</summary>
    public BardScheduler Scheduler => _scheduler;

    /// <summary>GCD 车道做出的动作次数。</summary>
    public int GcdActions { get; private set; }

    /// <summary>oGCD 车道做出的动作次数。</summary>
    public int OgcdActions { get; private set; }

    /// <summary>两条车道选中 NONE 的次数（无候选、最优收益 ≤ 0，或策略放弃）。</summary>
    public int NoneChoices { get; private set; }

    /// <summary>
    /// 敌对候选给了敌人身份却读不出 <c>ObjectId</c>、只能退回 <see cref="ActionTarget.CurrentTarget"/> 的提交次数。
    /// 正常路径恒为 0；规划形状为 <see cref="PlanTarget.Self"/> 的敌对动作不走这里，见 <see cref="SelfShapedHostileCasts"/>。
    /// </summary>
    public int TargetFallbacks { get; private set; }

    /// <summary>
    /// 规划形状为 <see cref="PlanTarget.Self"/> 的敌对动作提交次数（单目标直伤与群攻）：候选域只给一条自身目标的
    /// 候选，落点就是当前目标。它是设计，不是回退。
    /// </summary>
    public int SelfShapedHostileCasts { get; private set; }

    /// <summary>投影报出的缺口种类数（每帧取本帧的 <see cref="BardStateProjector.ProjectionGaps"/> 计数）。</summary>
    public int ProjectionGapKinds { get; private set; }

    /// <summary>GCD 车道被安全层改判成续期动作的次数（诊断：安全层在这里真的生效过几次）。</summary>
    public int ForcedRefreshes { get; private set; }

    /// <summary>因安全层强制续期而把窗头扣留让开的条数（诊断：两道门撞上过几次）。</summary>
    public int SafetyHoldExemptions { get; private set; }

    /// <summary>按游戏动作 id 统计的提交次数（只含提交给宿主的动作）。</summary>
    public IReadOnlyDictionary<uint, int> CastsByGameId => _castsByGameId;

    /// <summary>
    /// 敌对动作按（游戏动作 id, 锁定 ObjectId）统计的提交次数。诊断用：路由修好之后，
    /// 小怪格（9/10/11）上应当真的出现 DoT 施放，而不是全部堆在主 boss 的 id 上。
    /// </summary>
    public IReadOnlyDictionary<(uint GameId, ulong ObjectId), int> HostileCastsByTarget => _hostileCasts;

    // 诊断用：每次提交时的（时刻、游戏动作 id、灵魂之声、诗心层数）。只给校准命令读，不进 KPI。
    private readonly List<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> _decisionLog = new();

    /// <summary>诊断：决定提交的逐发记录（时刻、游戏动作 id、决定时的灵魂之声与诗心层数）。</summary>
    public IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> DecisionLog => _decisionLog;

    // 成功施放直接读世界的出手日志（`SimulatedCombatWorld.UseLog`）：世界在真正放行那一拍才追加，
    // 所以时刻就是出手时刻。拿 `ActionRequests` 的增量反推会把提前入队的施放记到决策时刻上，还会张冠李戴。

    /// <summary>
    /// 诊断：成功施放的逐发序列（出手时刻、游戏动作 id），直接读世界的只读出手日志。
    /// 与 <see cref="DecisionLog"/> 的区别：这一条只在世界放行之后才有记录，决策日志含被拒的提交且记决策时刻。
    /// </summary>
    public IReadOnlyList<(long AtMs, uint GameId)> AcceptedCasts
    {
        get
        {
            // 世界与决策日志用同一个 id 空间（提交前已解析成游戏动作 id），所以不需要映射。
            var log = _world.UseLog;
            if (log.Count == 0)
                return Array.Empty<(long, uint)>();

            var casts = new (long AtMs, uint GameId)[log.Count];
            for (var index = 0; index < log.Count; index++)
                casts[index] = (log[index].AtMs, log[index].ActionId);
            return casts;
        }
    }

    /// <inheritdoc />
    public string Name => "scenario L1 (constraint candidates, exact potency gain)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        if (resolverKey is not (GcdKey or OgcdKey))
            return ResolverResult.NoDecision;
        var lane = resolverKey == GcdKey ? PlanActionKind.Gcd : PlanActionKind.Ogcd;

        var state = Project(frame);
        _scheduler.Observe(in state);

        // 排班：歌轴切点与爆发窗头的开关到点就交，不参与收益排序——这张表就是它全部的"什么时候开爆发"。
        if (lane is PlanActionKind.Ogcd
            && BardScheduleArbiter.TryForce(_scheduler, _kernel, in state, out var scheduled, out _, out var step))
        {
            _scheduler.NoteSubmitted(in step);
            Audit?.NoteSelected(scheduled, forced: true);
            return Submit(scheduled, PlanTarget.Self, lane);
        }

        var count = GreedyCandidates.Collect(_kernel, in state, lane, in _scope, _buffer, out _);

        // DoT 续期安全层：与生产同一个判据与同一个域内查找，只在 GCD 车道改判，且只在那一发真的进了域时才生效
        // （玩家禁了 DoT 或目标不可打时照常走策略）。域怎么建起来（含点名那一件的 `UnknownGain` 豁免）由候选生成负责。
        if (lane is PlanActionKind.Gcd && _forcedRefresh is { } forcedAction)
        {
            var forcedIndex = BardSafetyPolicy.IndexOf(_buffer.AsSpan(0, count), forcedAction);
            if (forcedIndex >= 0)
            {
                ForcedRefreshes++;
                Audit?.NoteSelected(forcedAction, forced: true);
                return Submit(forcedAction, _buffer[forcedIndex].Action.Target, lane);
            }
        }

        // 窗尾 DoT 排班：安全层没要续期时，排班可以在窗尾点一发续期。它在安全层之后、收益排序之前。
        if (lane is PlanActionKind.Gcd
            && _scheduler.TryDueWindowTail(in state, out var tailStep)
            && BardActions.TryFindByCanonicalId(tailStep.ActionId, out var tailAction))
        {
            var tailIndex = BardSafetyPolicy.IndexOf(_buffer.AsSpan(0, count), tailAction);
            if (tailIndex >= 0)
            {
                _scheduler.NoteSubmitted(in tailStep);
                Audit?.NoteSelected(tailAction, forced: true);
                return Submit(tailAction, _buffer[tailIndex].Action.Target, lane);
            }
        }

        if (!Policy.TrySelect(in state, _buffer.AsSpan(0, count), lane, default, out var choice))
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }

        Audit?.NoteSelected(choice.Catalog, forced: false);

        // 候选自带目标身份：敌对动作按它的 ObjectId 锁定，不再一律改打当前目标。
        return Submit(choice.Catalog, choice.Action.Target, lane);
    }

    // 从当帧状态里抠出两条可举证的轴读数：战斗终点事件与爆发窗沿。只读，不影响任何判定。
    private void NoteTimelineEvidence()
    {
        for (var index = 0; index < _state.TimelineEventCount; index++)
        {
            if (_state.TimelineEvents[index].Kind != PlanTimelineEventKind.CombatEnd)
                continue;
            CombatEndEventMs = _state.TimelineEvents[index].AtMs;
            break;
        }

        if (!_state.BurstWindowKnown)
            return;

        var open = _state.InBurstWindow;
        if (_burstSampled && open == _burstOpen)
            return;

        _burstSampled = true;
        _burstOpen = open;
        if (_burstEdges.Count < BurstEdgeCapacity)
        {
            // 用轴时基（战斗毫秒）而不是帧采样时刻：窗沿要能与 `burstWindows` 的毫秒直接对照。
            var atMs = _observation.State.TimelineElapsedMs ?? _state.PhaseNowMs;
            _burstEdges.Add(new ScenarioBurstEdge(atMs, open));
        }
    }

    // 同一帧两条车道共用一次观测与投影：`BardObservation` 按帧时刻缓存，重复刷新是 no-op。
    private PlannerState Project(ICombatFrame frame)
    {
        _observation.Refresh(frame);
        var now = _observation.State.NowMs;

        // 安全层判决与生产同一处、同一判据：**先于裁剪**算，扣留据此让开。
        var safetyState = _observation.State;
        _forcedRefresh = BardSafetyPolicy.TryGetForcedRefresh(in safetyState, IronJawsSafetyMs, out var forced)
            ? forced
            : null;

        if (now == _projectedAtMs)
            return _state;

        _state = _projector.Project(_kernel, _observation, frame);
        _projectedAtMs = now;
        ProjectionGapKinds = _projector.ProjectionGaps.Count;

        // 窗口库存账采样（只读诊断）：挂在投影之后的同一帧门上，一帧只记一次。
        // 读的三份充能都是本帧动作面的现读值；其余量谱/状态读数取自同一份观测状态。
        // null 时这一段整体跳过，行为与没接线时逐位相同。
        if (InventoryRecorder is { } inventoryRecorder)
        {
            // 先落到局部再传引用：`in` 形参要一个稳定的存储位置，属性取值不算。
            var inventoryState = _observation.State;
            inventoryRecorder.Sample(
                now,
                in inventoryState,
                _observation.View(BardAction.HeartbreakShot).Charges,
                _observation.View(BardAction.EmpyrealArrow).Charges,
                _observation.View(BardAction.Sidewinder).Charges);
        }

        // 轴读数：峰值单独记。逐帧条数只收未来事件，末尾回落是正常的，
        // 用末帧判"接上没有"会把一场接好的轴读成没接上。
        if (_state.TimelineEventCount > TimelineEventPeak)
            TimelineEventPeak = _state.TimelineEventCount;
        NoteTimelineEvidence();

        // 约束面与投影同一个帧门：裁剪按当帧在场的那首歌判（观测层已经给出），
        // 紧接着重建约束集把同一批事实镜像成软禁令，然后重建当帧的作用域。
        _constraintSource.ObservePrune(
            _observation.State.Song,
            _observation.State.RagingRemainingMs,
            (long)_observation.View(BardAction.RagingStrikes).CooldownRemainingMs,
            _forcedRefresh);
        SafetyHoldExemptions = _constraintSource.LastPruneExemptions;
        _constraintSource.ContributeMerged(now, _constraints, _scratch, out _);
        _scope = new BardConstraintScope(
            _constraints, _constraintSource.Ledger, _constraintProfile, Audit, _forcedRefresh);

        return _state;
    }

    // 把选择翻译成意图：敌对动作锁**候选给的那个 ObjectId**，其余锁自己。
    // 与生产执行面同口径（`BardResolver.HostileTarget`：`PlanTarget.Enemy.ObjectId` → `ForObjectId`）：
    // 候选带不出具体 ObjectId 时才退回当前目标，并如实计数——退回不是错，但必须看得见。
    private ResolverResult Submit(BardAction catalog, in PlanTarget target, PlanActionKind lane)
    {
        ref readonly var definition = ref BardActions.Of(catalog);
        var resolvedTarget = definition.Target == ActionTargetCompatibility.Hostile
            ? HostileTarget(in target)
            : ActionTarget.Self;

        if (BardGameIds.TryGameId(catalog, out var gameId))
        {
            _castsByGameId[gameId] = _castsByGameId.GetValueOrDefault(gameId) + 1;
            _decisionLog.Add((_world.MonotonicTimeMs, gameId, _world.ReadSoulVoice(), _world.ReadRepertoire()));
            if (resolvedTarget.Kind == ActionTargetKind.ObjectId)
            {
                var key = (gameId, resolvedTarget.Value);
                _hostileCasts[key] = _hostileCasts.GetValueOrDefault(key) + 1;
            }
        }

        if (lane is PlanActionKind.Gcd)
        {
            GcdActions++;
            return IntentBuild.Gcd(definition.Key, resolvedTarget);
        }

        OgcdActions++;
        return IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, resolvedTarget);
    }

    // 目标反解：`PlanTarget` 带的是 (生命周期序号, ObjectId)，宿主只认 ObjectId。
    // `ForObjectId(0)` 会抛，所以 0 走退回分支（与生产侧同一个形状）。
    private ActionTarget HostileTarget(in PlanTarget target)
    {
        if (target.IsEnemy)
        {
            if (target.Enemy.ObjectId != 0)
                return ActionTarget.ForObjectId(target.Enemy.ObjectId);

            // 候选给了敌人身份却读不出 ObjectId：这是真正丢目标，必须计进 `TargetFallbacks`。
            TargetFallbacks++;
            return ActionTarget.CurrentTarget;
        }

        // 规划形状本身就是 `Self`：事实表里没有 `side=target` 状态的动作（单目标直伤、群攻）
        // 在候选域里只有一条自身目标的候选，落点本来就是当前目标。这不是回退，单独计。
        SelfShapedHostileCasts++;
        return ActionTarget.CurrentTarget;
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
