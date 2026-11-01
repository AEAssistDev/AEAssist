using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **规划器在生产帧上的最小接通**：每帧把观测投影成规划起点，走一步机制推进。
///
/// <para>
/// 它存在的理由是一条阶段级事实（P2 阶段评审的头条）：P0–P2 建起来的整条链
/// ——状态机、机制模型、事件全序、义务推进、非法性判定——**从未在战斗路径上执行过一次**。
/// <see cref="BardPlanningKernel"/> 在 `src/` 里零构造点，46 处引用全在 `test/`。
/// </para>
/// <para>
/// <b>它今天不参与选招。</b> 选招仍由 <c>BardSequenceSearch</c> 的束搜索做。
/// 规划器进选招需要先有"它给的方案比束搜索好"的证据，而那要先让它在真实帧上跑起来、
/// 把它的读数露出来——这正是本类型的作用。直接接进选招、同时没有任何对照，
/// 等于用一个没被验证过的求解器替换一个已经调好的，而那是最难回退的一类改动。
/// </para>
/// <para>
/// <b>为什么只走一步而不是每帧 <see cref="PlanOracle.Solve"/>：</b> 完整 oracle 是
/// 离线/短时域工具（实测 h=2400 需要 25 秒、400 万节点），每帧跑一次会把帧预算烧穿。
/// 推进步是 O(状态) 的，可以在每帧上跑。
/// </para>
/// <para>
/// <b>它不改变任何决策。</b> 读数是只读的，供诊断与后续阶段消费。
/// </para>
/// </summary>
public sealed class BardPlannerBridge
{
    // **搜索视界必须装得下几个 GCD，否则方案退化成"只推进"。**
    //
    // 这里原来是硬编码的 2_000，注释写"2 秒覆盖一个 GCD 周期"——而那个数是错的：
    // `BardJobFacts.GcdSlotMs == 2_500`。视界比一个 GCD 还短会产出一条**结构上串不起来**的搜索：
    // 做完一发 GCD，下一发要等 2_500 ms 才转好，已经越过视界 ⇒ 搜索算不出"动作 → 转好 → 再动作"，
    // 只能把"直接推进到视界"当成唯一能收工的走法。于是方案的第一步几乎总是推进步，
    // 而验收 3 的判据（首步是未来推进 ⇒ 本帧不签）让 lane 一直等待。
    //
    // 实测形状（600 帧 / 60 秒，生产口径 800µs 预算）：`[tk] wait` 85 条、`[tk] illegal` 0 条，
    // 方案首步是 `adv->未来`；"GCD 窗口开着且方案给的是 GCD"只有 7 帧。
    // 于是 MPC 只覆盖了 22 发 GCD 里的 2 发，其余全由旧 `Select` 决定——
    // 而旧 `Select` 不认识"纷乱箭买 3 段辉煌箭"，`--combat-run` 的「纷乱箭加成 0 段」由此而来。
    //
    // 取 18 个 GCD 周期（45 秒 = `GeneratedFacts.DotDurationMs`）。三条硬读数把它夹在中间：
    //   ① **必须够长到装下"动作 → 转好 → 动作"**（3 个周期的那一版只做到这一步）；
    //   ② **必须够长到看见 DoT 的整段收益**：一条 DoT 挂 45 秒、每 3 秒一跳，而
    //      `PassiveValueOver`/`HorizonScore` 只算**区间内**的跳数。视界 7 500 ms 时
    //      搜索眼里"挂一条 45 秒的 DoT"只值 2 跳，于是它系统性输给瞬发 GCD ——
    //      实测 `--combat-run` 的 DoT 总威力从 1 780 塌到 375、GCD 种类从 9 塌到 5，
    //      两条既有行为测试（`AiBardCombatRunTests` 的伤害下界、
    //      `SimulatorBardScenarioTests` 的「两条 lane 各自的动作种数」）一起转红。
    //      **12 个周期（30 秒）并没有真正满足这一条**：它短于 45 秒的持续时间，等于只
    //      结算了每发 DoT 的 2/3 且长于 7 500 ms 版，属于"半截"。代价是可见的——
    //      `AiBardCombatRunTests` 的 `dot >= 1_500` 在 800µs 预算下有 3/250 的概率掉到 1 360
    //      （干净基线是 0/270，见 `negative-results.md` 第 37 节）。取满 45 秒后
    //      `dot` 稳定在 1 700–1 760、总威力 22 135–22 265（原来 21 555 / 1 360），
    //      且 **0/210** 失败。
    //   ③ **不能长到把 800µs 预算全烧在广度上**：预算固定的前提下，视界越长、单个节点越贵，
    //      能展开的节点越少。实测 12 个周期 + 800µs 下 `PlansAdopted` 每帧都成（288/288），
    //      覆盖率 `gcdFromPlan = 120`（GCD 窗口开着 144 帧）；18 个周期下这两项仍成立
    //      （`PlannerCoverageTests` 5/0），代价是套件耗时翻倍（17 s → 36 s），仍在门禁内。
    //
    // **为什么停在 18 而不是继续加**：19/20/21/22/24/26/30/48 个周期都扫过（每次 4–6 条采样，
    // 60 秒跑道读数）。19 个周期（47 500 ms，比 DoT 多一格 GCD）把 `dot` 顶到 1 755、
    // 21/22 能碰到 1 780，30 与 48 仍是 1 780——**18 之后的全部收益都落在 1 755–1 780 这一档
    // 噪声里**，而每加一格都在加单节点成本（总威力反而从 22 260 掉回 22 125）。18 是唯一
    // **有原则**的停点：它恰好等于 `DotDurationMs / GcdSlotMs`，是"能看见一整条 DoT"的最短视界。
    // 换句话说，② 那条判据要的不是"尽量长"，而是"不短于一条 DoT"；超过它的部分只有边际收益。
    private const long EventHorizonMs = 18 * BardJobFacts.GcdSlotMs;

    // **内核的构造期视界：这里是"没有固定视界"。**
    //
    // `BardPlanningKernel` 的构造期视界是给夹具用的**绝对**上界（`CreateStart` 从 0 起算，
    // 于是"视界到了"与"这场战斗结束了"在夹具上是同一件事）。但这个桥是**在线**的：
    // 投影出来的 `NowMs` 是战斗绝对毫秒，而"这一帧要往前看多远"每次搜索都不同——
    // `EventHorizonMs` 已经显式传给 `PlanDeadlineSearch.Run` 与 `AdvanceToNextEvent`。
    //
    // 把 2_000 塞给内核会静默毁掉整条链：内核的 `IsLegal`/`CandidateActions` 拿它当终止界
    // （`state.NowMs >= horizonMs` ⇒ "终止状态没有任何合法动作"），战斗打过 2 秒之后
    // **每一个动作都判不合法** ⇒ `TryReadFirstIntent` 永远签不出 token ⇒
    // GCD lane 永远不让路。读数上一切正常（没有异常、没有告警），只是协议从来没生效过。
    // 在线的"终止"由死亡 / `CombatEndMs` / 每次搜索显式给的那个视界决定，不由内核常量决定。
    private const long KernelHorizonMs = long.MaxValue;

    // 单次在线搜索的时间预算（微秒）。**占位值，未冻结**：契约 §3.1 要求在线预算在发布验收前冻结，
    // 而那需要真机数据。所以读数里明写 `budgetFrozen = false`，不许把它读成"预算已定"。
    private const long ReplanBudgetMicros = 800;

    // **已废弃的节流下限。** 这里原来是 `MinReplanIntervalMs = 250`：两次"产出新方案"之间
    // 至少隔 250 ms，理由是"版本没变时下一帧会得出同一条方案，800µs 是白花的固定开销"。
    //
    // 那个理由**在相位上是错的**，而且是这一整条链上最难看见的缺陷：方案的第一步取决于
    // **这一刻**世界里哪些动作合法。节流让方案总是产出于 GCD 未就绪的那一帧（首步因此是
    // oGCD），等 GCD 转好时缓存里那份方案的首步仍然是 oGCD —— 两次相位错开，不是两次浪费。
    // 实测（600 帧 / 60 秒 / 每次读时钟 1µs）：节流 250 ms 时 `gcdFromPlan = 0`、
    // `ogcdFromPlan = 255`、`handed = 21`；去掉后 `gcdFromPlan = 473`、
    // `ogcdFromPlan = 260`、`handed = 45`。前者的形状是"GCD 窗口开着 144 帧，
    // 一发都没来自方案"，而 `PlanAttempts`、`PlansAdopted`、`EmptyPlanAttempts` 全都正常。
    //
    // 现在每个决策帧都跑一次搜索（计划 §3.1 ② 的原话），预算自己把它封顶。
    // `PlanAttempts` 因此从 118 涨到 306，那正是它应该有的形状。

    // 在线搜索的步数上限。
    //
    // 这条数字必须**跟着视界走**，不能跟着"以前实测够用"走：一发 GCD 在方案里占三步
    // （动作 → 动画锁结束 → GCD 转好），视界 12 格就要 36 步以上。曾写死 24
    // （当时的视界只有 1800ms），视界涨到 12 格之后它成了真正的天花板：
    // 播种走不到视界就返回空，`HasPlan` 恒假，读数只显示 `PlansAdopted = 0`。
    // 按格数算再留一倍余量，保证"每个 GCD 格都给得起三步"。
    // 它必须随 <see cref="EventHorizonMs"/> 一起涨：视界 18 格却留 12 格深度的那版，
    // 深搜会在见到快照之前就撞深度上限（同一形状的缺陷，只是换了一侧）。
    private const int PlanMaxDepth = 2 * 18 * 3;

    private readonly BardPlanningKernel _kernel;

    // 方案缓存与预算时钟。**时钟缺失时两者都不建**：没有亚帧时钟就做不到"预算到期"，
    // 硬跑会让整帧卡在搜索里（实测视界 1800ms 要展开 217717 个节点才穷尽）。
    // 所以"没有时钟"是一种正常配置——本帧不搜索，而不是用一个假时钟跑出"按时完成"的读数。
    private readonly PlanReplanCache _cache;
    private readonly ICombatRoutineClock? _clock;
    private readonly Func<long>? _clockMicroseconds;
    private readonly Func<PlannerState, long, float> _valueOf;
    private readonly PlanAction[] _candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
    private long _lastPlanAttemptMs = long.MinValue;

    // 把帧上的 ObjectId 折成规划器的生命周期身份。**它必须是跨帧的**：
    // 序号的意义就是"这一次出现"与"上一次出现"不同，单帧内发号发不出这个区别。
    private readonly PlannerTargetLifecycles _targets = new();

    // 缓存键四元组的派生。**同样必须跨帧复用**：每帧新建一个的话状态版本永远从 1 开始，
    // "世界变了"这一档就永远是死的（见 `PlanDeclaredVersions` 的文档）。
    private readonly PlanDeclaredVersions _versions = new();

    // 容量溢出计数（只读读数，不进状态）。
    private long _droppedSelfStatuses;
    private long _droppedInFlight;
    private long _droppedEnemyStatuses;

    // 每帧投影时收集的"这一帧没读到"的字段名；投影结束后交给 `ProjectionGaps`。
    private readonly List<string> _gaps = [];

    // 每帧从当帧观测**重投影**，而不是接着上一帧的状态往下滚。
    //
    // 为什么不接着滚：规划状态是"从此刻往后看"的起点，而战斗里状态每帧都在被外部改变
    // （buff 到期、目标切换、量谱变化）。接着滚等于假设世界只在规划器自己动作时变化，
    // 而那会让状态与现实静默分叉——分叉的读数看起来正常，只是越算越不对。
    private PlannerState _state;

    /// <summary>
    /// 构造一个桥；<paramref name="constraints"/> 非 null 时规划器会看见玩家控制。
    ///
    /// <para>
    /// <paramref name="clock"/> 是宿主提供的**亚帧**时钟；不给时（默认）本帧不做在线搜索，
    /// 本类型的行为与第 83 轮之前逐位相同。给了才会：每帧在
    /// <see cref="ReplanBudgetMicros"/> 内跑**至多一次** <see cref="PlanDeadlineSearch"/>。
    /// </para>
    /// <para>
    /// **只做一次有预算搜索，不做"回路推进"。** 每帧的起点是当帧投影（`NowMs` 就是本帧），
    /// 搜索只在内部展开候选；搜索结果只用来写方案缓存，桥**不**把这套状态推进到未来，
    /// 也**不**在宿主提交之前替方案"执行"任何一步（计划 §3.1 ③）。
    /// </para>
    /// </summary>
    public BardPlannerBridge(PlanConstraintSet? constraints = null, ICombatRoutineClock? clock = null)
    {
        _kernel = new BardPlanningKernel(KernelHorizonMs, constraints: constraints);
        _cache = new PlanReplanCache();
        _valueOf = EstimateReturnToGo;
        _clock = clock;
        if (clock is null)
            return;

        _clockMicroseconds = () => clock.ElapsedMicroseconds;
    }

    /// <summary>
    /// 在线规划是否接通（= 构造时给了亚帧时钟）。
    ///
    /// <para>
    /// 名字里的 `Loop` 是历史遗留：它曾经指示"执行回路"，那条路已经在 2026-10-30 摘掉
    /// （计划 §3.1 ③）。今天它只表示"有预算时钟，因此每帧会做一次有界搜索"。
    /// </para>
    /// </summary>
    public bool PlannerLoopEnabled => _clockMicroseconds is not null;

    /// <summary>单次在线搜索的时间预算（微秒）。**占位值**：见 <see cref="BudgetFrozen"/>。</summary>
    public long ReplanBudgetMicroseconds => ReplanBudgetMicros;

    /// <summary>
    /// 在线搜索往前看多远（毫秒）。
    ///
    /// <para>
    /// 公开成读数是为了让测试钉"事件落在视界内"而不是复述一个数字：这个值按 GCD 周期走，
    /// 写死的断言会在下一次调整时假红。
    /// </para>
    /// </summary>
    public long EventHorizonMilliseconds => EventHorizonMs;

    /// <summary>
    /// 预算是否已经按契约 §3.1 冻结。**今天恒为 <c>false</c>**，而这是要如实印出来的：
    /// 一个被读成"预算已定"的占位值，会让"超预算率"那类读数失去意义。
    /// </summary>
    public bool BudgetFrozen => false;

    /// <summary>
    /// 最近一帧的出口：`NeedsPlan` = 这一帧要算（真的进了一次搜索尝试），
    /// `Waiting` = 这一帧不必算（版本没变、方案仍然适用、也没到周期刷新）。
    ///
    /// <para>
    /// <b>它不再表示"方案被执行了几步"。</b> 那个含义随 `PlanExecutionLoop` 一起从生产路径摘掉了
    /// （见 <see cref="LoopStepsExecuted"/>）。今天它只回答"这一帧做没做搜索"。
    /// </para>
    /// </summary>
    public PlanLoopOutcome LastLoopOutcome { get; private set; } = PlanLoopOutcome.NeedsPlan;

    /// <summary>最近一帧为什么要/不要算（`LastLoopOutcome` 的理由）。</summary>
    public PlanReplanReason LastLoopReplanReason { get; private set; } = PlanReplanReason.ColdStart;

    /// <summary>
    /// **恒为 `None`，且这是确实的读数。**
    ///
    /// <para>
    /// 它原来是执行回路的演练类别。回路已经从生产路径摘掉（计划 §3.1 ③），
    /// 而五种演练里只有 `LateArrival` / `SubmissionFailed` 由回路自己产生、
    /// 另外三种（`StateLag` / `ControlChanged` / `ModelRefused`）本桥结构上从不观测。
    /// 保留这个属性而不是删掉：它是公开读数面的一部分，删了会让下游的读数表少一列，
    /// 而"这一列现在恒空"比"这一列不存在"更容易被读对。证据在 CLI 的 `drills` 命令。
    /// </para>
    /// </summary>
    public PlanDrillKind LastLoopDrill { get; private set; } = PlanDrillKind.None;

    /// <summary>
    /// **恒为 0：生产路径不再执行回路的步。**
    ///
    /// <para>
    /// 它曾经是"方案真的驱动了执行"的唯一直接读数，而 2026-10-30 的结论是那条路本身不成立
    /// （`PlanExecutionLoop.Step` 在宿主提交之前就 `Apply` + 推进游标，等于把"方案里这么写"
    /// 当成"这一发已经打出去了"；计划 §2.1 点名要求摘掉）。摘掉之后这个数**结构上**不可能再涨，
    /// 而它归零恰好是"旧缺陷真的被移除了"的证据，所以留着并如实印 0，而不是删掉让人以为
    /// "这一步从来不需要"。
    /// </para>
    /// <para>
    /// <b>不得把它当接管是否成功的判据。** 计划 §6 验收 2 原话："不以 `LoopStepsExecuted`
    /// 增长为成功"。接管成功的证据在 `PlansAdopted` / `PlanAttempts` 与首动作 token 上。
    /// </para>
    /// </summary>
    public int LoopStepsExecuted { get; private set; }

    /// <summary>
    /// **恒为 0**：回路不再请求重规划。今天"要不要算"由 <see cref="LastLoopReplanReason"/>
    /// 上的触发器判定回答，累计口径是 <see cref="PlanAttempts"/> 与 <see cref="DeferredReplans"/>。
    /// </summary>
    public int LoopReplanRequests { get; private set; }

    /// <summary>**恒为 0**：回路不再判观测滞后（那个判定随回路一起摘掉了）。</summary>
    public int LoopReobserveRequests { get; private set; }

    /// <summary>**恒为 0**：不再有"暂定方案被执行"这件事。</summary>
    public int LoopProvisionalExecutions { get; private set; }

    /// <summary>**恒为 0**：不再有"证完方案被执行"这件事。</summary>
    public int LoopConclusiveExecutions { get; private set; }

    /// <summary>本桥真正跑过的在线搜索次数。</summary>
    public int PlanAttempts { get; private set; }

    /// <summary>搜索没交出方案（预算内一条完整轨迹都没有）的次数。</summary>
    public int EmptyPlanAttempts { get; private set; }

    /// <summary>
    /// **恒为 0**：没有重算间隔下限了，于是"被压下的请求"这件事不再存在。
    /// 保留为历史缺口读数：它曾经是 250 ms 节流的计数器，而那道节流让
    /// <c>gcdFromPlan</c> 恒为 0（GCD 窗口开着 144 帧，一发都没来自方案）。
    /// 今天"算了没有"看 <see cref="PlanAttempts"/>。
    /// </summary>
    public int DeferredReplans { get; private set; }

    /// <summary>被接受进缓存的方案数。</summary>
    public int PlansAdopted { get; private set; }

    /// <summary>最近一次被接受的方案的分数；还没有时是 `NaN`。</summary>
    public float LastPlanScore { get; private set; } = float.NaN;

    /// <summary>最近一次被接受的方案的步数。</summary>
    public int LastPlanSteps { get; private set; }

    /// <summary>
    /// **最近一次交出方案是不是"已证"的**（穷尽且一个维度都没截断）。
    ///
    /// <para>
    /// 为假时那条方案只是 incumbent：它可执行、可重放，但"它是最好的"这句话没有证据。
    /// 读法必须连着 <see cref="LastPlanStopReason"/> 一起看——单看 `HasPlan` 会把
    /// "预算到点、手里这条先用着"读成"搜到了最优"。
    /// </para>
    /// </summary>
    public bool LastPlanIsComplete { get; private set; }

    /// <summary>最近一次在线搜索为什么停下（`Deadline` = 预算到点，`Exhausted` = 穷尽）。</summary>
    public PlanSearchStopReason LastPlanStopReason { get; private set; }

    /// <summary>
    /// **预算时钟**在最近一次在线搜索里走过的微秒数。
    ///
    /// <para>
    /// 它不是墙钟耗时，而是 <c>PlanDeadline.ElapsedMicroseconds</c>——
    /// 注入的那个 <c>IPlanClock</c> 从捕获起点到搜索结束的**读数增量**。
    /// 于是它的诚实性完全取决于注入的时钟是否会动：时钟只在帧间前进时（模拟器的
    /// <c>VirtualClock</c>、<c>BardAiRotationEntry</c> 的生产装配），这个字段对**任何工作量**
    /// 都读 0，哪怕搜索真的展开了几万个节点。
    /// </para>
    /// <para>
    /// 所以它单独出现时**不足以**证明"预算没绑住"。配合 <see cref="LastPlanExpandedNodes"/>
    /// 一起读：展开数 &gt; 0 而这里为 0，正是"搜索干过活、预算时钟没动"的读数。
    /// </para>
    /// </summary>
    public long LastPlanElapsedMicroseconds { get; private set; }

    /// <summary>最近一次在线搜索展开的节点数。</summary>
    public int LastPlanExpandedNodes { get; private set; }

    /// <summary>
    /// **最近一次搜索有没有被预算真的绑住过**（= 它是因为到点才停的）。
    ///
    /// <para>
    /// 它是 <see cref="LastPlanStopReason"/> 的派生读数，单独暴露是因为它的读法容易被读反：
    /// <c>stop=Exhausted</c> 看起来像"搜得很快"，其实它也可能意味着"时钟在这一帧里根本没走"。
    /// 只有 <c>true</c> 才是"预算绑住过"的证据。
    /// </para>
    /// </summary>
    public bool LastPlanBudgetExercised => LastPlanStopReason == PlanSearchStopReason.Deadline;

    /// <summary>
    /// **本桥累计被预算挡下过几次**。
    ///
    /// <para>
    /// <b>为什么这个计数必须存在。</b> 没有它，"预算在正常工作"这句话没有任何证据可挂——
    /// 而它恰好有两种截然不同的成因，读数上完全同形：
    /// ① 问题小，一帧里搜完（正常）；
    /// ② 时钟在一次搜索内部不走，于是 <c>IsExpired</c> 永远为假（缺陷）。
    /// </para>
    /// <para>
    /// 实测的就是第 ② 种：模拟器的 <c>VirtualClock</c> 只在 <c>world.Advance()</c> 时前进，
    /// 也就是**一帧一次**；一次 <c>PlanDeadlineSearch.Run</c> 内部读数恒为常量，
    /// 于是 <c>remaining = budget − 0</c> 永远为正，`Deadline` 这一档**结构上不可达**。
    /// 同一份实测里 <c>--ai-run</c> 墙钟从 13.3s 涨到 20.4s，决策读数逐位不变——
    /// 也就是说那 +53% 换来的是每 250ms 一次的无界搜索，而读数上看不出任何异常。
    /// </para>
    /// <para>
    /// 所以这个计数为 0 时必须被读成"预算从未生效"，**不是**"预算很宽裕"。
    /// 但那句话有一个**前置检查**，不先过它就会把"预算未生效"归错因：
    /// 回路本身不构造时（<see cref="PlannerLoopEnabled"/> 为 <c>false</c>，也就是生产入口的默认情形），
    /// 这个计数同样是 0，而原因是"根本没有搜索在跑"，不是"跑了但预算没绑住它"。
    /// 所以读它的正确顺序是：先看 <see cref="PlannerLoopEnabled"/>，再看
    /// <see cref="PlanAttempts"/>，只有这两者都为正，0 才指向"时钟在一个 <c>Run</c> 内部不走"。
    /// </para>
    /// </summary>
    public int DeadlineStops { get; private set; }

    /// <summary>最近一次推进解出的事件种类；还没推进过或视界内无事件时是 <c>null</c>。</summary>
    public PlanEventKind? LastEventKind { get; private set; }

    /// <summary>最近一次推进解出的事件时刻；没有时是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long LastEventAtMs { get; private set; } = PlannerClock.UnknownMs;

    /// <summary>累计推进次数（诊断用）。</summary>
    public long AdvanceCount { get; private set; }

    /// <summary>
    /// **本帧的规划状态**（诊断用）：它停在当帧观测投影出来的那一格，**不会被推到未来**。
    ///
    /// <para>
    /// 2026-10-30 之前这里存的是"从本帧起点向前推进到下一个事件之后"的推演结果，于是它
    /// 与 <see cref="DeclaredVersions"/>（按投影起点派生）配不上，谁把 <c>State</c> 当 <c>live</c>
    /// 传给执行回路谁就会造出"版本属于起点、状态属于下一步"的错配。
    /// </para>
    /// <para>
    /// 执行回路已按计划 §3.1 ③ 整条摘掉，桥不再把自身权威状态推进到未来，所以现在
    /// <see cref="State"/> 与 <see cref="ProjectedState"/> **逐位相等**，两者只是保留给
    /// 不同读者（前者是"当前状态"，后者强调它来自投影）。"下一个机制边界在哪"改由
    /// <see cref="LastEventAtMs"/> 单独报，不再写回状态。
    /// </para>
    /// </summary>
    public PlannerState State => _state;

    /// <summary>
    /// **本帧投影出来的起点状态**——`DeclaredVersions` 描述的就是它。
    ///
    /// <para>
    /// 现在是**唯一**的规划状态入口（<see cref="State"/> 与它逐位相等，保留是为了不动既有读者）。
    /// 计划 §6 验收 2 要求"真实状态 `NowMs` 等于帧"，判据就读这一格的 <c>NowMs</c>。
    /// </para>
    /// </summary>
    public PlannerState ProjectedState { get; private set; }

    /// <summary>最近一帧投影出的敌人槽位数（含当前目标与焦点目标，按 ObjectId 去重）。</summary>
    public int ProjectedTargetCount => _state.EnemyCount;

    /// <summary>
    /// 累计因为容量已满而**没有**进投影的目标数。
    ///
    /// <para>
    /// 它单独暴露而不是让 `AddTarget` 抛：容量是 <see cref="PlanCapacity.Enemies"/>，
    /// 而一帧最多三个目标（当前 + 两个焦点），正常路径走不到。但"走不到"不等于"不许有读数"——
    /// 一旦有人往投影里加第四个目标，这里会先涨，而不是让帧循环里抛一个
    /// `InvalidOperationException`。
    /// </para>
    /// </summary>
    public long DroppedTargets { get; private set; }

    /// <summary>累计因为容量已满而**没有**进投影的自身状态条数（容量 <see cref="PlanCapacity.SelfStatuses"/>）。</summary>
    public long DroppedSelfStatuses => _droppedSelfStatuses;

    /// <summary>累计因为容量已满而**没有**进投影的在途动作条数（容量 <see cref="PlanCapacity.InFlight"/>）。</summary>
    public long DroppedInFlight => _droppedInFlight;

    /// <summary>
    /// 累计因为容量已满而**没有**进投影的敌人状态条数
    /// （容量 <see cref="PlanCapacity.EnemyStatusesPerEnemy"/>）。
    /// </summary>
    public long DroppedEnemyStatuses => _droppedEnemyStatuses;

    /// <summary>最近一帧投影里**结构上量不到**的字段名（来自 <see cref="BardProjectionMatrix"/>）。</summary>
    public IReadOnlyList<string> ProjectionAbsentFields => BardProjectionMatrix.AbsentFields();

    /// <summary>
    /// 最近一帧投影**这一帧没读到**的字段名（不是"结构上没有"，见 <see cref="ProjectionAbsentFields"/>）。
    ///
    /// <para>
    /// 这份清单是 §5.1"缺口必须可见"的落点。它与 <see cref="ProjectionAbsentFields"/> 分开是
    /// 因为两者的处置完全不同：这里的缺口下一帧可能就补上了（宿主没给、状态还没到期），
    /// 那里的缺口只能靠补帧契约或补写入点消失。
    /// </para>
    /// <para>
    /// **空数组不等于"全知道"。** 它只覆盖这一帧问过的那些字段；结构上量不到的那些
    /// 永远不进这里，而在 <see cref="ProjectionAbsentFields"/> 里。
    /// </para>
    /// </summary>
    public IReadOnlyList<string> ProjectionGaps { get; private set; } = [];

    /// <summary>
    /// **本帧投影对应的版本四元组**——即调用方该拿去当缓存键 / 传给执行回路的那一份。
    ///
    /// <para>
    /// 它由 <see cref="PlanDeclaredVersions"/> 从离散观测事实派生；同一份观测连续投影两次返回相等版本，
    /// 只有世界真的变了（HP、量谱、死亡、敌人集合形状、约束、模型、环境）才动。
    /// <b>不是</b> <see cref="PlannerState.Versions"/>：那个字段每改一次时间就递增一次，
    /// 拿它当缓存键会让缓存永不命中。
    /// </para>
    /// </summary>
    public PlanStateVersions DeclaredVersions { get; private set; }

    /// <summary>
    /// 新一场：生命周期序号全部作废，读数归零。
    ///
    /// <para>
    /// **必须与战斗/rotation 的边界同步调用**。不调的话，上一场的 ObjectId 会带着旧序号
    /// 跨到下一场，而序号正是"旧快照作废"的依据——于是上一场的 DoT 快照会被当成这一场的。
    /// </para>
    /// </summary>
    public void Reset()
    {
        _targets.Reset();
        _versions.Reset();
        _state = default;
        ProjectedState = default;
        DeclaredVersions = default;
        LastEventKind = null;
        LastEventAtMs = PlannerClock.UnknownMs;
        AdvanceCount = 0;
        DroppedTargets = 0;

        // 新一场：缓存必须清空（旧方案的有效性前提已经变了），累计读数重新开始。
        _cache.Clear();
        _lastPlanAttemptMs = long.MinValue;
        LastLoopOutcome = PlanLoopOutcome.NeedsPlan;
        LastLoopReplanReason = PlanReplanReason.ColdStart;
        LastLoopDrill = PlanDrillKind.None;
        LoopStepsExecuted = 0;
        LoopReplanRequests = 0;
        LoopReobserveRequests = 0;
        LoopProvisionalExecutions = 0;
        LoopConclusiveExecutions = 0;
        PlanAttempts = 0;
        EmptyPlanAttempts = 0;
        DeferredReplans = 0;
        PlansAdopted = 0;
        LastPlanScore = float.NaN;
        LastPlanSteps = 0;
        LastPlanIsComplete = false;
        LastPlanStopReason = PlanSearchStopReason.None;
        LastPlanElapsedMicroseconds = 0;
        LastPlanExpandedNodes = 0;
        DeadlineStops = 0;
    }

    /// <summary>
    /// **采用一条方案**：把它写进缓存，于是执行回路与首动作 token 立刻看得见它。
    ///
    /// <para>
    /// 这是桥对外**唯一**的"方案进来"的口子。回路走的是它（<c>RunPlannerLoop</c>），
    /// 将来的 owner 也从这里交方案——两条路必须共用同一处，否则"缓存里有方案但回路看不见"
    /// 这类错位只会在集成时才暴露。
    /// </para>
    /// <para>
    /// 回路与缓存共享同一个 <see cref="PlanReplanCache"/> 实例，所以这里只写缓存一处。
    /// </para>
    /// </summary>
    public void AdoptPlan(in PlanCacheEntry entry) => _cache.Store(entry);

    /// <summary>
    /// **确认一个生命周期身份在当前投影里仍然可用**，并把它的 <c>ObjectId</c> 交给调用方
    /// （计划 §5.2 ⑦）。
    ///
    /// <para>
    /// 首动作 token 带的是 <see cref="PlanTargetId"/>（序号 + ObjectId）。这一步只回答
    /// "这个身份这一帧还在不在、还能不能打"，**不伪造一个 <see cref="BardTarget"/>**：
    /// DoT 剩余与快照倍率只存在于观测层，投影不保存它们，凭投影造出来的 `BardTarget`
    /// 会让"复活后不重上 DoT"那道门读到 0 剩余而失效。
    /// </para>
    /// <para>
    /// <b>必须查投影而不是查帧。</b> 帧上只有裸 <c>ObjectId</c>，没有"这是第几次出现"；
    /// 用帧去匹配等于把"同一个 ObjectId 重生后的新身体"当成旧目标，而那正是生命周期身份
    /// 要防住的事。投影里的 <c>Identity</c> 是同一个发号器的产物，所以两边可以逐字段比。
    /// </para>
    /// </summary>
    /// <param name="identity">要确认的身份。</param>
    /// <param name="objectId">该身份对应的宿主对象 id。</param>
    public bool TryResolveTarget(in PlanTargetId identity, out ulong objectId)
    {
        objectId = 0;
        if (identity.IsNone)
            return false;

        // 属性不能按 `ref` 传（CS8156），所以先落地成局部变量。`Enemies` 是定长数组，
        // 取出来的是引用而不是整份状态的拷贝。
        var enemies = ProjectedState.Enemies;
        for (var index = 0; index < ProjectedState.EnemyCount; index++)
        {
            ref readonly var slot = ref enemies[index];
            if (!slot.IsUsed)
                continue;
            if (slot.Identity.LifecycleOrdinal != identity.LifecycleOrdinal
                || slot.Identity.ObjectId != identity.ObjectId)
            {
                continue;
            }

            if (!slot.IsTargetable)
                return false;

            objectId = slot.Identity.ObjectId;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 把当帧**方案**里的首个动作读成一张首动作 token（计划 §5.2 ①）。
    ///
    /// <para>
    /// 它是那条"唯一链"今天在 `src/` 里唯一真实存在的方案源：token 里的动作、目标与 lane
    /// 全部来自 <see cref="PlanReplanCache"/> 里那条已采用的方案，而不是任何一条 lane 自己的求值。
    /// </para>
    /// <para>
    /// <b>为什么还要判合法性。</b> 方案是上一帧（或更早）产出的；期间目标可能死了、资源可能被
    /// 别的东西花掉、连击可能断了。把这些读数原样当"现在该做的事"，等于把过期方案当成实时意图。
    /// 不合法就不签 token —— 两条 lane 回到各自的判据，那也是改动前的行为。
    /// </para>
    /// <para>
    /// <b>为什么有效期只有一格 GCD。</b> 没有上界时，一个宿主永远拒绝的 oGCD 会让 GCD lane
    /// 永远让路（死锁）；有上界最多让掉一格，之后重新判。这一点与"不靠缓存了几毫秒猜有效"不冲突：
    /// 上界是**协议的一部分**（一次让路的范围），不是一个陈旧度猜测。
    /// </para>
    /// <para>
    /// 返回 <c>false</c>（含"缓存里没有方案"、"方案已越视界"、"首动作不是 lane 动作"）时
    /// <paramref name="token"/> 是 <see cref="PlanFirstIntentToken.None"/>。
    /// </para>
    /// <para>
    /// **返回 <c>false</c> 有两种意思，而调用方拿不到区分**：一种是"没有可用的方案"
    /// （缓存空 / 已越视界 / 首步不属于任何 lane），另一种是"方案说了话，而它说的是等"
    /// （首步是未来推进、首步是一等 `Wait`、或首步动作此刻不合法）。
    /// </para>
    /// <para>
    /// <b>我试过把两者用一个"方案有意见"的标志分开，撤回了。</b> 理由是那些"方案在说等"
    /// 的帧里，lane 用搜索把动作**提前一拍排进宿主队列**是这条 lane 本来的职责：
    /// 实测把它们堵成 `NoDecision` 之后，单场 GCD 从 49 发掉到 38 发、出现 2 次整格空转
    /// （`CombatRunCheck` 报"有 2 次整整一格 GCD 白白过去"）。判据因此留在
    /// "方案覆盖了多少个 GCD 机会"（`PlannerCoverageTests`），而不是"搜索一次都没被问过"。
    /// </para>
    /// </summary>
    /// <param name="nowMs">当帧时刻。</param>
    /// <param name="planVersion">当前计划版本（由持有者维护；token 原样带上它）。</param>
    /// <param name="token">签出的 token。</param>
    public bool TryReadFirstIntent(long nowMs, long planVersion, out PlanFirstIntentToken token)
    {
        token = PlanFirstIntentToken.None;
        if (_cache.Entry is not { } entry)
        {
            return false;
        }
        // **越过视界就不签。**
        //
        // 这一条不能只靠 `IsLegal`：动作本身往往仍然合法（GCD 转好了、资源还在），
        // 于是"方案早就不覆盖这一刻了"这件事在合法性上**完全看不出来**。
        // 症状是首动作被无限期重签，GCD lane 一直让路给一条两秒前的方案——
        // 与"不跨帧沿用"是同一个失效方向，只是入口在视界而不是版本。
        if (PlannerClock.IsKnown(entry.HorizonMs) && nowMs >= entry.HorizonMs)
        {
            return false;
        }

        // 对齐到当帧：游标之前的推进步已经落在过去，它们描述的是历史，不是"现在该做什么"。
        if (entry.AlignTo(nowMs) is not { } aligned)
        {
            return false;
        }

        // **首步是什么就是什么，不穿过推进步去找动作。**
        //
        // 这里原来写的是 `if (step.IsAdvance) continue;` —— 循环越过推进步，把后面的动作
        // 提前签出来。那等于把方案里的"等"擦掉：方案说"先等到 5 900，再打这一发"，
        // 桥却在本帧就签了那一发，于是"等待"这一段在两条 lane 眼里根本不存在，
        // 方案的时间结构只剩动作序列。计划 §3.1 ③ 的原话是"首步是未来推进，输出等待，
        // 不穿过推进找动作"，`continue` 正是它禁止的那个形状。
        //
        // `AlignTo` 已经跳过所有**落在过去**的推进步，所以走到这里的推进步一定在未来：
        // 在它到期之前，方案说的事还没轮到，这一帧就是不签（lane 回到各自的判据，等于等待）。
        var step = aligned.Steps[aligned.StepIndex];
        if (step.IsAdvance)
        {
            // **"方案说等"与"没有方案"在这里是同一个 `false`，试过分开了，撤回了。**
            //
            // 我曾加过一个 `PlanHoldsAnOpinion` 标志，把这一支（以及下面的一等 `Wait` 支）
            // 标成"方案在说等"，让 lane 据此不问搜索回退。读数很好看：600 帧 / 60 秒里
            // 回退从 120 次降到 24 次，方案交出的 GCD 一发不少（24 发）。
            //
            // 但它把整格 GCD 打空了。那 120 次里相当一部分不是噪声：它们发生在 GCD 就绪
            // **之前**约 500 ms 的队列窗口里，作用是把动作**提前排进宿主队列**（会在
            // 2 500 ms 边界上落地），不是替方案改主意。堵死之后单场 GCD 从 49 发掉到 38 发、
            // 相邻间隔出现 3 000 ms 的空档（`CombatRunCheck` 报"有 2 次整整一格 GCD 白白过去"）。
            // 详见 `docs/ai-acr/negative-results.md` §31。
            //
            // ⇒ 覆盖率判据是"每个 GCD 机会都由方案交出"（`PlannerCoverageTests`，实测 24/24），
            // **不是**"搜索一次都没被问过"。回退留着，它做的是另一件事。
            return false;
        }

        var action = step.Action;
        if (!action.HasAction)
        {
            // 一等动作 `Wait` 与推进步同理：方案在说"这一拍先不做动作"。与推进步一样，
            // 这里也**不**往 lane 传"别问搜索"的信号——上面 §31 记录的就是那样做的代价。
            return false;
        }

        PlanIntentLane lane;
        switch (action.Kind)
        {
            case PlanActionKind.Gcd:
                lane = PlanIntentLane.Gcd;
                break;
            case PlanActionKind.Ogcd:
                lane = PlanIntentLane.Ogcd;
                break;
            // 物品/药水/等待都不是两条 lane 职责内的动作：没有归属就不签 token，
            // 而不是硬塞进某一条 lane（那会让那条 lane 去交一个它不会交的动作）。
            default:
                return false;
        }

        // **这里没有一个"方案在说等"的标志 —— 这是有意的取舍，不是漏了。**
        //
        // 方案点名了动作、而 `IsLegal` 说不合法，有两种完全不同的原因，而 `IsLegal` 分不开：
        //   ① 这一发该等（GCD 没转好、资源不够）——拿搜索顶上就是替方案改主意；
        //   ② 这个动作 id 包根本不认识、或方案点名了一个不存在的目标身份——这时**必须**
        //      回退到搜索，那是计划 §6 验收 3 点名要保留的行为
        //      （`AnActionIdThePackageDoesNotKnowFallsBackToTheSearch` 与
        //      `APlanNamingATargetThatDoesNotExistIsNeverSigned` 两条钉着它）。
        // 我试过用"动作在表里 + 目标活着"把它们分开，实测**分不开**：夹具里方案点的是
        // `16495`、目标 `7/1` 也在敌人表里，`IsLegal` 照样判假（别的原因），于是
        // `TheGcdLaneDoesNotYieldToAGcdFirstIntent` 从 `Execute` 变成 `NoDecision`。
        // 猜错的代价是把 ② 闷死，那会让"训练侧试了新人形"整条路静默失效——比多问几次搜索严重。
        // 而"把 ① 也算成等"的代价已经量过：整格空转 2 次、GCD 从 49 掉到 38。
        // 两头都不划算 ⇒ 所以这里干脆不猜，`false` 就只是 `false`。
        if (!_kernel.IsLegal(ProjectedState, action, out _))
            return false;

        token = new PlanFirstIntentToken(
            action.ActionId,
            lane,
            nowMs,
            nowMs + ProjectedState.GcdDurationMs,
            action.Target.Enemy,
            planVersion,
            nowMs);
        return true;
    }

    /// <summary>
    /// **记下"首动作已经交出去了"**，于是下一帧不再从同一格重签。
    ///
    /// <para>
    /// 首动作 token 回答的是"这一帧该由哪条 lane 交出哪一个动作"。它说"哪一个"就隐含
    /// "交出去之后这一步就过去了"——否则同一条方案会在它的**整个视界**里每帧重签同一发。
    /// 视界通常是两秒（三到四发 GCD），症状是"方案说先补伶仃、结果连补三次"。
    /// </para>
    /// <para>
    /// 今天这条路径只在 <c>Own</c> 分支命中时被调用（<see cref="BardResolver"/>）。**没有它
    /// 也能跑**，因为视界到点会整体换方案；那正是这个缺陷此前没被发现的原因——它被
    /// "视界很短"掩盖着，一旦有人把视界放长（或者方案里有多步）就立刻露出。
    /// </para>
    /// <para>
    /// 只推进一格而不是清空：方案里剩下的步仍然要按顺序交出去。推进到末尾之后
    /// <see cref="PlanCacheEntry.AlignTo"/> 会返回 null，取首动作自然变成"没有"。
    /// </para>
    /// </summary>
    public void ConsumeFirstIntent()
    {
        if (_cache.Entry is not { } entry)
            return;

        _cache.Store(entry.AdvanceCursor());
    }

    /// <summary>
    /// **本帧决策面：把当帧观测投影成规划起点，然后做一次有预算搜索。**
    ///
    /// <para>
    /// 名字里的"advance"是历史遗留。这条路径**不再把权威状态推进到未来**（计划 §3.1 ③）：
    /// 推进只发生在搜索内部，用来展开候选；桥自己留着的状态就是本帧的投影，
    /// 于是 `_state.NowMs == frame.Header.SampledAtMs` 这条恒等式成立，方案的有效性也不再
    /// 依赖"上一帧留下的绝对时刻"。
    /// </para>
    /// <para>
    /// 2026-10-30 之前这里是 `RunPlannerLoop` + `AdvanceToNextEvent` 两段：回路在真实宿主提交
    /// 之前就 `Apply` 方案并推进游标，而 `AdvanceToNextEvent` 又把结果状态当作下一帧的起点。
    /// 那条路的失效方式已在 `RunPlannerLoop` 的注释里记着（每帧重新投影与方案跨帧存活互斥），
    /// 处置是**把回路整条从生产路径摘掉**，不是给它找一个新的接线位置。
    /// </para>
    /// </summary>
    public void AdvanceThroughOneEvent(BardObservation observation, ICombatFrame frame)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(frame);

        var now = frame.Header.SampledAtMs;
        var horizonMs = now + EventHorizonMs;
        _state = Project(observation, frame, horizonMs);
        ProjectedState = _state;
        AdvanceCount++;

        // 版本派生必须在**投影之后**：它描述的是本帧投影出的起点。
        DeclaredVersions = _versions.Next(_kernel, in _state);

        // 本帧唯一的搜索。需要不需要算由触发器回答（版本变了 / 方案不适用 / 周期刷新），
        // 而"要不要算"与"算出来用哪条"都在 `RunPlannerLoop` 里。
        RunPlannerLoop(now);

        // 视界内的下一个事件只是**读数**：它说明"如果照当前状态走下去，下一件会发生的事是
        // 什么、在什么时候"，不写回 `_state`。推进是搜索内部的事，不是桥的权威状态。
        if (!_kernel.AdvanceToNextEvent(_state, horizonMs, out _, out var atMs))
        {
            LastEventKind = null;
            LastEventAtMs = PlannerClock.UnknownMs;
            return;
        }

        LastEventKind = atMs.Kind;
        LastEventAtMs = atMs.DueAtMs;
    }

    /// <summary>
    /// 把当帧观测投影成规划起点状态。
    ///
    /// <para>
    /// **这个投影放在包内，不放在共享内核里**：内核（`AEAssist.ACR.Shared/Planning/`）
    /// 被链接进 `Planner.Tests` 与 `Planner.Cli`，而那两个工程**不引用** `AEAssist.ACR.BardAI`
    /// ——在内核里写 `BardObservation` 会让它们编译不过。这是真实的跨层约束，不是风格问题。
    /// </para>
    /// <para>
    /// **只投影观测层真的有的量。** 观测层给不出的留未知，由 `PlannerState` 的既有语义
    /// 保守处理——不在这里编默认值。把"我不知道"写成"是 0"会让所有依赖它的动作
    /// 判成合法或非法，而两种结果都没有可见症状。
    /// </para>
    /// </summary>
    private PlannerState Project(BardObservation observation, ICombatFrame frame, long horizonMs)
    {
        // **起点是 `EmptyUnknown`，不是 `CreateStart`。**
        //
        // `CreateStart` 是训练/教师夹具的起点：满层复唱、满资源、量谱写 11 个"已知的 0"、
        // `CombatEndMs` 取构造视界。那些假设对离线标签成立（"这一场从头开始"），
        // 对生产帧是**编造**：玩家可能正在冷却、正在读条、量谱可能根本读不到。
        // 计划 §5.1 的原话就是"不得从 `CreateStart()` 带出满 CD、满资源、预设歌或完整状态时长"。
        _gaps.Clear();
        var state = _kernel.EmptyUnknown();
        var facts = observation.State;

        state.NowMs = facts.NowMs;

        // **`CombatEndMs` 保持 `UnknownMs`：视界不是战斗终点**（计划 §6.2 ①）。
        // 终点未知时的编码就是"未知"，不是"h"。把 h 写进来会让 `TerminalValue` 在视界处
        // 返回 0，于是"叶子价值没估"从读数上整个消失。
        // 真正需要"在 h 处收住"的地方（搜索打分）由 `PlanScoringWindow` 显式裁剪并报 `IsTruncated`。
        ProjectHealth(ref state, in facts);
        ProjectDurations(frame, ref state);
        ProjectSelf(frame, ref state, in facts);
        ProjectGauge(ref state, frame);
        ProjectRecastGroups(frame, ref state);
        ProjectInFlight(frame, ref state);
        ProjectGaps(frame);
        ProjectTargets(frame, ref state, in facts);
        ProjectionGaps = _gaps.ToArray();

        return state;
    }

    /// <summary>
    /// **血量与死亡**：观测层只给**百分比**，所以按 100 缩放成自洽的相对量。
    ///
    /// <para>
    /// 机制判据（"会不会死"）只用比例，所以这个换算不引入误差；但它**不能**当真实 HP
    /// 用在伤害计算上——那属于 P3 的伤害模型，不在这里。
    /// </para>
    /// <para>
    /// 读不到百分比时**留 0 并且不假装满血**：`state.Hp = 0` 在机制判据里就是"一个打就死"，
    /// 那是保守方向；写 100 会让"会不会死"这个判据永远说不会。
    /// </para>
    /// </summary>
    private void ProjectHealth(ref PlannerState state, in BardState facts)
    {
        state.MaxHp = 100;
        state.Hp = facts.IsDead ? 0u : (uint)Math.Clamp(facts.PlayerHpPercent, 0, 100);
        state.IsDead = facts.IsDead;
    }

    /// <summary>
    /// GCD 剩余、动画锁、读条：**读得到就照搬，读不到留 `UnknownMs`**。
    ///
    /// <para>
    /// 这里最关键的一条是"读不到 ≠ 0"。`UnknownMs` 在 `IsLegal` 里会让 GCD lane 拒绝起手
    /// （不知道能不能按就先不按），而 0 会让它立刻放行——后者等于在观测缺失时连打两个 GCD。
    /// 旧的 `BardObservation` 把 `window.GcdRemainingMs ?? 0` 记进 `BardState`，
    /// 于是"窗口没给"与"GCD 已就绪"在投影里无法区分；本方法因此直接读帧，
    /// 不看那个已经丢掉可空性的读数。
    /// </para>
    /// </summary>
    private static void ProjectDurations(ICombatFrame frame, ref PlannerState state)
    {
        var window = frame.ExecutionWindow;
        // 读不到时**同时**写未知哨兵与未知位。只写哨兵不够：`IsGcdReady` 是
        // `GcdRemainingMs <= 0`，而哨兵是 `long.MinValue`，于是"读不到"会被读成
        // "已经就绪"——正好是 §5.1 禁止的缺值归一。数值留哨兵是为了让漏判未知的
        // 代码一眼算出离谱数，位是为了让真正的判定拿得到真相。
        if (window.GcdRemainingMs is { } gcdRemaining)
        {
            state.GcdRemainingMs = Math.Max(0, gcdRemaining);
            state.GcdRemainingUnknown = false;
        }
        else
        {
            state.GcdRemainingMs = PlannerClock.UnknownMs;
            state.GcdRemainingUnknown = true;
        }

        if (window.AnimationLockRemainingMs is { } animationLock)
        {
            state.AnimationLockRemainingMs = Math.Max(0, animationLock);
            state.AnimationLockUnknown = false;
        }
        else
        {
            state.AnimationLockRemainingMs = PlannerClock.UnknownMs;
            state.AnimationLockUnknown = true;
        }

        // GCD 单槽时长：帧报了就用帧的（技能速度会改它），没报**保留** `EmptyUnknown` 给的
        // 模型常数。这里与上面两项不同——那一项读不到必须留未知，因为"能不能按"取决于它；
        // 而单槽时长只影响"按了以后多久能再按"的估值，用模型常数是**有意的保守近似**，
        // 不是把缺失读成 0。所以它没有未知位，矩阵里标 `Derived`。
        if (window.GcdDurationMs is { } gcdDuration && gcdDuration > 0)
            state.GcdDurationMs = gcdDuration;

        // 读条：`IsCasting` 为真且两个字段都可读才填；否则按"没在读条"填 0。
        // 这里 0 是**正确的**已知值（不是缺省值）：玩家没有读条是绝大多数帧的常态，
        // 而 `CastRemainingMs = 0` 在 `IsLegal` 里就是"没有读条挡着"。
        var casting = frame.Player.IsCasting == true;
        state.CastActionId = casting ? (int)(frame.Player.CastActionId ?? 0u) : 0;
        state.CastRemainingMs = casting ? Math.Max(0, frame.Player.CastRemainingMs ?? 0) : 0;
        state.CastInterruptible = false;
    }

    /// <summary>
    /// **自身状态表**：帧里挂在玩家身上的每一条都进 `SelfStatuses`。
    ///
    /// <para>
    /// 旧投影一条都不填，于是 `BardMechanics` 的所有 proc 前提（鹰眼、弹幕、爆破箭、
    /// 共鸣箭、返场余音）在推演里恒为"没有"，那些动作在搜索域里**结构上不可达**。
    /// 那不是"少了一点精度"，是搜索域缺一整块。
    /// </para>
    /// <para>
    /// 到期未知的状态**不填**而不是填一个 0：`PlanStatusSlot.IsActiveAt` 本来就对未知到期返回
    /// false，填一条未知到期的反而会占掉一个槽位（容量 16）并把真正已知的挤出去。
    /// </para>
    /// </summary>
    private void ProjectSelf(ICombatFrame frame, ref PlannerState state, in BardState facts)
    {
        var playerId = frame.Player.ObjectId;
        if (playerId == 0)
            return;

        foreach (var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId != playerId || status.StatusId == 0)
                continue;
            if (state.SelfStatusCount >= PlanCapacity.SelfStatuses)
            {
                _droppedSelfStatuses++;
                continue;
            }

            state.SelfStatuses[state.SelfStatusCount++] = new PlanStatusSlot
            {
                StatusId = status.StatusId,
                ExpiresAtMs = status.RemainingMs is { } remaining
                    ? facts.NowMs + Math.Max(0, remaining)
                    : PlannerClock.UnknownMs,
                Stacks = status.Stacks ?? 0,
                SourceObjectId = status.SourceObjectId ?? 0,
                CanDispel = status.CanDispel == true,
                Stamp = PlanFactStamp.Observed,
                // 自身状态上没有"跳伤倍率"这回事：它是敌人的 DoT 才有的面板读数。
                // 锁定它只会给一条与伤害无关的 slot 编一个不存在的数，保持未锁定。
                DotSnapshot = PlanDotSnapshot.Unlocked
            };
        }
    }

    /// <summary>
    /// **量谱**：只在帧真的给了量谱时填，读不到时**一个字段都不进表**。
    ///
    /// <para>
    /// 这与 `CreateStart` 的"写 11 个已知的 0"是两种不同的断言：
    /// 写 0 = "我知道它现在是 0"；不进表 = "我不知道"。`TryGetGauge` 返回 false
    /// 会让依赖它的动作判不合法，而填 0 会让"没在唱歌"这个结论凭空成立。
    /// </para>
    /// <para>
    /// 帧契约的 `BardGauge` 只有 `ActiveSong / SongRemainingMs / Repertoire / SoulVoice /
    /// Coda1..3 + LastSong`，**没有 Muse/Ethos 与 GlobalProcTicks**，所以那两行在
    /// <see cref="BardProjectionMatrix"/> 里标 `Absent`——不是这一帧没读到，是结构上没有。
    /// </para>
    /// </summary>
    private void ProjectGauge(ref PlannerState state, ICombatFrame frame)
    {
        if (frame.JobGauge?.Bard is not { } gauge)
        {
            _gaps.Add(BardProjectionMatrix.ActiveSong);
            return;
        }

        SetGauge(ref state, PlanGaugeField.ActiveSong, (int)gauge.ActiveSong);
        SetGauge(ref state, PlanGaugeField.SongRemainingMs, (int)Math.Max(0, gauge.SongRemainingMs));
        SetGauge(ref state, PlanGaugeField.Repertoire, gauge.Repertoire);
        SetGauge(ref state, PlanGaugeField.SoulVoice, gauge.SoulVoice);

        // 尾声按**种类**填，不按槽位顺序填。
        //
        // 两侧的分组维度不一样：内核的 `CodaMage/CodaArmy/CodaWanderer` 是**三种尾声各一位**，
        // 而帧的 `Coda1/2/3` 是**三个槽**（谁先拿到谁占前面）——`FrameQuery.CodaCount` 数的就是
        // "三个槽里有几个非 None"，与槽号无关。所以 `Coda2 == Mage` 时那个 Mage 必须落到
        // `CodaMage`，按位置写成 `CodaArmy = (Coda2 == Army ? 1 : 0)` 会把它**整个丢掉**，
        // 而丢掉的后果是尾声计数少一：`RadiantFinale` 的层数与 `Apex Arrow` 的门都跟着错，
        // 读数上只表现为"那两发偶尔不合法"。
        var hasMage = gauge.Coda1 == BardCoda.Mage || gauge.Coda2 == BardCoda.Mage || gauge.Coda3 == BardCoda.Mage;
        var hasArmy = gauge.Coda1 == BardCoda.Army || gauge.Coda2 == BardCoda.Army || gauge.Coda3 == BardCoda.Army;
        var hasWanderer = gauge.Coda1 == BardCoda.Wanderer
            || gauge.Coda2 == BardCoda.Wanderer
            || gauge.Coda3 == BardCoda.Wanderer;
        SetGauge(ref state, PlanGaugeField.CodaMage, hasMage ? 1 : 0);
        SetGauge(ref state, PlanGaugeField.CodaArmy, hasArmy ? 1 : 0);
        SetGauge(ref state, PlanGaugeField.CodaWanderer, hasWanderer ? 1 : 0);
    }

    /// <summary>
    /// **复唱组层数**：按帧的动作状态表逐组填真实充能。
    ///
    /// <para>
    /// 这条是 §5.1 最直接的落点。`EmptyUnknown` 给所有组 0 层（"不知道还有没有层"），
    /// 而 0 层会让**所有带复唱的动作用不了**——搜索域只剩等待。所以必须逐组问一遍：
    /// </para>
    /// <list type="bullet">
    /// <item><description>帧的动作条目带 `RecastGroup` 且 `CurrentCharges` 可读 ⇒ 按组号填层数，
    /// 并用 `NextChargeRemainingMs` 推下一层到期；</description></item>
    /// <item><description>读不到 ⇒ 该组保持 0 层 + `Unknown` 戳。**这是有意的**：
    /// 不知道有没有层就别按，比少按一次糟得多（计划 §5.1 的"决定合法性的未知 ⇒ 不提交"）。</description></item>
    /// </list>
    /// <para>
    /// 同一组有多条动作条目时取**最大层数**：失血箭一族三个动作共享组 9，
    /// 任意一条报出的层数都是同一个数的读数，而它们之间可能只回填了一部分。
    /// 取最大而不是"第一条"是为了不因为表序就丢掉信息。
    /// </para>
    /// </summary>
    private void ProjectRecastGroups(ICombatFrame frame, ref PlannerState state)
    {
        var states = frame.ActionStates.Span;
        if (states.IsEmpty)
            return;

        foreach (var action in states)
        {
            if (action.CurrentCharges is not { } current)
                continue;
            if (GroupKeyOf(in action) is not { } groupKey)
                continue;

            for (var slot = 0; slot < state.RecastGroupCount; slot++)
            {
                ref var group = ref state.RecastGroups[slot];
                if (group.GroupKey != groupKey)
                    continue;

                // 同一组可能有多条动作条目（失血箭一族共享组 9），取**最大层数**：
                // 任意一条报的都是同一个数的读数，取最大是为了不因为表序就丢掉信息。
                //
                // **判据不能只写 `current > group.Charges`。** 起点 `EmptyUnknown` 把每组置成
                // 0 层 + `Unknown` 戳，而"0 层正在转"的组观测到的层数也是 0——`0 > 0` 为假，
                // 于是那个组**一次都不会被写**：层数永远 0、`NextChargeAtMs` 永远是 `UnknownMs`。
                // 后果分两段：`IsLegal` 认为那条 oGCD 永远不合法（它一次都不会被排进方案），
                // 而 `BardMechanics` 的 `ChargeRestored` 又靠这个时刻排序、`IsKnown` 为假就
                // `continue`——于是方案的时间轴上**根本没有这些 oGCD 的就绪时刻**。
                // 实测（oGCD 插槽帧、41 个复唱组）：880 次组观测里 506 次是这种
                // "0 层 + Unknown"，覆盖 16 个组；修好后是 195 次、5 个组，而"已知到期时刻"
                // 的观测从 10 次升到 307 次——**状态终于带上了 oGCD 的恢复时刻**。
                // 注意：这一条**没能**把 oGCD 覆盖率推上去（probe 读数 handed 22 → 21），
                // 它修的是"状态里那一格是不是未知"，不是"方案会不会去用它"。
                // 所以判据是"这一组本帧还没被观测过"或"层数更高"，不是"层数更高"。
                if (current > group.Charges || group.Stamp != PlanFactStamp.Observed)
                {
                    var perCharge = action.CooldownDurationMs is > 0 and var duration
                        ? Math.Max(group.PerChargeMs, duration)
                        : group.PerChargeMs;
                    group.Charges = current;
                    group.NextChargeAtMs = action.NextChargeRemainingMs is { } next && next > 0
                        ? state.NowMs + next
                        : current >= group.MaxCharges
                            ? PlannerClock.UnknownMs
                            : state.NowMs + perCharge;
                    group.Stamp = PlanFactStamp.Observed;
                }

                break;
            }
        }
    }

    /// <summary>
    /// 把帧里的一个动作状态归到内核的复唱组键。
    ///
    /// <para>
    /// **必须按动作 id 查事实表，不能拿帧里的 `RecastGroup` 直接比。** 那个字段是游戏自己的
    /// 冷却组下标，而内核的组键是 <see cref="BardActionTable.GroupKeyOf"/> 派生的：GCD/失血箭族
    /// 两档（57/9）碰巧同值，但**独占动作在内核里是 `100 + 动作 id`**，游戏侧报的是 -1/0。
    /// 直接比的结果是所有独占组永远填不上——而那些组正是一大半 oGCD 的复唱，读数上
    /// 只表现为"那些动作从来不合法"，很难归因。
    /// </para>
    /// </summary>
    private static int? GroupKeyOf(in ActionStateSnapshot action)
    {
        if (action.CanonicalId == 0)
            return null;
        return BardActionTable.Find((int)action.CanonicalId) is { } spec
            ? BardActionTable.GroupKeyOf(spec)
            : null;
    }

    /// <summary>
    /// **在途动作**：从执行历史里取还没定论的那些，按 `AttemptId` 折叠成一条。
    ///
    /// <para>
    /// 计划 §5.5 的第一条要求：`BardObservation` 直接数 `Submitted` 是**追加式历史的误读**
    /// ——同一个 attempt 后面还会追加 `Confirmed`/`Rejected`，旧的那条 `Submitted` 并不会消失。
    /// 所以这里按 `AttemptId` 归并，**取终态**：有 `Confirmed`/`Rejected`/`TimedOut`
    /// 就不再是"在途"，只有真正没定论的才进表。
    /// </para>
    /// <para>
    /// 没有任何 id 的条目（宿主没给 `AttemptId`）按 `(ActionId, OccurredAtMs)` 也归不了，
    /// 只能逐条看待：它们各自进表，宁可多条也不许把两条不同的提交合并成一条。
    /// </para>
    /// </summary>
    private void ProjectInFlight(ICombatFrame frame, ref PlannerState state)
    {
        var history = frame.ExecutionHistory;
        var entries = history.Entries.Span;
        if (entries.IsEmpty)
            return;

        // `CutoffMs > 0` 表示历史被截断过：表里看到的"没有在途"不等于"真的没有"。
        // 这个缺口由 `ProjectionGaps` 单独记，这里不做补偿性猜测。
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry.State != ExecutionHistoryState.Submitted)
                continue;

            // 同一个 attempt 的后续条目会覆盖前面的：后出现的更接近终态。
            var settled = false;
            for (var later = index + 1; later < entries.Length; later++)
            {
                var next = entries[later];
                if (next.AttemptId != entry.AttemptId)
                    continue;
                if (next.State is ExecutionHistoryState.Confirmed
                    or ExecutionHistoryState.Rejected
                    or ExecutionHistoryState.Cancelled
                    or ExecutionHistoryState.TimedOut)
                {
                    settled = true;
                    break;
                }
            }

            if (settled)
                continue;

            if (state.InFlightCount >= PlanCapacity.InFlight)
            {
                _droppedInFlight++;
                break;
            }

            state.InFlight[state.InFlightCount++] = new PlanInFlightEntry
            {
                Action = PlanAction.Wait(entry.EffectiveAtMs),
                AttemptId = entry.AttemptId.Sequence,
                SubmittedAtMs = entry.OccurredAtMs,
                EffectiveAtMs = entry.EffectiveAtMs,
                // **在途项上这个字段恒未知**——见 `PlanInFlightEntry.ObservedConfirmedAtMs`
                // 的 P2 评审 N2 裁决：有确认记录 ⇒ 已结算 ⇒ 不在在途表里。
                ObservedConfirmedAtMs = PlannerClock.UnknownMs,
                State = PlanInFlightState.Submitted
            };
        }
    }

    /// <summary>
    /// **把这一帧的"没读到"记成缺口**（§5.1 最后一句"history gap 可见"）。
    ///
    /// <para>
    /// 只记**会因为缺它而改变决策**的那几项。把所有可空字段都记一遍的后果是清单永远非空、
    /// 于是没有人再看它——一份总是报警的清单与没有清单等价。
    /// </para>
    /// </summary>
    private void ProjectGaps(ICombatFrame frame)
    {
        var window = frame.ExecutionWindow;
        if (window.GcdRemainingMs is null)
            _gaps.Add(BardProjectionMatrix.GcdRemainingMs);
        if (window.AnimationLockRemainingMs is null)
            _gaps.Add(BardProjectionMatrix.AnimationLockRemainingMs);

        // 执行历史被截断：表里"没有在途"不等于"真的没有"。
        if (frame.ExecutionHistory.CutoffMs > 0)
            _gaps.Add(BardProjectionMatrix.HistoryCutoffMs);

        // 事件源丢过事件：与上一项同理，但成因不同（宿主丢批 vs 本地剪枝），分开记。
        if (frame.Events.Loss.Kind != EventLossKind.Complete)
            _gaps.Add(BardProjectionMatrix.HistoryCutoffMs + ":event-loss");

        // 帧头没有会话号 ⇒ 无法证明"同一个 ObjectId 是同一场里的那个"。
        if (frame.Header.RuntimeSessionId == 0)
            _gaps.Add(BardProjectionMatrix.SessionEpoch);
    }

    private void ProjectTargets(ICombatFrame frame, ref PlannerState state, in BardState facts)
    {
        // 属性/字段不能直接按 `in` 传给方法（CS8156），所以先落地成局部变量。
        // 这不复制整个 BardState —— `BardTarget` 本身很小，且投影本来就要读它们。
        var current = facts.CurrentTarget;
        var focusA = facts.FocusTargetA;
        var focusB = facts.FocusTargetB;

        _targets.BeginFrame();
        AddTarget(frame, ref state, in current, facts.NowMs);
        AddTarget(frame, ref state, in focusA, facts.NowMs);
        AddTarget(frame, ref state, in focusB, facts.NowMs);
        _targets.EndFrame();
    }

    private void AddTarget(ICombatFrame frame, ref PlannerState state, in BardTarget target, long nowMs)
    {
        if (!target.IsValid)
            return;

        // 当前目标与焦点目标可以是同一个；同一个 ObjectId 只占一个槽位。
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].Identity.ObjectId == target.ObjectId)
                return;
        }

        if (state.EnemyCount >= PlanCapacity.Enemies)
        {
            DroppedTargets++;
            return;
        }

        // `AddTarget` 会按"观测到的满血"填默认值；下面随即用真实观测覆盖它。
        // 复用它是为了把身份发号、容量检查与 Stamp 三件事留在**一处**，
        // 而不是在包里再抄一份槽位构造。
        BardPlanningKernel.AddTarget(ref state, _targets.Observe(target.ObjectId));

        var slot = state.Enemies[state.EnemyCount - 1];
        slot.IsTargetable = target.IsTargetable;

        if (target.HpPercent is { } percent)
        {
            // 与自身 HP 同一口径：0..100 的相对量（观测层给的就是百分比）。
            // 不能把它当真实 HP 去算伤害——那属于 P3 的伤害模型。
            slot.Hp = (uint)Math.Clamp(percent, 0, 100);
            slot.MaxHp = 100;
            slot.HasKnownHp = true;
        }
        else
        {
            // 观测层读不到血量：**留未知**，不写 0 也不留 `AddTarget` 的"满血"默认值。
            // 后者更糟：它让"读不到"看起来像"满血"，而那份默认值会进 `ValueEquals` 与缓存键。
            slot.Hp = 0;
            slot.MaxHp = 0;
            slot.HasKnownHp = false;
        }

        // **距离未知时必须显式写 -1，不能留给结构体默认值。**
        // 评审实测指出：`AddTarget` 只填身份/HP/可打性/Stamp，`DistanceMilliYalms` 留在
        // 结构体零值 0——那不是"未知"（-1），而是"贴着玩家"这个肯定性事实。
        // 今天 `IsLegal` 对 0 与 -1 的行为相同（都放过），所以决策不变；
        // 但状态里记着的事实是错的，而下一个读它的人没有理由怀疑。
        slot.DistanceMilliYalms = target.DistanceYalms is { } distance
            ? (int)Math.Round(distance * 1000f, MidpointRounding.AwayFromZero)
            : -1;

        // 碰撞箱半径观测层没有 ⇒ 显式 -1。`IsLegal` 今天根本不读它，
        // 但"没读过"不是"可以填 0"的理由：填 0 等于声明这个目标没有碰撞箱。
        slot.HitboxRadiusMilliYalms = -1;

        ProjectEnemyStatuses(frame, ref slot, target.ObjectId, nowMs, in target);

        state.Enemies[state.EnemyCount - 1] = slot;
    }

    /// <summary>
    /// **敌人身上挂着的状态**（两条 DoT 与任何别的 debuff）逐条进这个槽位的状态表。
    ///
    /// <para>
    /// 这是 `BardProjectionMatrix.EnemyDots` 那一行的落点。旧投影一张敌人状态表都不填，
    /// 后果与"自身状态一条不填"同形但更隐蔽：`BardMechanics` 的 `RefreshOnly` 前提
    /// （"目标身上已经有这条状态才刷新"）在推演里恒为假，于是"刷 DoT"这条路径
    /// **结构上不在搜索域里**，而搜索仍然能交出一份看起来完整的方案。
    /// </para>
    /// <para>
    /// 只收**玩家施加的**那几条：`StatusSnapshot.SourceObjectId` 等于玩家才进表。
    /// 别人打的 DoT 不是诗人的资源，把它们算进"已经有这条状态"会让刷新判断凭空成立。
    /// 来源读不到（null）时**也收**——那是"不知道谁挂的"，比"当作不是自己挂的"更保守：
    /// 后者会把一条真实存在、可能正是自己挂的 DoT 判成不存在，于是重复施加。
    /// </para>
    /// <para>
    /// 到期读不到的状态**不填**：`PlanStatusSlot.IsActiveAt` 对未知到期本来就返回 false，
    /// 填进去只会占掉一个槽位（每敌容量 8）并把真正已知的挤出去。
    /// </para>
    /// </summary>
    private void ProjectEnemyStatuses(
        ICombatFrame frame, ref PlanEnemySlot slot, ulong objectId, long nowMs, in BardTarget target)
    {
        var playerId = frame.Player.ObjectId;
        var count = 0;
        foreach (var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId != objectId || status.StatusId == 0)
                continue;
            // 玩家自己挂的才算；来源未知（null）时按"可能是玩家挂的"收下。
            if (status.SourceObjectId is { } source && source != playerId)
                continue;
            if (status.RemainingMs is not { } remaining)
                continue;
            if (count >= PlanCapacity.EnemyStatusesPerEnemy)
            {
                _droppedEnemyStatuses++;
                break;
            }

            slot.Statuses[count++] = new PlanStatusSlot
            {
                StatusId = status.StatusId,
                ExpiresAtMs = nowMs + Math.Max(0, remaining),
                Stacks = status.Stacks ?? 0,
                SourceObjectId = status.SourceObjectId ?? 0,
                CanDispel = status.CanDispel == true,
                Stamp = PlanFactStamp.Observed,
                // **DoT 槽位必须带锁定快照，否则整条规划链读不出分数。**
                //
                // 原来这里写 `Unlocked`，注释说"观测层不报面板数"——那是**过时的**：
                // 观测层从 W1 起就有 `CausticSnapshotMultiplier`/`StormSnapshotMultiplier`
                // （`BardSessionMemory.ProjectDotSnapshots` 在每次刷新时重拍，
                // 值来自 `BardDamageModel.CurrentMultiplier`，即"施加那一刻的面板"）。
                //
                // 后果不是"少一点精度"，而是**搜索交不出方案**：`BardRewardModel.TryResolveTickWindow`
                // 对 `DamageMultiplierMilli == UnknownMilli` 返回 false ⇒ `DotSlotValueOver` 返回 NaN
                // ⇒ `PassiveValueOver`/`TransitionReward` 返回 NaN ⇒ 每条含"等待"或推进的边都读不出分
                // ⇒ `ScoreOfSteps` 返回 NaN ⇒ 贪心播种的 incumbent 被丢掉 ⇒ `HasPlan` 恒假。
                // 实测（800µs 生产预算、暖机后 600 帧）：`PlanAttempts=122`、`PlansAdopted=0`，
                // 而把预算放宽只是让别的路径偶尔侥幸交出一条（`adopted=13` 仍靠退化的 0 分方案）。
                DotSnapshot = LockDotSnapshot(status.StatusId, nowMs, in target)
            };
        }
    }

    /// <summary>
    /// 给一条敌人状态拍 DoT 快照：**只认诗人那两条 DoT**，其余状态保持未锁定。
    ///
    /// <para>
    /// 非 DoT 状态留 <see cref="PlanDotSnapshot.Unlocked"/> 是刻意的：那表示"这个状态不跳伤害"，
    /// 而"这是 DoT 但面板读不到"是另一回事。后者在今天不该出现——面板倍率由观测层逐帧给出。
    /// </para>
    /// <para>
    /// 暴击/直击发动率在这里填 <see cref="PlanDotSnapshot.UnknownMilli"/>：观测层没有这三项，
    /// 而填 0 就是"这一跳永远不暴击"，是一个会被当成读数的默认值。伤害倍率是**唯一**可读的那项，
    /// 也正是 <see cref="BardRewardModel.TryResolveTickWindow"/> 判断"这条 DoT 能不能算"的那项。
    /// </para>
    /// </summary>
    private static PlanDotSnapshot LockDotSnapshot(uint statusId, long nowMs, in BardTarget target)
    {
        if (statusId != BardStatusIds.CausticBite && statusId != BardStatusIds.Stormbite)
            return PlanDotSnapshot.Unlocked;

        var multiplier = statusId == BardStatusIds.CausticBite
            ? target.CausticSnapshotMultiplier
            : target.StormSnapshotMultiplier;

        // 倍率不是有限正数（NaN / 0 / 负数）⇒ 观测层这本就没读到，保持未锁定。
        if (!(multiplier > 0f) || float.IsInfinity(multiplier))
            return PlanDotSnapshot.Unlocked;

        var snapshot = PlanDotSnapshot.Unlocked;
        snapshot.Lock(
            // 锁定时刻用**观测时刻**而不是施加时刻：观测层只保证"这条状态在当帧仍然挂着，
            // 且它的倍率就是这一帧读到的那个"。搜索需要的是一个不晚于 `NowMs` 的已知时刻，
            // 用它给 `TryResolveTickWindow` 的 `Math.Max(fromMs, LockedAtMs)` 定界。
            nowMs,
            (int)Math.Round(multiplier * 1_000f, MidpointRounding.AwayFromZero),
            PlanDotSnapshot.UnknownMilli,
            PlanDotSnapshot.UnknownMilli,
            PlanDotSnapshot.UnknownMilli,
            PlanDotSnapshot.UnknownMilli,
            PlanFactStamp.Observed);
        return snapshot;
    }

    private static void SetGauge(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    /// <summary>
    /// **本帧一次有预算的搜索**：先问触发器要不要算，再在预算内搜一次，把方案交给缓存。
    ///
    /// <para>
    /// 三条刻意的边界，写在这里以免被读成"在线规划器已经在替宿主做决定"：
    /// </para>
    /// <list type="bullet">
    /// <item><description>搜索只在**内部**展开候选（`PlanDeadlineSearch` 内部会用
    /// `_kernel.Apply`/`AdvanceToNextEvent`），桥自己的状态停在当帧投影上。</description></item>
    /// <item><description>**每个决策帧都跑一次搜索**（计划 §3.1 ②），没有重算间隔下限。
    /// 这里原来有一道 250 ms 的节流（<c>DeferredReplans</c> 记被压下的次数），
    /// 它会让方案总是产出于 GCD 未就绪的那一帧，于是 GCD 窗口开着也签不出 GCD token ——
    /// 见 <see cref="DeferredReplans"/> 的 doc。</description></item>
    /// <item><description>预算未冻结（<see cref="BudgetFrozen"/> 恒假）。读数只能当"这一档在真实帧上
    /// 跑得动"的证据，不能当实时性门。</description></item>
    /// </list>
    /// <para>
    /// <b>2026-10-30 摘掉的那一段。</b> 这里原来是 `loop.Step(_state, declared, out _, in observation)`
    /// 的调用：`PlanExecutionLoop` 会在**宿主提交之前**就 `IsLegal → _kernel.Apply → StepsExecuted++ →
    /// AdvanceCursor`，也就是把"方案里这么写"当成"这一发已经打出去了"。它同时把出口档
    /// （`NeedsPlan`/`ExecutedAction`/…）与 `StepsExecuted` 当成生产读数暴露出去，而那两个数
    /// 在真实世界一次都没对上过——计划 §2.1 与 §6 验收 2 点名要求换成"每帧一次搜索"。
    /// 摘掉之后 `LoopStepsExecuted` 恒为 0 并保留为**历史缺口读数**（见其 doc），
    /// 不再是"接管是否成功"的判据。
    /// </para>
    /// </summary>
    private void RunPlannerLoop(long nowMs)
    {
        if (_clockMicroseconds is null)
            return;

        // 先读一次触发理由：它回答"为什么这一帧不能直接沿用上一帧的方案"。
        //
        // **它不再回答"要不要算"。** 计划 §3.1 ② 要的是"每个决策帧跑一次有预算的搜索"，
        // ⑤ 又明确不跨帧重用搜索树或轨迹游标——于是"版本没变就别算"在这里是错的判据：
        // 版本只描述四元组，而每帧真实帧都在往前走，同一份四元组下的首步可能已经换了。
        // 实测后果是 `PlanAttempts` 恒 0（读数看起来像"回路没开"，其实是它自己把每一帧都判成不必算）。
        //
        // `hasUsablePlan` 仍用真实当前状态判：被压下的那几帧里，缓存里那份方案还会被用来签 token，
        // 而它已经过期时不能签。
        var usable = _cache.Entry is { } existing && existing.IsUsableAt(_kernel, _state);
        var previousVersions = _cache.Entry is { } prior ? prior.Versions : (PlanStateVersions?)null;
        var sinceLastPlanMs = _lastPlanAttemptMs == long.MinValue ? 0 : nowMs - _lastPlanAttemptMs;
        var decision = PlanReplanTrigger.Evaluate(
            previousVersions, DeclaredVersions, usable, sinceLastPlanMs, staleAfterMs: 0);
        LastLoopReplanReason = decision.Reason;
        LastLoopOutcome = PlanLoopOutcome.NeedsPlan;

        // **没有节流。** 这里曾经有一道 `nowMs - _lastPlanAttemptMs < MinReplanIntervalMs`
        // 的门（250 ms），理由是"版本没变时下一帧会得出同一条方案，800µs 是白花的固定开销"。
        // 那个理由**在相位上是错的**：方案的第一步取决于**这一刻**世界里哪些动作合法。
        // 节流让方案总是产出于 GCD 未就绪的那一帧（首步因此是 oGCD），等 GCD 转好时
        // 缓存里那份方案的首步仍然是 oGCD —— 两次相位错开，而不是两次浪费。
        //
        // 实测（600 帧 / 60 秒 / 每次读时钟 1µs）：节流 250 ms 时 `gcdFromPlan=0`、
        // `ogcdFromPlan=255`、`handed=21`；去掉后 `gcdFromPlan=473`、`ogcdFromPlan=260`、
        // `handed=45`。前者的形状是"GCD 窗口开着 144 帧，一发都没来自方案"。
        // 代价是 `PlanAttempts` 从 118 涨到 306（每帧一次），这是计划 §3.1 ② 明确要的
        // "每个决策帧跑一次有预算的搜索"，预算自己会把它封顶。
        _lastPlanAttemptMs = nowMs;
        PlanAttempts++;

        var horizon = _state.NowMs + EventHorizonMs;
        var deadline = PlanDeadline.After(new HostMicrosecondClock(_clockMicroseconds!), ReplanBudgetMicros);
        var plan = PlanDeadlineSearch.Run(
            _kernel, _state, horizon, deadline, PlanMaxDepth, _valueOf, _candidateBuffer);
        LastPlanStopReason = plan.StopReason;
        LastPlanIsComplete = plan.IsComplete;
        LastPlanElapsedMicroseconds = plan.ElapsedMicroseconds;
        LastPlanExpandedNodes = plan.ExpandedNodes;
        if (plan.StopReason == PlanSearchStopReason.Deadline)
            DeadlineStops++;

        if (!plan.HasPlan)
        {
            // 预算内一条完整轨迹都没有：**不伪造方案**。下一帧（过了最小间隔）再试。
            EmptyPlanAttempts++;
            return;
        }

        // 版本用**本帧派生**的那一份，而不是 `plan` 自己算的：缓存的比较对象就是每帧派生出来的
        // 声明版本，两边必须同源。`IsConclusive` 直接取搜索的结论档（只有穷尽才算证完）。
        AdoptPlan(new PlanCacheEntry(DeclaredVersions, plan.Steps, _state.NowMs, horizon, plan.Score)
        {
            IsConclusive = plan.IsComplete,
        });

        PlansAdopted++;
        LastPlanScore = plan.Score;
        LastPlanSteps = plan.StepCount;
    }

    // 在线搜索的状态估值。
    //
    // **`EstimateReturnToGo` 对战斗中央的状态一律返回 `NaN`**：链路是
    // `BardPlanningKernel.EstimateReturnToGo` → `EstimateTerminalValue` → `BardRewardModel.TerminalValue`，
    // 只有"战斗结束 / 过 `CombatEndMs` / 死亡"三种情形返回 0，其余全是 `NaN`
    // （`BardRewardModel.cs` 的 `TerminalValue` 分支，理由写在它的 doc 里：拿不到就只说拿不到）。
    // 于是 `PlanDeadlineSearch.Run` 里每条动作边的分数都是 `NaN`，而前沿堆把 `NaN` 排在最后
    // （`PlanFrontierHeap.cs` 的 `Push`/`Pop`）⇒ **"最佳优先"退化成"深层优先"，实际交出去的
    // 是贪婪播种那一条**。
    //
    // 那个退化不是抽象的：实测（视界 45 000、节点预算 20 000、真内核、带一个敌人的起点）——
    // 冷起点交出的方案是 `3562,0,3558,0,16495,0,36975,0,...`，**一条 DoT 都没有**，
    // 因为贪婪播种只按"即时转移收益"排序，而两条 DoT 的即时收益（150 / 100）低于
    // 直线射击（220）与侧风（400）。唱了放浪神之后更糟：方案退化成一串铁颚 ×18。
    // 把估值换成 `HorizonScore` 后，同一份输入交出 `7407,3562,3558,36975,...,7406,...`
    // 并带上 **12 条 DoT**，ledger 分数从 6 655 升到 **7 480**（冷）/ 3 093 升到 **5 965**（唱过歌）。
    //
    // **所以这里做"能读就读、读不到退回可读的那部分"**：`V` 读不到时用
    // `BardRewardModel.HorizonScore`——它只算"已经挂上的 DoT 在剩余区间跳多少"，
    // 不猜还没做的决策（`HorizonScore` 的 doc 逐字写了这条界线），是唯一诚实的可读部分。
    // 它是**下界**，不是 `V`：`LastPlanScore` 因此仍是下界口径，不能与离线标签直接比。
    //
    // 不传常数（`0f`）的理由与上面同源：那会让 f 退化成"只比累计收益"，
    // 前置条件变成"谁先被打出来谁赢"，与"哪条路更值"无关。
    private float EstimateReturnToGo(PlannerState state, long horizonMs)
    {
        var terminal = _kernel.EstimateReturnToGo(state, horizonMs);
        return float.IsNaN(terminal) ? _kernel.HorizonScore(state, horizonMs) : terminal;
    }

    /// <summary>
    /// **同一个估值函数对外的只读入口**：给回归用，让它能问"搜索眼里的这个状态值多少"。
    ///
    /// <para>
    /// 之所以要暴露：这个函数曾经恒返回 `NaN`（理由与读数见上面
    /// <see cref="EstimateReturnToGo"/> 的整段注释），而那时**没有任何一条测试看得见它**——
    /// 方案照样被产出、被采用、被交出，只是全部来自贪婪播种那一条轨迹。
    /// 读数上唯一的痕迹是"方案里一条 DoT 都没有"，而那件事此前被解释成"预算不够"。
    /// 把入口开在这里，回归才能直接钉住"读得出有限值"。
    /// </para>
    /// <para>
    /// 视界取生产用的 <c>EventHorizonMs</c>（从这里往前推一整条 DoT），与搜索内部一致。
    /// </para>
    /// </summary>
    public float EstimateValueOf(in PlannerState state) =>
        EstimateReturnToGo(state, state.NowMs + EventHorizonMs);
}
