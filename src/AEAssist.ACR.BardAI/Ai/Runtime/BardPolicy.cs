using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 决策模型。选招只有**一条通道**：<see cref="BardSequenceSearch"/> 的序列分（<see cref="Tuning"/> 经
/// <see cref="BardValuation.FromTuning"/> 只影响估值）。最高分 ≤ 0 时返回"本帧不出手"。
/// **时间轴是决策输入**（<see cref="Timeline"/>）：用于算开窗起点与 DoT 估值终点（需要 `FightEndMs`）。
/// 缺席时开窗只看固定队友相位、估值终点不按战斗结束收紧，退化成反应式。**时间轴不参与 mask**（objective v2 §5）。
/// 本类只做装配与转发，自己不持有 lane 执行状态：会话记忆 <see cref="BardSessionMemory"/>、死亡/复活
/// <see cref="BardRecoveryController"/>、候选资格 <see cref="BardCandidateGate"/>、只读诊断
/// <see cref="BardDiagnostics"/>、搜索/选招/开窗 <see cref="BardDecisionLoop"/>，以及两条 lane 的
/// 执行/提交面 <see cref="BardResolver"/>。不写文件、不读时钟，时间只来自帧头与观测层的 `ElapsedMs`。
/// **装配入口只有一个**：`BardPolicy.Create` + <see cref="BardPolicyOptions"/>（两个便捷重载只是把基因组包成
/// options），构造函数私有；属性 setter 保留给生产的 `ReplaceTimeline` 与训练器/测试的后置赋值。
/// </summary>
public sealed class BardPolicy
{
    private readonly BardObservation _observation = new();
    private readonly BardControl _control;
    private readonly PlanConstraintSet? _constraints;
    private readonly BardValuation _valuation;

    // 死亡/复活恢复状态机（P2.5）：字段与判定整体在 `BardRecoveryController`，本类只转发读数与调用。
    private readonly BardRecoveryController _recovery = new();

    // 跨帧「会话记忆」（A1-1）：上一发 GCD、爆发窗起点、两条 DoT 的快照倍率与执行历史水位都在
    // `BardSessionMemory` 里；本类只按帧推进它、读它，不留这些字段。
    private readonly BardSessionMemory _memory = new();

    // 唯一一份收益类参数集（10 维）。估值读它，见 `BardValuation.FromTuning`。
    private readonly BardTuning _tuning;

    // 搜索 / 选招 / 开窗决策：束搜索实例、决策帧缓存、开窗迟滞与每帧一次的门都在 `BardDecisionLoop`。
    private readonly BardDecisionLoop _decision;

    // 只读诊断面（A1-5）：SecondOgcd 提交报告；本类只转发读数。
    private readonly BardDiagnostics _diagnostics = new();

    // 两条 lane 的执行 / 提交面（A1-6）：ResolveGcd / ResolveOgcd、每帧刷新与 lane 读数。
    private readonly BardResolver _resolver;

    /// <summary>
    /// **唯一装配入口**：<see cref="BardPolicyOptions"/> 的每一项落到下面同一批字段上；省略 = 生产默认
    /// （即 options 的 init 初值：模型臂 + 束搜索 8/8）。
    /// </summary>
    public static BardPolicy Create(BardPolicyOptions? options = null)
    {
        options ??= new();
        return new(options);
    }

    /// <summary>便捷重载（10 维基因组入口）：长度必须是 <see cref="BardTuning.Count"/>，null / 非 10 维当场抛。</summary>
    public static BardPolicy Create(float[] weights, BardControl? control = null)
    {
        ValidateWeights(weights);
        BardPolicyOptions options = new() { Weights = weights, Control = control };
        return Create(options);
    }

    /// <summary>便捷重载（生产入口）：直接给定唯一一份收益类参数集。</summary>
    public static BardPolicy Create(BardTuning tuning, BardControl? control = null)
    {
        BardPolicyOptions options = new() { Tuning = tuning, Control = control };
        return Create(options);
    }

    // 数组入口的校验：null / 非 10 维必须当场报错，不能静默落到先验。
    private static void ValidateWeights(float[] weights)
    {
        if (weights is null)
            throw new ArgumentNullException(nameof(weights));
        if (weights.Length != BardTuning.Count)
        {
            throw new ArgumentException(
                $"Expected {BardTuning.Count} tuning values, got {weights.Length}.",
                nameof(weights));
        }
    }

    // options 路径：`Weights` 到这里一定非 null（null 的含义是"用先验"）。
    private static BardTuning FromWeightsOrThrow(float[] weights)
    {
        ValidateWeights(weights);
        return BardTuning.FromWeights(weights);
    }

    /// <summary>唯一构造函数：**私有**，外部只能经 `Create` 装配。</summary>
    private BardPolicy(BardPolicyOptions options)
    {
        // 基因组：`Tuning` 优先；`Weights` null = 先验。
        var tuning = options.Tuning
                     ?? (options.Weights is null ? BardTuning.Prior : FromWeightsOrThrow(options.Weights));
        // `default(BardTuning)` 是 C# 结构体零值，不是先验；零值会把 DoT 窗夹到下限 3 000。
        // 生产只有 `Prior` 与训练器落盘的显式值两种来源，零值一律按先验处理，避免静默改估值。
        if (tuning == default)
            tuning = BardTuning.Prior;
        _tuning = tuning;
        // 估值口径只算一次：夹取在 `BardValuation` 里，观测层与策略共用同一份（不再各自解释）。
        _valuation = BardValuation.FromTuning(tuning);
        _observation.Valuation = _valuation;
        _control = options.Control ?? new BardControl();
        // 约束集：**永远有一份**。给了就用调用方那份（生产入口每帧往里喂玩家控制），
        // 没给就自建一份空的——调用方那份仍然会被用，自建只是"包自己的生产者不能是可选的"。
        //
        // **这条以前是 `_constraints = options.Constraints;`，即"不给就 null"，而那是个缺陷。**
        // 实测（`DeathRecoveryPolicyTests` 的死亡恢复场景，训练器与一批夹具都走
        // `BardPolicy.Create(BardTuning.Prior)`、不传 `Constraints`）：复活后的 DoT 重上门
        // 是**包自己的生产者**（`BardConstraintSource.ObserveDotGuard`），而它在
        // `if (_constraints is { } constraintSet)` 里，于是约束集为 null 时它整段不执行；
        // 恢复限制只剩 lane 上那道 `BlocksDotAfterResurrection` 否决。
        // 否决的结果是"方案提了、lane 拒了、没人接手"⇒ 复活后整整 10 秒零 GCD
        // （第一发在 28 000，复活在 18 000）。这正好是计划 §5 :107 点名的形状：
        // 恢复限制必须进**合法性**，不能只在 lane 上拦。
        _constraints = options.Constraints ?? new PlanConstraintSet();
        // **同一个实例挂两份引用**：决策循环按 `PlanConstraintSet` 判、控制层按 `IsBlocked` 判，
        // 两者必须是同一份——否则"约束改了但控制层还看着旧的"会是一条静默分叉。
        _control.Constraints = _constraints;
        // **生产默认 = 模型臂**（用户 2026-10-24 08:57 拍板）：`Beam + WindowPlan.Auto + SongPlan.Auto`。
        // A1-4 起这些默认值是决策配置快照的初值——搬家前是"属性初始化器 + 构造里再写三个 setter"，
        // 现在一次给全，快照的初值即出厂行为；S6a 起取值来自 `BardPolicyOptions`，初值不变。
        _decision = new BardDecisionLoop(
            _observation,
            _control,
            _memory,
            _recovery,
            new BardDecisionConfig
            {
                BeamDepth = options.BeamDepth,
                BeamWidth = options.BeamWidth,
                OgcdPerSlot = options.OgcdPerSlot,
                GcdBranches = options.GcdBranches,
                WindowPlan = options.WindowPlan,
                SongPlan = options.SongPlan,
                IronJawsSafetyMs = options.IronJawsSafetyMs,
                ForceWindowMs = options.ForceWindowMs,
                Tuning = _tuning,
                Constraints = _constraints,
            });
        _resolver = new BardResolver(_observation, _control, _memory, _recovery, _diagnostics, _decision, _constraints, options.Clock, options.ValueModel, options.CandidatePrior);
        // 两个接缝与时间轴：落点与搬家前的对象初始化器逐项相同（`Timeline` 走属性、诊断走 `_diagnostics`）。
        Timeline = options.Timeline ?? BardTimeline.Empty;
        OgcdCommitObserver = options.OgcdCommitObserver;
    }

    /// <summary>唯一一份收益类参数集（构造后不再变；诊断/离线读它复算估值）。</summary>
    public BardTuning Tuning => _tuning;

    public const BardWindowPlan DefaultWindowPlan = BardWindowPlan.Auto;

    /// <summary>
    /// 生产默认的歌轴：**重唱放浪神**。
    /// 依据是 2026-10-24 的实测——放浪神复唱 120 秒，若只在"没有歌在唱"时才考虑唱歌，
    /// 三首各跑满 45 秒会把周期拉到 136 秒、放浪神只盖住爆发窗的 30–40 %；改为放浪神一就绪
    /// （且计划窗落在覆盖范围内）就切过去，周期回到 120.8 秒、`songOnBurst` 100 %，
    /// `Selection` 27 724.94 → 27 995.14。玩家关掉爆发时整档退化回 <see cref="BardSongPlan.Off"/>。
    /// </summary>
    public const BardSongPlan DefaultSongPlan = BardSongPlan.Auto;

    /// <summary>
    /// 束搜索的深度（GCD 槽数）。默认 <see cref="BardSequenceSearch.DefaultDepth"/>（8 槽 = 20 秒）；
    /// 训练器 `<c>--beam-depth=</c>` 只用来做"视界够不够长"的扫描，线上不设它。
    /// </summary>
    public int BeamDepth
    {
        get => _decision.BeamDepth;
        set => _decision.BeamDepth = value;
    }

    /// <summary>
    /// 束搜索的束宽。默认 <see cref="BardSequenceSearch.DefaultBeamWidth"/>；训练器 `<c>--beam-width=</c>`。
    /// </summary>
    public int BeamWidth
    {
        get => _decision.BeamWidth;
        set => _decision.BeamWidth = value;
    }

    /// <summary>
    /// 每个 GCD 槽的 oGCD 预算（默认 <see cref="BardSequenceSearch.OgcdPerSlot"/> = 2）；
    /// 训练器 `<c>--ogcd-per-slot=</c>` 的装配面。执行层只有两个位置，所以 &gt; 2 的取值在搜索里等价于 2。
    /// </summary>
    public int OgcdPerSlot
    {
        get => _decision.OgcdPerSlot;
        set => _decision.OgcdPerSlot = value;
    }

    /// <summary>
    /// GCD 分支上限（默认 <see cref="BardSequenceSearch.GcdBranches"/> = 6）；训练器 `<c>--gcd-branches=</c>`。
    /// </summary>
    public int GcdBranches
    {
        get => _decision.GcdBranches;
        set => _decision.GcdBranches = value;
    }

    /// <summary>
    /// 模型臂的**开窗时机**：Auto（默认）由 <see cref="BardWindowPlanner"/> 算窗口起点，爆发开关只在那一拍
    /// 附近允许交；Off = 到期就交。训练器 `--window-plan=off|auto`。
    /// </summary>
    public BardWindowPlan WindowPlan
    {
        get => _decision.WindowPlan;
        set => _decision.WindowPlan = value;
    }

    /// <summary>
    /// 模型臂的**歌轴**：Auto = 放浪神复唱就绪且规划窗落在覆盖范围里时重唱放浪神（可顶掉当前歌）；
    /// Off = 只在没歌在唱时唱歌。训练器 `--song-plan=off|auto`，**只在 beam + window-plan=auto 下有效**。
    /// </summary>
    public BardSongPlan SongPlan
    {
        get => _decision.SongPlan;
        set => _decision.SongPlan = value;
    }

    /// <summary>
    /// **伶牙俐齿安全冗余**（毫秒，默认 2 000，用户设置项 `iron_jaws_safety`）：三件爆发 buff 里最后掉的
    /// 那件只剩 ≤ 它，或军神期间双 DoT 里较短的那条 ≤ 它（诗心把 GCD 压短，模型上的 2 秒在真机上会被
    /// 抖动吃掉一截）时强制补。判据在 <see cref="BardSafetyPolicy.MustRefresh"/>；0 或负数 = 关掉。
    /// 每帧由 `SyncIronJawsSafety` 从设置同步（同步时刻不变，仍在每帧门之前）。
    /// </summary>
    public long IronJawsSafetyMs
    {
        get => _decision.IronJawsSafetyMs;
        set => _decision.IronJawsSafetyMs = value;
    }

    /// <summary>
    /// **诊断**（P2b-fix3）：把某一轮爆发窗钉死在指定的绝对战斗时刻（毫秒，0 = 关）。
    /// 语义只有一条：ElapsedMs ∈ [值 − 30 000, 值] 时窗口起点就返回「值」，其余时间不做门（返回 null）。
    /// 训练器 --force-window-ms=（要 --allow-research），只给 ree 第二窗那次强制对照用。
    /// </summary>
    public long ForceWindowMs
    {
        get => _decision.ForceWindowMs;
        set => _decision.ForceWindowMs = value;
    }


    public BardSequenceDecision SequenceDecision => _decision.SequenceDecision;

    /// <summary>
    /// 本帧策略看到的状态快照（只读诊断接缝，默认路径不读）。训练器的 D4 采样器在候选观测回调里
    /// 取它，把"决策点上的特征"固定成纯值；它不改决策、也不分配。
    /// </summary>
    public BardState CurrentState => _observation.State;

    /// <summary>
    /// 本帧的根 rollout（只读诊断接缝；与 `BardDecisionLoop` 交给搜索的是同一个构造式）。
    /// 调用方只许读：数组引用归这一帧的观测层所有，搜索在推进前会自己 `Clone`。
    /// </summary>
    public BardRollout CurrentRoot => BardRollout.FromFrame(_observation.State, _observation);

    /// <summary>
    /// **训练器专用**的 `SecondOgcd` 落点观察者（默认 `null` = 生产不记账、不分配）。
    /// 接缝与口径见 <see cref="IBardOgcdCommitObserver"/>；`ogcd-loss` 在这里挂自己的实现，
    /// 包内只剩转发（T3 把 440 行诊断实现迁出发布包）。
    /// </summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver
    {
        get => _diagnostics.OgcdCommitObserver;
        set => _diagnostics.OgcdCommitObserver = value;
    }

    /// <summary>手动控制状态。生产路径每帧从设置同步，训练器按场景直接写——mask 只有一套判据。</summary>
    public BardControl Control => _control;

    /// <summary>
    /// 烈毒咬箭身上那份快照的增伤倍率（诊断/离线复算用）。它是**策略私有的跨帧事实**，存在
    /// <see cref="BardSessionMemory"/> 里：训练器的第二份观测层要靠它复算同一帧的 `Potency`。
    /// </summary>
    public float CausticSnapshotMultiplier => _memory.CausticSnapshotMultiplier;

    /// <summary>狂风蚀箭身上那份快照的增伤倍率（W1，语义同上）。</summary>
    public float StormSnapshotMultiplier => _memory.StormSnapshotMultiplier;

    /// <summary>
    /// 外部时间轴。**默认没有**（`BardTimeline.Empty`）：拿不到就等于"什么都不知道"，策略退化成纯反应式。
    /// 换战斗/换时间轴只改这一个对象。
    /// </summary>
    public BardTimeline Timeline { get; set; } = BardTimeline.Empty;

    /// <summary>
    /// 换轴：替换快照并作废开窗计划，下一帧按新轴重算。**下一帧生效**，不是重建 rotation；
    /// 起手/跨帧记录不清（它们属于战斗进程）。
    /// </summary>
    public void ReplaceTimeline(BardTimeline timeline)
    {
        Timeline = timeline;
        // 目标表/黑名单与窗口是同一份快照：观测层下一帧必须看到同一份，否则会出现“窗口已经换了、
        // 目标表还是上一场”的混轴。这里直接投影，`Refresh` 每帧也会再同步一次。
        _observation.Timeline = timeline;
        // 换场 / 换轴：开窗计划作废、每帧门重开；换轴后同一帧的 oGCD lane 也不能复用旧快照。
        _decision.Reset();
    }

    /// <summary>最近一帧第二层选中的 GCD（没有时为 <see cref="BardAction.BurstShot"/>，看 <see cref="HasGcd"/>）。</summary>
    public BardAction LastGcd => _resolver.LastGcd;

    /// <summary>
    /// 最近一帧 GCD 实际提交的目标；null = 走宿主默认（当前目标）。只有两个焦点里**另一个**
    /// 需要补 DoT 时才会带显式 object id。
    /// </summary>
    public BardTarget? LastGcdTarget => _resolver.LastGcdTarget;

    /// <summary>本场到目前为止，为“另一个焦点”提交的 DoT GCD 数（诊断；不参与决策）。</summary>
    public int TargetedDotGcds => _resolver.TargetedDotGcds;

    /// <summary>
    /// 最近一帧重建后约束集里的条数（`null` = 生产没给约束集）。
    ///
    /// <para>
    /// 只证明"重建跑了"，不证明"合并对了"——后者要看 <see cref="ConstraintVersionChanges"/>：
    /// 内容不变时版本必须不动，而"按前缀清掉外部来源"的实现会让它每帧跳一次。
    /// </para>
    /// </summary>
    public int? LastConstraintCount => _resolver.LastConstraintCount;

    /// <summary>最近一帧约束集的版本（`null` = 没有约束集）。内容变才变。</summary>
    public long? LastConstraintVersion => _resolver.LastConstraintVersion;

    /// <summary>
    /// **生产路径上约束版本一共变过几次**（只在内容真的变了时递增）。
    ///
    /// <para>
    /// 验收 4 的机械判据：控制不变、外部来源不变的连续帧里，这个计数必须不涨。
    /// 与"每帧打印版本"相比它不依赖人眼——版本抖动正是那种"看起来一切正常"的错。
    /// </para>
    /// </summary>
    public int ConstraintVersionChanges => _resolver.ConstraintVersionChanges;

    /// <summary>
    /// 约束集一共被重建过多少次（每帧至多一次）。
    ///
    /// <para>
    /// 与 <see cref="ConstraintVersionChanges"/> 是两个判据：内容不变时版本不动，
    /// 于是"同一帧被两条 lane 各重建一次"在版本上看不出来——那个计数在这里。
    /// </para>
    /// </summary>
    public int ConstraintRebuilds => _resolver.ConstraintRebuilds;

    public BardAction LastOgcd => _resolver.LastOgcd;

    public bool HasGcd => _resolver.HasGcd;

    public bool HasOgcd => _resolver.HasOgcd;

    public float LastGcdScore => _resolver.LastGcdScore;

    public float LastOgcdScore => _resolver.LastOgcdScore;

    public BardAction? LastGcdCandidate => _resolver.LastGcdCandidate;

    public BardAction? LastOgcdCandidate => _resolver.LastOgcdCandidate;

    /// <summary>
    /// **本帧的首动作 token**（计划 §5.2 ①②）。两条 lane 读同一份，宿主可据此解释"为什么这一格没动"。
    ///
    /// <para>
    /// 它每帧重签一次，<see cref="PlanFirstIntentToken.None"/> 表示本帧没有可执行的首动作
    /// （缓存里没有方案 / 方案已越视界 / 首个动作在当前状态下不合法 / 首个动作不归任一 lane）。
    /// </para>
    /// </summary>
    public PlanFirstIntentToken FirstIntent => _resolver.FirstIntent;

    /// <summary>本帧签发的计划版本（与 <see cref="FirstIntent"/> 一起读；每帧递增）。</summary>
    public long IntentVersion => _resolver.IntentVersion;

    /// <summary>
    /// **本帧规划器看到的真实状态**（只读诊断面），停在当帧投影那一格；
    /// 验收 2 的"真实状态 `NowMs` 等于帧"读这一格。语义见 <see cref="BardResolver.CurrentPlannerState"/>。
    /// </summary>
    public PlannerState CurrentPlannerState => _resolver.CurrentPlannerState;

    /// <summary>
    /// **搜索眼里的这个状态值多少**（只读诊断面）。语义见
    /// <see cref="BardResolver.EstimateValueOf"/>：生产视界内的回报，拿不到真终局时退回下界。
    /// 它恒为 `NaN` 会让最佳优先退化成贪心，而那时方案照样产得出来——所以要有回归盯着这一格。
    /// </summary>
    public float EstimateReturnToGoOf(in PlannerState state) => _resolver.EstimateValueOf(state);

    /// <summary>最近一帧 GCD lane 是不是**因为首动作 token 让了路**而返回的不决策。</summary>
    public bool LastGcdYieldedToFirstIntent => _resolver.LastGcdYieldedToFirstIntent;

    /// <summary>
    /// 最近一帧 GCD 这一发是不是**首动作 token 决定的**（不是搜索选的）。
    ///
    /// <para>
    /// 与 <see cref="LastGcdYieldedToFirstIntent"/> 合起来覆盖路由的两档：让路是"本 lane 不出手"，
    /// 这一条是"本 lane 出手，而那一手是方案说的"。两档都缺的话，`Own` 这一档就没有任何读数。
    /// </para>
    /// </summary>
    public bool LastGcdFromFirstIntent => _resolver.LastGcdFromFirstIntent;

    /// <summary>最近一帧 oGCD 这一发是不是首动作 token 决定的；语义与 <see cref="LastGcdFromFirstIntent"/> 相同。</summary>
    public bool LastOgcdFromFirstIntent => _resolver.LastOgcdFromFirstIntent;

    /// <summary>
    /// 本帧首动作 token 被拒的理由；`null` = 没被拒。诊断面：被拒后两条 lane 都静默退回搜索，
    /// 症状是"方案说先打 X、实际打了 Y"，而这三种原因是完全不同的处置。
    /// </summary>
    public string? LastIntentRejectReason => _resolver.LastIntentRejectReason;

    /// <summary>
    /// **采用一条方案**（§5.2 的 `owner.PlanOrResume` 落点）：写进桥的缓存，下一帧的首动作 token
    /// 与执行回路立刻看得见它。
    ///
    /// <para>
    /// 生产路径今天由 <c>BardPlannerBridge.RunPlannerLoop</c> 自己交方案；这个入口存在的理由是
    /// **owner 交方案必须与回路共用同一条写入路径**，否则"缓存里有方案、token 却看不见"只会在集成时暴露。
    /// 它也是测试唯一合法的交方案方式——绕过它会得到一条只验证测试写法的假链路。
    /// </para>
    /// </summary>
    public void AdoptPlan(in PlanCacheEntry entry) => _resolver.AdoptPlan(in entry);

    /// <summary>规划器执行回路是否接线（= 宿主给了一个**计算时钟**）。</summary>
    public bool PlannerLoopEnabled => _resolver.PlannerLoopEnabled;

    /// <summary>本场回路尝试过多少次搜索。</summary>
    public int PlanAttempts => _resolver.PlanAttempts;

    /// <summary>被接受进缓存的方案数。与 <see cref="EmptyPlanAttempts"/> 一起覆盖 <see cref="PlanAttempts"/>。</summary>
    public int PlansAdopted => _resolver.PlansAdopted;

    /// <summary>预算内一条完整轨迹都没交出来的次数。**不是失败**，是如实计数。</summary>
    public int EmptyPlanAttempts => _resolver.EmptyPlanAttempts;

    /// <summary>
    /// 本场执行回路真正执行了多少步（动作步 + 推进步）。
    ///
    /// <para>
    /// 这是"方案驱动执行"是否成立的**唯一直接读数**：回路跑起来（<see cref="PlanAttempts"/> &gt; 0）
    /// 且接受过方案（<see cref="PlansAdopted"/> &gt; 0）都可能发生在"交出的下一状态被丢弃"的实现上——
    /// 那时方案只被用来签首动作 token，游标一步也不前进，这个数是 0。
    /// </para>
    /// </summary>
    public int LoopStepsExecuted => _resolver.LoopStepsExecuted;

    /// <summary>回路执行过多少格**未证**方案（`IsConclusive == false`）的步。</summary>
    public int LoopProvisionalExecutions => _resolver.LoopProvisionalExecutions;

    /// <summary>回路执行过多少格已证方案（穷尽且域收全）的步。</summary>
    public int LoopConclusiveExecutions => _resolver.LoopConclusiveExecutions;

    /// <summary>
    /// 回路最近一帧的出口档。
    ///
    /// <para>
    /// `LoopStepsExecuted == 0` 时**必须**看这一格：`Waiting`（在等世界）与 `NeedsPlan`
    /// （方案每帧都被判过时）都会让执行数停在 0，但一个是正常等待、另一个是方案根本活不过一帧。
    /// 不看它就会把后者读成"回路还没热身"。
    /// </para>
    /// </summary>
    public PlanLoopOutcome LastLoopOutcome => _resolver.LastLoopOutcome;

    /// <summary>
    /// **交出去之后拿到回执、因而被划掉的那几发**（计划 §6 验收 1 的正向计数）。
    ///
    /// <para>
    /// 与 <see cref="PlanAttempts"/> 一起读：后者涨只说明在算，这一格涨才说明方案真的在推进。
    /// </para>
    /// </summary>
    public int SubmissionConsumed => _resolver.SubmissionConsumed;

    /// <summary>
    /// **把方案首动作交出去过多少次**（计划 §6 验收 1 的分母）。与 <see cref="SubmissionConsumed"/>
    /// 之差 = "交过但没拿到回执"的次数；拒绝**不偷走方案**，所以这个数会涨到宿主收下为止。
    /// </summary>
    public int SubmissionHandedOut => _resolver.SubmissionHandedOut;

    /// <summary>
    /// 上面那一发里由 **GCD lane** 交出的数量。
    /// <para>
    /// 与 <see cref="OgcdFromFirstIntentHandedOut"/> 一起构成"方案覆盖了多少机会"的唯一可靠口径：
    /// 帧里读 `LastGcd/OgcdFromFirstIntent` 会被跨帧粘住的标志骗（我先后用它量出 120 与 0
    /// 两个方向相反的错误数），而这两个计数器只在真正登记移交的那一行 +1。
    /// </para>
    /// </summary>
    public int GcdFromFirstIntentHandedOut => _resolver.GcdFromFirstIntentHandedOut;

    /// <summary>上面那一发里由 **oGCD lane** 交出的数量。</summary>
    public int OgcdFromFirstIntentHandedOut => _resolver.OgcdFromFirstIntentHandedOut;

    /// <summary>
    /// **GCD lane 这一帧方案没有说话**（等待 / 无方案 / 非法，分档见 `BardResolver.RecordPlanSilence`）。
    /// <para>
    /// 旧读数 `GcdSearchFallbacks` 已随旧束搜索入口一起删除：它的语义是"这一发最后由束搜索选出"，
    /// 而那个入口在 W2 不再存在，继续保留只会让人以为"回退还在、只是没触发"。
    /// 新读数的语义是"这一帧方案没给 GCD lane 动作"，它**不应当是 0 也不应当被追成 0**：
    /// GCD 还没转好、方案在等队列窗口、玩家禁了动作，都会落在这里。
    /// </para>
    /// <para>
    /// 它要与 <see cref="GcdFromFirstIntentHandedOut"/> 一起读：后者是"方案交了几发"，
    /// 前者是"方案没说话几帧"。两个都在涨说明方案在工作；只有前者为 0 而后者暴涨，
    /// 才说明方案链路断了。
    /// </para>
    /// </summary>
    public int GcdPlanSilences => _resolver.GcdPlanSilences;

    /// <summary>**oGCD lane 这一帧方案没有说话**（口径同 <see cref="GcdPlanSilences"/>）。</summary>
    public int OgcdPlanSilences => _resolver.OgcdPlanSilences;

    /// <summary>本帧方案说了什么：动作 / 等待（带原因）/ 没方案。</summary>
    public PlanFirstIntentReading IntentReading => _resolver.IntentReading;

    /// <summary>
    /// **oGCD lane 交出去的发数里有多少是歌**（`WanderersMinuet` / `MagesBallad` / `ArmysPaeon`）。
    /// </summary>
    /// <remarks>
    /// 这个数一旦归零，说明歌这条通道断了——但那不会在覆盖率计数器上报警：
    /// 我曾据"41 个 oGCD 机会里只有 6 次走回退"判断摘掉 oGCD 的 `Select` 损失很小，
    /// 实测歌切换 3 → 0、威力 −17 %、oGCD 46 → 20 发（`negative-results.md` §32）。
    /// 那次实测的对手是"旧 `Select` 是歌的唯一入口"，而 W2 之后歌不归束搜索管：
    /// 它由规划内核（`SingSong` / `ExpireSong` / `Repertoire`）作为一等状态转移算出来。
    /// 这个计数因此从"旧路径的见证"变成"新路径的必测项"——归零就是新方案的缺陷，要修方案。
    /// </remarks>
    public int SongHandedOut => _resolver.SongHandedOut;

    /// <summary>回路最近一次请求重算的理由。`VersionsUnchanged` 表示这一帧不是因重算而停。</summary>
    public PlanReplanReason LastLoopReplanReason => _resolver.LastLoopReplanReason;

    /// <summary>`true` = 最近一次搜索是**因为预算到期**才停的。</summary>
    public bool LastPlanBudgetExercised => _resolver.LastPlanBudgetExercised;

    /// <summary>本场累计被预算挡下过几次；为 0 时**不是**"预算很宽裕"，要先看 <see cref="PlanAttempts"/>。</summary>
    public int DeadlineStops => _resolver.DeadlineStops;

    /// <summary>最近一次交出方案是不是已证的（穷尽且域收全）；为假时它只是 incumbent。</summary>
    public bool LastPlanIsComplete => _resolver.LastPlanIsComplete;

    /// <summary>最近一次搜索因为什么停的。`HasPlan` 为假时要看这个才知道是"预算不够"还是"域穷尽了"。</summary>
    public PlanSearchStopReason LastPlanStopReason => _resolver.LastPlanStopReason;

    /// <summary>最近一次搜索展开了多少个节点。</summary>
    public int LastPlanExpandedNodes => _resolver.LastPlanExpandedNodes;

    /// <summary>最近一次搜索自己报出来的耗时（微秒）。</summary>
    public long LastPlanElapsedMicroseconds => _resolver.LastPlanElapsedMicroseconds;

    /// <summary>估值调用次数与三档命中（端到端读数的"模型到底被消费了没有"）；只读诊断面。</summary>
    public (long Calls, long Terminal, long Modelled, long ClosedForm) ValueTierCounters => _resolver.ValueTierCounters;

    /// <summary>最近一次交出去的方案的分数；`NaN` = 没有方案或分数读不出（视界之外的叶子价值还没建）。</summary>
    public float LastPlanScore => _resolver.LastPlanScore;

    /// <summary>最近一次交出去的方案的步数；0 = 没有方案。</summary>
    public int LastPlanSteps => _resolver.LastPlanSteps;

    // ── P2.5 的死亡/恢复读数（诊断；不参与打分） ─────────────────────────────────────
    /// <summary>玩家此刻是否死亡（策略自己看的边沿，不依赖时间轴）。</summary>
    public bool IsDead => _recovery.IsDead;

    public int DeathCount => _recovery.DeathCount;

    public int ResurrectionCount => _recovery.ResurrectionCount;

    /// <summary>最近一次死亡边沿的毫秒；`NeverMs` = 本场还没死过。</summary>
    public long DeathAtMs => _recovery.DeathAtMs;

    /// <summary>最近一次复活边沿的毫秒；`NeverMs` = 本场还没复活过。</summary>
    public long ResurrectedAtMs => _recovery.ResurrectedAtMs;

    /// <summary>最近一次死亡时（死前最后一帧）的爆发相位。</summary>
    public BardBurstPhase BurstPhaseAtDeath => _recovery.BurstPhaseAtDeath;

    /// <summary>最近一次死亡时记录的**死前**事实（歌/DoT/资源/爆发 buff）。</summary>
    public BardDeathSnapshot LastDeath => _recovery.LastDeath;

    /// <summary>`BurstJustOpened` 后是否仍在"等下一窗"的爆发门里。</summary>
    public bool BurstSwitchesHeld => _recovery.BurstSwitchesHeld;

    /// <summary>复活后到恢复完成之间提交的 GCD 数；`-1` = 还没恢复完成。</summary>
    public int RecoveryGcds => _recovery.RecoveryGcds;

    /// <summary>恢复完成（歌在唱或按循环推迟 + 存活焦点两条 DoT 都在）的时刻；`NeverMs` = 还没完成。</summary>
    public long RecoveryCompletedAtMs => _recovery.RecoveryCompletedAtMs;

    /// <summary>恢复完成时歌是否按循环被推迟（死在军神后等爆发窗唱放浪神；诊断）。</summary>
    public bool RecoverySongDeferred => _recovery.RecoverySongDeferred;

    /// <summary>
    /// 清掉首次观测时刻与跨帧记录（换目标/重开一场时调）：`BardAiRotationEntry` 的 `OnEnter` 与训练器
    /// 每场开头的 `Reset`。**没有独立的"进入战斗"边沿调用**——重锚由观测层识别，跨帧记录由
    /// `DropCrossFrameStateBefore` 按"记录时刻 ≥ 当前战斗时刻"作废（相等也算）。
    /// </summary>
    public void Reset()
    {
        _observation.Reset();
        _memory.Reset();
        _decision.Reset();
        _recovery.Reset();
        _diagnostics.Reset();
        _resolver.Reset();
    }

    /// <summary>
    /// 离线规划器在 `Fork()` 出来的世界上续跑时用：把策略眼里的战斗时刻锚到真实 episode 的同一时刻。
    /// **生产路径不调**。锚点换了必须让下一帧重新刷新，但跨帧记录**不清**——Fork 的语义是"接着打"。
    /// </summary>
    public void ResumeAt(long fightElapsedMs, long nowMs)
    {
        _observation.ResumeAt(fightElapsedMs, nowMs);
        _decision.InvalidateFrame();
    }

    /// <summary>
    /// 把当前帧 GCD lane 的**全部候选与分数**摊开（只给离线蒸馏读）。与 <see cref="ResolveGcd"/> 同一套
    /// mask 与打分，所以"标签不在候选里"与"分数算错"能分开。返回写入的条数。
    /// </summary>
    public int CopyGcdCandidates(Span<BardCandidateScore> destination) =>
        _decision.CopyGcdCandidates(destination);

    /// <summary>
    /// 把指定 lane 的**全部候选与分数**摊开（只给离线规划/蒸馏读）；语义同
    /// <see cref="CopyGcdCandidates"/>。
    /// </summary>
    public int CopyCandidates(BardActionTag lane, Span<BardCandidateScore> destination) =>
        _decision.CopyCandidates(lane, destination);

    /// <summary>GCD lane 的决策：返回 catalog-backed intent 或不出手。</summary>
    /// <param name="context">
    /// resolver 上下文（生产路径传入）。**传了才同步手动控制的设置**；训练器传 null，
    /// 由场景直接写 <see cref="Control"/>，这样训练不会把玩家设置当成策略的一部分。
    /// </param>
    public ResolverResult ResolveGcd(ICombatFrame frame, ICallbackContext? context = null) =>
        _resolver.ResolveGcd(frame, context, ResolverConfig);

    /// <summary>oGCD lane 的决策：返回 catalog-backed intent 或不出手。</summary>
    /// <param name="context">resolver 上下文；语义与 <see cref="ResolveGcd"/> 相同。</param>
    public ResolverResult ResolveOgcd(ICombatFrame frame, ICallbackContext? context = null) =>
        _resolver.ResolveOgcd(frame, context, ResolverConfig);

    // 执行面配置快照：每帧读当时的值，resolver 不回读策略对象（与 `BardDecisionConfig` 同一风格）。
    private BardResolverConfig ResolverConfig => new()
    {
        Tuning = _tuning,
        Timeline = Timeline,
        IronJawsSafetyMs = IronJawsSafetyMs,
    };
}

