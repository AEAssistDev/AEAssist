using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>单个动作在这一帧的时变事实（可用性、CD、充能、按当前状态估出的期望威力）。</summary>
public readonly record struct BardActionView(
    bool Ready,
    float Potency,
    float CooldownRemainingMs,
    byte Charges,
    byte MaxCharges,
    // 射程（雅尔姆）；null = 读不到。
    float? RangeYalms = null);

/// <summary>
/// 一帧里策略关心的全部事实。**只读、按帧重建**；不缓存跨帧状态（除了首次观测时刻，见 <see cref="BardObservation"/>）。
/// </summary>
public readonly record struct BardState(
    long NowMs,
    long ElapsedMs,
    BardSong Song,
    long SongRemainingMs,
    int Repertoire,
    int SoulVoice,
    int CodaCount,
    long CausticRemainingMs,
    long StormRemainingMs,
    long RagingRemainingMs,
    long BattleVoiceRemainingMs,
    long RadiantFinaleRemainingMs,
    int RadiantFinaleStacks,
    bool HasHawksEye,
    bool HasBarrage,
    bool HasBlastReady,
    bool HasResonantReady,
    bool HasEncoreReady,
    // 返场余音的层数（尾声种类数）。
    int EncoreStacks,
    // 目标附近敌对单位数（AoE 价值）。
    int HostileCount,
    float Threat,
    int PlayerHpPercent,
    int PartyMinHpPercent,
    long GcdRemainingMs,
    int RemainingWeaveCapacity,
    bool InCombat,
    // 队友给玩家的 +15% 支援窗口（party support window）此刻是否开着。
    // 包看不到世界，所以这个相位由观察层按 `ElapsedMs` 重算，数字与 `SimulatedPartySpec.Default` 重复一份；
    // 一致性由测试钉住（`BardPartyBuffFeatureTests`）。
    bool PartyBuffActive = false,
    // **还有多久进下一个支援窗口**（毫秒）；窗口内为 0。注意不是"窗口还剩多久"。
    long NextPartyBuffMs = 0)
{
    // ── W1 的跨帧事实（**写在策略里**，观察层每帧按策略给的数投影进来） ────────────────
    // 世界在 DoT **施加/刷新那一刻**锁住增伤倍率，之后每跳都按那份快照结算，刷新即重拍。
    // 这两个数就是"身上那条 DoT 被哪份倍率锁住了"：由 `BardPolicy` 跨帧观察并记录，
    // 读不到/还没观察到时按 1.0（保守：倾向于认为现在刷新是赚的）。
    // 用 init 属性而不是位置参数，构造出来的状态默认就是 1.0；**注意 `default(BardState)` 是 0**
    // （结构体的零值不走属性初始化器），所以 `BardDotValuation` 在消费侧把 ≤ 0 一律当 1.0。

    /// <summary>
    /// **时间轴时基**：本场战斗开始到现在的毫秒（`CombatElapsedMs`；没有它时用进战斗边沿重锚）。
    /// null = 观测层没给这条事实，消费方退回 <see cref="ElapsedMs"/>。它与 <see cref="ElapsedMs"/> 的差别
    /// 只在"倒计时被算进策略时钟"的场景：时间轴窗口的 t=0 永远是战斗开始，不是倒计时开始。
    /// </summary>
    public long? TimelineElapsedMs { get; init; }

    public float CausticSnapshotMultiplier { get; init; } = 1f;

    public float StormSnapshotMultiplier { get; init; } = 1f;

    /// <summary>
    /// 当前目标的完整目标事实（含预计寿命、可选中剩余与 DoT 黑名单）。没有时间轴目标表时是
    /// `default`，消费方必须看 <see cref="BardTarget.IsValid"/>；此时单目标判据继续读同一批标量字段。
    /// </summary>
    public BardTarget CurrentTarget { get; init; }

    /// <summary>第一个焦点目标（按时间轴声明顺序）；没有时是 `default`。</summary>
    public BardTarget FocusTargetA { get; init; }

    /// <summary>第二个焦点目标（按时间轴声明顺序）；没有时是 `default`。</summary>
    public BardTarget FocusTargetB { get; init; }

    public int FocusTargetCount { get; init; }

    /// <summary>
    /// 玩家身上有爆发药的增伤状态（世界表的状态 49，30 秒）。**读不到就是 false**——不猜，
    /// 于是 <see cref="BardDamageModel.CurrentMultiplier"/> 不乘那 1.10。
    /// </summary>
    public bool HasPotionBuff { get; init; }

    /// <summary>
    /// 玩家此刻是否死亡。死亡是**反应式事实**：策略要自己看这条边沿，不能只靠时间轴的
    /// `PlayerDead` 窗（真机上可能没有轴）。读不到就是 false。
    /// </summary>
    public bool IsDead { get; init; }

    /// <summary>
    /// 副本是否只剩**最后一场首领战**（多首领副本里前面几场死亡时不能进终局爆发）。
    /// null = 不知道（没有轴、或轴没声明），此时由 <see cref="Bard.BardFinalBurst"/> 按
    /// "主目标快死了"推断；false = 明确还有后续战斗，不许进终局爆发。
    /// </summary>
    public bool? FinalEncounter { get; init; }

    /// <summary>
    /// 终局爆发：主目标预计 7 秒内死（或血量已到按队伍人数缩放的比例以下），攒着的资源要尽快花掉。
    /// 由 <see cref="Bard.BardFinalBurst"/> 每帧算出，门与估值读它，不自己判断。
    /// </summary>
    public bool InFinalBurst { get; init; }

    /// <summary>
    /// 队伍人数（含自己，1 = 单人）。只用于把"还剩 7 秒"折成血量比例：
    /// 8 人队 DPS 高，2 % 血就够 7 秒；4 人队要 6 %；单人 15 %。
    /// </summary>
    public int PartySize { get; init; } = 1;
}

