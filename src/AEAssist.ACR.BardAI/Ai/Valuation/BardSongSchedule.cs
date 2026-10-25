using AEAssist.ACR.Shared;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 歌轴的**切歌时刻**：歌不应该唱满 45 秒。一个 120 秒周期里三首歌唱满会超过复唱，只能靠"最后一首被动
/// 截短"来对齐，结果是把军神压到 28 秒、放浪神/贤者各 45 秒——用户实测的最优是 **43 / 43 / 34**：
/// 贤者的期望威力高于军神，多给贤者、少给军神。
/// 这里只给纯值；真正的"到点切歌"由 oGCD lane 执行。切歌是**提前**切（当前歌还剩 1~2 秒），
/// 不是等它自然到期，所以不会在周期里留下无歌空档。
/// </summary>
public static class BardSongSchedule
{
    /// <summary>一首歌的自然时长（毫秒）：与 `BardSongCoverage.SongDurationMs` 同源。</summary>
    public const long SongDurationMs = BardJobFacts.SongDurationMs;

    /// <summary>一个完整歌 + 爆发周期的长度（毫秒）：放浪神复唱 120 秒。</summary>
    public const long CycleMs = BardJobFacts.SongCycleMs;

    /// <summary>
    /// 两首团辅歌的提前量（毫秒）：它们各自要在团辅窗之前重唱，所以固定让出 2 秒——**唯一的**经验值；
    /// 军神段由周期剩多少推出来，不再手写。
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
            return remaining is >= MinArmysMs and <= SongDurationMs ? remaining : FallbackCutMs;
        }
    }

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
    public static long CutLeadMs(BardSong song) => song switch
    {
        BardSong.WanderersMinuet or BardSong.MagesBallad or BardSong.ArmysPaeon =>
            SongDurationMs - CutDurationMs(song),
        _ => 0,
    };

    public static BardSong Next(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    public static BardAction Action(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardAction.WanderersMinuet,
        BardSong.MagesBallad => BardAction.MagesBallad,
        _ => BardAction.ArmysPaeon,
    };
}
