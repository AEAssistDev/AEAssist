using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;


namespace AEAssist4.Simulation;

// 模拟战斗世界：模拟环境下唯一持有可变状态的地方。
//
// 它同时是三件事：一个时基（时间只能靠 Advance 推进）、一个 `ICombatFrameSnapshotSource`（按帧回填纯值快照），
// 以及动作机制的持有者（实现 `IMemApiAction`）。模拟器与测试提供的替身都从这里读同一个答案——"战斗现在是
// 什么样"只有一个出处，替身只做翻译与驱动，不许在替身里硬编码任何会随战斗变化的值。
//
// 三条硬口径：
//   1. 不读墙钟：世界里没有任何取时间的 API，时间只从 `Advance` 进来；
//   2. 不按帧推进：`Advance` 是显式动作，与渲染了多少帧无关；
//   3. 回填零分配：各分区都是预分配定长数组，回填只用 `Span`，不新建集合、不装箱、不拼字符串。
//
// 还有一条不是"硬口径"但同样要紧：复唱读数与真实适配器同口径。`Framework/MemApi/AGENTS.md`
// 的"充能与复唱组"一节用自然语言定义了那套"资源条"语义，这里逐条实现同一套算法——同一个 ACR 在两个
// 环境下问"这个技能还要多久"，答案必须是同一个算法算出来的，否则模拟器的结论在真机上不成立，
// 而这类偏差不会被任何测试自动抓到（所以配了一条对照测试，见 `SimulatedCombatWorldTests`）。
//
// 不随战斗变化的静态数据（技能/物品名字典、爆发药清单、图标）不进世界。
// 动作规格（`SimulatedActionSpec`）是另一回事：它是一张由环境持有的技能表（等价于真机上的 Lumina
// `Action` 表，数据来自职业包的 `IJobWorld.Actions`），进世界的是数据不是状态，判据见那个类型的注释。
public sealed partial class SimulatedCombatWorld : ICombatFrameSnapshotSource, IMemApiAction
{
    // 容量与 `CombatFramePublisher` 的默认值逐项一致（Targeting/CombatFramePublisher.cs:59）：
    // 世界的定长存储就是发布器轮换缓冲能容纳的上限，回填时不必再做容量协商。
    public const int EntityCapacity = 256;
    public const int PartyCapacity = 8;
    public const int StatusCapacity = 512;
    // 技能表的容量。诗人包的动作表 40 条出头（`BardActionTable.BardDefaults`），
    // 留一倍余量。
    private const int SpecCapacity = 128;
    // 替换边与复唱组都是"声明驱动"的表，规模比技能表更小。
    private const int ReplacementCapacity = 128;
    private const int RecastCapacity = 64;
    private const int ItemRecastCapacity = 16;
    // 替换链最多走几步：声明表是场景给的，防一手"声明成环"把读帧路径挂死。
    private const int ReplacementChainLimit = 4;
    // 窄口子那两组原始事实的容量：它们比动作规格更少用（只有关心身位/可用性的场景才声明）。
    private const int FactCapacity = 32;
    // 量谱累积规则的容量。它比技能表小得多（今天诗人只有两条），但仍是定长表，不新建会溢出的集合。
    private const int GaugeRuleCapacity = 32;
    // 伤害修正表的容量（增伤/易伤都是内容声明；今天诗人只有两三条）。
    private const int DamageModifierCapacity = 16;

    // 一次提交最多声明几条状态。`Action.cs` 里那张"这次给不给"的位图按它开在栈上——
    // 声明条数是编译期已知的小整数（今天最多 3 条），给个 8 是留余量；超了就退回堆分配，
    // 不会错，只是多一次分配。
    private const int ProcBitmapInline = 8;
    /// <summary>
    /// `RefreshOnly` 的到期宽限：状态刚被移除后的这一小段里，仍把它当成"挂着"。
    ///
    /// <para>
    /// 1900 ms 取自实测的结算延迟上界——日志里新鲜 `applydebuff` 比产生它的 `cast` 晚
    /// 1 241–1 332 ms（262 对样本），`refreshdebuff` 更短。世界的 45 秒从施加那一刻起算，
    /// 于是世界总比日志早这么长一段到期；宽限取到这个量级就能把"落进缝里"的假缺失消掉。
    /// </para>
    /// <para>
    /// 不能再放大：`RefreshOnly` 的语义是"只续已有的"，宽限越长，"刚打完一发 Iron Jaws、
    /// 过一会儿再打一发"就越容易被判成"还有"而白送一整条 DoT。1900 ms 小于一个 GCD 的 2.5 s，
    /// 所以同一发 GCD 的窗口里最多命中一次。
    /// </para>
    /// </summary>
    private const long RefreshOnlyGraceMs = 1_900;
    // 事件来源的序号在帧里的固定位次；模拟器只有一个事件来源。
    private const ushort ActionSequenceEventOrdinal = 1;

    private readonly VirtualClock _clock = new();
    private readonly SimEntity[] _entities = new SimEntity[EntityCapacity];
    private readonly PartyMemberSnapshot[] _party = new PartyMemberSnapshot[PartyCapacity];
    private readonly StatusSnapshot[] _statuses = new StatusSnapshot[StatusCapacity];
    // 与 `_statuses` 同下标、同生命周期：DoT 快照倍率与跳伤害计时。契约快照里没有伤害字段，所以不放进 `StatusSnapshot`。
    private readonly StatusRuntime[] _statusRuntimes = new StatusRuntime[StatusCapacity];
    private readonly SimulatedDamageModifier[] _damageModifiers = new SimulatedDamageModifier[DamageModifierCapacity];
    private readonly SimulatedRateModifier[] _rateModifiers = new SimulatedRateModifier[DamageModifierCapacity];
    private readonly SimulatedPotencyScaling[] _potencyScalings = new SimulatedPotencyScaling[DamageModifierCapacity];
    private readonly SimulatedLinearPotencyScaling[] _linearPotencyScalings = new SimulatedLinearPotencyScaling[DamageModifierCapacity];
    private readonly SimulatedHitScaling[] _hitScalings = new SimulatedHitScaling[DamageModifierCapacity];
    private readonly SimulatedActionSpec[] _specs = new SimulatedActionSpec[SpecCapacity];
    private readonly uint[] _specIds = new uint[SpecCapacity];     // 与 _specSlots 同序，按 id 升序
    private readonly int[] _specSlots = new int[SpecCapacity];     // _specIds[i] 落在 _specs 的哪个下标
    // 动作使用账：与技能表同容量、同下标（`_specs` 的存储下标，`Declare` 的覆盖路径不换存储槽，
    // 所以下标是稳定的）。定长数组，不新增会溢出的集合。为什么它在世界而不在模拟器：这份账随战斗
    // 变化，而模拟器不得持有会随战斗变化的状态（`test/AEAssist4.Simulator/AGENTS.md` 的约定 6）。
    private readonly int[] _usedActionCounts = new int[SpecCapacity];
    private readonly Replacement[] _replacements = new Replacement[ReplacementCapacity];
    private readonly RecastState[] _recasts = new RecastState[RecastCapacity];
    private readonly ItemRecastState[] _itemRecasts = new ItemRecastState[ItemRecastCapacity];
    private readonly OmnidirectionalFact[] _omnidirectional = new OmnidirectionalFact[FactCapacity];
    private readonly ActionUsableFact[] _actionUsable = new ActionUsableFact[FactCapacity];
    private readonly SimulatedGaugeRule[] _gaugeRules = new SimulatedGaugeRule[GaugeRuleCapacity];
    // 最近一次到期移除的状态 id 与时刻（每份战斗只留一条，够用且不分配）。
    // 为什么需要它：日志里的 DoT 起边比产生它的 cast 晚 1 241–1 332 ms（服务器结算），而世界的
    // 45 秒从施加那一刻起算，于是世界总比日志早到期。`Iron Jaws` 的 `RefreshOnly` 只认"此刻挂着"，
    // 那一发只要落进"世界已到期、日志还没到期"的缝里就既不铺也不续 —— 此后整场再无 DoT。
    // 语料证据：31 份 parse 里 374 发 Iron Jaws 在 DoT 挂着时打（363 续 / 11 铺），真正缺失时只有
    // 9 发。也就是说"落进缝里"是结算延迟造成的假缺失，不是真机语义。
    // 这一格只放宽"刚刚到期"这一种情形，且严格限制在 `RefreshOnlyGraceMs` 内，所以
    // `docs/ai-acr/negative-results.md` 说的"没 DoT 时打 Iron Jaws 白送两条 45 秒 DoT"不会回来
    // ——那种情形的 DoT 从来就没挂过，这一格根本不会等于它。
    //
    // 必须按 (目标, 状态) 记多格，不能只留一条：`4706/4707` 与 `Iron Jaws` 都在同一发
    // 里同时施加 1200 与 1201，两条 DoT 的 45 秒也就同时到点，`AdvanceStatuses` 同一趟里先后移除它们。
    // 只留一条时后移除的那条覆盖前一条，先前那条就永远拿不到宽限——症状是"两条由同一个技能一起施加、
    // 窗口数一模一样（各 205）的 DoT，世界侧跳数却差 20 %"（实测 lindwurm 1200 = 2384 / 1201 = 1955，
    // 失败分布也完全偏在 1201：`coverageShortfall` 9 vs 45）。
    private readonly uint[] _expiredStatusIds = new uint[StatusCapacity];
    private readonly ulong[] _expiredTargetObjectIds = new ulong[StatusCapacity];
    private readonly long[] _expiredAtMsBySlot = new long[StatusCapacity];
    private int _expiredSlotCount;

    private int _entityCount;
    private int _partyCount;
    private int _statusCount;
    private int _specCount;
    private int _replacementCount;
    private int _recastCount;
    private int _itemRecastCount;
    private int _omnidirectionalCount;
    private int _actionUsableCount;
    private int _gaugeRuleCount;
    private int _damageModifierCount;
    private int _rateModifierCount;
    private int _potencyScalingCount;
    private int _linearPotencyScalingCount;
    private int _hitScalingCount;
    // 面板属性与由它折算出的基准命中率。命中率增益（战歌/战斗之声）在判定那一刻叠上去，不改这一份。
    private SimulatedCombatStats _combatStats = SimulatedCombatStats.Level100Base;
    private SimulatedHitRates _hitRates = SimulatedCombatStats.Level100Base.ToHitRates();
    private double _determinationMultiplier = 1.0;
    // DoT/HoT 的速度强度（只有 DoT 乘它；直伤的速度收益在 GCD 条数上）。
    private double _dotSpeedMultiplier = 1.0;
    // 确定性节拍的累加器：每次伤害事件加一份发动率，满 1 就触发并减 1。长期频率精确等于发动率。
    private double _criticalAccumulator;
    private double _directHitAccumulator;
    private int _damageHitIndex;
    // 目标身上的 DoT 全局节拍：每 3 秒一次，从这一场开始算，不跟着每条 DoT 的施加时刻走。
    // `_dotTickPhaseMs` 是距上一次全局跳的毫秒数；`Advance` 跨过边界时统一结算所有还在身上的 DoT。
    private long _dotTickPhaseMs;
    // 职业中立的 DoT 节拍：包没声明（或没装包）时的那一份，也是 `SimulatedCombatWorld.Timing.cs` 的
    // 回落值。运行期读的是 `_dotTickIntervalMs`；这个常量必须留着且仍是 const——`LearnedFactAlignmentTests`
    // 用反射读它核诗人日志的 3 秒节拍，它同时是"中立口径"的可执行声明。
    private const long DotTickIntervalMs = SimulatedActionTiming.DefaultDotTickMs;

    private uint _territoryId = 1;
    private ulong _runtimeSessionId = 1;
    private bool _sourceLost;
    private SimulatedPlayer _player = SimulatedPlayer.Default;
    private CurrentTargetSnapshot _currentTarget = new(DefaultTargetObjectId);
    // 量谱状态不在这里：它在当前职业的 `JobGaugeModel` 实例里（见 `SimulatedCombatWorld.Gauge.cs`）。
    // 这一条是"职业专属知识不落在世界"的一半——世界只持有"当前是哪个模型"这个引用。
    private EncounterSnapshot _encounter = DefaultEncounter;
    private UserTargetObservation _observation;
    private bool _hasObservation;

    // 动作机制的状态：复唱组（定长表）、动画锁、咏唱、道具复唱、动作序号。
    private float _animationLockMs;
    private uint _castingActionId;
    private long _castRemainingMs;
    private uint _comboActionId;
    private long _comboExpiresAtMs;
    private long _gcdDurationMs = DefaultGcdDurationMs;
    // 声明的 GCD 有效复唱（`SetGcdDurationMs`）；null = 用各 GCD spec 的常规复唱。
    // 默认值等于 spec 的 GCD 复唱，既有场景读数不变；fidelity 重放用它喂日志那场的 GCD。
    private long? _gcdDurationOverrideMs;
    // 满级技能速度覆盖；null = 沿用 2500ms 基准。只在 Declare 时作用于仍用基准的 GCD。
    private uint? _skillSpeed;
    // 满级咏唱速度倍率；1 = 无修正。读条时长 = spec.CastMs × 这个 × 量谱动作速度倍率。
    private float _spellSpeedMultiplier = 1f;
    private ushort _nextExclusiveRecastGroup = SimulatedActionTiming.GcdRecastGroup + 1;
    private uint _potionItemId;
    private ushort _actionSequence;
    private uint _lastAdvanceActionId;
    private bool _sequenceInitialized;
    private ushort _observedSequence;
    private CombatEvent? _pendingAction;
    // 这一场的运气脚本（鹰眼 / 诗心）。null = 没声明 → 世界按内置确定性节拍跑，读数与引入脚本之前逐位相同。
    // 它是声明输入，不属于量谱状态：`Setup.cs` 的 `DeclareProcScript` 是唯一写入口，`Reset` 清掉。
    private SimulatedProcScript? _procScript;
    // 成功提交的武器技能（GCD）数：脚本里"第 k 次武器技能之后"的序号来源。
    // 与 `_usedActionCounts`（每个动作各自的提交次数）是两条账，别合并。
    private int _weaponUseCount;

    // 默认当前目标。场景里的主目标就是这个 id；`IsBoss` 之类的判定由场景在实体上各自声明，
    // 世界不替宿主做 boss 判定。
    private const ulong DefaultTargetObjectId = 7;

    // GCD 基准时长。真机上它由技能速度与动作共同决定，模拟环境里没有那份数据，所以给一个通用值；
    // 场景要改就 `SetGcdDurationMs`。它只在 GCD 复唱组还没有过条目时生效。
    private const long DefaultGcdDurationMs = (long)SimulatedActionTiming.GcdRecastMs;

    /// <summary>默认遭遇：在副本中、Boss 战、执行任务中、高难、没有倒计时。场景基于它改自己那几项
    /// （比如 Countdown 场景只把倒计时填上），不必重抄一遍。</summary>
    // `SyncedLevel` 给 null 而不是一个数：契约里写着它与 `IsLevelSynced` 不同时有意义、未同步时为 null
    // （`Contracts/CombatFrame/Encounter.cs:41-43`），而这里 `IsLevelSynced = false`。给 100 是自相矛盾的。
    public static EncounterSnapshot DefaultEncounter { get; } = new(true, 10_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, null)
    {
        InBossBattle = true,
        InMission = true,
        InDeepDungeon = false,
        IsBetweenAreas = false
    };
}

// 世界里的一个实体：帧里那份快照 + 一个显示名。
// 名字多出来是因为 `EntitySnapshot` 没有名字字段，而"按 Dalamud 的形状问世界"（对象表、目标表）
// 要能答名字。名字由场景 setup 声明，不在替身里另存一份。
public readonly record struct SimEntity(EntitySnapshot Snapshot, string Name);

// 世界里的本地玩家：身份 + 采样读数。帧的 `PlayerSnapshot` 与 `IMemApiClient` 的 `PlayerInfo` 都从这一份派生。
// 只有一个 id：帧侧拿它匹配动作事件（ObjectId），客户端侧把它当实体 id 报出去（`PlayerInfo.EntityId`）——
// 真实环境里这两处读的也确实是同一个游戏实体 id（`MemApiCombatFrameSnapshotSource.cs:53` 读 `IBattleChara.EntityId`，
// `MemApiClient.cs:26` 读 `IPlayerState.EntityId`），所以模拟器里没有理由存两个。
public readonly record struct SimulatedPlayer(
    // 帧里的 ObjectId，也是动作事件的 actor id 与客户端报的实体 id。
    ulong ObjectId,
    // 角色名。
    string Name,
    // 职业。
    JobId Job,
    // 等级。
    byte Level,
    // 位置（雅尔姆）。
    Vector3 PositionYalms,
    // 面向弧度。
    float FacingRadians,
    // 当前 HP / 最大 HP。
    uint CurrentHp,
    uint MaxHp,
    // 当前 MP / 最大 MP。
    uint CurrentMp,
    uint MaxMp,
    // 是否死亡。
    bool IsDead)
{
    /// <summary>默认玩家：诗人 90 级。`MockPlayerState`/帧的玩家分区/`MemApiClient` 报的都是这一份。</summary>
    public static SimulatedPlayer Default { get; } = new(1, "SimPlayer", JobId.Bard, 90, Vector3.Zero, 0f, 100, 100, 10_000, 10_000, false);

    /// <summary>转成帧里那份玩家快照。不在记录里的事实（移动/读条/当前目标/战斗状态）由调用方补齐。</summary>
    public PlayerSnapshot ToSnapshot() => new(
        ObjectId,
        Job,
        Level,
        PositionYalms,
        FacingRadians,
        CurrentHp,
        MaxHp,
        CurrentMp,
        MaxMp,
        // 移动仍然不模拟（没有移动规则）；读条由 `ReadPlayer` 从世界的咏唱状态补上。
        IsMoving: false,
        IsCasting: false,
        CastActionId: null,
        CastRemainingMs: null,
        IsDead: IsDead,
        InCombat: null,
        CurrentTargetObjectId: null);
}
