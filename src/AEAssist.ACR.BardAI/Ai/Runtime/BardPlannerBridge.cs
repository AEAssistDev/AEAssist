using System.Globalization;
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
    // 历史上曾取 18 个 GCD 周期（45 秒 = `GeneratedFacts.DotDurationMs`），但当前事实已收敛至 15 个 GCD 周期
    // （37.5 秒 = `PlanFeatures.LookAheadMs`，见下文详述）。历史上有三条硬读数把它夹在中间：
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
    // **为什么是 15 而不是 18。**
    //
    // 18 是历史上那个"有原则"的停点：18 × `GcdSlotMs` = 45 000 ms，恰好等于 `DotDurationMs`，
    // 读作"能看见一整条 DoT 的最短视界"。早期扫描（19/20/21/22/24/26/30/48 个周期）
    // 也支持它——18 之后的收益都落在 `dot` 1 755–1 780 的噪声里，而单节点成本还在涨。
    //
    // **但那个结论是在旧策略还在兜底时测的。** W2 把两条 lane 的旧 `Select` 摘掉之后，
    // 视界长度不再只影响"看得多远"，它直接决定**方案本身**，于是 18 这个数带来一个
    // 结构性的偏差：视界恰好等于 DoT 时长 ⇒ "现在刷新"与"晚一格刷新"在视界内的跳数一样、
    // 视界外那段被免费推后 ⇒ 搜索只要碰到伶牙俐齿就刷。实测 150 秒免费场刷了 **12** 次
    // （`IronJawsIsARefreshNotASpam` 的上界是 10，`IronJawsRefreshesArePacedByTheDotWindow`
    // 要求相邻 ≥ 20 000 ms，实测 10 700 ms）。
    //
    // 15（37 500 ms）把视界收到 DoT 之内，那个偏差就不再对称：早刷与晚刷在视界内都能被
    // 看见差别。全量 1 591 条实测：18 槽 **14 红**，15 槽 **12 红**，且 15 槽让
    // `IronJawsIsARefreshNotASpam` 与 `AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants`
    // 同时转绿。
    //
    // **这个数是实测选的，不是推导的**，所以它带着一条义务：W3 一旦换了估值函数
    // （尤其 W4 的离线价值函数接进来），必须重扫这一档——18 的那套理由在新的估值下
    // 可能重新成立。加长视界（24 / 36）在同一轮里已试过并**否掉**：
    // `EveryBattleVoiceWindowContainsEnoughGcds` 变红、战斗场退回 `potency=0`。
    // **特征行与搜索共用的往前后看跨度。**
    //
    // 它原来是本类自己的常量（`15 * BardJobFacts.GcdSlotMs`）。现在改成引用
    // `PlanFeatures.LookAheadMs`：训练侧写 `OffsetRemainingMs` 用的是同一个数，
    // 两边一旦分叉就会重演 2026-11-02 那次"模型把继续打估成继续等"的事故
    // （详见 `PlanFeatures.LookAheadMs` 的注释与 `negative-results.md` 第 81 条）。
    private const long EventHorizonMs = PlanFeatures.LookAheadMs;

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
    //
    // **800 µs 是不够的，这一档是实测重钉的。** W2 删掉旧 `Select` 之后，生产装配（真实 scheduler +
    // 真服务链）的读数长成"120 秒只出 12 发 GCD、爆发开关一发没有"；探针逐个排除之后，真因是
    // **预算连一个节点都展开不了**：`PlanDeadlineSearch` 一进主循环就 `deadline.IsExpired`，
    // 报 `stop=Deadline nodes=0`（`durUs` 反而有 800–24 000，因为开销全在贪婪播种里），
    // 于是 `PlansAdopted` 只在少数几帧成、首动作大部分时间落在 oGCD 的推进步上。
    //
    // 实测（`AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants`，1200 帧 / 120 秒）：
    //   - 800 µs   → `nodes` 恒 0，GCD 12–13 发；
    //   - 4 000 µs → `nodes` 均值 1 330、峰值 5 776，GCD 48–51 发，三首歌都唱到；
    //   - 20 000 µs → `nodes` 均值约 5 400，读数与 4 000 µs 同档（GCD 48），没有额外收益。
    // 也就是说 4 ms 是这条跑道上的**收益拐点**，20 ms 只是把同一条方案的搜索做深一点。
    // 计划 §6（W3）要求 p99 ≤ 1 ms、max ≤ 2 ms——**这一档现在不满足那两条**，所以它明确是
    // 过渡值：W3 要在"同预算下换算法/换视界"里把它压回去，而不是把 4 ms 当成新标准。
    private const long ReplanBudgetMicros = 4000;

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
    // （动作 → 动画锁结束 → GCD 转好），当前视界为 15 格（37.5 秒 = `PlanFeatures.LookAheadMs`），
    // 就要 45 步以上。按格数算再留一倍余量，保证"每个 GCD 格都给得起三步"。
    // 它必须随 <see cref="EventHorizonMs"/> 一起保持一致：取 2 × 15 × 3 = 90。
    private const int PlanMaxDepth = 2 * 15 * 3;

    // 单次搜索的**节点预算**：决定答案的那把尺子，线上与离线共用同一个常量。
    //
    // 为什么答案必须由节点数决定：4 ms 墙钟预算在空机器上够展开一千多个节点、在满载时
    // 一个都展不开。实测同一个二进制：单独跑 `AiBardRunsTheProductionPipeline...` 得
    // `potency 19 415 / gcd 48`（通过），与整套 1 394 条并发跑得 `14 465 / 35`（失败）。
    // 一个"由邻居决定"的求解器在训练器与线上是两套行为，而这正是"唯一 owner"要消灭的东西。
    // 所以判据不是"这个数够大"，而是**确定性**：同样的输入必须得到同样的节点数与同样的方案。
    //
    // **250 是扫出来的，不是猜的。** W3 用 150 秒免费场逐档量质量（两次跑逐位相同）：
    //
    //   预算     60      80     100     120     150     180     200     250    2 000
    //   potency  22 380  26 260 26 510  27 105  27 595  26 585  26 585  26 585  26 585
    //
    // ⇒ **2 000 与 250 的读数逐位相同**：多出的 1 750 个节点一个字节的质量都买不到，
    // 只是把 p99 从 2.3 ms 拖到 11.5 ms。150 那一档 potency 更高，但它改变了 `IronJaws`
    // 的间距与死亡恢复的表现（4 条基准用例不再成立），说明那个"更高"是把别的行为换掉了。
    // 取 250：它是"质量与 2 000 逐位相同"的最小档，同时留出余量给之后估值函数的改动。
    //
    // 与它配套的是 `PlanFrontierHeap` 的槽位池。池化前每帧 25.2 MB 垃圾、p99 12.86 ms；
    // 池化 + 250 之后 2.75 MB、p99 2.34 ms（20 000 帧实测，5.5 倍）。计划 §6 的
    // 1 ms / 2 ms 还差一截——剩下的量在"每节点 26 条候选各自的 `IsLegal` + `Apply`
    // （7.5 KB 写时复制）"上，那需要 arena 或增量状态，属 W3 后续。
    private const int PlanNodeBudget = 250;


    private readonly BardPlanningKernel _kernel;

    // 方案缓存与预算时钟。**缓存永远建**：它是方案的唯一来源，而"方案源是否存在"
    // 不能取决于装配有没有传时钟——那会让"唯一 owner"在离线装配里整个消失（见
    // `RunPlannerLoop` 的注释）。时钟只决定**时间上界**；没有它时上界由节点预算提供。
    private readonly PlanReplanCache _cache;

    // 缓存里那份方案是"外部注入"还是"本类自算"。见 `AdoptPlan` 与 `StoreOwnPlan`。
    private bool _externalPlan;
    private readonly Func<long>? _clockMicroseconds;
    private readonly Func<PlannerState, long, float> _valueOf;

    private readonly PlanAction[] _candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];

    // 候选级先验（可选）。非 null 时，每帧在搜索给出方案之后，用先验给**当前候选域**打分；
    // 若先验的首选与方案的第一个动作不同、且领先超过 `PriorOverrideMargin`，就替换方案首步。
    //
    // **为什么只替换首步**：本仓的方案是每帧重算的（没有节流，见 `PlanPlanned` 的注释），
    // 因此真正被执行的只有第一个动作步骤；后面几步只影响版本比较与签 token 的形状。
    // 整条重排会让方案不再是一条搜索过的一致轨迹，而"首步替换 + 下一帧再搜"是自洽的。
    private readonly BardCandidatePrior? _candidatePrior;

    // 先验打分用的独立缓冲。**不能借 `_candidateBuffer`**：搜索会把候选写进自己的缓冲，
    // 而先验是在搜索**之后**才枚举候选的，共用会让两边互相覆盖。
    private readonly PlanAction[] _priorBuffer = new PlanAction[PlanCapacity.CandidateActions];
    private readonly float[] _priorFeatures = new float[PlanFeatures.Count];
    private readonly byte[] _priorMask = new byte[PlanFeatures.MaskBytes];

    /// <summary>
    /// 先验要领先多少才允许覆盖搜索的首步（单位 = 拟合时组内标准化的威力）。
    ///
    /// <para>
    /// **0.6 是扫出来的**（32 seed，同 seed 配对，基线 = 不装先验）：
    /// 0.3 → −12.34 %、0.6 → −0.73 %、1.2 → −0.37 %、2.5 → −0.25 % —— 一路都对不上，
    /// 因为"让先验改 GCD 的顺序"本身就在和搜索最强的那一半打架。把覆盖限制在 **oGCD**
    /// （见 <see cref="AllowsPriorOverride"/>）之后同一条扫描变成 0.3 → +0.80 %、
    /// **0.6 → +0.95 %**、1.2 → −0.13 %；留出 64 seed（10064–10127）0.6 是 **+0.69 %**
    /// （CI [+0.20 %, +1.18 %]，46/64 改善）。
    /// </para>
    /// </summary>
    private const float PriorOverrideMargin = 0.6f;

    /// <summary>
    /// 先验只允许覆盖 **oGCD** 的首步。
    ///
    /// <para>
    /// GCD 的先后是搜索最擅长的那一半（它按 37.5 秒的 ledger 比较整条轨迹），而先验是单步打分；
    /// 让单步打分去改 GCD 顺序，实测把 −0.4 % 变成 −12 %（见上）。oGCD 不同：它们不占 GCD 槽，
    /// 先后只影响"这一发能不能赶进爆发窗"，正是标签要回答的那种局部问题。
    /// </para>
    /// </summary>
    private const bool PriorOgcdOnly = true;

    /// <summary>先验覆盖过多少次首步（0 = 装着但从不触发，读数与空转要认真区分）。</summary>
    public long CandidatePriorOverrides { get; private set; }

    /// <summary>先验被问过多少次（每个决策帧一次，即使没覆盖）。</summary>
    public long CandidatePriorQueries { get; private set; }
    private long _lastPlanAttemptMs = long.MinValue;

    // 缓存键四元组的派生。**必须跨帧复用**：每帧新建一个的话状态版本永远从 1 开始，
    // "世界变了"这一档就永远是死的（见 `PlanDeclaredVersions` 的文档）。
    private readonly PlanDeclaredVersions _versions = new();

    // 投影那一半（含生命周期发号器、缺口清单、容量溢出计数）。见 `BardStateProjector`。
    private readonly BardStateProjector _projector = new();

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
    public BardPlannerBridge(PlanConstraintSet? constraints = null, ICombatRoutineClock? clock = null, LoadedPlanModel? valueModel = null, BardCandidatePrior? candidatePrior = null)
    {
        _kernel = new BardPlanningKernel(KernelHorizonMs, constraints: constraints);
        _cache = new PlanReplanCache();
        _intents = new BardFirstIntentPort(_kernel, _cache, () => ProjectedState);
        _values = new BardValueEstimator(_kernel, EventHorizonMs, valueModel);
        _valueOf = _values.EstimateReturnToGo;
        _candidatePrior = candidatePrior;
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

    // 投影读数**全部转发给 `_projector`**：这些数由投影期间累积，桥只是它们的出口。
    // 转发而不是复制，是为了让"容量满了没进投影"这类计数只有一个家（复制一份就会两处不同步）。

    /// <summary>累计因为容量已满而**没有**进投影的目标数。</summary>
    public long DroppedTargets => _projector.DroppedTargets;

    /// <summary>累计因为容量已满而**没有**进投影的自身状态条数（容量 <see cref="PlanCapacity.SelfStatuses"/>）。</summary>
    public long DroppedSelfStatuses => _projector.DroppedSelfStatuses;

    /// <summary>累计因为容量已满而**没有**进投影的在途动作条数（容量 <see cref="PlanCapacity.InFlight"/>）。</summary>
    public long DroppedInFlight => _projector.DroppedInFlight;

    /// <summary>
    /// 累计因为容量已满而**没有**进投影的敌人状态条数
    /// （容量 <see cref="PlanCapacity.EnemyStatusesPerEnemy"/>）。
    /// </summary>
    public long DroppedEnemyStatuses => _projector.DroppedEnemyStatuses;

    /// <summary>
    /// 累计因为**不是自己施加的**而没有进投影的敌人状态条数（双诗人队里最常见的就是另一个诗人的 DoT）。
    ///
    /// <para>
    /// 与 <see cref="DroppedEnemyStatuses"/> 分开报：那一条是容量，这一条是归属。
    /// 这个数长期非零说明队里真的有别的诗人在铺 DoT，规划器看到的是"我的两条 DoT 都在/不在"，
    /// 而不是"目标身上有几条 DoT"——这两件事在双诗人队里会分叉。
    /// </para>
    /// </summary>
    public long ForeignEnemyStatuses => _projector.ForeignEnemyStatuses;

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
    public IReadOnlyList<string> ProjectionGaps => _projector.ProjectionGaps;

    /// <summary>
    /// 本帧时间轴投影的读数：写了几条、丢了几条、下一个里程碑在哪。
    ///
    /// <para>
    /// <b>为什么它必须能被读出来。</b> 时间轴缺席与"时间轴在但不影响这一帧"在决策上完全同形，
    /// 而它们是完全不同的两件事：前者是"没有输入"，后者是"输入了但没用上"。
    /// `Dropped &gt; 0` 尤其不能静默——截断掉的远期事件正是"为什么不躲"的答案。
    /// </para>
    /// </summary>
    public BardTimelineProjection.Result TimelineProjection => _projector.TimelineProjection;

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
        _projector.Reset();
        _versions.Reset();
        _state = default;
        ProjectedState = default;
        DeclaredVersions = default;
        LastEventKind = null;
        LastEventAtMs = PlannerClock.UnknownMs;
        AdvanceCount = 0;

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
        _values.ResetCounters();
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
    /// <summary>
    /// 采纳一份**别处算好**的方案（训练器对照臂、脚本宿主、契约测试）。
    ///
    /// <para>
    /// 它与本类每帧自算的方案是两个有先后的层：注入品在被消费完之前，自算不再覆盖它。
    /// 判据不能靠条目上的字段（自算方案大多停在 `Deadline`/`Depth`，与注入品长得一样），
    /// 所以在这里显式记一笔 `_externalPlan`，等它 `IsUsableAt` 为假时自动交还给自算。
    /// </para>
    /// </summary>
    public void AdoptPlan(in PlanCacheEntry entry)
    {
        _cache.Store(entry);
        _externalPlan = true;
    }

    /// <summary>本类自己产出的方案。走这条就不打"外部注入"的标记，于是下一帧照常重算。</summary>
    private void StoreOwnPlan(in PlanCacheEntry entry)
    {
        _cache.Store(entry);
        _externalPlan = false;
    }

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

    // **首动作端口**：读方案、判合法性、签 token。它需要"这一刻的投影"，而投影的
    // 唯一持有者是本类（`ProjectedState`），所以用闭包把读取口交给它，而不是让它
    // 自己缓存一份快照——缓存一份就会让 `IsLegal` 判在上一帧的世界里。
    private readonly BardFirstIntentPort _intents;

    /// <summary>
    /// 把当帧**方案**里的首个动作读成一张首动作 token（计划 §5.2 ①）。
    /// 实现见 <see cref="BardFirstIntentPort.TryReadFirstIntent"/>。
    /// </summary>
    public bool TryReadFirstIntent(long nowMs, long planVersion, out PlanFirstIntentToken token) =>
        _intents.TryReadFirstIntent(nowMs, planVersion, out token);

    /// <summary>
    /// **owner 这一帧的意见**：动作、等待（带原因与下一次复查时刻）、或"没有方案"。
    /// 实现见 <see cref="BardFirstIntentPort.ReadFirstIntent"/>。
    /// </summary>
    public PlanFirstIntentReading ReadFirstIntent(long nowMs, long planVersion, in ExecutionWindow window) =>
        _intents.ReadFirstIntent(nowMs, planVersion, in window);

    /// <summary>
    /// **记下"首动作已经交出去了"**，于是下一帧不再从同一格重签。
    /// 实现见 <see cref="BardFirstIntentPort.ConsumeFirstIntent"/>。
    /// </summary>
    public void ConsumeFirstIntent() => _intents.ConsumeFirstIntent();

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
        _state = Project(observation, frame);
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
    /// 把当帧观测投影成规划起点状态（实现搬到了 <see cref="BardStateProjector"/>）。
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
    private PlannerState Project(BardObservation observation, ICombatFrame frame) =>
        _projector.Project(_kernel, observation, frame);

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
        // **这里不再有"没有时钟就整条回路不存在"的早退。**
        //
        // 那一行是这个文件里最贵的一处错误：`Clock` 曾经同时是"亚帧时钟"与"要不要开规划器"的
        // 开关，于是**凡是没传时钟的装配**（训练器 10 处 `BardPolicy.Create`、fidelity 的脚本宿主、
        // `BardPolicy.Create()`、`DeathRecoveryMatrix`）规划器整条链不存在、`TryReadFirstIntent`
        // 恒 false，两条 lane 只能各自去问束搜索——"唯一 owner"于是在那些路径上根本不成立，
        // 而读数上看不出区别（覆盖率计数器照常涨）。
        //
        // **决定方案的是节点数，不是墙钟。**
        //
        // 这里原来是"有时钟就按 4 ms 墙钟掐、没时钟才用节点数"。那条分工有一个致命的形状：
        // **同一份输入在不同机器负载下得出不同方案**。实测证据是同一个二进制、同一份代码：
        // `AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants` 单独跑两次都
        // `potency 19 415 / gcd 48 / 通过`；紧接着与那 1 394 条一起跑就退成
        // `potency 14 465 / gcd 35 / 失败`——差别只在于邻居占了多少 CPU。
        //
        // 那不只是"读数不好看"：`PlanDeadlineSearch` 的播种段一旦在墙钟上被掐死就交白卷，
        // 于是整帧没有方案、两条 lane 都不出手，而这在训练器与线上是**两套不同的行为**。
        // 计划 §5 要求"同一帧至多一次求解、可观测地证明"，而一个由邻居决定答案的求解器
        // 连"同一个解法"都谈不上。
        //
        // 所以现在**两份装配走同一条路径**：`PlanDeadline.Unbounded` + `PlanNodeBudget`。
        // `ReplanBudgetMicros` 降级成**只被记录、不被执行**的目标值——真机上"这一帧花了多久"
        // 由 `LastPlanElapsedMicroseconds` 如实报出来供 W3 收口，但它不再能改变方案。
        // 计划 §6 要求的 p99 ≤ 1 ms 因此变成"W3 要把这个算法做快"，而不是
        // "用墙钟把答案切碎到看起来很快"。
        var deadline = PlanDeadline.Unbounded;
        var horizon = _state.NowMs + EventHorizonMs;
        var nodeBudget = PlanNodeBudget;

        // **外部注入的方案压过自算的方案。**
        //
        // `AdoptPlan` 是"别处已经算好了"的入口（训练器的对照臂、脚本宿主、契约测试）。
        // 它原来是"只写缓存"，而每帧都会重算一次并覆盖它 —— 于是注入**一帧就失效**，
        // 读数长成"方案给了 Iron Jaws、lane 却出 BurstShot"。那不是注入方写错了，
        // 是这里没有把"谁说了算"表达出来。
        //
        // 判据不能用 `IsConclusive`：自算的方案大多停在 `Deadline`/`Depth`，那也是 false，
        // 拿它当"这是注入的"会连自算方案一起冻住。所以由 `_externalPlan` 显式记账：
        // 经公开 `AdoptPlan` 进来的是注入，本类自己产出的走 `StoreOwnPlan`。
        // 注入品被消费完（`IsUsableAt` 为假）后自动恢复自算。
        if (_externalPlan)
        {
            PlanAttempts++;
            return;
        }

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

        var plan = PlanDeadlineSearch.Run(
            _kernel, _state, horizon, deadline, PlanMaxDepth, _valueOf, _candidateBuffer, nodeBudget);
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
        var steps = _candidatePrior is null ? plan.Steps : ApplyCandidatePrior(plan.Steps);
        StoreOwnPlan(new PlanCacheEntry(DeclaredVersions, steps, _state.NowMs, horizon, plan.Score)
        {
            IsConclusive = plan.IsComplete,
        });

        PlansAdopted++;
        LastPlanScore = plan.Score;
        LastPlanSteps = plan.StepCount;
    }

    /// <summary>
    /// 用候选级先验覆盖方案的**第一步**动作。
    ///
    /// <para>
    /// 触发条件三条，缺一不可：①这一帧的方案首步是**动作**（推进步骤没有动作可比）；
    /// ②先验在这个局面上有参数；③首选与方案首步不同，且领先超过 <see cref="PriorOverrideMargin"/>。
    /// 余量是必须的：先验是线性模型，同分附近的排序本身不可靠，而搜索给出的那条至少是一条
    /// 完整轨迹的首步——只在先验明确更优时才值得破坏它。
    /// </para>
    /// <para>
    /// 覆盖只改首步，`steps` 的其余部分原样保留；缓存的分数也保持搜索那一份，
    /// 因为"这条轨迹值多少"是搜索的结论，不该被一次局部替换冒名顶替。因此这里同时记
    /// <see cref="CandidatePriorOverrides"/>，让"装着但从不触发"和"装了但结论不同"可分辨。
    /// </para>
    /// </summary>
    private PlanStep[] ApplyCandidatePrior(PlanStep[] steps)
    {
        CandidatePriorQueries++;
        if (steps.Length == 0 || !steps[0].IsAction)
            return steps;

        var prior = _candidatePrior!;
        PlanFeatures.Write(in _state, prior.LookAheadMs, _priorFeatures, _priorMask);

        var first = steps[0].Action;
        var firstScored = TryScoreAction(first, out var firstScore);
        var count = _kernel.CandidateActions(in _state, _priorBuffer, out _);

        var bestAction = first;
        var bestScore = firstScored ? firstScore : float.NegativeInfinity;
        var found = false;
        for (var index = 0; index < count; index++)
        {
            var candidate = _priorBuffer[index];
            if (candidate.Kind == PlanActionKind.Wait)
                continue;

            var spec = BardActionTable.Find(candidate.ActionId);
            if (spec is null || !prior.TryScore(spec, _priorFeatures, out var score))
                continue;

            // 只允许覆盖成 oGCD：理由与读数见 `PriorOgcdOnly`。
            if (PriorOgcdOnly && candidate.Kind != PlanActionKind.Ogcd)
                continue;

            if (!found || score > bestScore)
            {
                found = true;
                bestScore = score;
                bestAction = candidate;
            }
        }

        if (!found || bestAction.ActionId == first.ActionId)
            return steps;

        // 方案首步没有参数时**不覆盖**：先验对它没有意见，而我们没有任何依据说另一个动作更好。
        // （实测：一旦允许这条分支，未参与训练的爆破箭/绝峰箭那一格会被随便一个动作顶掉，
        // 整场读数在十几个 seed 上全线下降——那是把"先验没意见"读成了"先验反对"。）
        if (!firstScored)
            return steps;

        if (bestScore - firstScore <= PriorOverrideMargin)
            return steps;

        var patched = new PlanStep[steps.Length];
        Array.Copy(steps, patched, steps.Length);
        patched[0] = PlanStep.FromAction(bestAction);
        CandidatePriorOverrides++;
        return patched;
    }

    /// <summary>先验对方案首步的打分；没有参数时返回 false。</summary>
    private bool TryScoreAction(in PlanAction action, out float score)
    {
        score = 0f;
        var spec = BardActionTable.Find(action.ActionId);
        return spec is not null && _candidatePrior!.TryScore(spec, _priorFeatures, out score);
    }

    // **状态估值**：三档互斥（内核终止值 → 离线模型 → 闭式下界）。见 `BardValueEstimator`。    // 搜索拿到的是它的方法组，所以估值只在这一处被选择，而不是在搜索里再分一次支。
    private readonly BardValueEstimator _values;

    /// <summary>估值函数的调用次数（P0.1）。四档之和必须恒等于它。</summary>
    public long ValueCalls => _values.Calls;

    /// <summary>档一命中：内核终止值。</summary>
    public long ValueTerminalHits => _values.TerminalHits;

    /// <summary>档二命中：W4 离线价值模型。</summary>
    public long ValueModelledHits => _values.ModelledHits;

    /// <summary>档三命中：闭式兜底 <c>HorizonScore + BuffCarryValue</c>。</summary>
    public long ValueClosedFormHits => _values.ClosedFormHits;

    /// <summary>模型在、但输入越界被退回的次数（模型覆盖率读数，不是异常）。</summary>
    public long ValueModelRejectedHits => _values.ModelRejectedHits;

    /// <summary>
    /// **P0.1 的加法恒等式**：三档互斥，任何一次调用恰好落进一个档位。
    ///
    /// <para>
    /// 它是一条**可机械判定**的自检：只要有一档不为 0，就说明那条分支在生产上真的被走过；
    /// 反过来，`ValueCalls` 在涨而 `ValueModelledHits` 恒为 0，就直接证明"离线模型在这条路径上没被消费"，
    /// 不必再靠"改了模型读数不动的"去反推。
    /// </para>
    /// </summary>
    public bool ValueTiersSumToCalls =>
        ValueTerminalHits + ValueModelledHits + ValueClosedFormHits == ValueCalls;

    /// <summary>
    /// **同一个估值函数对外的只读入口**：给回归用，让它能问"搜索眼里的这个状态值多少"。
    /// 实现见 <see cref="BardValueEstimator.EstimateValueOf"/>。
    /// </summary>
    public float EstimateValueOf(in PlannerState state) => _values.EstimateValueOf(in state);
}
