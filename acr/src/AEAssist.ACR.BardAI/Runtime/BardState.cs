using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>单个动作在这一帧的时变事实（可用性、复唱、充能、射程）。</summary>
public readonly record struct BardActionView(
    bool Ready,
    float CooldownRemainingMs,
    byte Charges,
    byte MaxCharges,
    // 射程（雅尔姆）；null = 读不到。
    float? RangeYalms = null);

/// <summary>
/// 一帧里策略关心的全部事实：只读、按帧重建，不缓存跨帧状态（首次观测时刻除外，见 <see cref="BardObservation"/>）。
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
    // 队友给玩家的 +15% 支援窗此刻是否开着。包看不到世界，这个相位由观察层按 `ElapsedMs` 重算，
    // 数字与 `SimulatedPartySpec.Default` 重复一份，两份必须逐位一致。
    bool PartyBuffActive = false,
    // 还有多久进下一个支援窗（毫秒）；窗口内为 0。注意不是「窗口还剩多久」。
    long NextPartyBuffMs = 0)
{
    // DoT 快照倍率：世界在 DoT 施加/刷新那一刻锁住增伤倍率，之后每跳按那份快照结算，刷新即重拍。
    // 这两个数由 `BardPolicy` 跨帧观察并记录，读不到时按 1.0（保守：倾向于认为现在刷新是赚的）。
    // 用 init 属性而不是位置参数，构造出来的状态默认 1.0；**注意 `default(BardState)` 是 0**
    // （结构体零值不走属性初始化器），所以消费侧把 ≤ 0 一律当 1.0。

    /// <summary>
    /// 时间轴时基：本场战斗开始到现在的毫秒（`CombatElapsedMs`；没有它时用进战斗边沿重锚）。
    /// null = 观测层没给这条事实，消费方退回 <see cref="ElapsedMs"/>。
    /// </summary>
    public long? TimelineElapsedMs { get; init; }

    public float CausticSnapshotMultiplier { get; init; } = 1f;

    public float StormSnapshotMultiplier { get; init; } = 1f;

    /// <summary>
    /// 当前目标的完整目标事实（含预计寿命、可选中剩余与 DoT 黑名单）。没有时间轴目标表时是 `default`，
    /// 消费方必须看 <see cref="BardTarget.IsValid"/>；此时单目标判据继续读同一批标量字段。
    /// </summary>
    public BardTarget CurrentTarget { get; init; }

    /// <summary>第一个焦点目标（按时间轴声明顺序）；没有时是 `default`。</summary>
    public BardTarget FocusTargetA { get; init; }

    /// <summary>第二个焦点目标（按时间轴声明顺序）；没有时是 `default`。</summary>
    public BardTarget FocusTargetB { get; init; }

    public int FocusTargetCount { get; init; }

    /// <summary>
    /// 玩家身上有爆发药的增伤状态（世界表的状态 49，30 秒）。读不到就是 false——不猜，
    /// 于是 <see cref="BardDamageModel.CurrentMultiplier"/> 不乘那 1.10。
    /// </summary>
    public bool HasPotionBuff { get; init; }

    /// <summary>
    /// 玩家此刻是否死亡。死亡是反应式事实：策略要自己看这条边沿，不能只靠时间轴的 `PlayerDead` 窗
    /// （真机上可能没有轴）。读不到就是 false。
    /// </summary>
    public bool IsDead { get; init; }

    /// <summary>
    /// 终局爆发：主目标预计 7 秒内死（或血量已到按队伍人数缩放的比例以下），攒着的资源要尽快花掉。
    /// 由 <see cref="Bard.BardFinalBurst"/> 每帧算出，门与估值读它，不自己判断。
    /// </summary>
    public bool InFinalBurst { get; init; }

    /// <summary>
    /// 队伍人数（含自己，1 = 单人）。只用于把「还剩 7 秒」折成血量比例：
    /// 8 人队 2 % 血就够 7 秒，4 人队 6 %，单人 15 %。
    /// </summary>
    public int PartySize { get; init; } = 1;
}
