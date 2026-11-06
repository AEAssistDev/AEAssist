using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 歌轴的**周期算术**：三首歌唱多长、什么时候切下一首、下一首是哪首。
///
/// <para>
/// <b>为什么这段数学必须在内核里。</b>歌是候选域里的一等动作，什么时候允许切是**域**层面的问题，
/// 只能在 <see cref="BardPlanningKernel.CandidateActions"/> 里判；而内核看不见包层的
/// <c>BardSongSchedule</c>。两份各写一遍（43 / 34 的字面量在两处出现）就是"两个真相"——
/// 所以这里成为唯一实现，包层转调用本类型。
/// </para>
///
/// <para>
/// <b>为什么歌不该唱满 45 秒。</b>三首歌各自的复唱都是 120 秒（事实表 <c>RecastMs=120000</c>），
/// 而三首歌自然时长合计 135 秒 &gt; 120 秒。要把"每首歌每 120 秒重唱一次"这件事排成一条不留空档的轴，
/// 三段的长度就必须合计正好 120 秒，于是只能切短：<c>43 / 43 / 34</c>。
/// 唱满 45 秒的后果不是"多唱了两秒"，而是**下一首歌的复唱还没转好**，
/// 于是从当前歌自然到期到下一首可唱之间出现一段无歌空档——实测（2026-11-05，lindwurm）
/// 军神在 51.3 秒起唱、唱到自然到期 96.3 秒，而贤者要到 130.7 秒才转好，
/// 中间 **34.4 秒完全没有歌**：诗心判定停摆、军神加速消失、灵魂之声不再增长。
/// </para>
/// <para>
/// 用户 2026-11-05 的原话："bard 的歌曲持续 45 秒没有意义，因为第 45 秒的那一跳刚好遇到歌曲结束，
/// 所以一般是提前切歌。"
/// </para>
///
/// <para>
/// <b>为什么是 43 / 43 / 34 而不是别的分法。</b>贤者的期望威力高于军神（贤者每次诗心给碎心箭一族
/// 减 7.5 秒复唱，军神给的是 4%/层的加速），所以多给贤者、少给军神。唯一的经验值是两首团辅歌
/// 各自让出的 2 秒（<see cref="LeadMs"/>）：它们必须在团辅窗之前重唱。军神段由周期剩多少推出来，
/// 不是手写的 34。
/// </para>
/// </summary>
public static class BardSongCycle
{
    private static readonly GeneratedGauge Facts = GeneratedFacts.Gauge;

    /// <summary>一首歌的自然时长（毫秒）。</summary>
    public const long SongDurationMs = GeneratedFacts.SongDurationMs;

    /// <summary>一个完整歌 + 爆发周期的长度（毫秒）：放浪神复唱 120 秒。</summary>
    public const long CycleMs = GeneratedFacts.SongCycleMs;

    /// <summary>
    /// 两首团辅歌的提前量（毫秒）：它们各自要在团辅窗之前重唱，所以固定让出 2 秒——**唯一的**经验值；
    /// 军神段由周期剩多少推出来，不手写。
    /// </summary>
    public const long LeadMs = 2_000;

    /// <summary>军神段的保底下限（毫秒）：算出来比它还短说明周期常量配错了，回退到 43/43/34。</summary>
    public const long MinArmysMs = 20_000;

    /// <summary>保底方案：周期常量异常时用的手调值（43 / 43 / 34）。</summary>
    public const long FallbackCutMs = 43_000;

    /// <summary>放浪神段长度：歌自然时长减去团辅歌的提前量（45 − 2 = 43 秒）。</summary>
    public static long WanderersCutMs => SongDurationMs - LeadMs;

    /// <summary>贤者段长度：与放浪神同为团辅歌，同样让出 2 秒（43 秒）。</summary>
    public static long MagesCutMs => SongDurationMs - LeadMs;

    /// <summary>
    /// 军神段长度：**由周期剩多少推出来**（120 − 43 − 43 = 34 秒）。算出来越界（≤ <see cref="MinArmysMs"/>
    /// 或 &gt; 歌自然时长）时回退到保底方案，不让一个错常量变成"军神唱 0 秒"。
    /// </summary>
    public static long ArmysCutMs
    {
        get
        {
            var remaining = CycleMs - WanderersCutMs - MagesCutMs;
            return remaining is >= MinArmysMs and <= GeneratedFacts.SongDurationMs ? remaining : FallbackCutMs;
        }
    }

    /// <summary>这首歌在轴上应该唱多久（毫秒）；无歌返回 0。</summary>
    /// <param name="song">歌（量谱枚举值）。</param>
    public static long CutDurationMs(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => WanderersCutMs,
        BardSong.MagesBallad => MagesCutMs,
        BardSong.ArmysPaeon => ArmysCutMs,
        _ => 0,
    };

    /// <summary>
    /// 离自然到期还有多久就开始切：提前量 = 歌自然时长 − 切歌时长。放浪神/贤者 2 秒（43 秒切），
    /// 军神 11 秒（34 秒切）——不唱满，也不留空档。
    /// </summary>
    /// <param name="song">歌（量谱枚举值）；无歌返回 0。</param>
    public static long CutLeadMs(BardSong song) => song switch
    {
        BardSong.WanderersMinuet or BardSong.MagesBallad or BardSong.ArmysPaeon =>
            SongDurationMs - CutDurationMs(song),
        _ => 0,
    };

    /// <summary>周期里的下一首：放浪神 → 贤者 → 军神 → 放浪神。</summary>
    /// <param name="song">当前歌；无歌（<see cref="BardSong.None"/>）时给出周期的起点（放浪神）。</param>
    public static BardSong Next(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    /// <summary>歌在一个周期里的起点偏移（毫秒）：放浪神从 0 开始；贤者接在放浪神切歌时长之后；
    /// 军神接在前两段之后。只由切歌时长推出，不写死 43 / 34。</summary>
    /// <param name="song">当前歌（<see cref="BardSong.None"/> 无周期位置，按 0）。</param>
    public static long CycleOffsetMs(BardSong song) => song switch
    {
        BardSong.MagesBallad => WanderersCutMs,
        BardSong.ArmysPaeon => WanderersCutMs + MagesCutMs,
        _ => 0,
    };

    /// <summary>
    /// 距**下一次放浪神开始**还有多久（战斗毫秒）：即下一个放浪神爆发窗的兑现点。
    ///
    /// <para>
    /// 位置 = <see cref="CycleOffsetMs"/> + 当前歌已唱时长，对 <see cref="CycleMs"/> 取模；
    /// 下一次放浪神在一个周期后的同一位置，所以返回 <c>CycleMs − 位置</c>。位置恰为 0（刚开始放浪神）时
    /// 返回整整一个周期，即严格晚于当前，与 <c>BardEventSchedule</c> 的"严格晚于"同口径。
    /// </para>
    /// </summary>
    /// <param name="song">当前歌。</param>
    /// <param name="songElapsedMs">当前歌已唱时长（毫秒，负数按 0）。</param>
    /// <param name="msUntil">输出：距下一次放浪神开始的毫秒数（返回 <c>true</c> 时有效）。</param>
    /// <returns>当前没有歌（<see cref="BardSong.None"/>）时返回 <c>false</c>，不编造位置。</returns>
    public static bool TryMsUntilNextWanderers(BardSong song, long songElapsedMs, out long msUntil)
    {
        if (song == BardSong.None)
        {
            msUntil = 0;
            return false;
        }

        var position = (CycleOffsetMs(song) + Math.Max(0, songElapsedMs)) % CycleMs;
        msUntil = CycleMs - position;
        return true;
    }

    /// <summary>
    /// 距**下一个诗心判定边界**还有多久（毫秒）：歌自己的 3 秒计时器，边界是 3、6、…，
    /// 严格早于歌时长（45 秒的歌有 14 个边界，45.0 秒那次不判——那是到期，不是判定）。
    ///
    /// <para>
    /// 与 <see cref="BardMechanics"/> 推进时用的是同一条边界公式：歌的进度由"剩余"反推，
    /// 不另存一份。返回 <see cref="long.MaxValue"/> 表示这首歌剩下的时间里再没有边界——
    /// 调用方据此判断"再等等也攒不到"，而不是把一个假数当"马上就到"。
    /// </para>
    /// </summary>
    /// <param name="songRemainingMs">当前歌还剩多久（毫秒）。</param>
    public static long MsToNextProcTick(long songRemainingMs)
    {
        var interval = Facts.SongProcIntervalMs;
        if (interval <= 0 || songRemainingMs <= 0)
            return long.MaxValue;

        var elapsed = SongDurationMs - songRemainingMs;
        if (elapsed < 0)
            elapsed = 0;

        var boundary = ((elapsed / interval) + 1) * interval;
        return boundary < SongDurationMs ? boundary - elapsed : long.MaxValue;
    }

    /// <summary>
    /// 这一发是不是"唱某首歌"，是的话输出它会把 <see cref="PlanGaugeField.ActiveSong"/> 设成什么。
    ///
    /// <para>
    /// 判据取自事实表的形状（<c>GaugeEffects</c> 里有 <c>set / active-song</c>），不写死
    /// 114 / 116 / 3559 三个 id——数据版本换歌的 id 时这里跟着走。这与
    /// <see cref="BardBurstSwitches"/> 从 <c>AppliedStatuses</c> 的形状推开关是同一个做法。
    /// </para>
    /// </summary>
    /// <param name="spec">候选动作的规格。</param>
    /// <param name="song">输出：目标歌（<see cref="BardSong"/> 的量谱枚举值）。</param>
    public static bool TryTargetSong(in BardActionSpec spec, out BardSong song)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            if (!string.Equals(effect.Kind, "set", StringComparison.Ordinal))
                continue;
            if (!string.Equals(effect.Field, "active-song", StringComparison.Ordinal))
                continue;
            if (effect.Value is not ((int)BardSong.MagesBallad)
                and not ((int)BardSong.ArmysPaeon)
                and not ((int)BardSong.WanderersMinuet))
                continue;

            song = (BardSong)effect.Value;
            return true;
        }

        song = BardSong.None;
        return false;
    }
}
