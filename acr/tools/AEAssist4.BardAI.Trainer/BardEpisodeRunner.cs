using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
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
    // 推演时长（模拟毫秒）。默认 150 秒：120 秒看不到 2 分钟爆发窗口的第二个完整循环。
    int DurationMs = 150_000,
    // 一步的世界演化时长。
    int StepMs = 100,
    // 一步里生产管线求值几次（与 CombatRunCheck.EvaluationsPerStep 同口径）。
    int EvaluationsPerStep = 2,
    // 这一场的时间轴；null = 全程可打（木桩）。场景自带时间轴时以场景为准。
    FightSchedule? Schedule = null,
    // 把时间轴喂给策略。false = 同一场里策略"看不见未来"，用来量时间轴输入值多少。
    bool FeedTimeline = true,
    // 这一场的 rotation：AI 策略 / 手写对照组。
    TrainerRotation Rotation = TrainerRotation.Ai,
    // AI 策略要请求的起手 plan key（null = 不请求，起手也交给策略）。
    string? OpenerPlanKey = null,
    // 起手的期望落点：双团辅落在第几个 GCD（1 起算）；0 = 从 OpenerPlanKey 推。
    // 与 OpenerPlanKey 是两条独立的路：给 key 会额外跑固定序列（离线对照），给拍数则只让候选门压住三件增伤直到那一拍。
    byte TargetBurstGcd = 0,
    // 队伍相位平移（毫秒，--party-shift-ms）：正 = 队友的爆发窗与支援窗整体更晚；0 = 不动，读数逐位不变。
    long PartyShiftMs = 0,
    // 起手这一段喝不喝爆发药（--opener-potion=on|off）：false = 第一瓶留到下一个爆发窗头。
    bool OpenerUsePotion = true,
    // 跑道：true = GCD 就绪（开打那一刻，见 TrainingWorld.Create）；false = GCD 刚打出去。
    bool PullReady = true,
    // 这一场的运气脚本（鹰眼 / 诗心）。null = 不声明，世界保持建好时的 proc 来源（内置节拍）；
    // FFLogs 重放在自己的 rotation 工厂里声明。非 null 时在推演开始前落地。
    SimulatedProcScript? ProcScript = null,
    // 观察窗（窗内期望伤害读数的差分区间）。null/空 = 不拍快照、读数逐位不变；窗与窗可以不相邻，只读。
    IReadOnlyList<(long StartMs, long EndMs)>? WatchWindows = null,
    // 歌轴（--song-plan=off|auto）。只影响复活后要不要主动续歌：正常循环换哪首歌由 L2 的 Song 位决定。
    BardSongPlan SongPlan = BardSongPlan.Auto,
    // KPI 采样（--kpi，默认 false）。打开只多记一份只读采样环，不参与决策、不进目标；
    // 手写/重放臂没有策略观测面，开了也采不到。
    bool CollectKpi = false,
    // 训练期扰动种子（train --perturb=<seed>）。null = 关，评估路径恒为 null；
    // 非 null 时 Run 用 TrainingPerturbation.For(seed, 场景) 落地偏移，eval/run/trace 的 CLI 直接拒绝它。
    int? PerturbSeed = null,
    // 倒计时：非 null 时世界以"还有这么多毫秒开怪"起步（InCombat = false + 倒计时读数）；
    // null = 直接以开打态起步，读数逐位不变。倒计时期间的出手全由规划器算，那条路径只有世界真报倒计时时才走到。
    long? CountdownMs = null,
    // 技能速度（--skill-speed，1000–1300）：null = 世界 2500ms 基准；
    // 非 null 时世界用 SetSkillSpeed 在 DeclareRange 之前改写 GCD 复唱与 DoT 速度。
    uint? SkillSpeed = null,
    // GCD 抖动（--gcd-jitter-ms）：0 = 关；正数时每格在基准复唱上加 0..N 毫秒，种子由场景名与幅度派生。
    int GcdJitterMs = 0,
    // 动画锁档位（--lock-profile）：默认档与今天的动作表逐位一致；压力档只改锁值。
    BardLockProfileKind LockProfile = BardLockProfileKind.Default,
    // 起手量谱（--soul / --rep / --codas）：0 = 今天的空量谱（逐位不变），三者都走世界的 SetGauge。
    byte StartSoulVoice = 0,
    byte StartRepertoire = 0,
    byte StartCodas = 0,
    // 显式 --episode-ms：true 时盖过场景自带的时长（free 场景钉死 150000 ms）。
    bool DurationOverride = false,
    // 整场禁用爆发药（--potion=off）：true 时固定起手里不生成药水步，稳态药水规则也被 gate 压住。
    bool SuppressPotion = false,
    // 歌轴余量（--song-cycle-slack，毫秒，0–5000）：-1 = 用排班表原样（默认路径逐位不变）；
    // ≥0 = 用 SchedulePlan.WithSongCycleSlack 换一条歌轴（只动切点提前量，爆发窗头不动）。
    // 读它的是 EpisodePolicyOptions.ToPolicyOptions；直接注入 BardPolicy 的调用方必须让策略带上同一个余量，否则 Run 抛。
    long SongCycleSlackMs = -1)
{
    /// <summary>
    /// 这一场的"起手打几发 GCD 之后队伍开团辅"（2..4）：策略与世界读同一份——策略用它定支援窗相位与四件团辅的落拍
    /// （<see cref="BardPolicyOptions.PartyWindowStartMs"/>），世界用它把支援窗平移过去（<see cref="PartyPhaseShift"/>）。
    /// 显式给了 <see cref="TargetBurstGcd"/> 就用它，否则从 <see cref="OpenerPlanKey"/> 推，都没有就是出厂档位。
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
/// 用生产调度器跑一场诗人战斗：<c>CombatFramePublisher</c> 发帧 → <c>CombatScheduler.ExecuteFrame</c> →
/// <c>WorldExecutionHost</c> 把意图落到 <c>SimulatedCombatWorld</c>。每 100ms 推进世界一次，然后在同一份世界上连续求值两次，
/// 两次之间世界不演化（与 <c>--combat-run</c> 同形）。
/// 场景只改 <c>BardPolicy.Control</c>：开跑前把"关爆发/关 DoT/禁用"写进控制状态，包内 mask 是同一份代码。
/// 时间轴由世界自己落地（<c>SetSchedule</c>），本类不参与"这一秒能不能打"的判定。
/// </summary>
public sealed class BardEpisodeRunner
{
    // 诊断用的定长缓冲：满了静默不记（不抛），只影响报告，不影响推演与得分。
    private const int TraceCapacity = 2_048;
    private const int GcdCapacity = 1_024;
    // 决策快照容量按这一场的规模算（`duration / step * evaluations + 余量`），上限 32 768。
    private const int MinDecisionCapacity = 4_096;
    private const int MaxDecisionCapacity = 32_768;
    private int _decisionCapacity = MinDecisionCapacity;
    private bool _decisionsTruncated;

    // 一次爆发包覆盖的时长（与包内 BardPolicy.BurstWindowMs 同口径：猛者/战斗之声/光明神都是 20 秒）。
    private const int BurstWindowMs = 20_000;

    // 一格 GCD 的判定上限：GCD 基准 + 200ms 容差。从基准推，不写死。
    private static long VoluntaryGapMs => (long)SimulatedActionTiming.GcdRecastMs + 200;

    private readonly SimulatedCombatWorld _world;
    private readonly WorldFramePump _pump;
    private readonly BardPolicy? _policy;
    private readonly BardControl _control;
    private readonly Action<CombatFrame> _callback;

    // GCD 抖动：null = 不开，Run 按本场 options 落地；流的状态只前进不重置，跨场复用 runner 时由 Run 重建。
    private GcdJitterStream? _gcdJitter;
    private long _gcdJitterBaseMs;
    private int _gcdJitterMaxMs;

    // KPI 采样器：由 Run 按这一场的开关落地（同一个 runner 会被连跑几场），关掉或没有策略观测面时为 null。
    private BardKpiSampler? _kpi;

    // KPI 专用观测层（另一份对象，只给采样读）：策略自己那份只在某条 lane 打开时才刷新，
    // 拿它的 State 当逐帧事实会停在最多一两秒之前。这里每帧刷新，只读帧、不碰策略。
    private BardObservation? _kpiObservation;

    // DoT 快照追踪（采样器自己逐帧判施加/刷新帧；策略那份只在其 lane 刷新时才更新）。
    private readonly BardKpiDotSnapshotTracker _kpiDotSnapshots = new();

    /// <summary>
    /// 结算前接缝：世界推进完、调度器还没执行时回调一次（参数是那一毫秒的世界时刻，与 <see cref="EpisodeTrace.AtMs"/> 同源）。
    /// <c>analyze inventory</c> 在这里用 <see cref="Charges"/> 读"这一发消费之前的层数"。为 null 时一行都不执行。
    /// </summary>
    internal Action<long>? BeforeSettlement { get; set; }

    // 九项观测读数：每场一份，逐帧只读取数。没有策略的场次也照记世界侧读数。
    private EpisodeObservability _observability = new();
    // 本场开跑时的三个只读计数基线（策略对象跨场复用，读数是差值）。
    private int _weaveDeniedAtStart;
    private int _songBlockAtStart;
    private int _burstSkipAtStart;

    private readonly List<EpisodeTrace> _trace = new(256);

    // 诊断用：每发提交时刻的（灵魂之声、诗心层数），只给 trace 命令打印，不进 KPI。
    private readonly List<(long AtMs, int SoulVoice, int Repertoire)> _gaugeAtSubmit = new(256);
    internal IReadOnlyList<(long AtMs, int SoulVoice, int Repertoire)> GaugeAtSubmit => _gaugeAtSubmit;
    private readonly List<long> _gcdTimes = new(128);

    // 观察窗（EpisodeOptions.WatchWindows）与它们在起点/终点第一次被跨过时的 TotalExpectedDamage 快照。
    // null = 那个边界还没走到；每次 Run 重新落地一遍（窗内期望伤害是这一场的差分）。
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

    /// <summary>AI 策略一场。<paramref name="openerPlanKey"/> 非 null 时声明固定起手 plan（离线对照臂；线上装配不声明）。</summary>
    /// <param name="policy">这一场的策略。</param>
    /// <param name="openerPlanKey">起手 plan key；null = 起手也交给策略。</param>
    /// <param name="pullReady">跑道：true = GCD 就绪（开打那一刻）。</param>
    /// <param name="gcdDurationMs">GCD 有效复唱覆盖；null = 世界默认。训练扰动在这里落 GCD 余量，Run 也会补一次同样的值。</param>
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
    /// 任意 rotation 回调面一场（FFLogs 重放用它）：rotation 由工厂在本场世界建好之后构造，因为它读的
    /// "这一发就绪了吗"必须来自同一个世界。场景控制是全新的一份（重放没有手动控制设定），诊断按"没有策略"处理。
    /// </summary>
    /// <param name="control">
    /// 这一场的控制层。默认 null = 自建一份；影子对照必须传——场景开关写在 <see cref="Run"/> 拿到的那份对象上，
    /// rotation 若读另一份控制层，"关掉爆发"这场就完全不生效。
    /// </param>
    public BardEpisodeRunner(
        Func<SimulatedCombatWorld, IRotationCallbackHost> createRotation,
        bool pullReady = true,
        long? gcdDurationMs = null,
        BardControl? control = null)
        : this(null, null, control ?? new BardControl(), pullReady, null, createRotation, gcdDurationMs)
    {
    }
    // 两条公开构造的公共部分。`policy` 为 null = 这一场的决策不由 BardPolicy 做（手写规则表 / 重放序列），
    // 策略侧的诊断全部跳过，场景控制仍走同一份 BardControl。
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
        // 定时抑制是跨场景的状态（同一个 policy 会被连跑几个场景），开跑前清掉：场景只由 ApplySettings 那三个参数描述。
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
            // --potion=off 连固定序列里的药水步一起去掉：plan 执行面不经过 resolver 的药水判据。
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

        // 注入策略与 --song-cycle-slack 是两条互斥的路：选项再给一个不同的余量只会让观测层与调度层读出两个值。
        if (options.SongCycleSlackMs >= 0 && _policy is not null
            && _policy.Schedule.SongCycleSlackMs != options.SongCycleSlackMs)
        {
            throw new ArgumentException(
                $"--song-cycle-slack={options.SongCycleSlackMs} but the injected policy carries " +
                $"SongCycleSlackMs={_policy.Schedule.SongCycleSlackMs}.", nameof(options));
        }

        // 采样器按这一场的开关在这里落地（不是构造函数：同一个 runner 会按不同 options 连跑几场）。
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

        var schedule = scenario.Schedule ?? options.Schedule ?? FightSchedule.Free;
        // 显式 --episode-ms 只盖过"没有时间轴"的场景；带时间轴的窗口场次仍按轴自身的长度。
        var durationMs = options.DurationOverride && scenario.Schedule is null
            ? options.DurationMs
            : scenario.DurationMs ?? options.DurationMs;
        // 训练期扰动：PerturbSeed 为 null 时下面一段一行都不执行，读数逐位不变。偏移是纯值，由 (seed, 场景名) 派生。
        var perturbation = options.PerturbSeed is { } perturbSeed
            ? TrainingPerturbation.For(perturbSeed, scenario, schedule)
            : (TrainingPerturbation?)null;
        // 决策轨迹按本场规模分配，避免长轴在固定容量处被截断。
        var expectedDecisions = (long)Math.Ceiling((double)durationMs / options.StepMs) * options.EvaluationsPerStep;
        _decisionCapacity = (int)Math.Clamp(expectedDecisions + 256, MinDecisionCapacity, MaxDecisionCapacity);
        _decisions.Clear();
        _decisionsTruncated = false;

        _scenario = scenario;
        _control.ApplySettings(scenario.BurstBlocked, scenario.DotBlocked, scenario.BannedActions);

        // 倒计时跑道：InCombat = false 与 CountdownRemainingMs 必须一起改，任缺一件投影出来的状态都会退回"已经在战斗"。
        // 放在这里（每场一次、世界时间还没动）而不是构造函数里：同一个 runner 会按不同 options 连跑几场。
        if (options.CountdownMs is { } countdown)
        {
            _world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with
            {
                InCombat = false,
                CountdownRemainingMs = countdown,
            });
        }
        // 队友 buff 只有一份模型：世界在 TrainingWorld.Create 声明的 SimulatedPartySpec.Default，与副本无关。
        var partySpec = SimulatedPartySpec.Default;
        var partyChanged = false;
        // 队伍支援窗起点随"起手打几发 GCD"走：世界默认第 5 秒（2G），第 N 发之后开窗就是 N × 2500。
        // PartyPhaseShift 同时挪支援窗与队友爆发窗，与策略侧 BardPolicyOptions.PartyWindowStartMs 是同一个换算。
        var burstStartShiftMs = (options.BurstStartGcd * BardJobFacts.GcdSlotMs) - SimulatedPartySpec.Default.SupportStartMs;
        if (burstStartShiftMs != 0)
        {
            partySpec = PartyPhaseShift.Apply(partySpec, burstStartShiftMs);
            partyChanged = true;
        }
        // --party-shift-ms 把两段窗口一起挪；与扰动里的 PartySupportStartMs 独立（那条只挪支援窗）。
        if (options.PartyShiftMs != 0)
        {
            partySpec = PartyPhaseShift.Apply(partySpec, options.PartyShiftMs);
            partyChanged = true;
        }
        // 场景声明的三根相位轴（phase 族）与训练扰动走同一条接缝，因此可以叠加：GCD 的扰动余量加在场景基准上
        //（场景优先），两条偏移取和。默认值（null / 0 / 0）让今天每一场逐位不变。
        var sceneGcdMs = scenario.GcdDurationMsFor(perturbation);
        var partyStartShiftMs = scenario.PartySupportStartShiftMs + (perturbation?.PartySupportStartMs ?? 0);
        var dotTickPhaseMs = scenario.DotTickPhaseMs + (perturbation?.DotTickPhaseMs ?? 0);
        // 第三项扰动（提交延迟）没有接缝：BardPolicyOptions 不提供 decision lead，这里不应用，也不假装应用。
        // DoT 相位：有扰动时照旧每次都写（含写 0，让上一场钉过的相位不残留）；只有场景相位时不写 0。
        if (scenario.DotTickPhaseMs != 0 || perturbation is not null)
            _world.SetDotTickPhase(dotTickPhaseMs);
        // GCD 基准：场景钉了基准就以场景为准（覆盖 --skill-speed 折算出来的值），否则沿用扰动拍出来的绝对值。
        if (sceneGcdMs is { } gcdDurationMs)
            _world.SetGcdDurationMs(gcdDurationMs);
        // 队友支援窗起点：只挪"队友给玩家"的那一段，队友自己的爆发窗与固定 20 秒长度都不动；
        // 场景相位与扰动偏移先取和，再进同一个钳位函数（钳位只发生一次）。
        if (partyStartShiftMs != 0)
        {
            partySpec = TrainingPerturbation.ApplySupportShift(partySpec, partyStartShiftMs);
            partyChanged = true;
        }
        // 目标寿命：只改带 despawnMs 的目标；现有场景没有这类目标，返回同一个实例。
        if (perturbation is { } perturbed)
            schedule = perturbed.ApplyTargetLifetime(schedule);
        // 起手量谱：只有显式给过其中一项才替换世界建好时那份空量谱（默认三项都是 0，与 default(BardGauge) 逐位相同）。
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

        // GCD 抖动：0 = 关。基准是这一场的 GCD（场景钉的基准 > --skill-speed 折算值 > 世界的 2500ms）。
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
        // 运气脚本在开跑之前声明（脚本是声明，不是历史）。场景优先，--proc-script 是全局覆盖。
        // 两者都没有时什么都不做，让世界保留建好时的来源；FFLogs 重放自己声明脚本，这里再声明 null 会把那份清掉。
        var scenarioScript = scenario.ProcScript ?? options.ProcScript;
        if (scenarioScript is not null)
            _world.DeclareProcScript(scenarioScript);
        // SetSchedule 会把累计账归零，于是 ForcedIdleMs 从"这一场的 0"起算（必须在世界时间动之前装）。
        _world.SetSchedule(schedule);
        // 同一份时间轴交给策略：世界按它拦动作，策略按它提前让路。FeedTimeline = false 时策略拿到 Empty，
        // 这就是时间轴输入的消融。手写对照组没有时间轴输入（规则表只看帧）。
        if (_policy is not null)
            _policy.Timeline = options.FeedTimeline ? ToTimeline(schedule) : BardTimeline.Empty;
        // KPI 专用的第二份观测层（只在开采样且有策略时建）：时间轴按这一场的策略配置投影，采到的事实口径才一致。
        if (_kpi is not null && _policy is not null)
        {
            _kpiObservation = new BardObservation
            {
                Timeline = _policy.Timeline,
            };
        }

        // 观察窗在开跑前落地（起点 ≤ 0 的窗从"开打前"起算，第一帧的提交属于它）。
        StartWatchWindows(options.WatchWindows);

        // 开怪由驱动侧决定，不由世界决定：世界对倒计时的契约是"只把读数推到 0 就停"，真机上开怪等价于倒计时走完。
        // 不补这一脚的话整场都停在 InCombat = false：战斗相关性判据一直说"还没开打"，队友窗口永不触发。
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

        // 首帧（t = 0）没有 afterAdvance（RunEventDriven 先 Advance(0) 再发布第一帧），在这里补一次结算前读数，
        // 窗头之前的读数才不会缺第一拍。没有接缝时是一句空调用。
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

    // 世界的 FightSchedule（绝对模拟毫秒）→ 包的 BardTimeline（战斗时刻）。两者在 episode 里数值相同；
    // "还能打多久"用时间轴自己声明的总长，没声明就按"最后一个窗口 + 1 分钟"估（与 DurationFor 同源）。
    // internal：数据集生成器要给策略喂同一份时间轴（它不经过 Run）。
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
        // 目标表与 DoT 黑名单是同一份 TimelineSchedule 的字段：只搬窗口会让 episode 里的策略看不到双焦点/黑名单。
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
        // 死亡对策略的含义就是"这段时间按不出东西"，所以折成 ActionLocked。
        if ((window & FightWindow.PlayerDead) != 0)
            flags |= TimelineWindowFlags.ActionLocked;
        return flags;
    }

    // 一帧的求值（在调度器执行之后被 WorldFramePump 调用）：先对提交账，再记诊断样本。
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
            // 训练器的 CombatFrame.ExecutionWindow 在这条跑道上没有填 GcdRemainingMs，就绪时刻用世界同一时刻的读数。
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

    // 每次求值之后对一次提交账：ActionRequests 变了就说明这一发成功了。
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
            _gaugeAtSubmit.Add((atMs, _world.ReadSoulVoice(), _world.ReadRepertoire()));
        }
        // 场景对账：mask 漏一个动作、或哪条路径绕过了 policy，都会在这里露出来（两路读的是同一份位图，不再重复判）。
        if (BardActions.TryFindByCanonicalId(actionId, out var used) && _scenario.IsBlocked(used))
            _violations++;
        if (!isGcd)
            return actionId;

        // 漏拍只算自愿的：这一格里被时间轴按住（上天/锁行动）的时长要先扣掉——那不是策略能选的。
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

    // 观察窗只在 Run 里落地一次。起点 ≤ 当前时刻的窗立刻拍下开跑前的值：第一帧的提交发生在第一次 Evaluate
    // 之前，等到 100ms 才拍就会把第一发 GCD 的期望伤害漏在窗外。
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

    // 每窗只在边界第一次被跨过时拍一次。求值发生在世界推进（与这一帧的提交）之后，所以拍到的值已经包含这一帧的
    // 伤害：相邻窗的 end 快照与下一窗的 start 快照是同一个值，正好接上、不重不漏。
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

    // 三个充能槽此刻的层数（世界现读值）。SampleKpi 在结算之后读它当诊断读数，BeforeSettlement 在结算之前读它
    // 当"消费前的层数"——同一个读法，两侧口径的差别只在挂点。
    internal ChargeReading Charges() => new(
        (int)_world.CurrentCharges(BardActions.Of(BardAction.HeartbreakShot).CanonicalId),
        (int)_world.CurrentCharges(BardActions.Of(BardAction.EmpyrealArrow).CanonicalId),
        (int)_world.CurrentCharges(BardActions.Of(BardAction.Sidewinder).CanonicalId));

    // 把这一帧的只读事实收进采样环（只有 --kpi 打开的场次才走这里）。
    // 事实面来自专用的第二份观测层并逐帧刷新（理由见字段 _kpiObservation）；"上一次决策"字段仍取策略读数。
    private void SampleKpi(CombatFrame frame)
    {
        if (_kpi is null || _kpiObservation is null || _policy is null)
            return;

        // 用调度器的 LastFrame（= 发布帧 + 本帧执行窗口/历史）：原始发布帧的 ExecutionWindow 是空的，
        // 而 GcdRemainingMs / RemainingWeaveCapacity 就在那里。Refresh 收接口，所以这里有一次装箱（诊断路径）。
        _kpiObservation.Refresh(_pump.Scheduler.LastFrame);
        var state = _kpiObservation.State;
        // DoT 快照按帧判：剩余升到满档那一帧就是施加/刷新，把当时的增伤倍率记成新快照。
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

        // 动作行按 catalog 下标走（与观测层的 _views 同一顺序）：栈上开一格，帧内零分配。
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
        // 两条 DoT 满跳的上界：45 威力 / 3 秒 = 15/秒。分母扣两段：免疫（DoT 照跳但不结算）与目标不可选中
        // （AdvanceStatuses 那一跳直接 continue）；锁行动与死亡不扣，那两段 DoT 照跳。
        // 参考侧同样按 duration − untargetableMs 建分母，两边不扣的话这个分母天生够不到 1。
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

        // 三个逐动作读数都按 BardActions 反查 canonical id：catalog 换 id 时不会静默数成 0。
        var empyrealId = BardActions.Of(BardAction.EmpyrealArrow).CanonicalId;
        var empyreal = _trace.Count(entry => entry.ActionId == empyrealId);
        var expectedEmpyreal = durationMs / 15_000 + 1;
        var heartbreakId = BardActions.Of(BardAction.HeartbreakShot).CanonicalId;
        var heartbreak = _trace.Count(entry => entry.ActionId == heartbreakId);

        // 逐动作提交次数只数这一场的决策轨迹（世界侧的 used 表按整场生命周期累积）。
        var castCounts = new Dictionary<uint, int>(BardActions.Count);
        foreach (var entry in _trace)
            castCounts[entry.ActionId] = castCounts.TryGetValue(entry.ActionId, out var seen) ? seen + 1 : 1;
        // 采样集在 Build 里拷成定长副本，覆盖率与报告读同一份，避免两处各建一次。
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
            RatedPotency = _world.TotalRatedPotency,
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
    // 口径由 catalog 的标签与基础威力决定（能反查到、有基础威力、且不带歌/爆发开关/防御标签），catalog 一改这里自动跟着变。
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
