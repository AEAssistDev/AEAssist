using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 学习策略决策点特征向量（计划 §2 特征、§4 D1–D3）：纯函数，输入只读的 <see cref="LearnedDecisionSnapshot"/>，
/// 输出 <see cref="FeatureCount"/>（55）维 float。不读世界、不引用 Simulator，不含 boss 身份 / dataId / rank / player。
/// 每维的名称（与索引一一对应）见 <see cref="FeatureNames"/>；归一化口径写在下表。
/// 记号：clamp01 = 截断到 [0,1]；signed = 截断到 [-1,1]；U(v,c) = clamp01(v/c)，NaN 视作 0，±∞ 饱和；
/// R(v,c) = min(max(v,0),c)/c（非负比值，夹到 [0,c] 后除以 c）。
/// 未读量（快照 UnreadFields 登记的 NaN / MaxCharges ≤ 0）不经上述截断口径静默补值：其数值维写 0，并由 48–54 的未读指示维显式标出，
/// 模型因此能区分"未读"与"真实 0"。
/// 维度布局：
///   资源（0–21）
///     0 soulVoice = U(SV,100)；1 repertoire = U(Repertoire,5)；2 coda = U(CodaCount,3)；
///     3–6 song one-hot（songEnum0..3，枚举 0=无 1 2 3 与 Pi0Features 同序）；
///     7 songRemaining = U(歌剩余ms, 45000)；
///     8/9 bloodletter：charges/max、满层倒计时 U(ms,60000)（读不出则两维为 0，见 48）；
///     10/11 causticBite、12/13 mindWind：同上（读不出见 49、50）；
///     14 windowStart = signed(距窗起ms / 20000)（窗已开始为负）；15 windowEnd = signed(距窗止ms / 20000)；
///     16 gcdsInWindow = U(窗内剩余GCD数, 8)；17 msToNextGcd = U(ms, 2500)；
///     18 svOverflowRatio = R(OverflowToWindowRatio(SV溢出ms, 距窗起ms), 10)/10（读不出则 0，见 51）；
///     19 repOverflowRatio = 同理，用 Repertoire 溢出ms（读不出则 0，见 52）；
///     20 repOverflowsBeforeWindow = 1 当且仅当 Repertoire 溢出ms &lt; 距窗起ms（窗前溢出的确定性代理；读不出则 0）；
///     21 svOverflowsBeforeWindow = 同理，用 SV 溢出ms（读不出则 0）。
///   DoT（每条 9 维；烈毒咬 22–30，狂风蚀箭 31–39；偏移 +0..+8 同序）
///     +0 remaining = U(剩余ms, 45000)；
///     +1 effectiveTicks / 15，其中有效跳数 = <see cref="LearnedDotFeatures.EffectiveTicks"/>(剩余, 存活)（D3）；
///     +2 tickGain = clamp(45000 − max(剩余,0), 0, 45000) / 3000 / 15，即续满后的有效 tick 增量（D1 账本）；
///     +3 mNowOverRefresh = R(M_now / <see cref="BardDotValuation.RefreshRatioThreshold"/>, 4)/4；
///     +4 mNowOverThreshold = R(M_now / M*, 4)/4，M* = <see cref="LearnedDotFeatures.RefreshThresholdAgainstFiller"/>(有效跳数, M_old)（D1 闭式阈值）；
///         快照倍率读不出（非有限）时写 0（见 53 / 54）；
///     +5 mOld = R(M_old, 4)/4（M_old 为有限值且 ≤0 按 1；非有限时写 0，见 53 / 54）；
///     +6 expiryMinusWindowStart = signed((剩余 − 距窗起ms) / 45000)（D2：到期时刻 − 窗口起点）；
///     +7 expiresBeforeGcd = 1 当且仅当在场且 剩余 &lt; 距下一GCD ms（D1：到下一个 GCD 前过期）；
///     +8 present = 1 当且仅当剩余 &gt; 0（D4：缺失即 0，续期账上它的 remaining 为 0 时 tickGain 饱和为 1）。
///   时间轴 / 目标 / 队友（40–47）
///     40 permitHorizon = U(permitUntil − now, 120000)（截断到 [0,cap]）；
///     41 forbiddenDistance = U(下一个 Forbidden 起点 − now, 120000)（之后无 Forbidden 时饱和为 1）；
///     42 msToFightEnd = U(距战斗结束ms, 600000)；43 fightEndKnown = 0/1（"已知"标志，D3 加噪口径）；
///     44 targetSelectable = 0/1；45 targetAlive = U(存活ms, 60000)（D3，仅可选中时有意义）；
///     46 partyBuffActive = 0/1；47 partyPhase = U(队友窗相位ms, 120000)。
///   未读指示（48–54；0/1）：1 = 该输入组读不出，对应数值维已写 0；0 = 已读（含真实 0）。
///     48 unreadBloodletterCharge = 1 当且仅当放血 MaxCharges ≤ 0 或 FullInMs 为 NaN（8、9 置 0）；
///     49 unreadCausticBiteCharge = 同理（烈毒咬，10、11 置 0）；
///     50 unreadMindWindCharge = 同理（心神风，12、13 置 0）；
///     51 unreadOverflowSv = 1 当且仅当 SV 溢出ms 为 NaN（未满上限，溢出时刻未知；18、21 置 0）；
///     52 unreadOverflowRep = 同理（Repertoire，19、20 置 0）；
///     53 unreadCausticSnapshot = 1 当且仅当烈毒咬在场且快照倍率非有限（+4、+5 置 0）；
///     54 unreadStormSnapshot = 同理（狂风蚀箭，31+4、31+5 置 0）。
///     不在场且无快照（快照 NaN）的 DoT 不算未读：present 已表明不在场，+4、+5 写 0，指示为 0。
/// 没有纳入的计划条目（需要新的世界读数或模型，本步不做）：PP 层数、宿命状态、窗口内期望倍率（D2 的"窗口起点后的期望倍率"）、
/// Repertoire 溢出的二项概率（以确定性指示 20/21 代替）。
/// </summary>
public static class LearnedFeatureVector
{
    /// <summary>特征维数。</summary>
    public const int FeatureCount = 55;

    /// <summary>每维名称（长度 == <see cref="FeatureCount"/>）；名称不含 boss / rank / player / dataId。</summary>
    public static IReadOnlyList<string> FeatureNames { get; } =
    [
        "soulVoice/100",
        "repertoire/5",
        "coda/3",
        "songEnum0_onehot",
        "songEnum1_onehot",
        "songEnum2_onehot",
        "songEnum3_onehot",
        "songRemaining/45s",
        "bloodletter.charges/max",
        "bloodletter.fullIn/60s",
        "causticBite.charges/max",
        "causticBite.fullIn/60s",
        "mindWind.charges/max",
        "mindWind.fullIn/60s",
        "windowStart/20s_signed",
        "windowEnd/20s_signed",
        "gcdsInWindow/8",
        "msToNextGcd/2.5s",
        "svOverflowRatio/10",
        "repOverflowRatio/10",
        "repOverflowsBeforeWindow",
        "svOverflowsBeforeWindow",
        "caustic.remaining/45s",
        "caustic.effectiveTicks/15",
        "caustic.tickGain/15",
        "caustic.mNow/1.216_over4",
        "caustic.mNow/threshold_over4",
        "caustic.mOld/4",
        "caustic.expiryMinusWindowStart_signed45s",
        "caustic.expiresBeforeGcd",
        "caustic.present",
        "storm.remaining/45s",
        "storm.effectiveTicks/15",
        "storm.tickGain/15",
        "storm.mNow/1.216_over4",
        "storm.mNow/threshold_over4",
        "storm.mOld/4",
        "storm.expiryMinusWindowStart_signed45s",
        "storm.expiresBeforeGcd",
        "storm.present",
        "permitHorizon/120s",
        "forbiddenDistance/120s",
        "msToFightEnd/600s",
        "fightEndKnown",
        "targetSelectable",
        "targetAlive/60s",
        "partyBuffActive",
        "partyPhase/120s",
        "unread.bloodletterCharge",
        "unread.causticBiteCharge",
        "unread.mindWindCharge",
        "unread.overflowSv",
        "unread.overflowRep",
        "unread.causticSnapshot",
        "unread.stormSnapshot",
    ];

    // 各归一化分母（毫秒或倍数）。
    private const double SongCapMs = BardSongSchedule.SongDurationMs;
    private const double DotCapMs = BardDotValuation.DotDurationMs;
    private const double TickMs = LearnedDotFeatures.TickMs;
    private const double MaxTicks = BardDotValuation.DotFullTicks;
    private const double CountdownCapMs = 60_000d;
    private const double WindowScaleMs = 20_000d;
    private const double GcdSlotMs = 2_500d;
    private const double MaxGcdsInWindow = 8d;
    private const double OverflowRatioCap = 10d;
    private const double MultiplierCap = 4d;
    private const double TimelineCapMs = 120_000d;
    private const double FightCapMs = 600_000d;
    private const double TargetAliveCapMs = 60_000d;
    private const double PartyCycleMs = 120_000d;
    private const double MaxSoulVoice = 100d;
    private const double MaxRepertoire = 5d;
    private const double MaxCoda = 3d;

    /// <summary>分配一个新数组并写入特征。</summary>
    public static float[] Build(LearnedDecisionSnapshot snapshot)
    {
        var dst = new float[FeatureCount];
        Fill(snapshot, dst);
        return dst;
    }

    /// <summary>把特征写入 <paramref name="dst"/>（长度必须为 <see cref="FeatureCount"/>）。零分配。</summary>
    public static void Fill(LearnedDecisionSnapshot snapshot, Span<float> dst)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (dst.Length != FeatureCount)
            throw new ArgumentException($"feature buffer must be {FeatureCount}", nameof(dst));
        dst.Clear();

        // 资源
        dst[0] = (float)Unit(snapshot.SoulVoice, MaxSoulVoice);
        dst[1] = (float)Unit(snapshot.Repertoire, MaxRepertoire);
        dst[2] = (float)Unit(snapshot.CodaCount, MaxCoda);
        var song = snapshot.ActiveSong;
        if (song is >= 0 and <= 3)
            dst[3 + song] = 1f;
        dst[7] = (float)Unit(snapshot.SongRemainingMs, SongCapMs);
        WriteCharge(snapshot.BloodletterCharge, dst, 8, 48);
        WriteCharge(snapshot.CausticBiteCharge, dst, 10, 49);
        WriteCharge(snapshot.MindWindCharge, dst, 12, 50);

        // 窗口
        var distStart = snapshot.DistToWindowStartMs;
        dst[14] = (float)Signed(distStart, WindowScaleMs);
        dst[15] = (float)Signed(snapshot.DistToWindowEndMs, WindowScaleMs);
        dst[16] = (float)Unit(snapshot.GcdsRemainingInWindow, MaxGcdsInWindow);
        dst[17] = (float)Unit(snapshot.MsToNextGcd, GcdSlotMs);

        // 溢出比（距窗口取窗起；窗已开始时 OverflowToWindowRatio 把距窗按 1 ms 计）。溢出 NaN = 未读：数值维写 0，指示 51 / 52 置 1。
        var svOverflow = snapshot.SoulVoiceOverflowMs;
        var repOverflow = snapshot.RepertoireOverflowMs;
        var svUnread = double.IsNaN(svOverflow);
        var repUnread = double.IsNaN(repOverflow);
        dst[18] = svUnread
            ? 0f
            : (float)(Ratio(LearnedOverflowFeature.OverflowToWindowRatio(svOverflow, distStart), OverflowRatioCap) / OverflowRatioCap);
        dst[19] = repUnread
            ? 0f
            : (float)(Ratio(LearnedOverflowFeature.OverflowToWindowRatio(repOverflow, distStart), OverflowRatioCap) / OverflowRatioCap);
        dst[20] = !repUnread && repOverflow < distStart ? 1f : 0f;
        dst[21] = !svUnread && svOverflow < distStart ? 1f : 0f;
        dst[51] = svUnread ? 1f : 0f;
        dst[52] = repUnread ? 1f : 0f;

        // DoT：烈毒咬箭（1200）与狂风蚀箭（1201），共用同一快照倍率与同一窗口
        var mNow = SanitizeNonNegative(snapshot.CurrentMultiplier);
        WriteDot(snapshot, snapshot.CausticBiteDot, mNow, dst, 22, 53);
        WriteDot(snapshot, snapshot.StormbiteDot, mNow, dst, 31, 54);

        // 时间轴 / 目标 / 队友
        dst[40] = (float)Unit(snapshot.PermitUntilMs - snapshot.NowMs, TimelineCapMs);
        dst[41] = (float)Unit(snapshot.NextForbiddenStartMs - snapshot.NowMs, TimelineCapMs);
        dst[42] = (float)Unit(snapshot.MsToFightEnd, FightCapMs);
        dst[43] = snapshot.FightEndKnown ? 1f : 0f;
        dst[44] = snapshot.TargetSelectable ? 1f : 0f;
        dst[45] = (float)Unit(snapshot.TargetAliveMs, TargetAliveCapMs);
        dst[46] = snapshot.PartyBuffActive ? 1f : 0f;
        dst[47] = (float)Unit(snapshot.PartyWindowPhaseMs, PartyCycleMs);
    }

    // 写一组充能（charges/max、满层倒计时）到 dst[offset..offset+1]；读不出（MaxCharges ≤ 0 或 FullInMs 为 NaN）时两维保持 0，
    // 并置未读指示 dst[unreadIndex] = 1。
    private static void WriteCharge(LearnedChargeReading reading, Span<float> dst, int offset, int unreadIndex)
    {
        if (reading.MaxCharges <= 0 || double.IsNaN(reading.FullInMs))
        {
            dst[unreadIndex] = 1f;
            return;
        }

        dst[offset] = (float)Math.Clamp((double)reading.Charges / reading.MaxCharges, 0d, 1d);
        dst[offset + 1] = (float)Unit(reading.FullInMs, CountdownCapMs);
    }

    // 写一条 DoT 的 9 维到 dst[offset..offset+8]（口径见类注释 +0..+8）。
    // 快照倍率非有限时 +4、+5 写 0（不再按 1 计）；在场且快照读不出则置未读指示 dst[unreadIndex] = 1；
    // 不在场且无快照（NaN）不算未读，present 已表明不在场。
    private static void WriteDot(LearnedDecisionSnapshot snapshot, LearnedDotReading dot, double mNow, Span<float> dst, int offset, int unreadIndex)
    {
        var remaining = Math.Clamp(double.IsNaN(dot.RemainingMs) ? 0d : dot.RemainingMs, 0d, double.MaxValue);
        var snapshotKnown = double.IsFinite(dot.SnapshotMultiplier);
        // D3：目标不可选中时有效跳数为 0（存活口径按可选中计）。
        var alive = snapshot.TargetSelectable ? LearnedFeatureMath.ToLongMs(snapshot.TargetAliveMs) : 0L;
        var ticks = LearnedDotFeatures.EffectiveTicks(LearnedFeatureMath.ToLongMs(remaining), alive);
        var present = remaining > 0d;

        dst[offset + 0] = (float)Unit(remaining, DotCapMs);
        dst[offset + 1] = (float)(ticks / MaxTicks);
        dst[offset + 2] = (float)(Math.Clamp((DotCapMs - Math.Min(remaining, DotCapMs)) / TickMs, 0d, MaxTicks) / MaxTicks);
        dst[offset + 3] = (float)(Ratio(mNow / BardDotValuation.RefreshRatioThreshold, MultiplierCap) / MultiplierCap);
        if (snapshotKnown)
        {
            var mOld = SnapshotOrOne(dot.SnapshotMultiplier);
            var threshold = LearnedDotFeatures.RefreshThresholdAgainstFiller(ticks, (float)mOld);
            dst[offset + 4] = (float)(Ratio(mNow / Math.Max(threshold, 1e-6d), MultiplierCap) / MultiplierCap);
            dst[offset + 5] = (float)(Ratio(mOld, MultiplierCap) / MultiplierCap);
        }
        dst[offset + 6] = (float)Signed((remaining - snapshot.DistToWindowStartMs) / DotCapMs, 1d);
        dst[offset + 7] = present && remaining < snapshot.MsToNextGcd ? 1f : 0f;
        dst[offset + 8] = present ? 1f : 0f;
        dst[unreadIndex] = present && !snapshotKnown ? 1f : 0f;
    }

    // 截断到 [0,1]，v/c；NaN→0，±∞ 饱和。
    private static double Unit(double value, double cap) => LearnedFeatureMath.ClampRange(value / cap, 1d);

    // 截断到 [-1,1]，v/c；NaN→0。
    private static double Signed(double value, double cap) => LearnedFeatureMath.ClampSigned(value / cap);

    // 非负比值：截断到 [0,cap]（不除）；NaN→0。
    private static double Ratio(double value, double cap) => LearnedFeatureMath.ClampRange(value, cap);

    // 快照倍率（有限值）：≤0 时按 1 计（与 LearnedDotFeatures 的口径一致）。非有限值由 WriteDot 置未读，不会走到这里。
    private static double SnapshotOrOne(double value) =>
        double.IsFinite(value) && value > 0d ? value : 1d;

    // 当前倍率：非有限或负数按 0 计。
    private static double SanitizeNonNegative(double value) =>
        double.IsFinite(value) && value >= 0d ? value : 0d;
}

