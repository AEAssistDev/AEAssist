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

    // **交出意图 ≠ 提交成功**（计划 §6 验收 1）。
    //
    // 这一段是本轮之前最贵的一处错位：两条 lane 一旦把首动作 token 落成动作，就当场
    // `ConsumeFirstIntent()` 并把这一发记进执行记忆。而宿主那一步完全可能把它挡回来——
    // 窗口关着、`ValidateLive` 拒发、`Request` 返回 false。三种情况下方案的那一步已经被划掉、
    // 记忆里已经记了一发，读数上却什么都没发生：`Submitted` 一条都没有。
    //
    // 所以改成两段：lane 只登记"这一发交出去了"，划掉这一步留到**回执**——
    // 下一帧在 `ExecutionHistory` 里真的看见这一发的 `Submitted` 才消费。
    private PendingSubmission? _pendingSubmission;

    /// <summary>
    /// **交出之后拿到回执、因而被划掉的那几发**（计划 §6 验收 1 的正向计数）。
    ///
    /// <para>
    /// 它与 <see cref="PlanAttempts"/> 一起读：前者涨说明方案真的在推进，后者涨只说明在算。
    /// </para>
    /// </summary>
    public int SubmissionConsumed { get; private set; }

    /// <summary>
    /// **把方案首动作交出去过多少次**（计划 §6 验收 1 的分母）。
    ///
    /// <para>
    /// 与 <see cref="SubmissionConsumed"/> 之差就是"交过、但没拿到回执"的次数：窗口关着、
    /// `ValidateLive` 拒发、`Request` 返回 false 三种拒绝都落在这条差里，而它们在
    /// `LastGcd/LastGcdFromFirstIntent` 上与"打出去了"完全同形。差值为 0 且方案确实在推进，
    /// 才是"每一发都交上了"。
    /// </para>
    /// <para>
    /// 它不是失败计数：一发被拒后方案的那一步**没有**被划掉，下一帧会拿同一发再交一次，
    /// 于是这个数会一直涨到宿主收下为止。这正是拒绝**不偷走方案**的表现。
    /// </para>
    /// </summary>
    public int SubmissionHandedOut { get; private set; }

    /// <summary>其中由 GCD lane 交出的发数。</summary>
    /// <remarks>
    /// <para>
    /// 与 <see cref="GcdFromFirstIntentHandedOut"/> 一起，构成"方案覆盖了哪些机会"的**唯一可靠口径**。
    /// </para>
    /// <para>
    /// **为什么必须按 lane 分开计数，而不能在帧里读 `LastGcdFromFirstIntent`：** 那个标志是
    /// 跨帧粘的——窗口关着时调度器根本不调 resolver，标志停在上一帧的 `true` 上。我先后用它
    /// 量出过 `gcdFromPlan=120`（真值 24）与 `ogcdOnOpportunity=0`（真值 21）两个错误的数，
    /// 方向还相反。计数只在**真正登记移交**的那一行 +1，就不存在这个问题。
    /// </para>
    /// </remarks>
    public int GcdFromFirstIntentHandedOut { get; private set; }

    /// <summary>其中由 oGCD lane 交出的发数。</summary>
    public int OgcdFromFirstIntentHandedOut { get; private set; }

    /// <summary>
    /// **GCD 这一发最后是靠旧搜索回退选的**，不是方案给的。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 计划 §8 第 5 条的完成判据是"生产不再调用旧择优入口"。这句话要能被证伪，就必须可数：
    /// 只数"方案交了多少发"不够——方案交不出的那些帧会被束搜索悄悄补上，而读数上看不出区别。
    /// </para>
    /// <para>
    /// **它不应当为 0，也不应当被追成 0。** 实测 600 帧 / 60 秒：24 个 GCD 机会全部由方案交出，
    /// 而这个数停在 120——那 120 次里有相当一部分发生在 GCD 就绪**之前**的队列窗口里，作用是把
    /// 动作提前排进宿主队列（会在 2 500 ms 边界上落地）。把它堵成 0 的尝试已撤回：单场 GCD 从
    /// 49 发掉到 38 发，并出现 2 次整格空掉（见 `docs/ai-acr/negative-results.md` §31）。
    /// 判据是覆盖率（`PlannerCoverageTests.EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork`），
    /// **不是**这个计数为 0。没有时钟的装配（训练器、`BardPolicy.Create(weights)`、fidelity 的
    /// 脚本宿主）不开规划回路，方案缓存永远是空的，这里会照常涨——那是设计使然，不是缺陷。
    /// </para>
    /// </remarks>
    public int GcdSearchFallbacks { get; private set; }

    /// <summary>
    /// **oGCD 这一发最后是靠旧搜索回退选的**，不是方案给的。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="GcdSearchFallbacks"/> 同一口径，但数值形状完全不同：oGCD 的机会比 GCD 多
    /// （一个 GCD 周期里有多个插槽），实测 600 帧 / 60 秒是 41 个机会、25 个由方案交出。
    /// **两个 lane 分开数**是必要的——它们一个是"每格一次"、一个是"每格多次"，
    /// 合成一个数会让"哪条 lane 还没被接管"看不出来。
    /// </remarks>
    public int OgcdSearchFallbacks { get; private set; }

    /// <summary>
    /// **oGCD lane 交出去的发数里，有多少是歌**（`WanderersMinuet` / `MagesBallad` / `ArmysPaeon`）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这个计数存在的理由是一次误判。§8.5 量到"41 个 oGCD 机会里只有 6 次走回退"，据此判断
    /// 摘掉 oGCD 的旧 `Select` 损失很小。实测是灾难：歌切换 3 → 0、威力 20 415 → 16 990
    /// （−17 %）、oGCD 46 → 20 发（`docs/ai-acr/negative-results.md` §32）。
    /// ⇒ **旧 `Select` 在 oGCD 侧不是"回退"，是歌的唯一入口。**
    /// </para>
    /// <para>
    /// 单独把它数出来，是因为<b>覆盖率计数器完全看不出这件事</b>：歌没了之后
    /// `OgcdFromFirstIntentHandedOut` 与 `OgcdSearchFallbacks` 照常算得出来，只是整条
    /// oGCD lane 变成"只插伤害、不换歌"。
    /// </para>
    /// <para>
    /// 歌走两条路：分数为正时走普通路径；换歌的单格收益读不出来（当前歌的剩余覆盖被全额
    /// 记成机会成本），所以还有 `structuralSongPlan` 那支让分数不为正的歌也出手。**这个计数
    /// 把两条路都算上**——要钉的是"歌这条通道整体还在"，不是其中某一支。
    /// 曾试图只数结构支并据此断言 `&gt; 0`，实测那一支在 60 秒夹具里一次都没触发（歌都是
    /// 正分选中的），那样写会是一条假红。
    /// </para>
    /// </remarks>
    public int SongHandedOut { get; private set; }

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

    // 每帧重建约束时的暂存集：本包自己的贡献先落这里，再与外部来源一次原子合并。
    //
    // **它是字段而不是局部变量**：`PlanConstraintSource.ContributeMerged` 的契约是
    // "调用方持有、每帧复用"，每帧新分配一个 `PlanConstraintSet` 会让 `ReplaceAll` 的
    // 内容比较失去意义（新实例初值总是空），并且 256 格数组每帧一份是纯垃圾。
    private readonly PlanConstraintSet _constraintScratch = new();

    /// <summary>
    /// 最近一帧重建后约束集里的条数（`null` = 本解析器没有约束集）。
    ///
    /// <para>
    /// 存在的理由是**只有条数读不出"合并是否正确"**：`ContributeMerged` 按精确来源保留
    /// 外部约束，写错一次的症状是"外部禁令消失"，而那时候条数往往只少一两条，
    /// 与"玩家刚解除一条禁爆发"完全同形。
    /// </para>
    /// </summary>
    public int? LastConstraintCount { get; private set; }

    /// <summary>
    /// 最近一帧约束集的 <see cref="PlanConstraintSet.ConstraintVersion"/>（`null` = 没有约束集）。
    /// </summary>
    public long? LastConstraintVersion { get; private set; }

    /// <summary>
    /// **约束版本变过多少次**（只在内容真的变了时递增，见 <see cref="PlanConstraintSet.ReplaceAll"/>）。
    ///
    /// <para>
    /// 这是验收 4 的机械判据：连续 N 帧控制不变、外部来源不变，这个计数必须**不涨**。
    /// 它比"每帧打印一次版本"可靠——后者要靠人眼看，而版本抖动正是那种"看起来一切正常"的错。
    /// </para>
    /// </summary>
    public int ConstraintVersionChanges { get; private set; }

    /// <summary>
    /// 约束集一共被重建过多少次（每帧至多一次，见 `BardDecisionLoop.TryBeginRefresh` 那道门）。
    ///
    /// <para>
    /// 与 <see cref="ConstraintVersionChanges"/> 是两个判据：内容不变时版本不动，
    /// 于是"同一帧重建了两次"在版本上看不出来——被重建的那个计数就在这里。
    /// </para>
    /// </summary>
    public int ConstraintRebuilds { get; private set; }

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
    /// **本帧规划器看到的真实状态**（只读诊断面），停在当帧投影那一格。
    ///
    /// <para>
    /// 存在的理由是验收口径：计划 §6 验收 2 要求"真实状态 `NowMs` 等于帧"，
    /// 而这句话只有能读到那个状态才验得了。它**不是**观测层的 <c>BardState</c>——
    /// 后者是帧事实的只读视图，前者是内核能搜索的规划状态。
    /// </para>
    /// <para>
    /// 读到的是当帧投影，**不是**被推到未来的推演结果：桥已按计划 §3.1 ③ 摘掉执行回路，
    /// 不会把自身权威状态推进到未来（见 <see cref="BardPlannerBridge.State"/> 的 doc）。
    /// </para>
    /// </summary>
    public PlannerState CurrentPlannerState => _planning.ProjectedState;

    /// <summary>
    /// **搜索眼里的这个状态值多少**（只读诊断面）——直接转发桥的估值函数。
    ///
    /// <para>
    /// 语义是"从这一格起、按生产视界算的回报"，**不是**标签里的 <c>G</c>：
    /// 战斗中央的状态拿不到真终局，退回的是已挂 DoT 的剩余跳数（下界）。
    /// 一旦它恒为 `NaN`，最佳优先搜索会静默退化成一维贪心——那件事此前没有任何读数能看见。
    /// </para>
    /// </summary>
    public float EstimateValueOf(in PlannerState state) => _planning.EstimateValueOf(state);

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
    /// <para>
    /// 五档取值（`null` = 没被拒）：`unknown-action`（动作 id 不在本包表里）/ `wrong-lane-kind`
    /// （token 的 lane 与本 lane 要收的种类不符）/ `burst-switch-held`（刚开完爆发就死的保持）/
    /// `target-gone`（方案点名的敌人当帧已不在观测的三个槽里）/ `dot-guard`（复活后十秒内
    /// 不重上已挂着的 DoT）。它们**都对应"退回搜索"**，但处置不同：前两档是坏方案，
    /// `target-gone` 要等重规划，后两档是正常的安全门。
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

    /// <summary>最近一次搜索是因为什么停的（穷尽 / 预算 / 节点预算 / 深度 / 候选装不下）。</summary>
    public PlanSearchStopReason LastPlanStopReason => _planning.LastPlanStopReason;

    /// <summary>最近一次搜索展开了多少个节点。</summary>
    public int LastPlanExpandedNodes => _planning.LastPlanExpandedNodes;

    /// <summary>最近一次搜索自己报出来的耗时（微秒）。</summary>
    public long LastPlanElapsedMicroseconds => _planning.LastPlanElapsedMicroseconds;

    /// <summary>最近一次交出去的方案的分数。`NaN` = 没有方案，或分数读不出。</summary>
    public float LastPlanScore => _planning.LastPlanScore;

    /// <summary>最近一次交出去的方案的步数。0 = 没有方案。</summary>
    public int LastPlanSteps => _planning.LastPlanSteps;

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
        // 上一场交出去、还没等到回执的那一发必须作废：执行历史已经换代，
        // 让它在下一场里等着对账，等到的会是本场某个同键动作。
        _pendingSubmission = null;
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
        //
        // **但只在 oGCD lane 这一帧真的接得住时才让。** 判据取宿主自己算出来的窗口
        // （`CanSubmitOgcd` = 队列开放且还有插槽容量）：动画锁没清零、本周期插槽已用尽、
        // GCD 还没起转（冷启动 `weavesThatFit == 0`）时，让路的结果是 GCD 不发、oGCD 也发不出，
        // 整整一格 2 500 ms 空掉。实测（`AiBardCombatRunTests`）单场因此少 21 发 GCD。
        if (PlanFirstIntentGate.MustYield(
                in _firstIntent, PlanIntentLane.Gcd, nowMs, _intentVersion,
                otherLaneCanSubmit: frame.ExecutionWindow.CanSubmitOgcd))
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
            // **交出去不等于交上了**（计划 §6 验收 1）：这一步只登记"要交这一发"，
            // 划掉方案的这一步留到下一帧的回执对账（`ReconcilePendingSubmission`）。
            //
            // 以前这里直接 `ConsumeFirstIntent()`，于是窗口关、`ValidateLive` 拒发、
            // `Request` 返回 false 三种拒绝都会把方案的那一步吃掉：读数是"PlanAttempts 在涨、
            // 一发也没交出去"，而方案已经往前走了。
            _pendingSubmission = new PendingSubmission(intentGcd, BardActions.Of(intentGcd).Key, nowMs, IsGcd: true);
            SubmissionHandedOut++;
            GcdFromFirstIntentHandedOut++;
            if (intentGcdTarget is not null && BardCandidateGate.IsDotAction(intentGcd))
                TargetedDotGcds++;
            return IntentBuild.Gcd(
                BardActions.Of(intentGcd).Key,
                BardActions.Of(intentGcd).Target == ActionTargetCompatibility.Hostile
                    ? intentGcdTarget?.ToActionTarget() ?? ActionTarget.CurrentTarget
                    : ActionTarget.Self);
        }

        // 两个焦点时，决策循环的 `EnsureSequenceDecision` 会分别以当前目标与另一个焦点为根各跑一次
        // 短视界，选分数更高的一条；这里只负责把决策上的目标落到返回值。
        //
        // **这是搜索回退，它必须可数**（计划 §8 第 5 条）。实测 600 帧 / 60 秒、每次读时钟前进
        // 1 µs：`GcdSearchFallbacks = 120`，而方案交出的 GCD 是 24 发。
        //
        // **不能因此删掉它**：没有时钟的装配（训练器、`BardPolicy.Create(weights)`、fidelity
        // 的脚本宿主）根本不开规划回路，方案缓存永远是空的，删掉这里等于让那些路径一发 GCD
        // 都不出。所以选择让它**可数**——`GcdSearchFallbacks` 每次真的靠它选出一发就 +1，
        // 于是"生产不再调用旧择优入口"变成一条能读数、能写进门禁的判据，而不是一句无法证伪的话。
        //
        // **一条我必须记住的教训**：我曾把这段换成 `throw`，观察到"一次都没触发"，据此写下
        // "这条路径已经不再被走到"。那是假的——`ResolverLaneRunner.cs:48` 把 resolver 抛出的
        // 异常一律吞成 `NoDecision`（异常隔离，本身是对的），120 次抛出一次都没让我看见。
        // **凡是"没观察到异常所以没发生"的结论，先确认这一层不吞异常。**
        //
        // **试过"方案说了话就别问搜索"，撤回了。** 那 120 次回退里有相当一部分不是噪声：
        // 它们在 GCD 就绪**之前**的队列窗口里就已经选出动作、提前排进宿主队列——真实流水线上
        // 那一发会在 2 500 ms 边界上落地。把这几帧堵成 `NoDecision` 之后，单场 GCD 从 49 发
        // 掉到 38 发、`min/avg/max = 2100/3148/30000`，并且出现 2 次整格空掉（`CombatRunCheck`
        // 报"有 2 次整整一格 GCD 白白过去"）。⇒ **提前一拍排队不是替方案改主意，是这条 lane
        // 本来就必须做的事**；方案说"下一格打这一发"时，本帧先按搜索把队排上，两者不冲突。
        // 判据因此保留在"方案覆盖了多少个 GCD 机会"（`PlannerCoverageTests`），而不是
        // "搜索一次都没被问过"。
        var state = _observation.State;
        var best = _decision.Select(BardActionTag.Gcd, in state, config.Timeline, _diagnostics, out var score);
        // 本帧的搜索决策（`Select` 之后读，本方法内不再重算）：目标与"这一发是不是搜索选的那一发"都从它来。
        var decision = _decision.SequenceDecision;
        LastGcdCandidate = best;
        LastGcdScore = score;
        // 出手阈值：`score <= 0` 时不出手。0 分的候选（防御 oGCD 等）在 `0 <= 0` 下本来就不出手。
        if (best is not { } action || score <= 0f)
            return ResolverResult.NoDecision;
        GcdSearchFallbacks++;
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
            // 与 GCD 同一口径：登记这一发，划掉这一步要等回执（计划 §6 验收 1）。
            _pendingSubmission = new PendingSubmission(intentOgcd, intentDef.Key, frame.Header.SampledAtMs, IsGcd: false);
            SubmissionHandedOut++;
            OgcdFromFirstIntentHandedOut++;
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
        // **歌必须单独可数。** 这一发如果不是方案给的（走回退），那它只能是旧 `Select` 选的；
        // 而歌的唯一入口就在那条路上。我曾只看"41 个 oGCD 机会里只有 6 次走回退"就判断
        // 摘掉 oGCD 的 `Select` 损失很小，实测歌切换 3 → 0、威力 −17 %、oGCD 46 → 20 发：
        // 那是"整条歌通道被关掉"的形状，覆盖率计数器上完全看不出来。
        // 详见 `docs/ai-acr/negative-results.md` §32。
        if (action is BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon)
            SongHandedOut++;

        HasOgcd = true;
        LastOgcd = action;
        // 与 GCD 同一口径：这一发是搜索选出来的，而不是方案给的。两条 lane 的回退各自可数，
        // 才能把"方案覆盖了多少个机会"拆开看——实测 60 秒 / 600 帧、每次读时钟 1 µs：
        // GCD 侧 24 个机会全由方案交出、回退被问 120 次；oGCD 侧 41 个机会里 25 个由方案交出。
        OgcdSearchFallbacks++;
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

        // 同一个时刻只刷新一次：门在决策循环里（`BardDecisionLoop.TryBeginRefresh` / `EndRefresh`），
        // `ResolveGcd` 里刚记下的"这一发"绝不能让同一帧的 `ResolveOgcd` 又算一遍。写入时刻不变，
        // 仍在刷新段的末尾（`RecordLiveState` 之前）。
        var now = frame.Header.SampledAtMs;
        if (!_decision.TryBeginRefresh(now))
            return;

        // **设置 → 约束**：控制层刚同步完，立刻把它翻译成规划器约束。
        //
        // 位置有两个约束，两个都来自实测：
        //   ① **必须在 `TryBeginRefresh` 门之后**。放在门之前（本方法早期的写法）会让
        //      同一帧被两条 lane 各重建一次——内容没变时版本不动，所以这个"重建两次"
        //      在版本读数上完全看不出来，只有按重建次数才数得到（`ConstraintRebuilds`
        //      就是这么来的），而代价是每帧多一次 256 格的合并数组分配。
        //   ② **必须在投影与搜索之前**。玩家按下"停爆发"的那一帧里，规划器拿着上一帧的
        //      空约束就会选出爆发，而那一发已经提交出去了。
        // 门之后的这一段与"投影 → 搜索"同属本帧唯一的一次刷新，两条都满足。
        if (_constraints is { } constraintSet)
        {
            // 时基必须是**同一个**：`BardControl.Advance` 用的就是这个 `SampledAtMs`，
            // 于是约束的写与读共用一个时钟（P2-WP1 评审 B2：之前写用 `CombatElapsedMs`、
            // 读用 `SampledAtMs`，真机上相差"启动到开怪"，按一次热键就是空操作）。
            var nowMs = frame.Header.SampledAtMs;

            // 每帧重建，且**由全部来源重建**。走 `ContributeMerged`，不再自己拼这份合并：
            //
            // 这里踩过两次，两次都是"合并口径"而不是"贡献内容"错：
            //   ① 第一版写成 `ReplaceAll([])` + 只 `Contribute` 控制层，于是任何**外部持有**的
            //      约束（时间轴窗口、义务、别的系统塞进来的硬禁令）在下一帧就被抹掉，
            //      而"被抹掉"没有任何读数可见；
            //   ② 第二版改成自己数 `external`，判据是 `Source.StartsWith("ai.bard:")` ——
            //      前缀属于**整个包**，同一前缀下将来任何第二个生产者都会被当成自己人丢掉，
            //      而且 `ReplaceAll([])` 那一瞬间集合真的空了，`ConstraintVersion` 于是
            //      "非空 → 空 → 非空"跳两次，即使内容一模一样（§3.1 第 6 条点名的版本抖动）。
            //
            // `ContributeMerged`（`BardConstraintSource:93`）实现的正是计划 §3.1 第 6 条要的顺序：
            // 本帧贡献先落暂存集 → 按**精确来源**保留别人的 → 一次原子替换，
            // 内容没变时 `PlanConstraintSet.ReplaceAll` 不递增版本。
            // 版本只统计**这次重建自己**动了没有：先记下重建前的版本，重建后再比。
            //
            // 不能拿"上一帧重建后的版本"当基线：任何外部来源在帧间写集合（时间轴窗口、
            // 义务）都会让那个比较看见差，于是读数把**别人的写**算到重建头上，
            // 而"重建在抖动"与"别人改了内容"是两件必须分得开的事。
            var versionBefore = constraintSet.ConstraintVersion;
            var written = _constraintSource.ContributeMerged(nowMs, constraintSet, _constraintScratch, out var full);
            LastConstraintCount = written;
            LastConstraintVersion = constraintSet.ConstraintVersion;
            ConstraintRebuilds++;
            if (constraintSet.ConstraintVersion != versionBefore)
                ConstraintVersionChanges++;
            if (full > 0)
            {
                // "满了"必须在生产上可观测：静默丢弃的症状是"某个限制忽然不生效"。
                _diagnostics.NoteConstraintOverflow(full);
            }
        }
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
        // **上一帧交出去的那一发，配上回执了吗**（计划 §6 验收 1）。
        //
        // 位置在 `ObserveSubmittedGcds` 之后：那一支是"起手 plan 的 GCD 没经过 lane"，
        // 这一支是"lane 交出去的那一发宿主收没收"，两者读同一份历史、互不重叠
        // （待回执登记的键不来自起手 plan）。
        // 必须在 `AdvanceThroughOneEvent` 之前：划分游标是搜索的起点，晚一帧就等于
        // 让搜索从"方案说这一步还没做"的状态再算一遍。
        ReconcilePendingSubmission(frame);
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
    /// <para>
    /// <b>每一道都写 <see cref="LastIntentRejectReason"/></b>（`unknown-action` / `wrong-lane-kind` /
    /// `burst-switch-held` / `target-gone` / `dot-guard`）。前四道里有两道曾经是裸 `return false`，
    /// 于是"方案说打 A、实际打了 B"在读数上分不出是目标没了还是被复活保护挡了——这两种的
    /// 处置完全相反（前者要重规划、后者是安全门的正常动作）。诊断面宁可多两个字符串常量。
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
            {
                LastIntentRejectReason = "target-gone";
                return false;
            }

            target = FindTarget(in state, objectId);
            if (target is not { IsValid: true })
            {
                LastIntentRejectReason = "target-gone";
                return false;
            }
        }
        else if (hostile)
        {
            target = state.CurrentTarget;
        }

        if (_recovery.BlocksDotAfterResurrection(resolved, target ?? state.CurrentTarget, TimelineNow(in state, in config)))
        {
            LastIntentRejectReason = "dot-guard";
            return false;
        }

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

    /// <summary>
    /// **等回执的那一发**（计划 §6 验收 1）：lane 把首动作 token 落成动作时登记，回执到达时清掉。
    ///
    /// <para>
    /// 只记"哪个动作、什么时刻交出去的"——判据不是身份，而是执行历史里由**本帧之后的**
    /// 提交产生的那一条 `Submitted`。宿主没有把 `AttemptId` 提前交出来，所以对账只能靠
    /// （动作键、时刻）这一对；时刻取的是提交发生的那一帧，而历史条目的 `OccurredAtMs`
    /// 用的正是同一个帧时间轴。
    /// </para>
    /// </summary>
    private readonly record struct PendingSubmission(
        // 交出去的动作。
        BardAction Action,
        // 交出去的动作（catalog key 决定对账用的身份）。
        ActionCatalogKey Key,
        // 交出去的那一帧的时刻。
        long FrameMs,
        // 交出时是不是 GCD lane 交的（GCD 的记账由 `ObserveSubmittedGcds` 按同一份历史做，oGCD 没有那条路）。
        bool IsGcd);

    /// <summary>
    /// **回执对账**：只有真的出现过 `Submitted`，才划掉方案的那一步、才记进执行记忆。
    ///
    /// <para>
    /// 三条拒绝（窗口关、`ValidateLive` 拒、`Request` 返回 false）都落在同一个形态上：
    /// 交出去的那一发在历史里**永远只有 `Rejected` 或什么都没有**。以前它们照样消费了 token，
    /// 于是"方案说的第一发被拒之后，第二发直接顶上来"——而那一步在读数上没有任何痕迹。
    /// </para>
    /// <para>
    /// 反过来，`Submitted` **不是**生效、也不是确认：它只说明宿主收下了这一发。这足够用来
    /// 划掉方案的这一步（那一步确实被交出去了），不足以当"打中了"。
    /// </para>
    /// </summary>
    private void ReconcilePendingSubmission(ICombatFrame frame)
    {
        if (_pendingSubmission is not { } pending)
            return;

        foreach (var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.ActionKey != pending.Key || entry.State != ExecutionHistoryState.Submitted)
                continue;
            // 只认**交出那一帧之后**产生的条目：历史跨帧存活，上一场的同键动作不能顶替这一发。
            if (entry.OccurredAtMs < pending.FrameMs)
                continue;

            _pendingSubmission = null;
            _planning.ConsumeFirstIntent();
            // GCD 的"上一发"记账已经有专门的一条路（`ObserveSubmittedGcds`，它认历史里的
            // `Submitted` 且覆盖起手 plan）；oGCD 那条路没有，所以在这里补诊断。
            if (!pending.IsGcd)
                NoteOgcdCommit(pending.Action);
            SubmissionConsumed++;
            return;
        }

        // 没有回执就**什么都不做**：方案的那一步还该被执行，下一帧的两条 lane 会再交同一发，
        // 登记被覆盖成新的一帧。拒绝于是表现为"分子不涨"，而不是"方案被吃掉一步"。
    }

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
