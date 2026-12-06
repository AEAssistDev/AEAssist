using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using System.Runtime.CompilerServices;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条 parse 的日志侧事实（事件级对账的输入），全部由 <see cref="FidelityLogEvents"/> 从 v2 事件缓存里读出。
///
/// 缺数据不补 0：`EventsAvailable=false` 时这条 parse 只有 cast 可测，DoT/buff 的分母把它排除，报告逐条写明原因。
/// DoT 区间与跳都带目标：m1s/m2s 会把 DoT 挂在 add 上，而重放只打主目标，不分开报就会把 add 上的跳算成漏跳
/// （见 `FidelityMeasurement` 的 on-boss / off-target 拆分）。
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
    /// 事件缓存里诗人自己投出的 `cast`，逐条带原始身份（包号 / 源行号 / 目标 actor）。参考序列只留归一化后的
    /// `(t, id, target 桶)`，行级对账表要的原始 log event ID 与包号只能从缓存再读一遍。
    /// 缓存缺失时为空列表（此时对账表那一列留空并写明原因，不能填 0 冒充"包号是 0"）。
    /// </summary>
    public IReadOnlyList<FidelityLogCast> Casts { get; init; } = [];

    /// <summary>
    /// 原始的 `targetabilityupdate` 事件：`(actor, atMs, targetable)`，"某个 actor 自己能不能被选为目标"的唯一
    /// 日志证据。它按 actor 说话，不能折成一份全局窗（m2s 里两个 boss 各自升降、区间错开）；
    /// 时间轴契约的 `TimelineTarget.Targetable` 就由它填。停在文件末尾仍不可选中的 actor 如实留成开区间
    /// （`ToMs` 为空），由消费方按战斗长度收口——补一个假的闭合时刻就是把"什么时候回来"变成猜测。
    /// </summary>
    public IReadOnlyList<FidelityTargetabilityUpdate> TargetabilityUpdates { get; init; } = [];

    /// <summary>
    /// `actors.json` 里的 `actor id → gameID`（即 DataId）：日志事件、参考序列的 `actorTarget`、`BossActorId` 用
    /// actor id，时间轴文件用 gameID，没有这张表"按 actor 的声明"落不回世界实体。
    /// </summary>
    public IReadOnlyDictionary<long, uint> ActorGameIds { get; init; } = new Dictionary<long, uint>();

    /// <summary>
    /// 回归棘轮（报告里 `gate` 那一列）覆盖的状态：战斗之声 141 + 三首歌 2216/2217/2218。清单必须固定：棘轮问的是
    /// "比基线退步了吗"，分母一变历史阈值（`config/fidelity-thresholds.json`）就不再可比，只能跟"故意重新定阈值"一起改。
    /// 认证问的是另一个问题（世界复现了日志没有），范围见 <see cref="CertifiedBuffStatuses"/>；两份清单不能合并。
    /// </summary>
    public static readonly IReadOnlyList<uint> GateBuffStatuses = [141u, 2_216u, 2_217u, 2_218u];

    /// <summary>
    /// 认证覆盖的自身 buff：世界建模为"施加在自己身上"的全部状态，从技能表推出（`BardActionTable.BardDefaults`
    /// 的 `AppliedStatuses` 且 `Side == Self`），不抄 id 表。比棘轮多出的正是要求检查而棘轮从没量过的那些
    /// （125 / 128 / 3861 / 3862 / 3863 / 2692 / 2964），认证必须量它们。
    /// </summary>
    public static readonly IReadOnlyList<uint> CertifiedBuffStatuses = BuildCertifiedBuffStatuses();

    /// <summary>
    /// 世界建模了自身 buff、但当前重放路径结构上产不出来的状态：只有强化药 49。药是道具（走 `SetPotionItemId`），
    /// 刻意不在 `BardDefaults` 里，而重放只投递 `kind == gcd/ogcd` 的记录行，所以日志里锚定的药区间在世界侧永远 0 段。
    /// 它必须被显式列出并写进认证项 detail，而不是从分母里静默消失。
    /// </summary>
    public static readonly IReadOnlyList<uint> ExcludedBuffStatuses = [BardActionTable.BardPotionStatusId];

    /// <summary>两条 DoT 的状态 id。</summary>
    public static readonly IReadOnlyList<uint> DotStatuses = [1_200u, 1_201u];

    /// <summary>没有事件缓存时的空数据。</summary>
    public static FidelityLogData Unavailable(string reason) =>
        new(false, reason, [], [], [], [], [], [], [], [], [],
            new FidelityProcGrantDiagnostics(0, 0, 0, 0));

    /// <summary>某条 DoT 状态在日志里算不算 DoT（报告/测试共用一份判据）。</summary>
    public static bool IsDot(uint statusId) => statusId is 1_200 or 1_201;

    /// <summary>
    /// 自动攻击的动作 id（日志里叫"射击"）。世界不建模它——不是 ACR 提交的，来自游戏的平A节拍——所以它是一条必须
    /// 显式排除的维度：日志侧有、世界侧结构性 0 条。列出来，而不是让它从分母里静默消失。
    /// </summary>
    public const uint AutoAttackActionId = 8;

    /// <summary>这条伤害是不是自动攻击（报告层按它把两个分母分开）。</summary>
    public static bool IsAutoAttack(uint guid) => guid == AutoAttackActionId;

    /// <summary>某个状态算不算"这个世界建模的自身 buff"（日志侧读取器与世界侧过滤共用这一条，范围是
    /// <see cref="CertifiedBuffStatuses"/> 而不是棘轮那份；"要不要进门"是报告层的事）。</summary>
    public static bool IsModelledBuff(uint statusId) => CertifiedBuffStatusSet.Contains(statusId);

    private static readonly System.Collections.Frozen.FrozenSet<uint> CertifiedBuffStatusSet =
        System.Collections.Frozen.FrozenSet.ToFrozenSet(CertifiedBuffStatuses);

    // 从技能表推自身 buff 清单：只认 `AppliedStatuses` 里 `Side == Self` 的那些（状态挂在动作上，不挂 id 别名）。
    private static IReadOnlyList<uint> BuildCertifiedBuffStatuses()
    {
        var ids = new SortedSet<uint>();
        var specs = BardActionTable.BardDefaults;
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
/// 一条原始 `cast` 事件的身份。`Line` 是 `events.jsonl` 里的 1 基行号（分页重复行各占一行），
/// 是"这条证据在原始文件里"的位置。
/// </summary>
public readonly record struct FidelityLogCast(
    uint ActionId,
    long AtMs,
    long PacketId,
    long TargetId,
    int Line);

/// <summary>
/// 一条 `targetabilityupdate` 事件：`ActorId` 这个 actor 从 `AtMs` 起能不能被选中。这是按 actor 的事实而不是
/// 全场的：`Targetable=false` 期间它接不到新 DoT、身上的 DoT 也不跳。
/// </summary>
public readonly record struct FidelityTargetabilityUpdate(
    long ActorId,
    long AtMs,
    bool Targetable);

/// <summary>日志里出现、但 buff 门不建模的自身 buff（只计数，不进分母）。</summary>
public readonly record struct FidelityUnmodelledBuff(uint StatusId, int Applied, int Refreshed);

/// <summary>
/// 一次 proc 发放的因果证据强度。等级只由证据本身决定，不由"离哪一发最近"决定。
/// </summary>
public enum FidelityProcAttribution : byte
{
    /// <summary>包级因果：`packetID` join 到的 `cast` 与 `extraAbility.guid` 两路独立证据一致，且那个动作确实
    /// 声明了这个状态。唯一可以标"观测到了"的等级。</summary>
    PacketExact = 0,

    /// <summary>只有一路证据（有 `extraAbility` 没有可 join 的 `cast`，或反之），或两路一致但那个动作没有声明
    /// 该状态：因果动作可信，但仍不是双路对账过的读数。</summary>
    SingleEvidence = 1,

    /// <summary>两路证据指向不同的动作：原因歧义，不得当成精确归因。</summary>
    Ambiguous = 2,

    /// <summary>两路都没有：无法归因。这一条不产生 grant，只在诊断里计数。</summary>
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
/// 一份 parse 的 grant 流归因诊断。分母必须留在这里：只报"归因成功"的那部分会让覆盖率看起来比实际高。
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

/// <summary>把诗人事实装进通用测量层。模块加载时执行一次；换职业时改这里，而不是改 `FidelityMeasurement`。</summary>
internal static class FidelityProfileBootstrap
{
    /// <summary>诗人三首歌的仅诊断语义 buff 状态 id。</summary>
    private static readonly uint[] BardDiagnosticOnlyBuffStatuses = [2_216u, 2_217u, 2_218u];

    /// <summary>设置测量层使用的职业 profile。</summary>
    [ModuleInitializer]
    internal static void Initialize() =>
        FidelityMeasurement.Profile = new FidelityProfile(
            FidelityLogData.DotStatuses,
            [FidelityLogData.AutoAttackActionId],
            FidelityLogData.CertifiedBuffStatuses,
            BardActions.DeliberatelyExcludedActionIds,
            diagnosticOnlyBuffStatuses: BardDiagnosticOnlyBuffStatuses,
            excludedActionsReference: "BardActions.DeliberatelyExcludedActionIds",
            castLedgerSchema: FidelityCastLedger.SchemaFor("brd"));
}
