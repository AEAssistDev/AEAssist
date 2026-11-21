using AEAssist.ACR.BardAI.Bard;
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **把当帧观测投影成规划起点状态**。
///
/// <para>
/// 投影只回答"这一帧世界长什么样"，规划那一侧负责"拿到这个世界之后怎么规划"。
/// 两者分开，于是"投影读错一格"与"定价错了"这两种缺陷在 diff 上长得不一样。
/// </para>
/// <para>
/// <b>状态归它自己</b>：生命周期发号器、缺口清单、容量溢出计数都是"跨帧累积的投影副作用"，
/// 不是规划本身的状态。规划那一侧只读它们的出口（<see cref="ProjectionGaps"/> 等）。
/// </para>
/// <para>
/// <b>它不认识缓存与估值</b>：没有任何一个字段或参数与方案有关。这条边界就是它存在的
/// 判据——一旦这里出现"为了定价而多读一格"，就说明边界画错了。
/// </para>
/// </summary>
public sealed class BardStateProjector
{
    // 把帧上的 ObjectId 折成规划器的生命周期身份。**它必须是跨帧的**：
    // 序号的意义就是"这一次出现"与"上一次出现"不同，单帧内发号发不出这个区别。
    private readonly PlannerTargetLifecycles _targets = new();

    // 容量溢出计数（只读读数，不进状态）。
    private long _droppedSelfStatuses;
    private long _droppedInFlight;
    private long _droppedEnemyStatuses;


    // 每帧投影时收集的"这一帧没读到"的字段名；投影结束后交给 ProjectionGaps。
    private readonly List<string> _gaps = [];

    /// <summary>
    /// 被丢掉的目标状态条数中，因"不是自己施加的"而丢的那部分。
    ///
    /// <para>
    /// 单独计数而不是混进 <see cref="DroppedEnemyStatuses"/>：后者是**容量**读数
    /// （"我只看到这么多"），这一条是**归属**读数（"这条不是我的"）。
    /// 两者混在一起时，双诗人队里"我的 DoT 被别人的挤掉"会表现成容量不足，
    /// 于是下一次会去调大容量——而真正该做的是把状态表按施加者过滤。
    /// </para>
    /// </summary>
    private long _foreignEnemyStatuses;

    /// <summary>
    /// 累计因为容量已满而**没有**进投影的目标数。
    ///
    /// <para>
    /// 它单独暴露而不是让 AddTarget 抛：容量是 <see cref="PlanCapacity.Enemies"/>，
    /// 而一帧最多三个目标（当前 + 两个焦点），正常路径走不到。但"走不到"不等于"不许有读数"——
    /// 一旦有人往投影里加第四个目标，这里会先涨，而不是让帧循环里抛一个
    /// InvalidOperationException。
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

    /// <summary>
    /// 累计因为**不是自己施加的**而没有进投影的敌人状态条数（双诗人队里最常见的就是另一个诗人的 DoT）。
    ///
    /// <para>
    /// 与 <see cref="DroppedEnemyStatuses"/> 分开报：那一条是容量，这一条是归属。
    /// 这个数长期非零说明队里真的有别的诗人在铺 DoT，规划器看到的是"我的两条 DoT 都在/不在"，
    /// 而不是"目标身上有几条 DoT"——这两件事在双诗人队里会分叉。
    /// </para>
    /// </summary>
    public long ForeignEnemyStatuses => _foreignEnemyStatuses;

    /// <summary>
    /// 最近一帧投影**这一帧没读到**的字段名（不是"结构上没有"，见
    /// <c>BardProjectionMatrix.AbsentFields()</c>）。
    ///
    /// <para>
    /// 这份清单是"缺口必须可见"的落点。它与"结构上量不到"分开是因为两者的处置完全不同：
    /// 这里的缺口下一帧可能就补上了（宿主没给、状态还没到期），那里的缺口只能靠补帧契约
    /// 或补写入点消失。
    /// </para>
    /// <para>
    /// **空数组不等于"全知道"。** 它只覆盖这一帧问过的那些字段；结构上量不到的那些
    /// 永远不进这里。
    /// </para>
    /// </summary>
    public IReadOnlyList<string> ProjectionGaps { get; private set; } = [];

    /// <summary>本帧时间轴投影的读数：写了几条、丢了几条、下一个里程碑在哪。</summary>
    public BardTimelineProjection.Result TimelineProjection { get; private set; }

    /// <summary>
    /// **这一场**（不是这一次搜索）每个动作被确认提交过几次。
    ///
    /// <para>
    /// `PlannerState.ActionUseCounts` 是规划器自己的转移ledger：`RecordActionUse` 在 `Apply` 里累加，
    /// 每帧投影又从 `EmptyUnknown` 重建，所以它只反映"当前这条搜索路径"，投影回来永远是空的。
    /// 于是任何需要**跨帧历史**的规则（"三首歌里补唱最少的那首"）在今天都写不出来——
    /// `ActionUseCountOf` 恒返回 0，需要跨帧历史的规则一次都触发不了。
    /// </para>
    /// <para>
    /// 这里补上这份历史：从 `frame.ExecutionHistory` 里数**已确认**的条目，按全局序号去重
    /// （历史是有界保留，序号不会重号，因此去重是稳的），再写进投影出来的状态。
    /// 容量与状态里的表同源（<see cref="PlanCapacity.ActionUseCounters"/>）；表满时多出来的动作
    /// **不记**也不抛——这是读数不是不变量，投影层抛异常会把整帧决策打断。
    /// </para>
    /// </summary>
    private readonly PlanActionUseCounter[] _actionUses = new PlanActionUseCounter[PlanCapacity.ActionUseCounters];

    private int _actionUseCount;

    /// <summary>
    /// 记一次"解析器把这一发交给了调度器"。
    ///
    /// <para>
    /// 数据源是解析器自己的交付点（`BardResolver` 的 `_pendingSubmission` 赋值处），
    /// 不是 `ExecutionHistory`：训练器那条路（`WorldFramePump` + `WorldExecutionHost`）根本不写
    /// 执行 ledger，从历史里数会在 KPI 里恒得 0——那样写出来的规则在训练器里永远是惰性的，
    /// 也就没法用 KPI 判定它值不值得留。
    /// </para>
    /// <para>
    /// 记的是**决策**而不是**命中**：调度器可能因为预算或方案变更丢掉这一发。
    /// 对歌（自身目标、零威力 oGCD）两者等价；对其它动作，这份表只用于"这一场大概打过几次"，
    /// 精度足够。
    /// </para>
    /// </summary>
    public void NoteActionUse(int actionId)
    {
        if (actionId <= 0)
            return;

        CountActionUse(actionId);
    }

    /// <summary>新一场：生命周期序号作废、累计读数归零。</summary>
    public void Reset()
    {
        _targets.Reset();
        _gaps.Clear();
        ProjectionGaps = [];
        TimelineProjection = default;
        DroppedTargets = 0;
        _droppedSelfStatuses = 0;
        _droppedInFlight = 0;
        _droppedEnemyStatuses = 0;
        _foreignEnemyStatuses = 0;
        Array.Clear(_actionUses);
        _actionUseCount = 0;
    }

    // 把这一场的次数表写进投影状态；表本身由 `NoteActionUse` 维护。
    private void ProjectActionUses(ref PlannerState state)
    {
        for (var index = 0; index < _actionUseCount; index++)
            state.ActionUseCounts[index] = _actionUses[index];
        state.ActionUseCount = _actionUseCount;
    }

    // 记一次提交；表满时**不记也不抛**（这是读数，不是不变量——见字段注释）。
    private void CountActionUse(int actionId)
    {
        for (var index = 0; index < _actionUseCount; index++)
        {
            if (_actionUses[index].ActionId != actionId)
                continue;
            _actionUses[index].Count++;
            return;
        }

        if (_actionUseCount >= _actionUses.Length)
            return;

        _actionUses[_actionUseCount++] = new PlanActionUseCounter { ActionId = actionId, Count = 1 };
    }
    /// <summary>
    /// 把当帧观测投影成规划起点状态。
    ///
    /// <para>
    /// **这个投影放在包内，不放在共享内核里**：内核（`src/AEAssist4.CombatRoutine.Ai/Planning/`）
    /// 只依赖纯值与职业事实，不引用 `AEAssist.ACR.BardAI`——在内核里写 `BardObservation`
    /// 会反转依赖。这是跨层约束，不是风格问题。
    /// </para>
    /// <para>
    /// **只投影观测层真的有的量。** 观测层给不出的留未知，由 `PlannerState` 的既有语义
    /// 保守处理——不在这里编默认值。把"我不知道"写成"是 0"会让所有依赖它的动作
    /// 判成合法或非法，而两种结果都没有可见症状。唯一的例外是宿主**声明**的时间轴
    /// （窗口与总长）：它不是观测，投影时按 `PlanFactStamp.Estimated` 标注，见 `BardTimelineProjection`。
    /// </para>
    /// </summary>
    public PlannerState Project(BardPlanningKernel kernel, BardObservation observation, ICombatFrame frame)
    {
        // **起点是 `EmptyUnknown`，不是 `CreateStart`。**
        //
        // `CreateStart` 是训练/教师夹具的起点：满层复唱、满资源、量谱写 11 个"已知的 0"、
        // `CombatEndMs` 取构造视界。那些假设对离线标签成立（"这一场从头开始"），
        // 对生产帧是**编造**：玩家可能正在冷却、正在读条、量谱可能根本读不到。
        // 规则就是"不得从 `CreateStart()` 带出满 CD、满资源、预设歌或完整状态时长"。
        _gaps.Clear();
        var state = kernel.EmptyUnknown();
        var facts = observation.State;

        state.NowMs = facts.NowMs;

        // **相位时钟与结算时钟分开**：`NowMs` 是帧采样时刻（真机 = 游戏进程单调时钟，可能已开服几小时），
        // 而 `PhaseNowMs` 是"本场从 0 起算"的经过时间。决策层不再用它做相位落点（默认 120 秒轴已删），
        // 保留它是因为 `PlannerState` 的只读诊断面与纯值契约仍把它算作一个投影事实。
        state.PhaseNowMs = facts.ElapsedMs;

        // **`CombatEndMs` 只由时间轴的终点声明填**（`BardTimelineProjection.Project`：轴给了
        // `FightEndMs` 且换算后仍在未来时写标量，来源 `PlanFactStamp.Estimated`——`Inferred`，
        // 不是观测到的击杀时刻）；其余情况保持 `UnknownMs`。
        //
        // 它不是视界：把 `h` 写进来会让 `TerminalValue` 在视界处返回 0，于是"叶子价值没估"
        // 从读数上整个消失。真正需要"在 h 处收住"的地方（搜索打分）由 `PlanScoringWindow`
        // 显式裁剪并报 `IsTruncated`，那不是战斗终点。
        ProjectHealth(ref state, in facts);
        ProjectDurations(frame, ref state);
        ProjectCountdown(frame, ref state);
        ProjectSelf(frame, ref state, in facts);
        ProjectGauge(ref state, frame);
        ProjectRecastGroups(frame, ref state);
        ProjectInFlight(frame, ref state);
        ProjectGaps(frame);
        ProjectActionUses(ref state);
        ProjectTargets(frame, ref state, in facts);
        // **开关层**：这一帧在不在爆发窗里。
        //
        // 判据只剩一条：**时间轴说了算**（`schedule.burstWindows` 的 `BurstAllowanceAt`：
        // 声明了 `Allowed` 就是要求开，声明了 `Forbidden` 就是不许开）。
        // 没有声明（无轴、或轴没写爆发时段）⇒ **不约束**：`InBurstWindow` 为真、`BurstWindowKnown` 为假，
        // 什么时候开由通用规划器与约束集决定。旧版在这里还有第二、第三级判据（固定 120 秒默认轴、
        // 以及"身上挂着开关状态就当窗开着"的回退），它们把团辅按假设相位收拢，与"直接消费时间轴"分叉，
        // 已随位策略一并删除。
        var timelineNow = facts.TimelineElapsedMs ?? state.NowMs;
        var declaredBurst = observation.Timeline.BurstAllowanceAt(timelineNow);
        state.InBurstWindow = declaredBurst ?? true;
        state.BurstWindowKnown = declaredBurst is not null;
        // **窗距离**：与上面同一段、同一时刻、同一份窗口表，口径也与 `BurstAllowanceAt` 对齐。
        // 窗内 = 0；窗外 = 距最近一个未来 `Allowed` 窗起点；没声明（或再没有未来窗）= -1。
        state.NextBurstInMs = declaredBurst switch
        {
            null => -1L,
            true => 0L,
            _ => NextAllowedBurstStartInMs(observation.Timeline.BurstWindows, timelineNow),
        };

        // **终局爆发**：主目标快死时开闸，攒着的资源尽快花；判据在 `BardFinalBurst`。
        state.InFinalBurst = facts.InFinalBurst;

        // **歌轴的周期**：三首歌合计最多 135 秒，而相邻爆发窗的起点间隔可以是 120 / 130 / 140 秒。
        // 时间轴声明了 `Allowed` 爆发时段时，用"最近一次爆发的起点 → 下一次爆发的起点"当周期；
        // 没声明就留 0，`BardSongCycle` 退回 120 秒的复唱周期（木桩/离线路径逐位不变）。
        state.BurstCycleMs =
            BardSongCycle.TryCycleFromBurstWindows(observation.Timeline.BurstWindows, timelineNow, out var burstCycle)
                ? burstCycle
                : 0;
        // **时间轴进状态。**
        //
        // 放在最后一步：前面的投影都可能往 `_gaps` 里写缺口，而时间轴投影自己也要报截断计数，
        // 放在最后能让"这一帧到底读到了多少"集中在同一次出口里。
        //
        // `observation.Timeline` 是策略每帧推进来的那一份（与 `BardPolicy.Timeline` 同一对象），
        // 不是从帧里读的——时间轴是宿主发布的**声明**，不随帧变化。
        TimelineProjection = BardTimelineProjection.Project(ref state, observation.Timeline, in facts);
        if (TimelineProjection.Dropped > 0)
            _gaps.Add(BardProjectionMatrix.TimelineEvents + ":truncated");

        ProjectionGaps = _gaps.ToArray();

        return state;
    }

    /// <summary>
    /// **血量与死亡**：观测层只给**百分比**，所以按 100 缩放成自洽的相对量。
    ///
    /// <para>
    /// 机制判据（"会不会死"）只用比例，所以这个换算不引入误差；但它**不能**当真实 HP 用在伤害计算上：
    /// 伤害计算要的是绝对值，这个相对量给不出。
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
    /// `BardState` 里的 GCD 读数缺省折成 0，"窗口没给"与"GCD 已就绪"在那里分不开，
    /// 所以本方法直接读帧，不读那个已经折平的数。
    /// </para>
    /// </summary>
    /// <summary>
    /// 倒计时：**把"还有多久开怪"投影成状态里的一等事实**。
    ///
    /// <para>
    /// 两个来源都要看，缺一不可：
    /// </para>
    /// <list type="number">
    /// <item><description>玩家或当前目标进入战斗 ⇒ 一定不在倒计时里。**抢开**走的正是这条路：
    /// 队友在倒计时还剩两秒时把 Boss 拉起来，于是目标的 <c>InCombat</c> 先翻真、<c>CountdownRemainingMs</c>
    /// 还可能残留一帧。这里让 <c>InCombat</c> 优先，投影立刻变成"正常战斗"，
    /// 预拉门整段不参与——ACR 因此不会还按"离开怪还有 1.2 秒"去排那几发预拉。</description></item>
    /// <item><description>否则读 <c>CountdownRemainingMs</c>；为负或缺失 ⇒ 没有倒计时。</description></item>
    /// </list>
    /// <para>
    /// **`InCountdown` 与数值分开写**：<c>long</c> 的默认 0 含义是"刚好归零"，那恰好是
    /// 最危险的一档（所有动作都该合法）。用独立的位说清"有没有倒计时这回事"。
    /// </para>
    /// </summary>
    private static void ProjectCountdown(ICombatFrame frame, ref PlannerState state)
    {
        var encounter = frame.Encounter;
        if (encounter.InCombat == true
            || FrameQuery.IsCurrentTargetInCombat(frame)
            || encounter.CountdownRemainingMs is not { } remaining
            || remaining < 0)
        {
            state.InCountdown = false;
            state.CountdownRemainingMs = PlannerClock.UnknownMs;
            return;
        }

        state.InCountdown = true;
        state.CountdownRemainingMs = remaining;
    }

    private static void ProjectDurations(ICombatFrame frame, ref PlannerState state)
    {
        var window = frame.ExecutionWindow;
        // 读不到时**同时**写未知哨兵与未知位。只写哨兵不够：`IsGcdReady` 是
        // `GcdRemainingMs <= 0`，而哨兵是 `long.MinValue`，于是"读不到"会被读成
        // "已经就绪"——正是缺值归一这条禁忌。数值留哨兵是为了让漏判未知的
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

        // 织入容量：**宿主报了才写，没报就保持"未知"**。
        //
        // 极性刻意与上面两项相反：`GcdRemainingUnknown` 的默认值必须等于"已知"（否则所有直接
        // 写数值的调用点一夜之间变成未知），而这里的默认值必须等于"不拦"（否则所有不填它的
        // 调用点会以为一格都织不进去，能力技整批消失）。
        //
        // 判据用 `GcdQueueOpenMs` 而不是 `WeavesThatFit` 本身：后者是无符号的 `int`，
        // "宿主算出来是 0"与"没人算过"在它上面同形；而队列窗口只有真宿主会填
        // （`CalculateWindow` 每次都写 `(long)ActionQueueWindowMs`），夹具构造的
        // `ExecutionWindow` 留 null。这正是"这条读数存不存在"该问的问题。
        if (window.GcdQueueOpenMs is not null)
        {
            state.WeaveSlotsAvailable = Math.Max(0, window.WeavesThatFit);
            state.WeaveCapacityKnown = true;
        }
        else
        {
            state.WeaveSlotsAvailable = 0;
            state.WeaveCapacityKnown = false;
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
    /// 若一条都不填，`BardMechanics` 的所有 proc 前提（鹰眼、弹幕、爆破箭、
    /// 共鸣箭、返场余音）在推演里恒为"没有"，那些动作在候选域里**结构上不可达**。
    /// 那不是"少了一点精度"，是候选域缺一整块。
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
    /// 这条是缺口清单最直接的落点。`EmptyUnknown` 给所有组 0 层（"不知道还有没有层"），
    /// 而 0 层会让**所有带复唱的动作用不了**——候选域只剩等待。所以必须逐组问一遍：
    /// </para>
    /// <list type="bullet">
    /// <item><description>帧的动作条目带 `RecastGroup` 且 `CurrentCharges` 可读 ⇒ 按组号填层数，
    /// 并用 `NextChargeRemainingMs` 推下一层到期；</description></item>
    /// <item><description>读不到 ⇒ 该组保持 0 层 + `Unknown` 戳。**这是有意的**：
    /// 不知道有没有层就别按，比少按一次糟得多（"决定合法性的未知 ⇒ 不提交"）。</description></item>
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
                // 状态没带上这些恢复时刻时，方案的时间轴上就没有它们的就绪时刻；
                // 但这一条只修"状态里那一格是不是未知"，不改变方案会不会去用它。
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
    /// `BardObservation` 直接数 `Submitted` 是**追加式历史的误读**
    /// ——同一个 attempt 后面还会追加 `Confirmed`/`Rejected`，先前那条 `Submitted` 并不会消失。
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
                // 的规则：有确认记录 ⇒ 已结算 ⇒ 不在在途表里。
                ObservedConfirmedAtMs = PlannerClock.UnknownMs,
                State = PlanInFlightState.Submitted
            };
        }
    }

    /// <summary>
    /// **把这一帧的"没读到"记成缺口**（"history gap 可见"）。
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

        // **先投当前目标与两个焦点，再按最大血量补满到 8 个。**
        //
        // 顺序不是随意的：前三个位置有语义（0 = 当前目标、1/2 = 时间轴声明的主/副焦点），
        // 而 3 起是"这一帧能看到的其他敌对单位"（通常第 3 个开始是临时小怪）。
        // 所以不能简单"按血量排序取前 8"——那会把当前目标挤到随机位置，
        // 而投影出的特征维度下标含义、以及"当前目标在槽 0"这条既有契约，都依赖它。
        AddTarget(frame, ref state, in current, facts.NowMs);
        AddTarget(frame, ref state, in focusA, facts.NowMs);
        AddTarget(frame, ref state, in focusB, facts.NowMs);

        // 有空位时，用帧上其余敌对单位按**最大血量降序**补满。
        if (state.EnemyCount < PlanCapacity.Enemies)
            AddRemainingTargets(frame, ref state, facts.NowMs);

        _targets.EndFrame();
    }

    /// <summary>
    /// 把帧上其余**被目标准入放行**的敌对实体按最大血量降序补进空闲槽位。
    ///
    /// <para>
    /// 用户提出实际战斗可能有多个目标、但通常第 3 个起是临时小怪，且要求
    /// "为减少计算量最多考虑 8 个目标，按最大血量排序，多余的直接忽略"。
    /// 这一支就是那个排序：血量最大的先占槽，超出的进 <see cref="DroppedTargets"/>。
    /// </para>
    /// <para>
    /// 排序键是 `(MaxHp 降序, ObjectId 升序)`。**第二个键不能省**：
    /// `frame.Entities` 的顺序不保证跨帧稳定，只按血量排会让两个同血量的单位
    /// 在两帧之间交换槽位，而特征行按位置取值——那个抖动会直接喂进模型。
    /// 用 `ObjectId` 当决胜键是确定的，且同一场战斗里它不变。
    /// </para>
    /// <para>
    /// 判据是宿主的目标选择法则（<c>TargetSelection.Admit</c>）：敌对、可选中、未死，且倒计时只认当前选中目标、
    /// 其余时间只认敌对列表成员或当前目标。**过滤走宿主法则、排序是职业策略**——两边各写一份判据就会出现
    /// "包想打、宿主每帧拒"的静默空转。
    /// </para>
    /// </summary>
    private void AddRemainingTargets(ICombatFrame frame, ref PlannerState state, long nowMs)
    {
        var free = PlanCapacity.Enemies - state.EnemyCount;
        if (free <= 0)
            return;

        var entities = frame.Entities.Span;

        // 候选下标放栈上：一屏敌对单位最多几十个，固定 64 足够；
        // 溢出的部分直接不参与（它们都是血量靠后的小怪，本来也会被 8 槽截掉）。
        var capacity = Math.Min(entities.Length, MaxRemainingCandidates);
        Span<int> candidates = stackalloc int[capacity];
        var count = 0;
        for (var index = 0; index < entities.Length && count < capacity; index++)
        {
            var entity = entities[index];
            if (TargetSelection.Admit(frame, entity.ObjectId) != TargetAdmission.Admitted)
                continue;
            if (AlreadyProjected(ref state, entity.ObjectId))
                continue;
            candidates[count++] = index;
        }

        if (count == 0)
            return;

        // 插入排序（候选很少，且**必须稳定**：同血量同 ObjectId 只可能来自重复条目）。
        for (var index = 1; index < count; index++)
        {
            var pending = candidates[index];
            var probe = index - 1;
            while (probe >= 0 && RanksBefore(in entities[candidates[probe]], in entities[pending]))
            {
                candidates[probe + 1] = candidates[probe];
                probe--;
            }

            candidates[probe + 1] = pending;
        }

        for (var index = 0; index < count && state.EnemyCount < PlanCapacity.Enemies; index++)
            ProjectEntityAsEnemy(frame, ref state, in entities[candidates[index]], nowMs);
    }

    /// <summary>参与"按最大血量补槽"的候选上限。超出的不参与排序，直接当作被截掉。</summary>
    private const int MaxRemainingCandidates = 64;

    /// <summary>这个 ObjectId 是否已经占了槽位（当前目标 / 焦点 / 本帧已补的）。</summary>
    private static bool AlreadyProjected(ref PlannerState state, ulong objectId)
    {
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].Identity.ObjectId == objectId)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 把一个**非当前目标、非焦点**的实体作为敌人投进槽位。
    ///
    /// <para>
    /// 与 <see cref="AddTarget"/> 的差别只有两处：没有 `BardTarget` 那一层
    /// （所以拿不到 `EstimatedRemainingLifeMs` 与 DoT 黑名单，寿命按未知 -1 写），
    /// 以及 HP 取自实体的**绝对** `CurrentHp/MaxHp` 后换算成百分比——
    /// 因为 `PlanEnemySlot.Hp/MaxHp` 的既有口径就是 0..100 的相对量对。
    /// </para>
    /// </summary>
    private void ProjectEntityAsEnemy(
        ICombatFrame frame, ref PlannerState state, in EntitySnapshot entity, long nowMs)
    {
        BardPlanningKernel.AddTarget(ref state, _targets.Observe(entity.ObjectId));

        var slot = state.Enemies[state.EnemyCount - 1];
        slot.IsTargetable = entity.IsTargetable == true;

        if (FrameQuery.HpPercent(entity) is { } percent)
        {
            slot.Hp = (uint)Math.Clamp(percent, 0, 100);
            slot.MaxHp = 100;
            slot.HasKnownHp = true;
        }
        else
        {
            slot.Hp = 0;
            slot.MaxHp = 0;
            slot.HasKnownHp = false;
        }

        slot.DistanceMilliYalms = FrameQuery.HitboxDistanceYalms(frame.Player, entity) is { } distance
            ? (int)Math.Round(distance * 1000f, MidpointRounding.AwayFromZero)
            : -1;
        slot.HitboxRadiusMilliYalms = entity.HitboxRadiusYalms is { } radius
            ? (int)Math.Round(radius * 1000f, MidpointRounding.AwayFromZero)
            : -1;

        // 以这个实体为 AoE 中心的覆盖数（见 `GreedyCoverage`）。
        slot.AoeCoverage = (byte)Math.Min(GreedyCoverage(frame, in entity), byte.MaxValue);

        // 没有时间轴身份 ⇒ 读不到剩余寿命。**按未知写 -1**，不按"无穷"写：
        // 后者会让估值给一个马上要消失的临时小怪铺满一条 45 秒的 DoT。
        slot.EstimatedRemainingLifeMs = PlanEnemySlot.UnknownRemainingLifeMs;

        ProjectEnemyStatuses(frame, ref state, ref slot, entity.ObjectId, nowMs, default);

        state.Enemies[state.EnemyCount - 1] = slot;
    }

    /// <summary>按 ObjectId 从实体表取坐标再算覆盖数；取不到返回 0（= 没算过）。</summary>
    private byte TryCoverageAt(ICombatFrame frame, ulong objectId)
    {
        foreach (var entity in frame.Entities.Span)
        {
            if (entity.ObjectId == objectId)
                return (byte)Math.Min(GreedyCoverage(frame, in entity), byte.MaxValue);
        }

        return 0;
    }

    /// <summary>
    /// **贪心 AoE 覆盖数**：以 <paramref name="center"/> 为圆心、<paramref name="radiusYalms"/> 为半径，
    /// 数一发群体技能能打到几个敌对单位（含中心自己）。
    ///
    /// <para>
    /// 关系判据按 AoE 技能的目标选择逻辑算：以候选中心为圆心数覆盖到的敌对单位
    /// （贪心即可，不要求精准；高难环境很少需要用到 AoE 技能）。
    /// </para>
    /// <para>
    /// 所以这里算的是**答案**：不是把坐标塞进规划状态让规划器自己再算一遍，
    /// 而是在投影层用一次圆判定把"这个中心能覆盖几个"折成一个字节。
    /// 判定复用 `FrameQuery.CountHostileHits` 与 `AoeCircle`——那个函数已经把
    /// "可攻击 + 敌对 + 存活 + hitbox 相交"这四条写在一处，本方法与它同口径，
    /// 免得将来两处对"算不算命中"给出不同答案。
    /// </para>
    /// <para>
    /// **形状口径是圆形、半径 5 雅尔姆**：诗人的群体武器技能（影噬箭 16494 / 百首龙牙箭 25783）
    /// 都是"目标周围"的圆形 AoE，游戏内半径 5 雅尔姆。不做逐动作的精确形状枚举——
    /// 用户明确说"不要求精准"，而精确形状（扇形/直线的朝向）要读目标的 `FacingRadians`，
    /// 那是另一个观测维度，收益远小于它的复杂度。
    /// </para>
    /// <para>
    /// 读数口径与用户的要求一致：**高难环境几乎不用 AoE**，所以这个量只在特征行里当一位使用，
    /// 不参与合法性判定——它不该让单体循环因为"覆盖数不够"而拒掉某个 GCD。
    /// </para>
    /// </summary>
    private int GreedyCoverage(ICombatFrame frame, in EntitySnapshot center)
    {
        if (center.PositionYalms is not { } origin)
            return 0;

        return FrameQuery.CountHostileHits(frame, new AoeCircle(origin, _aoeCoverageRadiusYalms));
    }

    // 覆盖圆半径：生产恒为默认值 5；评测的单目标视图把它设为 0（见 BardPolicyOptions.AoeCoverageRadiusYalms）。
    private readonly float _aoeCoverageRadiusYalms = DefaultAoeCoverageRadiusYalms;

    /// <summary>构造投影器；半径省略 = 生产口径（<see cref="DefaultAoeCoverageRadiusYalms"/>）。</summary>
    public BardStateProjector(float aoeCoverageRadiusYalms = DefaultAoeCoverageRadiusYalms)
    {
        _aoeCoverageRadiusYalms = aoeCoverageRadiusYalms;
    }

    /// <summary>
    /// 群体技能的覆盖半径（雅尔姆）。诗人 AoE 的公共口径，见 <see cref="GreedyCoverage"/>。
    /// </summary>
    public const float DefaultAoeCoverageRadiusYalms = 5f;

    /// <summary>血量大的排前面；同血量按 ObjectId 升序（见 <see cref="AddRemainingTargets"/> 的注释）。</summary>
    private static bool RanksBefore(in EntitySnapshot first, in EntitySnapshot second)
    {
        var firstHp = first.MaxHp ?? 0u;
        var secondHp = second.MaxHp ?? 0u;
        if (firstHp != secondHp)
            return firstHp > secondHp;
        return first.ObjectId < second.ObjectId;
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
            // 不能把它当真实 HP 去算伤害——那是伤害模型的活。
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
        // `AddTarget` 只填身份/HP/可打性/Stamp，`DistanceMilliYalms` 留在
        // 结构体零值 0——那不是"未知"（-1），而是"贴着玩家"这个肯定性事实。
        // 今天 `IsLegal` 对 0 与 -1 的行为相同（都放过），所以决策不变；
        // 但状态里记着的事实是错的，而下一个读它的人没有理由怀疑。
        slot.DistanceMilliYalms = target.DistanceYalms is { } distance
            ? (int)Math.Round(distance * 1000f, MidpointRounding.AwayFromZero)
            : -1;

        // 碰撞箱半径观测层没有 ⇒ 显式 -1。`IsLegal` 今天根本不读它，
        // 但"没读过"不是"可以填 0"的理由：填 0 等于声明这个目标没有碰撞箱。
        slot.HitboxRadiusMilliYalms = -1;

        // **以这个目标为 AoE 中心的覆盖数**（见 `GreedyCoverage` 的注释）。
        // 需要坐标，而 `BardTarget` 不带坐标（它是策略层的值，只放决策要用的量），
        // 所以从实体表里按 ObjectId 再取一次。取不到就留 0 = 没算过。
        slot.AoeCoverage = TryCoverageAt(frame, target.ObjectId);

        // 剩余寿命：观测层**有**这个读数（`BardTarget.EstimatedRemainingLifeMs`，
        // 由 `TargetLifeEstimator` 从时间轴的 despawn 与目标的可选中剩余推），
        // 不填就等于把"还能活 3 秒"当成"活到无穷"——估值会给一个马上要消失的目标
        // 铺满一条按 45 秒计价的 DoT，而读数上看不出错。
        slot.EstimatedRemainingLifeMs = target.EstimatedRemainingLifeMs is { } lifeMs
            ? (int)Math.Min(lifeMs, int.MaxValue)
            : -1;

        ProjectEnemyStatuses(frame, ref state, ref slot, target.ObjectId, nowMs, in target);

        state.Enemies[state.EnemyCount - 1] = slot;
    }

    /// <summary>
    /// **敌人身上挂着的状态**（两条 DoT 与任何别的 debuff）逐条进这个槽位的状态表。
    ///
    /// <para>
    /// 这是 `BardProjectionMatrix.EnemyDots` 那一行的落点。一张敌人状态表都不填的话，
    /// 后果与"自身状态一条不填"同形但更隐蔽：`BardMechanics` 的 `RefreshOnly` 前提
    /// （"目标身上已经有这条状态才刷新"）在推演里恒为假，于是"刷 DoT"这条路径
    /// **结构上不在候选域里**，而决策仍然能交出一份看起来完整的方案。
    /// </para>
    /// <para>
    /// 只收**玩家施加的**那几条：`StatusSnapshot.SourceObjectId` 等于玩家才进表。
    /// 别人打的 DoT 不是诗人的资源，把它们算进"已经有这条状态"会让刷新判断凭空成立。
    /// </para>
    /// <para>
    /// **来源读不到（null）时不收下。** "收下更保守"的理由是：不收会把一条真实存在、
    /// 可能正是自己挂的 DoT 判成不存在，于是重复施加。
    /// 这条理由只在**队里只有一个诗人**时成立。实际战斗可能有 ≥2 个诗人，
    /// 此时"来源未知"最常见的成因就是**另一个诗人的 DoT**
    /// ——它和我的 DoT 状态 id 完全一样（1200/1201），只是 `SourceObjectId` 不同。
    /// 收下它的后果不是"重复施加"，而是更糟的一种：**以为自己的 DoT 还在，于是不刷新**
    /// ——快照倍率是别人的、跳伤也不是我的，而规划器把它当成自己的收益在算。
    /// </para>
    /// <para>
    /// 所以判据是正向的：只有 `SourceObjectId == playerId` 才收。
    /// 代价是"观测层读不到来源"的帧里我会把一条真是自己的 DoT 当不存在（少一条信息），
    /// 收益是**不会把别人的 DoT 算成自己的**。后者会让策略系统性错，
    /// 前者只是退化成"看不见"——而看不见有 `BardProjectionMatrix.EnemyDots` 这个缺口可以报，
    /// 算错了没有任何地方能发现。
    /// </para>
    /// <para>
    /// 到期读不到的状态**不填**：`PlanStatusSlot.IsActiveAt` 对未知到期本来就返回 false，
    /// 填进去只会占掉一个槽位（每敌容量 8）并把真正已知的挤出去。
    /// </para>
    /// </summary>
    private void ProjectEnemyStatuses(
        ICombatFrame frame,
        ref PlannerState state,
        ref PlanEnemySlot slot,
        ulong objectId,
        long nowMs,
        in BardTarget target)
    {
        var playerId = frame.Player.ObjectId;
        var count = 0;
        foreach (var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId != objectId || status.StatusId == 0)
                continue;
            // **只收玩家自己施加的**（可能有两个诗人同队）。
            //
            // 若写成 `if (status.SourceObjectId is { } source && source != playerId) continue;`，
            // 即"来源未知时也收下"，那条在单诗人队里只是保守，在双诗人队里是**错的**：
            // 另一个诗人的 DoT 与我的状态 id 相同（1200/1201），收下它会让规划器
            // 以为"我的 DoT 还在"而不刷新——快照倍率与跳伤都不是我的，却按我的收益在算。
            if (status.SourceObjectId != playerId)
            {
                _foreignEnemyStatuses++;
                continue;
            }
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
                // 必须写锁定快照，不能写 `Unlocked`：观测层每帧都给出 `CausticSnapshotMultiplier` /
                // `StormSnapshotMultiplier`（`BardSessionMemory.ProjectDotSnapshots` 在每次刷新时重拍，
                // 值来自 `BardDamageModel.CurrentMultiplier`，即"施加那一刻的面板"），
                // 所以"面板读不到"这个前提不成立。
                //
                // 后果不是"少一点精度"，而是**搜索交不出方案**：`BardRewardModel.TryResolveTickWindow`
                // 对 `DamageMultiplierMilli == UnknownMilli` 返回 false ⇒ `DotSlotValueOver` 返回 NaN
                // ⇒ `PassiveValueOver`/`TransitionReward` 返回 NaN ⇒ 每条含"等待"或推进的边都读不出分
                // ⇒ `ScoreOfSteps` 返回 NaN ⇒ 贪心播种的 incumbent 被丢掉 ⇒ `HasPlan` 恒假，
                // 于是这条路径永远交不出可提交的方案；放宽预算只会让别的路径侥幸交一条 0 分方案。
                DotSnapshot = LockDotSnapshot(in state, status.StatusId, nowMs, in target)
            };
        }
    }

    /// <summary>
    /// 给一条敌人状态拍 DoT 快照：**只认诗人那两条 DoT**，其余状态保持未锁定。
    ///
    /// <para>
    /// 非 DoT 状态留 <see cref="PlanDotSnapshot.Unlocked"/> 是刻意的：那表示"这个状态不跳伤害"，
    /// 而"这是 DoT 但面板读不到"是另一回事。后者不该出现——面板倍率由观测层逐帧给出。
    /// </para>
    /// <para>
    /// <b>增伤倍率来自观测层</b>（<see cref="BardTarget.CausticSnapshotMultiplier"/> 等，是施加那一刻
    /// 真值 <c>BardDamageModel.CurrentMultiplier</c> 的拷贝）。
    /// <b>暴击/直击发动率没有观测来源</b>（<see cref="BardState"/> 只记猛者/战斗之声/光明神三条，
    /// 看不见 <c>2216</c>/<c>2218</c>），所以按**当帧状态**用
    /// <see cref="BardRateModifiers.RatesAt"/> 算一份——那是"如果这一刻重新挂，世界会锁什么"。
    /// </para>
    /// <para>
    /// <b>为什么不填 Unknown（口径：威力要按实际生效价值 × 全部增益算）。</b>
    /// <see cref="BardRewardModel"/> 的 <c>DotSlotValueOver</c> 会把任一未知发动率
    /// 折算成整条 `NaN`——因为世界侧 <c>RuntimeFor</c> 锁的确实是完整发动率（战斗之声挂着时挂的 DoT
    /// 到期后仍按 +20% 直击结算）。填 Unknown 的后果不是"少一点精度"，而是**每条带 DoT 的边
    /// 都读不出分** ⇒ `HasPlan` 恒假。
    /// </para>
    /// <para>
    /// <b>这是近似，不是真值，必须说清楚</b>：真值锁在施加那一刻，而投影只能看到"现在"。
    /// 两条能改变发动率的增益（放浪神的小步舞曲 2216 / 军神的赞美歌 2218）在这套链路上进不了
    /// <see cref="BardState"/>，所以 DoT 挂上之后 buff 到期、或挂的时候 buff 不在，这里的发动率
    /// 会与真值差一段。选"当帧实算"而不是"Unknown"，是因为前者是一个**可对账的数**（拿当帧
    /// `frame.Statuses` 一比就知道差多少），后者是一个会让整条规划链空转的洞。
    /// </para>
    /// </summary>
    private static PlanDotSnapshot LockDotSnapshot(
        in PlannerState state, uint statusId, long nowMs, in BardTarget target)
    {
        if (statusId != BardStatusIds.CausticBite && statusId != BardStatusIds.Stormbite)
            return PlanDotSnapshot.Unlocked;

        var multiplier = statusId == BardStatusIds.CausticBite
            ? target.CausticSnapshotMultiplier
            : target.StormSnapshotMultiplier;

        // 倍率不是有限正数（NaN / 0 / 负数）⇒ 观测层这本就没读到，保持未锁定。
        if (!(multiplier > 0f) || float.IsInfinity(multiplier))
            return PlanDotSnapshot.Unlocked;

        BardRateModifiers.RatesAt(in state, nowMs, out var criticalRate, out var directRate);

        var snapshot = PlanDotSnapshot.Unlocked;
        snapshot.Lock(
            // 锁定时刻用**观测时刻**而不是施加时刻：观测层只保证"这条状态在当帧仍然挂着，
            // 且它的倍率就是这一帧读到的那个"。搜索需要的是一个不晚于 `NowMs` 的已知时刻，
            // 用它给 `TryResolveTickWindow` 的 `Math.Max(fromMs, LockedAtMs)` 定界。
            nowMs,
            (int)Math.Round(multiplier * 1_000f, MidpointRounding.AwayFromZero),
            ToMilli(criticalRate),
            ToMilli(BardRateModifiers.CriticalMultiplier),
            ToMilli(directRate),
            ToMilli(BardRateModifiers.DirectMultiplier),
            PlanFactStamp.Observed);
        return snapshot;
    }

    // 千分比：与 `BardMechanics.PlanStatusBonus` 的 `ToMilli` 同一口径（四舍五入到最近整数，
    // 不是截断）。1.15 截断会掉到 1149，而世界那一发确实是 1.15 倍。
    private static int ToMilli(float value) =>
        (int)MathF.Round(value * 1_000f, MidpointRounding.AwayFromZero);

    private static void SetGauge(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    // 距最近一个**未来** `Allowed` 窗起点还有多少毫秒；没有就是 -1。
    //
    // 口径与 `CombatTimeline.BurstAllowanceAt` 对齐：窗区间半开 `[StartMs, EndMs)`——起点那一刻
    // 已经在窗里（由 `declaredBurst` 判成 0），所以这里只找 `StartMs > nowMs` 的窗；`Forbidden`
    // 不是"爆发窗起点"，不参与等待。窗内但被 `Forbidden` 压过（allowance 为 false）也走这一支：
    // 此刻确实不在允许窗里，等待目标仍是下一个 `Allowed` 起点。
    // internal：单测要逐条钉住半开区间与 `Forbidden` 不参与等待这两条口径，不值得为此跑整场模拟。
    internal static long NextAllowedBurstStartInMs(IReadOnlyList<TimelineBurstWindow> windows, long nowMs)
    {
        var best = -1L;
        for (var index = 0; index < windows.Count; index++)
        {
            var window = windows[index];
            if (window.Mode != TimelineBurstMode.Allowed)
                continue;
            if (window.StartMs <= nowMs)
                continue;

            var remaining = window.StartMs - nowMs;
            if (best < 0 || remaining < best)
                best = remaining;
        }

        return best;
    }
}


