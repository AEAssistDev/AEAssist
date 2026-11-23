using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;
using AEAssist.ACR.BardAI.Policy;

namespace AEAssist4.BardAI.Trainer;

/// <summary>这一场由谁决策。</summary>
public enum TrainerRotation : byte
{
    /// <summary>训练出来的两层策略（<see cref="BardPolicy"/>）。</summary>
    Ai,
    /// <summary>手写 3G 起手 + 优先级表（对照组）。</summary>
    Handwritten
}

/// <summary>一次推演的参数。</summary>
public readonly record struct EpisodeOptions(
    // 推演时长（模拟毫秒）。默认 150 秒：120 秒看不到 2 分钟爆发窗口的第二个完整循环，
    // 而"军神收尾 → 换歌 10 秒加速 → 下一套爆发"这条正是第 2 个窗口里的收益。
    int DurationMs = 150_000,
    // 一步的世界演化时长。
    int StepMs = 100,
    // 一步里生产管线求值几次（与 `CombatRunCheck.EvaluationsPerStep` 同口径）。
    int EvaluationsPerStep = 2,
    // 这一场的时间轴；null = 全程可打（木桩）。场景自带时间轴时以场景为准。
    FightSchedule? Schedule = null,
    // 把时间轴喂给策略。false = 同一场里策略"看不见未来"，用来量时间轴输入值多少。
    bool FeedTimeline = true,
    // 这一场的 rotation：AI 策略 / 手写对照组。
    TrainerRotation Rotation = TrainerRotation.Ai,
    // AI 策略要请求的起手 plan key（null = 不请求，起手也交给策略）。
    string? OpenerPlanKey = null,
    // 起手的**期望落点**：双团辅落在第几个 GCD（1 起算）。0 = 从 `OpenerPlanKey` 推（没给 key 就是 0）。
    //
    // 起手是玩家配置项，训练只产出"第 N 拍开完团辅"这个期望。所以这条与
    // `OpenerPlanKey` 是**两条独立的路**：给了 key 会额外跑固定序列（离线对照用），给了拍数则只让
    // 候选门压住三件增伤直到那一拍——训练器要搜的就是后者。
    byte TargetBurstGcd = 0,
    // 队伍相位平移（毫秒，`--party-shift-ms`）：正 = 队友的爆发窗与支援窗整体更晚。
    //
    // 不同起手是为不同队伍准备的（有的队伍第 2 拍就吃到增益，有的第 3 / 4 拍）。
    // 世界只声明一份默认相位，要回答"这套起手适合哪支队伍"就得在多个相位下各评一次。0 = 不动，
    // 读数与引入前逐位相同。
    long PartyShiftMs = 0,
    // 起手这一段喝不喝爆发药（`--opener-potion=on|off`）。起手的第二个期望维度。
    // true = 按 `BardPotionRule` 的既有时机在双团辅落地后喝；false = 这一整段起手不喝，
    // 第一瓶留到下一个爆发窗头（与 Icy Veins 的"留到更大的爆发"同向）。
    bool OpenerUsePotion = true,
    // 跑道：true = GCD 就绪（开打那一刻，见 `TrainingWorld.Create`）；false = GCD 刚打出去。
    bool PullReady = true,
    // 这一场的运气脚本（鹰眼 / 诗心）。null = 不在这里声明——世界保持它被建好时的 proc 来源
    //（训练/评测默认是内置节拍；FFLogs 重放在自己的 rotation 工厂里声明）。非 null 时在推演开始前落地。
    SimulatedProcScript? ProcScript = null,
    // 观察窗（窗内期望伤害读数的差分区间）。null/空 = 不拍快照、读数逐位不变；
    // 窗与窗可以不相邻。只读——加不加它都不改决策。
    IReadOnlyList<(long StartMs, long EndMs)>? WatchWindows = null,
    // B：歌轴（--song-plan=off|auto）。只影响复活后要不要主动续歌：正常循环换哪首歌由 L2 的
    // Song 位决定，不读这里。Off = 复活后不主动续，等下一次决策自然唱。
    BardSongPlan SongPlan = BardSongPlan.Auto,
    // KPI 采样（`--kpi`，默认 false）。关掉时行为与读数逐位不变；打开只是多记一份只读采样环，
    // 不参与决策、不进目标。手写/重放臂没有策略观测面，开了也采不到（`EpisodeResult.KpiSamples` 为 null）。
    bool CollectKpi = false,
    // 训练期扰动种子（`train --perturb=<seed>`）。null = 关，评估路径恒为 null。
    // 非 null 时 `Run` 用 `TrainingPerturbation.For(seed, 场景)` 落地偏移；eval/run/trace 的 CLI 直接拒绝它。
    int? PerturbSeed = null,
    // 倒计时：非 null 时世界以"还有这么多毫秒开怪"起步（`InCombat = false` + 倒计时读数）。
    // null（默认）= 直接以开打态起步，读数与引入前逐位相同。
    //
    // 存在的理由：倒计时期间的出手现在全由规划器算（`PlannerState.InCountdown` +
    // `BardPlanningKernel` 的预拉门），而那条路径只有在世界真的报倒计时时才被走到。
    long? CountdownMs = null,
    // 技能速度（`--skill-speed`，1000–1300）：null = 世界 2500ms 基准（逐位不变）。
    // 非 null 时世界用 `SetSkillSpeed` 在 `DeclareRange` 之前改写 GCD 复唱与 DoT 速度。
    uint? SkillSpeed = null,
    // GCD 抖动（`--gcd-jitter-ms`）：0 = 关（逐位不变）；正数时每格在基准复唱上加 0..N 毫秒，
    // 种子由场景名与幅度派生，不用随机时钟。
    int GcdJitterMs = 0,
    // 动画锁档位（`--lock-profile`）：默认档与今天的动作表逐位一致；压力档只改锁值。
    BardLockProfileKind LockProfile = BardLockProfileKind.Default,
    // 起手量谱（`--soul` / `--rep` / `--codas`）：0 = 今天的空量谱（逐位不变）。
    // 三者都走世界现有的 `SetGauge`，不新增 JobPack 事实字段。
    byte StartSoulVoice = 0,
    byte StartRepertoire = 0,
    byte StartCodas = 0,
    // 显式 `--episode-ms`：true 时盖过场景自带的时长（free 场景钉死 150000 ms）。
    bool DurationOverride = false,
    // 整场禁用爆发药（`--potion=off`）：false（默认）= 保持既有行为。true 时固定起手里不生成药水步，
    // 稳态药水规则也被 gate 压住——读数是"这一场 0 瓶药"，不是"起手先把药留到下一个窗"。
    bool SuppressPotion = false,
    // 歌轴余量（`--song-cycle-slack`，毫秒，0–5000）：-1 = 不给（用排班表原样，默认路径逐位不变）；
    // ≥0 = 用 `SchedulePlan.WithSongCycleSlack` 换一条歌轴（只动切点提前量，爆发窗头不动）。
    // 存在的理由：回答"余量 0（切点与复唱就绪重合）到底亏多少"必须能在同一二进制上对拍。
    // 读它的是 `EpisodePolicyOptions.ToPolicyOptions`（CLI 装策略那条路）。直接注入 `BardPolicy`
    // 的调用方必须让策略自己带上同一个余量：不一致时 `Run` 直接抛（不许一个静默生效、另一个静默忽略）。
    long SongCycleSlackMs = -1)
{
    /// <summary>
    /// 这一场的"起手打几发 GCD 之后队伍开团辅"（2..4）。**策略与世界读同一份**：
    /// 策略用它定支援窗相位与四件团辅的落拍（<see cref="BardPolicyOptions.PartyWindowStartMs"/>），
    /// 世界用它把支援窗平移过去（<see cref="PartyPhaseShift"/>）。
    ///
    /// <para>
    /// 口径：显式给了 <see cref="TargetBurstGcd"/>（训练器搜的那一维）就用它；否则从
    /// <see cref="OpenerPlanKey"/> 推；都没有就是出厂档位（3 发 = 第 7.5 秒进窗）。
    /// </para>
    /// </summary>
    public byte BurstStartGcd
    {
        get
        {
            var ordinal = TargetBurstGcd > 0
                ? TargetBurstGcd
                : BardOpenerExpectation.For(OpenerPlanKey).TargetBurstGcd;
            return ordinal > 0
                ? BardPartyWindow.ClampBurstStartGcd(ordinal)
                : BardPartyWindow.DefaultBurstStartGcd;
        }
    }
}

/// <summary>
/// 用生产调度器跑一场诗人战斗：`CombatFramePublisher` 发帧 → `CombatScheduler.ExecuteFrame` →
/// `WorldExecutionHost` 把意图落到 `SimulatedCombatWorld`。训练器不初始化 Core/DI，
/// 但调度、窗口、结算、attempt 确认全部是 Core 里那一份实现（不是训练器另写的近似）。
///
/// 时间推进与 `--combat-run` 同形：每 100ms 推进世界一次，然后在同一份世界上连续求值两次，
/// 两次之间世界不演化。
///
/// 场景只改 `BardPolicy.Control`：训练器不走设置（没有 context），所以在开跑前直接把
/// "爆发/DoT 关掉、这些技能禁用"写进控制状态；包内 mask 是同一份代码，两边不会各理解一套。
///
/// 时间轴由世界自己落地（`SetSchedule`）：本类只把 `options.Schedule` 交给世界，不参与
/// "这一秒能不能打"的判定。漏拍罚与 DoT 上界都从世界的累计读数推（`ForcedIdleMs`/`InvulnerableMs`），
/// 所以换了时间轴不用改这里一行。
/// </summary>
public sealed class BardEpisodeRunner
{
    // 十分钟跑道要装得下整场：~230 发 GCD + ~250 发 oGCD。这些是诊断用的定长缓冲，
    // 满了就静默不记（不抛）——它们只影响报告，不影响推演与得分。
    private const int TraceCapacity = 2_048;
    private const int GcdCapacity = 1_024;
    // 决策快照容量：按这一场的规模算（`duration / step * evaluations + 余量`），上限 32 768。
    // 列表初始容量仍然很小、按需增长；短场次不会预分配大数组。
    private const int MinDecisionCapacity = 4_096;
    private const int MaxDecisionCapacity = 32_768;
    private int _decisionCapacity = MinDecisionCapacity;
    private bool _decisionsTruncated;

    // 一次爆发包覆盖的时长（与包内 `BardPolicy.BurstWindowMs` 同口径：猛者/战斗之声/光明神都是 20 秒）。
    private const int BurstWindowMs = 20_000;

    // 一格 GCD 的判定上限：GCD 基准 + 200ms 容差。从基准推，不写死。
    private static long VoluntaryGapMs => (long)SimulatedActionTiming.GcdRecastMs + 200;

    private readonly SimulatedCombatWorld _world;
    private readonly WorldFramePump _pump;
    private readonly BardPolicy? _policy;
    private readonly BardControl _control;
    private readonly Action<CombatFrame> _callback;

    // GCD 抖动：null = 不开（默认），`Run` 按本场 options 落地。流的状态只前进不重置，
    // 所以同一场里每格只掷一次；跨场复用 runner 时由 `Run` 重建。
    private GcdJitterStream? _gcdJitter;
    private long _gcdJitterBaseMs;
    private int _gcdJitterMaxMs;

    // 世界回执只用于诊断，不再喂给任何计划。

    // KPI 采样器：由 `Run` 按这一场的开关落地（同一个 runner 会被连跑几场），关掉或没有策略
    // 观测面时为 null。不是 readonly：`Run` 是它唯一的赋值点，C# 的 readonly 字段只能构造函数赋值。
    private BardKpiSampler? _kpi;

    // KPI 专用观测层（另一份对象，只给采样读）：策略自己那份只在某条 lane 打开时才刷新
    //（动画锁里两条 lane 都关），拿它的 `State` 当逐帧事实会停在最多一两秒之前。这里每帧刷新，
    // 与 `_kpi` 同生同死；它只读帧、不碰策略，对决策与读数没有任何影响。
    private BardObservation? _kpiObservation;

    // DoT 快照追踪（采样器自己逐帧判施加/刷新帧；策略那份只在其 lane 刷新时才更新）。
    private readonly BardKpiDotSnapshotTracker _kpiDotSnapshots = new();

    /// <summary>
    /// 结算前接缝：世界推进完、调度器还没执行时回调一次（参数是那一毫秒的世界时刻，与
    /// <see cref="EpisodeTrace.AtMs"/> 同源）。`analyze inventory` 在这里用 <see cref="Charges"/>
    /// 读"这一发<b>消费之前</b>的层数"。为 null 时一行都不执行——默认路径逐位不变。
    /// </summary>
    internal Action<long>? BeforeSettlement { get; set; }

    // 九项观测读数：每场一份，逐帧只读取数。没有策略的场次也照记世界侧读数。
    private EpisodeObservability _observability = new();
    // 本场开跑时的三个只读计数基线（策略对象跨场复用，读数是差值）。
    private int _weaveDeniedAtStart;
    private int _songBlockAtStart;
    private int _burstSkipAtStart;

    private readonly List<EpisodeTrace> _trace = new(256);

    // 诊断用：每发提交时刻的（灵魂之声、诗心层数），只给 `trace` 命令打印，不进 KPI。
    private readonly List<(long AtMs, int SoulVoice, int Repertoire)> _gaugeAtSubmit = new(256);
    internal IReadOnlyList<(long AtMs, int SoulVoice, int Repertoire)> GaugeAtSubmit => _gaugeAtSubmit;
    private readonly List<long> _gcdTimes = new(128);

    // 观察窗（`EpisodeOptions.WatchWindows`）与它们在起点/终点第一次被跨过时的
    // `TotalExpectedDamage` 快照。null = 那个边界还没走到。每次 `Run` 重新落地一遍
    //（窗内期望伤害是这一场的差分，不能跨 episode 复用）。
    private readonly List<(long StartMs, long EndMs)> _watchWindows = new();
    private double?[] _windowStartValues = [];
    private double?[] _windowEndValues = [];
    private double?[] _windowStartPotency = [];
    private double?[] _windowEndPotency = [];
    private int _seenRequests;
    private int _gcdGaps;
    private long _forcedIdleAtLastGcd;
    private int _violations;
    private EpisodeScenario _scenario = EpisodeScenario.Free;
    private long _maxGcdIntervalMs;
    private readonly Dictionary<ContractErrorCode, int> _failures = new();
    private readonly List<DecisionTrace> _decisions = new(240);

    /// <summary>
    /// AI 策略一场。`openerPlanKey` 非 null 时声明固定起手 plan（离线对照臂；线上装配不声明）；
    /// null = 连起手也交给策略逐帧排（"AI 自己规划起手"的对照臂）。
    /// </summary>
    /// <param name="policy">这一场的策略。</param>
    /// <param name="openerPlanKey">起手 plan key；null = 起手也交给策略。</param>
    /// <param name="pullReady">跑道：true = GCD 就绪（开打那一刻）。</param>
    /// <param name="gcdDurationMs">
    /// GCD 有效复唱覆盖；null = 世界默认。训练扰动在这里落 GCD 余量（`Train` 的入口会传），
    /// 直接构造 runner 时 `Run` 也会补一次同样的值——两条路给的是同一个绝对值。
    /// </param>
    public BardEpisodeRunner(
        BardPolicy policy,
        string? openerPlanKey = null,
        bool pullReady = true,
        long? gcdDurationMs = null,
        uint? skillSpeed = null,
        BardLockProfileKind lockProfile = BardLockProfileKind.Default)
        : this(policy, null, policy.Control, pullReady, openerPlanKey,
            gcdDurationMs: gcdDurationMs, skillSpeed: skillSpeed, lockProfile: lockProfile)
    {
    }

    /// <summary>手写 ACR 一场（对照组）：同一份调度器/世界/目录，决策换成固定规则表。</summary>
    public BardEpisodeRunner(HandwrittenBardRotation rotation, bool pullReady = true, long? gcdDurationMs = null,
        uint? skillSpeed = null, BardLockProfileKind lockProfile = BardLockProfileKind.Default)
        : this(null, rotation, rotation.Control, pullReady, gcdDurationMs: gcdDurationMs,
            skillSpeed: skillSpeed, lockProfile: lockProfile)
    {
    }

    /// <summary>
    /// 用已经装配好的 <see cref="PolicyRotationHost"/> 跑一场（标注/强制动作用）。
    /// host 必须包着同一个 <paramref name="policy"/>：策略的跨帧状态由它推进，这里只是不另建一层。
    /// </summary>
    /// <param name="policy">这一场的策略（与 host 里的是同一个）。</param>
    /// <param name="rotation">已经装配好的 host。</param>
    /// <param name="pullReady">跑道：true = GCD 就绪（开打那一刻）。</param>
    public BardEpisodeRunner(
        BardPolicy policy,
        PolicyRotationHost rotation,
        bool pullReady = true)
        : this(policy, rotation, policy.Control, pullReady)
    {
    }

    /// <summary>
    /// 任意 rotation 回调面一场（FFLogs 重放用它）。rotation 由工厂在本场世界建好之后构造：
    /// 重放 host 的"这一发就绪了吗"必须读同一个世界的读数，先建 host 再建世界就做不到这一点。
    /// 场景控制是全新的一份（重放没有手动控制设定），诊断按"没有策略"处理。
    /// </summary>
    /// <param name="control">
    /// 这一场的控制层。默认 null = 自建一份（所有既有调用点逐位不变）。影子对照必须传：
    /// 场景开关（关爆发 / 关 DoT / 禁用名单）写在 <see cref="Run"/> 拿到的那份对象上，
    /// 而 rotation 若读另一份控制层，"关掉爆发"这场就完全不生效、对新链不公平。
    /// </param>
    public BardEpisodeRunner(
        Func<SimulatedCombatWorld, IRotationCallbackHost> createRotation,
        bool pullReady = true,
        long? gcdDurationMs = null,
        BardControl? control = null)
        : this(null, null, control ?? new BardControl(), pullReady, null, createRotation, gcdDurationMs)
    {
    }
    // 两个公开构造的公共部分。`policy` 为 null = 这一场的决策不由 `BardPolicy` 做
    // （手写规则表 / 重放序列），于是策略侧的诊断全部跳过，场景控制仍走同一份 `BardControl`。
    private BardEpisodeRunner(
        BardPolicy? policy,
        IRotationCallbackHost? rotation,
        BardControl control,
        bool pullReady,
        string? openerPlanKey = null,
        Func<SimulatedCombatWorld, IRotationCallbackHost>? createRotation = null,
        long? gcdDurationMs = null,
        uint? skillSpeed = null,
        BardLockProfileKind lockProfile = BardLockProfileKind.Default)
    {
        _policy = policy;
        _control = control;
        policy?.Reset();
        // 定时抑制是"跨场景"的状态（同一个 policy 会被连跑几个场景），开跑前清掉：
        // 场景只由 ApplySettings 那三个参数描述。
        control.ClearTimedSuppression();

        _world = TrainingWorld.Create(
            pullReady, gcdDurationMs, skillSpeed: skillSpeed, lockProfile: lockProfile);
        var resolved = ResolveRotation(policy, rotation, openerPlanKey, createRotation);
        _pump = new WorldFramePump(_world, resolved);
        _callback = Evaluate;
        _seenRequests = _world.ActionRequests;
    }

    // 三条装配路径的唯一分派点：显式 rotation > 工厂（拿到世界之后建 host）> 由 policy 包一层。
    private IRotationCallbackHost ResolveRotation(
        BardPolicy? policy,
        IRotationCallbackHost? rotation,
        string? openerPlanKey,
        Func<SimulatedCombatWorld, IRotationCallbackHost>? createRotation)
    {
        if (rotation is not null)
            return rotation;
        if (createRotation is not null)
            return createRotation(_world);
        if (policy is not null)
        {
            // `--potion=off` 连固定序列里的药水步一起去掉：plan 执行面不经过 resolver 的药水判据，
            // 只在 gate 上压是不够的。
            var plans = policy.SuppressPotion
                ? BardAiRotationEntry.CreateOpenerPlans(includePotion: false)
                : BardAiRotationEntry.CreateOpenerPlans();
            return new PolicyRotationHost(policy, plans, openerPlanKey);
        }
        throw new ArgumentException("An episode needs a rotation, a rotation factory, or a policy.", nameof(rotation));
    }

    /// <summary>跑满一段并返回读数。</summary>
    public EpisodeResult Run(EpisodeOptions options, EpisodeScenario scenario)
    {
        if (options.DurationMs <= 0 || options.StepMs <= 0 || options.EvaluationsPerStep <= 0)
            throw new ArgumentOutOfRangeException(nameof(options));

        // 注入策略与 `--song-cycle-slack` 是两条互斥的路：策略的排班表已经定好了切点提前量，
        // 选项再给一个不同的余量只会在观测层与调度层读出两个值。这里立刻炸，不静默其一。
        if (options.SongCycleSlackMs >= 0 && _policy is not null
            && _policy.Schedule.SongCycleSlackMs != options.SongCycleSlackMs)
        {
            throw new ArgumentException(
                $"--song-cycle-slack={options.SongCycleSlackMs} but the injected policy carries " +
                $"SongCycleSlackMs={_policy.Schedule.SongCycleSlackMs}.", nameof(options));
        }

        // 采样器按这一场的开关在这里落地（不是构造函数：同一个 runner 会按不同 options 连跑几场）。
        // 手写/重放臂没有策略观测面（`_policy is null`），开了也采不到，于是保持 null；
        // 关掉时它与没有这段代码逐位相同。
        _kpi = options.CollectKpi && _policy is not null ? new BardKpiSampler() : null;
        _kpiObservation = null;
        _kpiDotSnapshots.Reset();

        // 观测层每场重开一份：读数是本场的差值，不能跨 episode 复用。
        _observability = new EpisodeObservability();
        // 切点提前量跟生效排班表走（歌轴余量会改军神那一档的提前量），读不到策略才退回默认周期。
        _observability.Begin(
            _policy?.Parameters.SongCutWeaveLeadMs ?? BardPolicyParameters.Default.SongCutWeaveLeadMs,
            _policy?.Schedule.SongAxis);
        _weaveDeniedAtStart = _policy?.WeaveBudgetRejections ?? 0;
        _songBlockAtStart = _policy?.SongBlockCount ?? 0;
        _burstSkipAtStart = _policy?.BurstStepSkipCount ?? 0;

        // 场景可以自带时间轴与时长：木桩（120 秒、无窗口）与十分钟的窗口场次必须能同代一起训。
        var schedule = scenario.Schedule ?? options.Schedule ?? FightSchedule.Free;
        // 显式 `--episode-ms` 只盖过"没有时间轴"的场景（free / burst-locked / dot-locked 都钉 150 秒）；
        // 带时间轴的窗口场次仍按轴自身的长度，不传时一行都不变。
        var durationMs = options.DurationOverride && scenario.Schedule is null
            ? options.DurationMs
            : scenario.DurationMs ?? options.DurationMs;
        // 训练期扰动。`PerturbSeed` 为 null（评估路径与默认训练）时下面一段一行都不执行，
        // 读数与没有这段代码逐位相同。偏移是纯值，由 (seed, 场景名) 派生，不是全局开关。
        var perturbation = options.PerturbSeed is { } perturbSeed
            ? TrainingPerturbation.For(perturbSeed, scenario, schedule)
            : (TrainingPerturbation?)null;
        // 决策轨迹按本场规模分配，避免 378 s 的 lindwurm 在 ~205 s 处被 4096 条截断。
        var expectedDecisions = (long)Math.Ceiling((double)durationMs / options.StepMs) * options.EvaluationsPerStep;
        _decisionCapacity = (int)Math.Clamp(expectedDecisions + 256, MinDecisionCapacity, MaxDecisionCapacity);
        _decisions.Clear();
        _decisionsTruncated = false;

        _scenario = scenario;
        _control.ApplySettings(scenario.BurstBlocked, scenario.DotBlocked, scenario.BannedActions);

        // 倒计时跑道：`CountdownMs` 非 null 时把整场掀回"还没开怪"。
        //
        // 放在这里（每场一次、世界时间还没动）而不是构造函数里：同一个 runner 会按不同
        // options 连跑几场，倒计时是这一场的跑道属性。两件必须一起改：
        // `InCombat = false` 与 `CountdownRemainingMs`。任缺一件，投影出来的状态都会退回
        // "已经在战斗"，预拉那条路径根本走不到。
        if (options.CountdownMs is { } countdown)
        {
            _world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with
            {
                InCombat = false,
                CountdownRemainingMs = countdown,
            });
        }
        // 队友 buff 只有一份模型：世界在 `TrainingWorld.Create` 声明的 `SimulatedPartySpec.Default`
        //（所有职业、所有副本同一段"爆发期第 5–25 秒 ×1.15"）。
        // 队友 buff 与副本无关：不按副本改写相位。
        var partySpec = SimulatedPartySpec.Default;
        var partyChanged = false;
        // 队伍支援窗起点随"起手打几发 GCD"走：世界侧的默认是第 5 秒（2G），
        // 第 N 发之后开窗就是 `N × 2500`，所以这里按同一个数把两段窗口一起平移
        // （`PartyPhaseShift` 同时挪支援窗与队友爆发窗，与策略侧 `BardPolicyOptions.PartyWindowStartMs`
        // 是**同一个换算**——两边各写一份就会一半新一半旧）。
        var burstStartShiftMs = (options.BurstStartGcd * BardJobFacts.GcdSlotMs) - SimulatedPartySpec.Default.SupportStartMs;
        if (burstStartShiftMs != 0)
        {
            partySpec = PartyPhaseShift.Apply(partySpec, burstStartShiftMs);
            partyChanged = true;
        }
        // 队伍相位：`--party-shift-ms` 把两段窗口一起挪，用来问"这套起手适合哪支队伍"。
        // 与扰动里的 `PartySupportStartMs` 独立（那条只挪支援窗、且只服务训练扰动）；默认 0 时不走。
        if (options.PartyShiftMs != 0)
        {
            partySpec = PartyPhaseShift.Apply(partySpec, options.PartyShiftMs);
            partyChanged = true;
        }
        // 场景声明的三根相位轴（`phase` 族）：GCD 基准 / 团辅支援窗起点 / DoT 节拍相位。
        //
        // 三条接缝与训练扰动完全同一条（`SetGcdDurationMs` / 支援窗起点 + `DeclareParty` /
        // `SetDotTickPhase`），所以"场景钉的相位"与"训练扰动"可以叠加：GCD 的扰动余量加在
        // 场景基准上（场景优先），两条偏移取和。默认值（null / 0 / 0）让今天每一场逐位不变——
        // 没有扰动时 `GcdDurationMsFor(null)` 是 null、两个偏移都是 0，下面一段一行都不执行。
        var sceneGcdMs = scenario.GcdDurationMsFor(perturbation);
        var partyStartShiftMs = scenario.PartySupportStartShiftMs + (perturbation?.PartySupportStartMs ?? 0);
        var dotTickPhaseMs = scenario.DotTickPhaseMs + (perturbation?.DotTickPhaseMs ?? 0);
        // 四项可接线的扰动都在世界时间还没动时装上（与其它 setup 同一时机）。
        // 第三项（提交延迟）没有接缝：`BardPolicyOptions` 不提供 decision lead，`WorldFramePump` 的
        // 100ms 步长是生产时序的一部分——`TrainingPerturbation` 照算它，但这里不应用，也不假装应用。
        // DoT 相位：世界唯一的全局 3 秒节拍（与保真度共用同一处接缝，名字已中性化为 `SetDotTickPhase`）。
        // 有扰动时照旧每次都写（含写 0，让上一场钉过的相位不残留）；只有场景相位时不写 0。
        if (scenario.DotTickPhaseMs != 0 || perturbation is not null)
            _world.SetDotTickPhase(dotTickPhaseMs);
        // GCD 基准：同一条 `SetGcdDurationMs` 接缝；场景钉了基准就以场景为准（覆盖
        // `--skill-speed` 折算出来的值），否则沿用扰动拍出来的绝对值（null = 世界 2500ms 基准）。
        if (sceneGcdMs is { } gcdDurationMs)
            _world.SetGcdDurationMs(gcdDurationMs);
        // 队友支援窗起点：只挪"队友给玩家"的那一段（±2 s），
        // 队友自己的爆发窗（BurstStartMs）与固定 20 秒长度都不动。场景相位与扰动偏移先取和，
        // 再进同一个钳位函数——钳位只发生一次。
        if (partyStartShiftMs != 0)
        {
            partySpec = TrainingPerturbation.ApplySupportShift(partySpec, partyStartShiftMs);
            partyChanged = true;
        }
        // 目标寿命：只改带 `despawnMs` 的目标；现有场景没有这类目标，返回同一个实例。
        if (perturbation is { } perturbed)
            schedule = perturbed.ApplyTargetLifetime(schedule);
        // 起手量谱：只有显式给过其中一项才替换世界建好时那份空量谱（默认三项都是 0，
        // 与 `TrainingWorld.Create` 的 `default(BardGauge)` 逐位相同，所以这条分支在默认路径上不执行）。
        if (options.StartSoulVoice != 0 || options.StartRepertoire != 0 || options.StartCodas != 0)
        {
            // 尾声按 放浪神 / 贤者 / 军神 的顺序取前 N 个，与真机量谱的槽位语义一致。
            var gauge = new BardGauge(
                BardSong.None,
                0,
                options.StartRepertoire,
                options.StartSoulVoice,
                options.StartCodas >= 1 ? BardCoda.Wanderer : BardCoda.None,
                options.StartCodas >= 2 ? BardCoda.Mage : BardCoda.None,
                options.StartCodas >= 3 ? BardCoda.Army : BardCoda.None);
            _world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, gauge));
        }

        // GCD 抖动：0 = 关（默认路径一行都不执行）。基准是"这一场的 GCD"——场景钉的基准优先，
        // 其次是 `--skill-speed` 折算值，最后是世界的 2500ms；幅度照旧在每个基准上叠加，
        // 每发 GCD 落地后才掷下一格，所以一个索引恰好对应一格。
        _gcdJitterMaxMs = Math.Max(0, options.GcdJitterMs);
        _gcdJitterBaseMs = scenario.GcdDurationMs
            ?? (options.SkillSpeed is { } skillSpeedForJitter
                ? (long)SimulatedActionTiming.GcdMsForSkillSpeed(skillSpeedForJitter)
                : (long)SimulatedActionTiming.GcdRecastMs);
        _gcdJitter = _gcdJitterMaxMs > 0
            ? GcdJitterStream.For(scenario.Name, _gcdJitterMaxMs)
            : null;
        if (_gcdJitter is not null)
            ArmNextGcdJitter();

        if (partyChanged)
            _world.DeclareParty(partySpec);
        // 运气脚本：在开跑之前、世界时间还没动的时候声明（脚本是声明，不是历史）。
        // 场景优先：训练场景可以给自己钉一份运气（同一代里每个候选共享同一份）；
        // `--proc-script` 是全局覆盖，服务 `eval` / `fflogs-benchmark`（它们的场景不自带脚本）。
        // 两者都没有时什么都不做，让世界保留建好时的来源（内置节拍）——这时读数逐位不变；
        // FFLogs 重放在它自己的 rotation 工厂里声明脚本，这里再声明一次 null 会把那份清掉。
        var scenarioScript = scenario.ProcScript ?? options.ProcScript;
        if (scenarioScript is not null)
            _world.DeclareProcScript(scenarioScript);
        // 时间轴的装点：在开跑之前、世界时间还没动的时候。`SetSchedule` 会把累计账归零，
        // 于是 `ForcedIdleMs` 从"这一场的 0"起算。
        _world.SetSchedule(schedule);
        // 同一份时间轴交给策略：世界按它拦动作，策略按它提前让路。`FeedTimeline = false`
        // 时策略拿到的是 Empty——同一场里"看不见未来"，这就是时间轴输入的消融。
        // 手写对照组没有时间轴输入（规则表只看帧），所以这里为空。
        if (_policy is not null)
            _policy.Timeline = options.FeedTimeline ? ToTimeline(schedule) : BardTimeline.Empty;
        // KPI 专用的第二份观测层（只在开采样且有策略时建）。估值与时间轴按这一场的策略配置投影，
        // 采到的事实口径才与策略一致；它在 `SampleKpi` 里每帧刷新，不与策略共享任何状态。
        if (_kpi is not null && _policy is not null)
        {
            _kpiObservation = new BardObservation
            {
                Timeline = _policy.Timeline,
            };
        }

        // 观察窗在开跑前落地（起点 ≤ 0 的窗从"开打前"起算，第一帧的提交属于它）。
        StartWatchWindows(options.WatchWindows);

        // 开怪由驱动侧决定，不由世界替它决定。
        //
        // 世界对倒计时的契约是"只把读数推到 0 就停"（`SimulatedCountdownTests` 与
        // `SimulatedPartyModelTests` 都钉着这一条：`InCombat` 的翻转是场景/宿主的事）。
        // 真机上开怪是外部事件；一条"从倒计时起步"的跑道里，它等价于倒计时走完。
        // 所以在这里补那一脚：读数到 0 且还没进战斗时把 `InCombat` 翻真。
        //
        // 不补这一脚的形状：整场都停在 `InCombat = false`，战斗相关性判据一直说"还没开打"，
        // `CombatElapsedMs` 不累加，队友窗口永远不触发，读数看起来像"策略不出手"。
        void PullWhenTheCountdownReachesZero(long _)
        {
            if (options.CountdownMs is null)
                return;
            var encounter = _world.Encounter;
            if (encounter.InCombat == true)
                return;
            if (encounter.CountdownRemainingMs is > 0)
                return;
            _world.SetEncounter(encounter with { InCombat = true, CountdownRemainingMs = null });
        }

        // 首帧（t = 0）没有 `afterAdvance`（`RunEventDriven` 先 `Advance(0)` 再发布第一帧），
        // 在这里补一次结算前读数，窗头之前的 `c` 才不会缺第一拍。没有接缝时是一句空调用。
        BeforeSettlement?.Invoke(_world.MonotonicTimeMs);

        _pump.RunEventDriven(
            durationMs,
            options.StepMs,
            _callback,
            afterAdvance: atMs =>
            {
                PullWhenTheCountdownReachesZero(atMs);
                BeforeSettlement?.Invoke(atMs);
            });

        return BuildResult(durationMs);
    }

    // 世界的 `FightSchedule`（绝对模拟毫秒）→ 包的 `BardTimeline`（战斗时刻）。
    // 两者的数值在 episode 里相同——世界每场从 0 开始，策略的 `ElapsedMs` 也从第一帧算起（偏 ~100ms）。
    // "还能打多久"用时间轴自己声明的总长；没声明就按"最后一个窗口 + 1 分钟"估（与 `DurationFor` 同源）。
    // `internal`：数据集生成器要给策略喂同一份时间轴（它不经过 `Run`）。
    internal static BardTimeline ToTimeline(FightSchedule schedule)
    {
        if (schedule.Segments.Count == 0 && schedule.LengthMs <= 0)
            return BardTimeline.Empty;
        var windows = new TimelineSegment[schedule.Segments.Count];
        for (var index = 0; index < windows.Length; index++)
        {
            var segment = schedule.Segments[index];
            windows[index] = new TimelineSegment(segment.StartMs, segment.EndMs, ToFlags(segment.Window));
        }

        long? fightEnd = schedule.LengthMs > 0
            ? schedule.LengthMs
            : schedule.LastEndMs > 0 ? schedule.LastEndMs + 60_000 : null;
        // 目标表与 DoT 黑名单是同一份 `TimelineSchedule` 的字段；训练器不能只搬窗口，
        // 否则 episode 里的策略看不到双焦点/黑名单，读数会与生产分叉。
        var blacklist = new uint[schedule.Timeline.DotBlacklist.Count];
        for (var index = 0; index < blacklist.Length; index++)
            blacklist[index] = schedule.Timeline.DotBlacklist[index].DataId;
        return new BardTimeline(windows, fightEnd, schedule.Timeline.Targets, blacklist, schedule.Timeline.BurstWindows);
    }

    private static TimelineWindowFlags ToFlags(FightWindow window)
    {
        var flags = TimelineWindowFlags.None;
        if ((window & FightWindow.Untargetable) != 0)
            flags |= TimelineWindowFlags.Untargetable;
        if ((window & FightWindow.Invulnerable) != 0)
            flags |= TimelineWindowFlags.Invulnerable;
        if ((window & FightWindow.ActionLocked) != 0)
            flags |= TimelineWindowFlags.ActionLocked;
        // 死亡对策略的含义就是"这段时间按不出东西"：手被按住了，不是"可以打但要少打"。
        if ((window & FightWindow.PlayerDead) != 0)
            flags |= TimelineWindowFlags.ActionLocked;
        return flags;
    }

    // 一帧的求值（在调度器执行之后被 `WorldFramePump` 调用）：先对提交账，再记诊断/蒸馏样本。
    private void Evaluate(CombatFrame frame)
    {
        var submitted = ObserveSubmissions();
        // 观测层：调度器执行之后取这一毫秒的读数（与提交账同一时刻）。
        var state = _policy?.CurrentPlannerState ?? default;
        _observability.Observe(_world.MonotonicTimeMs, _world, in state, _policy is not null, submitted);
        SampleWatchWindows();
        SampleKpi(frame);
        if (_policy is null)
            return;

        if (_decisions.Count < _decisionCapacity)
        {
            // 训练器的 `CombatFrame.ExecutionWindow` 在这条跑道上没有填 `GcdRemainingMs`；
            // 就绪时刻用世界同一时刻的读数（`AtMs + GcdRemainingMs` 的定义不变）。
            var gcdRemaining = (long)_world.GetRemainingGCDMs();
            _decisions.Add(new DecisionTrace(
                _world.MonotonicTimeMs,
                _policy.HasGcd, _policy.LastGcdCandidate, _policy.LastGcdScore,
                _policy.HasOgcd, _policy.LastOgcdCandidate, _policy.LastOgcdScore,
                gcdRemaining, -1));
        }
        else
        {
            _decisionsTruncated = true;
        }
    }

    // 每次求值之后对一次提交账：`ActionRequests` 变了就说明这一发成功了。
    // 返回这一帧新落地的动作 id（没有新提交返回 null）；观测层用它把锁/切歌归到动作上。
    private uint? ObserveSubmissions()
    {
        var requests = _world.ActionRequests;
        if (requests == _seenRequests)
        {
            var error = _pump.Scheduler.LastResult.ErrorCode;
            if (error != ContractErrorCode.None)
                _failures[error] = _failures.GetValueOrDefault(error) + 1;
            return null;
        }
        _seenRequests = requests;
        var actionId = _world.LastSuccessfulActionId;
        var known = _world.IsDeclared(actionId, out var kind);
        var isGcd = known && kind == SimulatedActionKind.Gcd;
        var atMs = _world.MonotonicTimeMs;
        if (_trace.Count < TraceCapacity)
        {
            _trace.Add(new EpisodeTrace(atMs, actionId, isGcd));
            _gaugeAtSubmit.Add((atMs, _world.SoulVoice, _world.Repertoire));
        }
        // 场景对账：mask 漏一个动作、或哪条路径绕过了 policy，都会在这里露出来。
        //
        // `_control.IsBlocked` 这一路不在这里重复判：
        // `Run` 每场都用场景参数重置 `_control`
        // （`ApplySettings(scenario.BurstBlocked, scenario.DotBlocked, scenario.BannedActions)`），
        // 而策略遵守这些约束——"被禁却仍打出去"不成立，两路判据读的又是同一份位图，
        // 加进去既不改变读数、也无法被任何测试区分。
        //
        // 要覆盖"规划约束被违反"，得先有不来自场景的约束源；训练器没有接 `PlanConstraintSet`，
        // 在这里加一句 `||` 解决不了。
        if (BardActions.TryFindByCanonicalId(actionId, out var used) && _scenario.IsBlocked(used))
            _violations++;
        if (!isGcd)
            return actionId;

        // 漏拍只算自愿的：这一格里被时间轴按住（上天/锁行动）的时长要先扣掉。不扣的话
        // "Boss 上天 10 秒"会记成 4 次漏拍、罚在策略身上——而那不是它能选的。
        var forced = _world.ForcedIdleMs - _forcedIdleAtLastGcd;
        if (_gcdTimes.Count > 0)
        {
            var interval = atMs - _gcdTimes[^1];
            if (interval > _maxGcdIntervalMs)
                _maxGcdIntervalMs = interval;
            if (interval - forced > VoluntaryGapMs)
                _gcdGaps++;
        }

        _forcedIdleAtLastGcd = _world.ForcedIdleMs;
        if (_gcdTimes.Count < GcdCapacity)
            _gcdTimes.Add(atMs);
        // 这一发的复唱已经在落地时按上一格定好；现在掷下一格的增量。
        ArmNextGcdJitter();
        return actionId;
    }

    // 给下一发 GCD 落地复唱：基准 + 0..N 的确定性抖动。未开抖动时是空操作。
    private void ArmNextGcdJitter()
    {
        if (_gcdJitter is null)
            return;
        _world.SetGcdDurationMs(_gcdJitterBaseMs + _gcdJitter.Next());
    }

    // 观察窗只在 `Run` 里落地一次。起点 ≤ 当前时刻（正常是 0）的窗立刻拍下开跑前的值：
    // 第一帧的提交发生在第一次 `Evaluate` 之前，等到 100ms 才拍就会把第一发 GCD 的期望伤害漏在窗外。
    private void StartWatchWindows(IReadOnlyList<(long StartMs, long EndMs)>? windows)
    {
        _watchWindows.Clear();
        if (windows is not null)
            _watchWindows.AddRange(windows);
        _windowStartValues = new double?[_watchWindows.Count];
        _windowEndValues = new double?[_watchWindows.Count];
        _windowStartPotency = new double?[_watchWindows.Count];
        _windowEndPotency = new double?[_watchWindows.Count];
        var now = _world.MonotonicTimeMs;
        for (var index = 0; index < _watchWindows.Count; index++)
        {
            if (_watchWindows[index].StartMs <= now)
            {
                _windowStartValues[index] = _world.TotalExpectedDamage;
                _windowStartPotency[index] = _world.TotalPotency;
            }
        }
    }

    // 每窗只在边界第一次被跨过时拍一次。求值发生在世界推进（与这一帧的提交）之后，所以拍到的值
    // 已经包含这一帧的伤害：相邻窗的 end 快照与下一窗的 start 快照是同一个值，正好接上、不重不漏。
    private void SampleWatchWindows()
    {
        if (_watchWindows.Count == 0)
            return;
        var now = _world.MonotonicTimeMs;
        var value = _world.TotalExpectedDamage;
        var potency = _world.TotalPotency;
        for (var index = 0; index < _watchWindows.Count; index++)
        {
            if (_windowStartValues[index] is null && now >= _watchWindows[index].StartMs)
            {
                _windowStartValues[index] = value;
                _windowStartPotency[index] = potency;
            }

            if (_windowEndValues[index] is null && now >= _watchWindows[index].EndMs)
            {
                _windowEndValues[index] = value;
                _windowEndPotency[index] = potency;
            }
        }
    }

    // 三个充能槽此刻的层数（世界现读值）。`SampleKpi` 在结算之后读它当诊断读数，
    // `BeforeSettlement` 在结算之前读它当"消费前的层数"——同一个读法，两侧口径的差别只在挂点。
    internal ChargeReading Charges() => new(
        (int)_world.CurrentCharges(BardActions.Of(BardAction.HeartbreakShot).CanonicalId),
        (int)_world.CurrentCharges(BardActions.Of(BardAction.EmpyrealArrow).CanonicalId),
        (int)_world.CurrentCharges(BardActions.Of(BardAction.Sidewinder).CanonicalId));

    // 把这一帧的只读事实收进采样环（只有 `--kpi` 打开的场次才走这里）。
    // 事实面来自专用的第二份观测层并逐帧刷新：策略自己那份只在 GCD/oGCD lane 打开时刷新
    //（动画锁里两条 lane 都关），拿它当逐帧事实的话，buff/DoT 剩余、队友窗相位与动作可用性会停在
    // 最多一两秒之前。这份观测层是另一个对象，只读帧、不碰策略，对决策与读数没有任何影响。
    // `HasGcd` / `HasOgcd` 等"上一次决策"字段仍取策略读数（它们本来就只有 lane 跑过才有值）。
    private void SampleKpi(CombatFrame frame)
    {
        if (_kpi is null || _kpiObservation is null || _policy is null)
            return;

        // 用调度器的 `LastFrame`（= 发布帧 + 本帧执行窗口/历史）：原始发布帧的 `ExecutionWindow` 是空的，
        // 而 `GcdRemainingMs` / `RemainingWeaveCapacity` 就在那里。`Refresh` 收接口，所以这里有一次装箱
        //（诊断路径；采样器内部仍然零分配）。
        _kpiObservation.Refresh(_pump.Scheduler.LastFrame);
        var state = _kpiObservation.State;
        // DoT 快照按帧判：剩余升到满档那一帧就是施加/刷新，把当时的增伤倍率记成新快照。
        // 策略自己那份只在 lane 刷新时才更新（最多晚一两秒），不能当采样口径。
        _kpiDotSnapshots.Observe(in state);
        _kpiObservation.SetDotSnapshotMultipliers(
            _kpiDotSnapshots.CausticSnapshotMultiplier, _kpiDotSnapshots.StormSnapshotMultiplier);
        state = _kpiObservation.State;

        var row = BardKpiFrame.Create(
            // 行时刻 = 这一帧的发布时刻（与采样器的去重键同源，严格递增）。
            frame.Header.SampledAtMs,
            in state,
            state.CausticSnapshotMultiplier,
            state.StormSnapshotMultiplier,
            _policy.HasGcd,
            _policy.HasOgcd,
            _policy.LastGcdCandidate,
            _policy.LastOgcdCandidate,
            _policy.LastGcdScore,
            _policy.LastOgcdScore,
            _world.ForcedIdleMs,
            _world.InvulnerableMs);

        // 动作行按 catalog 下标走（与观测层的 `_views` 同一顺序）：栈上开一格，帧内零分配。
        Span<BardKpiActionSample> samples = stackalloc BardKpiActionSample[BardActions.Count];
        for (var index = 0; index < samples.Length; index++)
        {
            ref readonly var view = ref _kpiObservation.View((BardAction)index);
            var canonicalId = BardActions.Defs[index].CanonicalId;
            samples[index] = new BardKpiActionSample(
                view.Ready,
                view.CooldownRemainingMs,
                (byte)_world.CurrentCharges(canonicalId),
                (byte)_world.MaxCharges(canonicalId),
                (float)_world.GetRecastTime(canonicalId).TotalMilliseconds);
        }

        _kpi.Capture(frame.Header.SampledAtMs, in row, samples);
    }

    // 落在免疫窗口里的爆发开关发数：那几发按下去，整段 buff 窗口都在白打。
    // 用世界自己的时间轴判（策略那边看的是 BardTimeline，两者是同一份数据的两种形状）。
    private long CountWastedBurst()
    {
        if (_world.InvulnerableMs <= 0)
            return 0;
        var wasted = 0L;
        foreach (var entry in _trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.BurstCooldown) == 0)
                continue;
            // 一发开关的价值 = 它开出来的 20 秒窗口；落在免疫里的那一段就是白付的。
            wasted += _world.Schedule.CoveredMs(FightWindow.Invulnerable, entry.AtMs, entry.AtMs + BurstWindowMs);
        }

        return wasted;
    }

    private EpisodeResult BuildResult(long durationMs)
    {
        var used = new Dictionary<uint, int>();
        Span<uint> ids = stackalloc uint[128];
        var count = _world.CopyUsedActions(ids);
        for (var index = 0; index < count; index++)
            used[ids[index]] = _world.UsedActionCount(ids[index]);

        var minInterval = long.MaxValue;
        var maxInterval = 0L;
        for (var index = 1; index < _gcdTimes.Count; index++)
        {
            var interval = _gcdTimes[index] - _gcdTimes[index - 1];
            if (interval < minInterval)
                minInterval = interval;
            if (interval > maxInterval)
                maxInterval = interval;
        }

        var average = _gcdTimes.Count > 1
            ? (_gcdTimes[^1] - _gcdTimes[0]) / (_gcdTimes.Count - 1)
            : 0;
        var dotPotency = _world.PotencyByStatus.GetValueOrDefault(BardStatusIds.CausticBite)
                         + _world.PotencyByStatus.GetValueOrDefault(BardStatusIds.Stormbite);
        // 世界自己记的两本账：被迫空转（上天/锁行动）与伤害作废（免疫）。
        var forcedIdleMs = _world.ForcedIdleMs;
        var invulnerableMs = _world.InvulnerableMs;
        var activeMs = durationMs - forcedIdleMs;
        // 两条 DoT 满跳的上界：45 威力 / 3 秒 = 15/秒。分母要扣掉两段：
        // ① 免疫：DoT 照常挂、照常跳，但跳伤不结算；
        // ② 目标不可选中：`AdvanceStatuses` 在不可选中的那一跳直接 `continue`，跳了也不结算。
        // 锁行动与死亡不扣：那两段 DoT 照跳（与 `ForcedIdle` 的三种情形刻意区分）。
        // 参考侧同样按 `duration − untargetableMs` 建分母（`BardReferenceKpiFactReader`），
        // 两边不扣的话我们这个分母天生够不到 1（lindwurm 11.6 秒 ≈ 3 %）。
        var dotCapacityMs = Math.Max(0, durationMs - invulnerableMs - _world.UntargetableMs);
        var maxDotPotency = 15d * (dotCapacityMs / 1_000d);

        // 窗内期望伤害 = end 快照 − start 快照。end 没走到（窗越过收场）就用当前值；
        // start 也没走到（整窗在 episode 之外）则 start = end，记 0（不是负值）。
        var windowExpectedDamage = new double[_watchWindows.Count];
        var windowPotency = new double[_watchWindows.Count];
        for (var index = 0; index < windowExpectedDamage.Length; index++)
        {
            var end = _windowEndValues[index] ?? _world.TotalExpectedDamage;
            var start = _windowStartValues[index] ?? end;
            windowExpectedDamage[index] = end - start;
            var potencyEnd = _windowEndPotency[index] ?? _world.TotalPotency;
            var potencyStart = _windowStartPotency[index] ?? potencyEnd;
            windowPotency[index] = potencyEnd - potencyStart;
        }

        // 诊断：直伤落在 Raging/BV/RF 窗口里的比例；九天/碎心的实际发数。
        var buffWindows = new List<(long Start, long End)>(8);
        foreach (var entry in _trace)
        {
            if (entry.ActionId is 101 or 118 or 25785)
                buffWindows.Add((entry.AtMs, entry.AtMs + 20_000));
        }

        var damageHits = 0;
        var coveredHits = 0;
        foreach (var entry in _trace)
        {
            if (!IsDirectDamageId(entry.ActionId))
                continue;
            damageHits++;
            foreach (var window in buffWindows)
            {
                if (entry.AtMs < window.Start || entry.AtMs >= window.End)
                    continue;
                coveredHits++;
                break;
            }
        }

        // 三个逐动作读数都按 `BardActions` 反查 canonical id：catalog 换 id 时不会静默数成 0。
        var empyrealId = BardActions.Of(BardAction.EmpyrealArrow).CanonicalId;
        var empyreal = _trace.Count(entry => entry.ActionId == empyrealId);
        var expectedEmpyreal = durationMs / 15_000 + 1;
        var heartbreakId = BardActions.Of(BardAction.HeartbreakShot).CanonicalId;
        var heartbreak = _trace.Count(entry => entry.ActionId == heartbreakId);

        // 逐动作提交次数只数这一场的决策轨迹（世界侧的 used 表按整场生命周期累积）。
        var castCounts = new Dictionary<uint, int>(BardActions.Count);
        foreach (var entry in _trace)
            castCounts[entry.ActionId] = castCounts.TryGetValue(entry.ActionId, out var seen) ? seen + 1 : 1;
        // 采样集在 `Build` 里拷成定长副本，覆盖率与报告读同一份，避免两处各建一次。
        var kpiSamples = _kpi?.Build();

        return new EpisodeResult
        {
            Scenario = _scenario.Name,
            Schedule = _world.Schedule.Describe(),
            DurationMs = durationMs,
            ForcedIdleMs = forcedIdleMs,
            InvulnerableMs = invulnerableMs,
            ActiveMs = activeMs,
            ExpectedGcds = activeMs / SimulatedActionTiming.GcdRecastMs,
            TotalPotency = (float)_world.TotalPotency,
            DirectPotency = (float)_world.DirectPotency,
            DotPotency = (float)_world.DotPotency,
            WeightedPotency = (float)_world.TotalWeightedPotency,
            WeightedDirectPotency = (float)_world.WeightedDirectPotency,
            WeightedDotPotency = (float)_world.WeightedDotPotency,
            DamageDealt = _world.TotalDamageDealt,
            ExpectedDamage = _world.TotalExpectedDamage,
            PartyDamage = _world.PartyDamage,
            PartyBuffDamage = _world.PartyBuffDamage,
            GcdSubmissions = _gcdTimes.Count,
            OgcdSubmissions = _trace.Count(entry => !entry.IsGcd),
            DistinctActions = used.Count,
            GcdGaps = _gcdGaps,
            FirstGcdMs = _gcdTimes.Count > 0 ? _gcdTimes[0] : -1,
            MinGcdIntervalMs = minInterval == long.MaxValue ? 0 : minInterval,
            AverageGcdIntervalMs = average,
            MaxGcdIntervalMs = maxInterval,
            DotUptime = maxDotPotency > 0 ? (float)Math.Min(1d, dotPotency / maxDotPotency) : 0f,
            BuffCoveredDamageRatio = damageHits == 0 ? 0d : (double)coveredHits / damageHits,
            EmpyrealCoverage = expectedEmpyreal == 0 ? 0d : (double)empyreal / expectedEmpyreal,
            HeartbreakCasts = heartbreak,
            WindowExpectedDamage = windowExpectedDamage,
            WindowPotency = windowPotency,
            WastedBurstMs = CountWastedBurst(),
            ControlViolations = _violations,
            // 恢复读数从世界的复活边来（策略无状态，包里没有可信的"复活时刻"）。
            ResurrectedAtMs = _world.LastResurrectionAtMs,
            PostResurrectionPotency = _world.PostResurrectionPotency,
            PostResurrectionGcds = _world.PostResurrectionGcds,
            Trace = _trace,
            GaugeAtSubmit = _gaugeAtSubmit,
            UsedActions = used,
            Failures = _failures,
            Decisions = _decisions,
            DecisionsTruncated = _decisionsTruncated,
            // 采样只在 `--kpi` 打开的场次存在；`Build` 拷出定长副本，之后与采样器解耦。
            KpiSamples = kpiSamples,
            // 覆盖率与 KPI 同源：没有采样集就没有读数（空表，不是 0 空转）。
            ActionCoverage = kpiSamples is null
                ? []
                : BardActionCoverageCalculator.Compute(kpiSamples, castCounts, activeMs, IsSingleTarget(kpiSamples)),
            // 九项观测读数：计数器读本场差值（策略对象跨场复用，累计值不能直接当读数）。
            Observability = _observability.Build(
                (_policy?.WeaveBudgetRejections ?? 0) - _weaveDeniedAtStart,
                (_policy?.SongBlockCount ?? 0) - _songBlockAtStart,
                (_policy?.BurstStepSkipCount ?? 0) - _burstSkipAtStart),
        };
    }

    // 直伤动作（GCD + 伤害 oGCD）。歌、爆发开关、防御/治疗不算，避免把 buff 本身算进分母。
    // 按 catalog 反查而不是手写 16 个 id：能反查到、有基础威力、且不带歌 / 爆发开关 / 防御标签的
    // 就是直伤；口径由 catalog 的标签与基础威力决定，catalog 一改这里自动跟着变。
    internal static bool IsDirectDamageId(uint id) =>
        BardActions.TryFindByCanonicalId(id, out var action) && IsDirectDamage(in BardActions.Of(action));

    private static bool IsDirectDamage(in BardActionDef def) =>
        def.BasePotency > 0f
        && (def.Tags & (BardActionTag.Song | BardActionTag.BurstBuff | BardActionTag.BurstCooldown
                        | BardActionTag.Defensive)) == 0;

    // 单体判定：整场每一帧的敌人数都不超过 1。只有这时才把 AoE 形态排除出覆盖率表
    // （死亡箭雨是碎心箭一族的 AoE 版本，与它共用同一组充能；单体场里 0 发是正确的）。
    private static bool IsSingleTarget(BardKpiSamples samples)
    {
        var frames = samples.Frames;
        for (var index = 0; index < frames.Count; index++)
        {
            if (frames[index].HostileCount > 1)
                return false;
        }

        return true;
    }
}

