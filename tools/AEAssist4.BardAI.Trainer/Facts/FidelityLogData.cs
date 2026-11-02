using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条 parse 的**日志侧**事实（B6 事件级对账的输入）。全部由 <see cref="FidelityLogEvents"/> 从
/// v2 事件缓存里读出来：DoT 施加区间、DoT 跳、诗人自身 buff 区间、世界未建模的自施 buff 计数。
///
/// **缺数据不补 0**：`EventsAvailable=false` 时这条 parse 只有 cast 可测，DoT/buff 的分母把它排除，
/// 报告逐条写明原因（参考集里就有一份：`7wbB8qYNGMHTkWjx/f30` 的缓存属于别的诗人 actor）。
///
/// DoT 区间与跳都带**目标**：m1s/m2s 会把 DoT 挂在 add 上，而重放只会打主目标，二者必须分开报，
/// 否则 add 上的跳会被当成世界的漏跳（见 `FidelityMeasurement` 的 on-boss / off-target 拆分）。
/// </summary>
public sealed record FidelityLogData(
    bool EventsAvailable,
    string? MissingReason,
    IReadOnlyList<FidelityDotWindow> DotWindows,
    IReadOnlyList<FidelityLogTick> DotTicks,
    IReadOnlyList<FidelityBuffInterval> BuffIntervals,
    IReadOnlyList<FidelityUnmodelledBuff> UnmodelledBuffs,
    IReadOnlyList<long> BossActorIds,
    IReadOnlyList<FidelityLogDeath> Deaths,
    IReadOnlyList<FidelityLogDamage> DamageEvents,
    IReadOnlyList<long> AutoAttacks,
    IReadOnlyList<FidelityProcGrant> ProcGrants,
    FidelityProcGrantDiagnostics ProcGrantDiagnostics)
{
    /// <summary>
    /// 事件缓存里**诗人自己投出的** `cast` 事件，逐条带原始身份（包号 / 源行号 / 目标 actor）。
    ///
    /// <para>
    /// 参考序列（`reference-sequences.jsonl`）只留了归一化后的 `(t, id, target 桶)`，把"这条施法在原始
    /// 事件流里是哪一行、包号是多少"丢掉了。计划 §4.1 的行级对账表要求逐条记「原始 log event ID、
    /// packet、source/target actor」，所以这一层必须从缓存里再读一遍——它是**证据**，
    /// 不是参考序列能推出来的东西。
    /// </para>
    /// <para>
    /// 事件缓存缺失时是空列表（`EventsAvailable=false`），此时对账表里那一列留空并在原因里写明，
    /// 不能填 0 冒充"包号是 0"。
    /// </para>
    /// </summary>
    public IReadOnlyList<FidelityLogCast> Casts { get; init; } = [];

    /// <summary>
    /// 原始的 `targetabilityupdate` 事件：`(actor, atMs, targetable)`。
    ///
    /// <para>
    /// 这条事件是"某个 actor 自己能不能被选为目标"的**唯一日志证据**。它和全局不可选中段是两件事：
    /// m2s 里两个 boss 各自升降、区间错开，诗人对升空的那个 0 次命中、对另一个 81 次命中——
    /// 一份全局窗只能把两个一起关掉。时间轴契约里 `TimelineTarget.Targetable` 本来就是按目标准备的，
    /// 这个列表就是填它的数据来源。
    /// </para>
    /// <para>
    /// 停在文件末尾仍不可选中的 actor **没有闭合事件**，这里如实留成开区间（`ToMs` 为空），
    /// 由消费方按战斗长度收口——补一个假的闭合时刻会让"它到底什么时候回来"变成猜测。
    /// </para>
    /// </summary>
    public IReadOnlyList<FidelityTargetabilityUpdate> TargetabilityUpdates { get; init; } = [];

    /// <summary>
    /// `actors.json` 里的 `actor id → gameID`（即 DataId）映射。
    ///
    /// <para>
    /// 两套 id 必须能互相翻译：日志事件、参考序列的 `actorTarget`、`BossActorId` 都用 actor id，
    /// 而时间轴文件用 gameID 说"这是哪个 boss"。没有这张表，任何"按 actor 的声明"都落不回世界实体。
    /// </para>
    /// </summary>
    public IReadOnlyDictionary<long, uint> ActorGameIds { get; init; } = new Dictionary<long, uint>();

    /// <summary>
    /// **B6 回归棘轮**（报告里 `gate` 那一列）覆盖的状态：战斗之声 141 + 三首歌 2216/2217/2218。
    ///
    /// 这份清单是**冻结的**：棘轮问的是"这一版比上一版退步了吗"，它的分母一旦变动，
    /// 历史阈值（`config/fidelity-thresholds.json`）就与本列读数不再可比——扩一次清单会让
    /// 整列读数暴跌，而它看起来和"退步"一模一样。所以它只跟着"故意重新定阈值"一起改。
    ///
    /// 认证问的是另一个问题（"世界到底复现了日志没有"），范围见
    /// <see cref="CertifiedBuffStatuses"/>。两个问题、两份清单，不能合并。
    /// </summary>
    public static readonly IReadOnlyList<uint> GateBuffStatuses = [141u, 2_216u, 2_217u, 2_218u];

    /// <summary>
    /// **认证**覆盖的自身 buff：世界建模为"施加在自己身上"的**全部**状态，逐条从技能表推出来
    /// （`SimulatedActionSpecs.BardDefaults` 的 `AppliedStatuses` 且 `Side == Self`），不在这里抄 id 表。
    ///
    /// 与 <see cref="GateBuffStatuses"/> 的差正是 §4.4 ④ 要求检查、而棘轮从来没量过的那几个：
    /// Raging Strikes 125、纷乱箭 128、鹰眼 3861、共鸣箭/返场余音就绪 3862/3863、
    /// 爆破箭就绪 2692、光明神的伤害提高 2964。认证必须量它们，否则"buff 不只测 141"只是一句声明。
    /// </summary>
    public static readonly IReadOnlyList<uint> CertifiedBuffStatuses = BuildCertifiedBuffStatuses();

    /// <summary>
    /// 世界建模了自身 buff、但当前重放路径**结构上产不出来**的状态：只有强化药 49。
    ///
    /// 理由：药是道具，`SimulatedActionSpec.BardPotion` 刻意不在 `BardDefaults` 里（走 `SetPotionItemId`），
    /// 而重放（`DirectWorldReplay`）只投递 `kind == gcd/ogcd` 的记录行，日志里 35 段锚定的药区间
    /// 在世界侧永远是 0 段。这不是"世界算错了"，是"这条路测不到"，所以它必须被**显式列出**
    /// 并写进认证项的 detail，而不是从分母里静默消失。
    /// </summary>
    public static readonly IReadOnlyList<uint> ExcludedBuffStatuses = [SimulatedActionSpecs.BardPotionStatusId];

    /// <summary>两条 DoT 的状态 id。</summary>
    public static readonly IReadOnlyList<uint> DotStatuses = [1_200u, 1_201u];

    /// <summary>没有事件缓存时的空数据。</summary>
    public static FidelityLogData Unavailable(string reason) =>
        new(false, reason, [], [], [], [], [], [], [], [], [],
            new FidelityProcGrantDiagnostics(0, 0, 0, 0));

    /// <summary>某条 DoT 状态在日志里算不算 DoT（报告/测试共用一份判据）。</summary>
    public static bool IsDot(uint statusId) => statusId is 1_200 or 1_201;

    /// <summary>
    /// 自动攻击的动作 id（日志里叫"射击"）。
    ///
    /// 世界**不建模自动攻击**——`SimulatedActionSpecs.BardDefaults` 里没有这个动作，它由游戏的
    /// 平A节拍产生，不是 ACR 提交的。所以它是 §4.4 ⑤ 里一条**必须显式排除**的维度：
    /// 日志侧有 4 367 条、世界侧结构性 0 条。列出来，而不是让它从分母里静默消失。
    /// </summary>
    public const uint AutoAttackActionId = 8;

    /// <summary>这条伤害是不是自动攻击（报告层按它把两个分母分开）。</summary>
    public static bool IsAutoAttack(uint guid) => guid == AutoAttackActionId;

    /// <summary>
    /// 某个状态算不算"这个世界建模的自身 buff"（日志侧读取器与世界侧过滤共用这一条）。
    /// 范围是 <see cref="CertifiedBuffStatuses"/> 而不是棘轮那份：日志侧只该有一次判断，
    /// 而"要不要进门"是报告层的事。
    /// </summary>
    public static bool IsModelledBuff(uint statusId) => CertifiedBuffStatusSet.Contains(statusId);

    private static readonly System.Collections.Frozen.FrozenSet<uint> CertifiedBuffStatusSet =
        System.Collections.Frozen.FrozenSet.ToFrozenSet(CertifiedBuffStatuses);

    // 从技能表推自身 buff 清单：只认 `AppliedStatuses` 里 `Side == Self` 的那些。
    // `CanonicalId` 不需要——状态挂在动作上，不挂在 id 别名上。
    private static IReadOnlyList<uint> BuildCertifiedBuffStatuses()
    {
        var ids = new SortedSet<uint>();
        var specs = SimulatedActionSpecs.BardDefaults;
        for (var specIndex = 0; specIndex < specs.Count; specIndex++)
        {
            if (specs[specIndex].AppliedStatuses is not { } statuses)
                continue;
            for (var statusIndex = 0; statusIndex < statuses.Count; statusIndex++)
            {
                if (statuses[statusIndex].Side == SimulatedStatusSide.Self)
                    ids.Add(statuses[statusIndex].StatusId);
            }
        }

        return [.. ids];
    }
}

/// <summary>
/// 日志里一次 DoT 施加/刷新打开的区间：`[StartMs, EndMs)`（同一状态、同一目标的下一次事件或战斗结束）。
/// `TargetId` 是 FFLogs 的 actor id（不是世界 object id）。
/// </summary>
public readonly record struct FidelityDotWindow(uint StatusId, long TargetId, long StartMs, long EndMs);

/// <summary>日志里的一跳 DoT 伤害（已按 时刻/状态/目标 去重）。</summary>
public readonly record struct FidelityLogTick(uint StatusId, long TargetId, long AtMs);

/// <summary>
/// 一条原始 `cast` 事件的身份。`Line` 是 `events.jsonl` 里的 1 基行号（分页重复行会各占一行），
/// 它是"这条证据在原始文件里的位置"，比对账表里的任何计数都更能定位问题。
/// </summary>
public readonly record struct FidelityLogCast(
    uint ActionId,
    long AtMs,
    long PacketId,
    long TargetId,
    int Line);

/// <summary>
/// 一条 `targetabilityupdate` 事件：`ActorId` 这个 actor 从 `AtMs` 起能不能被选中。
///
/// 这是**按 actor** 的事实，不是全场的。`Targetable=false` 期间这个 actor 接不到新 DoT、
/// 身上的 DoT 也不跳（日志实测：m2s 里升空 boss 在整个区间内 0 次命中，另一个 boss 同期 81 次）。
/// </summary>
public readonly record struct FidelityTargetabilityUpdate(
    long ActorId,
    long AtMs,
    bool Targetable);

/// <summary>
/// 日志里诗人自身 buff 的一段 on 区间：`applybuff`/首个 `refreshbuff` 打开、`removebuff` 或战斗结束关闭。
///
/// `StartObserved=false` 表示这段是**一条 refreshbuff 开的**（真正的 applybuff 在观测窗之外或没被记录），
/// 起点只是下界，不能拿它去和世界的起点比 ±300 ms——这类区间单独报 `unanchored`。
/// `AnchoredStartMs` 是**施加动作的 `cast` 事件时刻**（在同一动作 id、1000 ms 内向前找最近的一发）：
/// 日志的 `applybuff` 比 `cast` 晚约一个动画锁（实测 141 的 p50 = −624 ms），拿 `applybuff` 当起点
/// 会把整类自身 buff 判成"世界早 600 ms"。门用动作锚点比，`applybuff` 的偏差只作诊断。
/// </summary>
public readonly record struct FidelityBuffInterval(
    uint StatusId,
    long StartMs,
    long EndMs,
    bool StartObserved = true,
    long? AnchoredStartMs = null);

/// <summary>日志里出现、但 B6 buff 门不建模的自身 buff（只计数，不进分母）。</summary>
public readonly record struct FidelityUnmodelledBuff(uint StatusId, int Applied, int Refreshed);

/// <summary>
/// 日志里的一条直伤：动作 id（= 日志的 `ability.guid`，**不是**状态 id）与相对时刻。
///
/// 不带目标：`critical-mapping` 问的是"这一发直伤世界有没有打出来"，不是"打在谁身上"——
/// 后者已经是 cast 那本账的事（`StrictMatcher` 里按目标一对一）。
///
/// **带包号**（`PacketId`，`0` = 日志没给）：FFLogs 对 AoE 能力**按目标各记一条** `damage`
/// （同 `packetID`、不同 `targetID`、时间戳相差 132–268 ms），而世界一次 `TryUseAction` 只结算一条。
/// 包号是唯一能把"一次发动"从"多次命中"还原回来的证据；不带它，两边的"一发"定义就不同
/// （见 `docs/ai-acr/negative-results.md` 第 57 节）。
/// </summary>
public readonly record struct FidelityLogDamage(uint ActionId, long AtMs, long PacketId = 0);

/// <summary>日志里的死亡事件（actor id + 相对时刻）：DoT 多余跳的"目标已死"归因用。</summary>
public readonly record struct FidelityLogDeath(long TargetId, long AtMs);

/// <summary>
/// 一次 proc 发放的**因果证据强度**。等级只由证据本身决定，不由"离哪一发最近"决定。
/// </summary>
public enum FidelityProcAttribution : byte
{
    /// <summary>
    /// 包级因果：`packetID` join 到的 `cast` 与 `extraAbility.guid` **两路独立证据一致**，
    /// 且那个动作确实声明了这个状态。这是唯一可以标"观测到了"的等级。
    /// </summary>
    PacketExact = 0,

    /// <summary>
    /// 只有一路证据（有 `extraAbility` 但没有可 join 的 `cast`，或反之），或两路一致但那个动作
    /// 没有声明该状态。因果动作可信，但仍不是双路对账过的读数。
    /// </summary>
    SingleEvidence = 1,

    /// <summary>两路证据指向**不同的**动作：原因歧义，不得当成精确归因。</summary>
    Ambiguous = 2,

    /// <summary>两路都没有：无法归因。这一条**不产生 grant**，只在诊断里计数。</summary>
    Unmatched = 3,
}

/// <summary>一次 proc 发放的因果证据：哪个动作发的、什么时候发、证据有多硬。</summary>
public readonly record struct FidelityProcGrant(
    uint StatusId,
    long CastAtMs,
    uint CauseActionId,
    FidelityProcAttribution Attribution)
{
    /// <summary>这一条能不能当作"日志证明发过"的读数（歧义与无证据都不行）。</summary>
    public bool IsCausal => Attribution is FidelityProcAttribution.PacketExact
        or FidelityProcAttribution.SingleEvidence;
}

/// <summary>
/// 一份 parse 的 grant 流归因诊断。**分母必须留在这里**：多少条真的归因上了、多少条歧义、
/// 多少条没法归因——只报"归因成功"的那部分会让覆盖率看起来比实际高。
/// </summary>
public readonly record struct FidelityProcGrantDiagnostics(
    int PacketExact,
    int SingleEvidence,
    int Ambiguous,
    int Unmatched)
{
    /// <summary>这份日志里一共观测到多少次 proc 施加/刷新事件。</summary>
    public int Total => PacketExact + SingleEvidence + Ambiguous + Unmatched;

    /// <summary>可用于脚本的 grant 数（双路一致 + 单路证据）。</summary>
    public int Causal => PacketExact + SingleEvidence;

    /// <summary>没有归因上的比例（0–1）。报告必须带这一行，否则"脚本发了几次"无法被质疑。</summary>
    public float UnattributedShare => Total == 0 ? 0f : (Ambiguous + Unmatched) / (float)Total;

    /// <summary>报告行：`grants=exact N single N ambiguous N unmatched N share=…`。</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"grants=exact {PacketExact} single {SingleEvidence} ambiguous {Ambiguous} unmatched {Unmatched} share={UnattributedShare:0.0000}");
}
