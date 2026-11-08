using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 歌轴的**切歌时刻**：歌不应该唱满 45 秒。一个 120 秒周期里三首歌唱满会超过复唱，只能靠"最后一首被动
/// 截短"来对齐，结果是 43 / 43 / 34（用户实测的最优分法：贤者的期望威力高于军神，多给贤者）。
/// 但 120 秒只是"爆发每 120 秒一次"时的周期：真正的锚点是相邻两个爆发窗的间隔——130 秒 ⇒ 43-43-44，
/// 140 秒 ⇒ 45-45-45 再空 5 秒（见 `BardSongCycle.LayoutFor`）。
/// 这里只给纯值；真正的"到点切歌"由 oGCD lane 执行。切歌是**提前**切（当前歌还剩 1~2 秒），
/// 不是等它自然到期，所以不会在周期里留下无歌空档。
///
/// <para>
/// <b>算术只有一份。</b>这些常量与函数定义在共享内核
/// （<see cref="BardSongCycle"/>）——切歌门要在候选域里判"到点没有"，而内核看不见包。
/// 本类型按项转调那边，不在此复算；两份数字并存就是两个真相。
/// </para>
/// </summary>
public static class BardSongSchedule
{
    /// <summary>一首歌的自然时长（毫秒）：与 `BardSongCoverage.SongDurationMs` 同源。</summary>
    public const long SongDurationMs = BardJobFacts.SongDurationMs;

    /// <summary>一个完整歌 + 爆发周期的长度（毫秒）：放浪神复唱 120 秒。</summary>
    public const long CycleMs = BardJobFacts.SongCycleMs;

    /// <summary>
    /// 两首团辅歌的提前量（毫秒）：它们各自要在团辅窗之前重唱，所以固定让出 2 秒——**唯一的**经验值；
    /// 军神段由周期剩多少推出来。
    /// </summary>
    public const long LeadMs = BardSongCycle.LeadMs;

    /// <summary>军神段的保底下限（毫秒）：算出来比它还短说明周期常量配错了，回退到 43/43/34。</summary>
    public const long MinArmysMs = BardSongCycle.MinArmysMs;

    /// <summary>保底方案：周期常量异常时用的手调值（43 / 43 / 34）。</summary>
    public const long FallbackCutMs = BardSongCycle.FallbackCutMs;

    /// <summary>放浪神段长度：歌自然时长减去团辅歌的提前量（45 − 2 = 43 秒）。</summary>
    public static long WanderersCutMs => BardSongCycle.WanderersCutMs;

    /// <summary>贤者段长度：与放浪神同为团辅歌，同样让出 2 秒（43 秒）。</summary>
    public static long MagesCutMs => BardSongCycle.MagesCutMs;

    /// <summary>
    /// 军神段长度：**由周期剩多少推出来**（120 − 43 − 43 = 34 秒）。算出来越界（≤ <see cref="MinArmysMs"/>
    /// 或 &gt; 歌自然时长）时回退到保底方案，不让一个错常量变成"军神唱 0 秒"。
    /// </summary>
    public static long ArmysCutMs => BardSongCycle.ArmysCutMs;

    public static long CutDurationMs(BardSong song, long cycleMs = 0) => BardSongCycle.CutDurationMs(song, cycleMs);

    /// <summary>
    /// 离自然到期还有多久就开始切：提前量 = 歌自然时长 − 切歌时长。放浪神/贤者 2 秒（43 秒切），
    /// 军神 11 秒（34 秒切）——不唱满，也不留空档。
    /// </summary>
    public static long CutLeadMs(BardSong song, long cycleMs = 0) => BardSongCycle.CutLeadMs(song, cycleMs);

    /// <summary>
    /// 歌在一个周期里的起点偏移（毫秒）：放浪神从 0 开始；贤者接在放浪神切歌时长之后；军神接在前两段之后。
    /// 只由切歌时长推出，不写死 43 / 34。
    /// </summary>
    /// <param name="song">当前歌（<see cref="BardSong.None"/> 无周期位置，按 0）。</param>
    public static long CycleOffsetMs(BardSong song, long cycleMs = 0) => BardSongCycle.CycleOffsetMs(song, cycleMs);

    /// <summary>
    /// 距**下一次放浪神开始**还有多久（战斗毫秒）：即下一个放浪神爆发窗的兑现点。
    ///
    /// <para>
    /// 位置 = <see cref="CycleOffsetMs"/> + 当前歌已唱时长，对 <see cref="CycleMs"/> 取模；
    /// 下一次放浪神在一个周期后的同一位置，所以返回 <c>CycleMs − 位置</c>。位置恰为 0（刚开始放浪神）时返回整整一个周期，
    /// 即严格晚于当前，与 <c>BardEventSchedule</c> 的"严格晚于"同口径。
    /// </para>
    /// </summary>
    /// <param name="song">当前歌。</param>
    /// <param name="songElapsedMs">当前歌已唱时长（毫秒，负数按 0）。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    /// <param name="msUntil">输出：距下一次放浪神开始的毫秒数（返回 <c>true</c> 时有效）。</param>
    /// <returns>当前没有歌（<see cref="BardSong.None"/>）时返回 <c>false</c>，不编造位置。</returns>
    public static bool TryMsUntilNextWanderers(BardSong song, long songElapsedMs, long cycleMs, out long msUntil)
        => BardSongCycle.TryMsUntilNextWanderers(song, songElapsedMs, cycleMs, out msUntil);

    public static BardSong Next(BardSong song) => BardSongCycle.Next(song);

    public static BardAction Action(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardAction.WanderersMinuet,
        BardSong.MagesBallad => BardAction.MagesBallad,
        _ => BardAction.ArmysPaeon,
    };
}

