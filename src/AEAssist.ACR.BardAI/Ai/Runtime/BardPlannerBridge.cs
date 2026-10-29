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
    // 每帧推进只需要一个"下一个事件"的视界；它不必等于选招的搜索深度。
    // 2 秒覆盖一个 GCD 周期，够看到下一个机制边界。
    private const long EventHorizonMs = 2_000;

    // 单次在线搜索的时间预算（微秒）。**占位值，未冻结**：契约 §3.1 要求在线预算在发布验收前冻结，
    // 而那需要真机数据。所以读数里明写 `budgetFrozen = false`，不许把它读成"预算已定"。
    private const long ReplanBudgetMicros = 800;

    // 两次"产出新方案"之间的最小间隔（帧时基）。搜索本身是受预算约束的，但"每帧都重算一次
    // 800µs"是一笔没有意义的固定开销：世界的离散事实没变时，下一帧会得出同一条方案。
    // 期间被压下的请求**计数**而不是静默丢弃，读数里看得见。
    private const long MinReplanIntervalMs = 250;

    // 在线搜索的步数上限：与 `replan` 命令同一档（实测视界 1800ms 时 24 步足够到视界）。
    private const int PlanMaxDepth = 24;

    private readonly BardPlanningKernel _kernel;

    // 方案缓存与执行回路。**时钟缺失时两者都不建**：没有亚帧时钟就做不到"预算到期"，
    // 硬跑会让整帧卡在搜索里（实测视界 1800ms 要展开 217717 个节点才穷尽）。
    // 所以"没有时钟"是一种正常配置——回路整条不开，而不是用一个假时钟跑出"按时完成"的读数。
    private readonly PlanReplanCache _cache;
    private readonly ICombatRoutineClock? _clock;
    private readonly Func<long>? _clockMicroseconds;
    private PlanExecutionLoop? _loop;
    private readonly Func<PlannerState, long, float> _valueOf;
    private readonly PlanAction[] _candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
    private long _lastPlanAttemptMs = long.MinValue;

    // 把帧上的 ObjectId 折成规划器的生命周期身份。**它必须是跨帧的**：
    // 序号的意义就是"这一次出现"与"上一次出现"不同，单帧内发号发不出这个区别。
    private readonly PlannerTargetLifecycles _targets = new();

    // 缓存键四元组的派生。**同样必须跨帧复用**：每帧新建一个的话状态版本永远从 1 开始，
    // "世界变了"这一档就永远是死的（见 `PlanDeclaredVersions` 的文档）。
    private readonly PlanDeclaredVersions _versions = new();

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
    /// <paramref name="clock"/> 是宿主提供的**亚帧**时钟；不给时（默认）整条执行回路不接，
    /// 本类型的行为与第 83 轮之前逐位相同。给了才会：每帧跑一次 `PlanExecutionLoop.Step`，
    /// 需要方案时在 <see cref="ReplanBudgetMicros"/> 内跑一次 <see cref="PlanDeadlineSearch"/>。
    /// </para>
    /// <para>
    /// **仍然只读**：回路交出的下一状态被丢弃，决策仍由束搜索做。它证明的是"回路能在真实帧上
    /// 连续运行并持续推进"，不是"它的方案已经比束搜索好"。
    /// </para>
    /// </summary>
    public BardPlannerBridge(PlanConstraintSet? constraints = null, ICombatRoutineClock? clock = null)
    {
        _kernel = new BardPlanningKernel(EventHorizonMs, constraints: constraints);
        _cache = new PlanReplanCache();
        _valueOf = EstimateReturnToGo;
        _clock = clock;
        if (clock is null)
            return;

        _clockMicroseconds = () => clock.ElapsedMicroseconds;
        _loop = new PlanExecutionLoop(_kernel, _cache, staleAfterMs: 0);
    }

    /// <summary>执行回路是否接通（= 构造时给了亚帧时钟）。</summary>
    public bool PlannerLoopEnabled => _loop is not null;

    /// <summary>单次在线搜索的时间预算（微秒）。**占位值**：见 <see cref="BudgetFrozen"/>。</summary>
    public long ReplanBudgetMicroseconds => ReplanBudgetMicros;

    /// <summary>
    /// 预算是否已经按契约 §3.1 冻结。**今天恒为 <c>false</c>**，而这是要如实印出来的：
    /// 一个被读成"预算已定"的占位值，会让"超预算率"那类读数失去意义。
    /// </summary>
    public bool BudgetFrozen => false;

    /// <summary>最近一帧执行回路的出口；回路未接通时是 `NeedsPlan`（初值，未被使用）。</summary>
    public PlanLoopOutcome LastLoopOutcome { get; private set; } = PlanLoopOutcome.NeedsPlan;

    /// <summary>最近一帧回路的触发理由（`NeedsPlan` 时有效）。</summary>
    public PlanReplanReason LastLoopReplanReason { get; private set; } = PlanReplanReason.ColdStart;

    /// <summary>
    /// 最近一帧回路的演练类别（`None` = 本帧没判成异常）。
    ///
    /// <para>
    /// <b>`None` 不等于"五种都检查过了"。</b> 这条桥把 <c>default(PlanDrillObservation)</c> 交给回路
    /// （<c>RunPlannerLoop</c> 里 `var observation = default(PlanDrillObservation);`），而
    /// <c>PlanDrill.IsLagging</c> 在 `AllowedLagMs = 0` 这第一道守卫上就返回 false，
    /// 于是 <c>Classify</c> 落空。结果是这五种里**有三种从本桥结构上不可能出现**：
    /// <c>StateLag</c>（需要观测滞后）、<c>ControlChanged</c>（需要控制变化观测）、
    /// <c>ModelRefused</c>（需要模型拒载观测）——本桥根本不观测这三样。
    /// 只有 <c>LateArrival</c> 与 <c>SubmissionFailed</c> 会出现，因为它们由
    /// <c>StepAdvance</c>/<c>StepAction</c> 从实际推进里自己产生，不经过 observation。
    /// 所以本读数最多只能证明那两种，另外三种的证据在别处（CLI 的 `drills` 命令）。
    /// </para>
    /// </summary>
    public PlanDrillKind LastLoopDrill { get; private set; } = PlanDrillKind.None;

    /// <summary>回路累计执行的步数（动作步 + 推进步，**推演意义上的**执行）。</summary>
    public int LoopStepsExecuted { get; private set; }

    /// <summary>回路累计请求重规划的帧数。</summary>
    public int LoopReplanRequests { get; private set; }

    /// <summary>回路累计因观测滞后拒绝做决定的帧数。</summary>
    public int LoopReobserveRequests { get; private set; }

    /// <summary>回路累计执行"暂定方案"的帧数。</summary>
    public int LoopProvisionalExecutions { get; private set; }

    /// <summary>回路累计执行"证完方案"的帧数。与上一项分开记：合并后两种情形同一个读数。</summary>
    public int LoopConclusiveExecutions { get; private set; }

    /// <summary>本桥真正跑过的在线搜索次数。</summary>
    public int PlanAttempts { get; private set; }

    /// <summary>搜索没交出方案（预算内一条完整轨迹都没有）的次数。</summary>
    public int EmptyPlanAttempts { get; private set; }

    /// <summary>因为最小重算间隔而被压下的请求数。**不是**"忽略"，是"推迟到下一次"。</summary>
    public int DeferredReplans { get; private set; }

    /// <summary>被接受进缓存的方案数。</summary>
    public int PlansAdopted { get; private set; }

    /// <summary>最近一次被接受的方案的分数；还没有时是 `NaN`。</summary>
    public float LastPlanScore { get; private set; } = float.NaN;

    /// <summary>最近一次被接受的方案的步数。</summary>
    public int LastPlanSteps { get; private set; }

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
    /// **推进之后**的规划状态（诊断用）。
    ///
    /// <para>
    /// 它是"从本帧起点向前推进到下一个事件"之后的推演结果，**不是**本帧观测的投影起点。
    /// 与 <see cref="DeclaredVersions"/> 成对读会配错：版描述的是<b>投影起点</b>，
    /// 而执行回路的 `Step(live, declared)` 要求两者指同一个状态。要那一对，用
    /// <see cref="ProjectedState"/>。
    /// </para>
    /// </summary>
    public PlannerState State => _state;

    /// <summary>
    /// **本帧投影出来的起点状态**——`DeclaredVersions` 描述的就是它，执行回路的
    /// `Step(live, declared)` 要的也是它。
    ///
    /// <para>
    /// 评审指出过一处会配错的地方：`State` 是推进后的状态，而版本是推进前派生的；
    /// 两个属性并排暴露、名字又都不带方向，下一个人很容易把 `State` 当 `live` 传给回路，
    /// 于是"版本属于起点、状态属于下一步"这种错误在读数上完全看不出来。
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

        // 执行回路与新一场：缓存必须清空（旧方案的有效性前提已经变了），累计读数重新开始。
        // 重建回路而不是加一个 `Reset` 方法：那条路要维护两份"归零"逻辑，早晚会分叉。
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
        LastPlanStopReason = PlanSearchStopReason.None;
        LastPlanElapsedMicroseconds = 0;
        LastPlanExpandedNodes = 0;
        DeadlineStops = 0;
        _loop = _clock is null ? null : new PlanExecutionLoop(_kernel, _cache, staleAfterMs: 0);
    }

    /// <summary>
    /// 从当帧观测重投影规划起点，然后推进到下一个事件。
    ///
    /// <para>
    /// 视界内没有事件时**不抛也不算错**：那是正常情形（GCD 还远、也没有别的到期），
    /// 读数会如实变成 <c>LastEventKind = null</c>。
    /// </para>
    /// </summary>
    public void AdvanceThroughOneEvent(BardObservation observation, ICombatFrame frame)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(frame);

        var now = frame.Header.SampledAtMs;
        var horizonMs = now + EventHorizonMs;
        _state = Project(observation, horizonMs);
        ProjectedState = _state;

        // 版本派生必须在**投影之后、推进之前**：推进会把 `NowMs` 推向前，
        // 而"世界声明的版本"描述的是本帧投影出的起点，不是推进后的推演状态。
        DeclaredVersions = _versions.Next(_kernel, in _state);

        // **只读接线**：回路拿本帧投影当活状态、拿派生版本当声明版本，跑一步。
        // 它交出的下一状态被丢弃——决策仍由束搜索做，`_state` 也不被它改写。
        RunPlannerLoop(now);

        if (!_kernel.AdvanceToNextEvent(_state, horizonMs, out var next, out var atMs))
        {
            LastEventKind = null;
            LastEventAtMs = PlannerClock.UnknownMs;
            return;
        }

        _state = next;
        LastEventKind = atMs.Kind;
        LastEventAtMs = atMs.DueAtMs;
        AdvanceCount++;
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
    private PlannerState Project(BardObservation observation, long horizonMs)
    {
        var state = _kernel.CreateStart();
        var facts = observation.State;

        state.NowMs = facts.NowMs;
        state.GcdRemainingMs = Math.Max(0, facts.GcdRemainingMs);
        state.CombatEndMs = horizonMs;

        // 观测层只给**百分比** HP。按 100 缩放成自洽的相对量：机制判据（"会不会死"）
        // 只用比例，所以这个换算不引入误差；但它**不能**当真实 HP 用在伤害计算上
        // ——那属于 P3 的伤害模型，不在这里。
        state.MaxHp = 100;
        state.Hp = facts.IsDead ? 0u : (uint)Math.Clamp(facts.PlayerHpPercent, 0, 100);
        state.IsDead = facts.IsDead;

        // 量谱：给得出的照搬，给不出的留未知（不猜 0）。
        SetGauge(ref state, PlanGaugeField.ActiveSong, (int)facts.Song);
        SetGauge(ref state, PlanGaugeField.SongRemainingMs, (int)Math.Max(0, facts.SongRemainingMs));
        SetGauge(ref state, PlanGaugeField.Repertoire, facts.Repertoire);
        SetGauge(ref state, PlanGaugeField.SoulVoice, facts.SoulVoice);

        ProjectTargets(ref state, in facts);

        return state;
    }

    /// <summary>
    /// **把当帧的目标表投影成敌人槽位。**
    ///
    /// <para>
    /// 在这之前 <c>Project</c> 从不调用 <see cref="BardPlanningKernel.AddTarget"/>，
    /// 于是 <c>EnemyCount</c> 恒为 0。后果不是"少了一份读数"，而是两件事同时不成立：
    /// 规划器的环境哈希折的"敌人数量/身份/可打性"恒等于折 0，
    /// 而敌对动作在 <c>IsLegal</c> 里因为"没有可攻击目标"全部非法——
    /// 搜索能产出的方案只剩等待与推进。那是一份**看起来在跑、其实在空世界里的**方案。
    /// </para>
    /// <para>
    /// 三个槽位（当前目标 + 两个焦点）足以覆盖包内的目标模型（>`2` 时主目标 + AoE），
    /// 且按 <c>ObjectId</c> 去重：当前目标常常同时是焦点目标之一。
    /// </para>
    /// </summary>
    private void ProjectTargets(ref PlannerState state, in BardState facts)
    {
        // 属性/字段不能直接按 `in` 传给方法（CS8156），所以先落地成局部变量。
        // 这不复制整个 BardState —— `BardTarget` 本身很小，且投影本来就要读它们。
        var current = facts.CurrentTarget;
        var focusA = facts.FocusTargetA;
        var focusB = facts.FocusTargetB;

        _targets.BeginFrame();
        AddTarget(ref state, in current);
        AddTarget(ref state, in focusA);
        AddTarget(ref state, in focusB);
        _targets.EndFrame();
    }

    private void AddTarget(ref PlannerState state, in BardTarget target)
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

        state.Enemies[state.EnemyCount - 1] = slot;
    }

    private static void SetGauge(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    /// <summary>
    /// **一帧的只读执行回路**：跑 `Step`，需要方案时在预算内搜一次，把方案交给缓存。
    ///
    /// <para>
    /// 三个刻意的边界，写在这里以免被读成"在线规划器已经接进决策"：
    /// </para>
    /// <list type="bullet">
    /// <item><description>`Step` 交出的下一状态被丢弃。回路在**推演意义上**执行方案，
    /// 世界的真实状态由观测层负责；决策仍是束搜索。</description></item>
    /// <item><description>两次产出方案之间有 <see cref="MinReplanIntervalMs"/> 的下限，
    /// 被压下的请求计数（<see cref="DeferredReplans"/>）而不是静默丢弃。</description></item>
    /// <item><description>预算未冻结（<see cref="BudgetFrozen"/> 恒假）。读数只能当"这一档在真实帧上
    /// 跑得动"的证据，不能当实时性门。</description></item>
    /// </list>
    /// </summary>
    private void RunPlannerLoop(long nowMs)
    {
        if (_loop is not { } loop)
            return;

        var declared = DeclaredVersions;
        var observation = default(PlanDrillObservation);
        var report = loop.Step(_state, declared, out _, in observation);
        LastLoopOutcome = report.Outcome;
        LastLoopReplanReason = report.ReplanReason;
        LastLoopDrill = report.Drill;
        LoopStepsExecuted = loop.StepsExecuted;
        LoopReplanRequests = loop.ReplanRequests;
        LoopReobserveRequests = loop.ReobserveRequests;
        LoopProvisionalExecutions = loop.ProvisionalExecutions;
        LoopConclusiveExecutions = loop.ConclusiveExecutions;

        if (!report.NeedsPlan)
            return;

        // `_lastPlanAttemptMs` 的初值是 `long.MinValue`（"从没试过"）。**不能直接相减**：
        // `nowMs - long.MinValue` 会溢出成负数，于是"第一次"永远被判成"太快了"，
        // 整条回路一次搜索都不会跑，而读数上只表现为 `PlanAttempts = 0`。
        if (_lastPlanAttemptMs != long.MinValue
            && nowMs - _lastPlanAttemptMs < MinReplanIntervalMs)
        {
            DeferredReplans++;
            return;
        }

        _lastPlanAttemptMs = nowMs;
        PlanAttempts++;

        var horizon = _state.NowMs + EventHorizonMs;
        var deadline = PlanDeadline.After(new HostMicrosecondClock(_clockMicroseconds!), ReplanBudgetMicros);
        var plan = PlanDeadlineSearch.Run(
            _kernel, _state, horizon, deadline, PlanMaxDepth, _valueOf, _candidateBuffer);

        LastPlanStopReason = plan.StopReason;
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
        loop.Adopt(new PlanCacheEntry(DeclaredVersions, plan.Steps, _state.NowMs, horizon, plan.Score)
        {
            IsConclusive = plan.IsComplete,
        });

        PlansAdopted++;
        LastPlanScore = plan.Score;
        LastPlanSteps = plan.StepCount;
    }

    // 在线搜索的状态估值：直接用内核自己的 O(1) 续期估计。传常数会在 f 上退化成"只比累计收益"，
    // 而那是 `replan` 命令刻意用注入来避开的东西；这里没有注入的理由。
    //
    // **但它今天对战斗中央的状态返回 `NaN`，读 `LastPlanExpandedNodes`/`LastPlanScore` 时必须知道这件事。**
    // 链路是 `EstimateReturnToGo` → `BardPlanningKernel.EstimateReturnToGo` → `EstimateTerminalValue`
    // → `BardRewardModel.TerminalValue`，只有"战斗结束 / 过 `CombatEndMs` / 死亡"才返回 0，
    // 其余一律 `NaN`（`BardRewardModel.cs:196-210`）。于是 `PlanDeadlineSearch.Run` 里每条**动作边**
    // 的分数都是 `NaN`，而前沿堆把 `NaN` 排在最后（`PlanFrontierHeap.cs:107-112`）。
    // 净效果：这条搜索的"最佳优先"实际由推进边与贪婪播种驱动，不是由奖励模型驱动。
    //
    // 这不是正确性缺陷，也不是本轮引入的回归：`Project` 把 `state.CombatEndMs` 设成 `horizonMs`，
    // 搜索视界同值，所以走到视界的方案仍能被打分，`ScoreOfSteps`/`HasPlan` 照常工作，
    // 产出的方案也是合法的。它是一个**搜索质量**观察，写在这里是为了避免下一个人把
    // "展开节点数在涨"读成"在线搜索在探索一个良序前沿"。
    private float EstimateReturnToGo(PlannerState state, long horizonMs) =>
        _kernel.EstimateReturnToGo(state, horizonMs);
}
