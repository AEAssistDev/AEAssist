namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 量谱字段的封闭名单：规划器能装下的所有量谱量。
/// 用枚举而不是字符串键——出现在状态里就必然进比较与缓存键，字符串键要么每帧哈希、要么靠驻留表，
/// 两者都会在"每决策零分配"的门上出问题；枚举是编译期常量，比较是整数比较。
/// 加职业 = 在这里加成员（不是加结构体字段）。0 保留给"这个槽位没用过"，第一个真实字段从 1 开始。
/// 名单取自世界侧的真实量谱，少一个会在同源转移测试上红，多一个就是永远没人读的死字段。
/// </summary>
public enum PlanGaugeField
{
    /// <summary>没有字段（槽位未使用）。</summary>
    None = 0,

    // ── 诗人：载荷上的量 ─────────────────────────────────────────────

    /// <summary>当前战歌（`BardSong` 的数值，0 = 没在唱）。</summary>
    ActiveSong = 1,

    /// <summary>当前战歌剩余毫秒。</summary>
    SongRemainingMs = 2,

    /// <summary>诗心层数。</summary>
    Repertoire = 3,

    /// <summary>灵魂之声（0..100）。</summary>
    SoulVoice = 4,

    // ── 诗人：不在载荷上、但改变决策的量 ─────────────────────────────

    /// <summary>军神的加护（Army's Muse）层数。</summary>
    MuseStacks = 5,

    /// <summary>军神的加护剩余毫秒。</summary>
    MuseRemainingMs = 6,

    /// <summary>军神的遗志（Army's Ethos）层数。</summary>
    EthosStacks = 7,

    /// <summary>军神的遗志剩余毫秒。</summary>
    EthosRemainingMs = 8,

    // ── 诗人：尾声（三者各自一位，CodaCount 由它们派生） ──────────────

    /// <summary>贤者的尾声是否持有（0/1）。</summary>
    CodaMage = 9,

    /// <summary>军神的尾声是否持有（0/1）。</summary>
    CodaArmy = 10,

    /// <summary>放浪神的尾声是否持有（0/1）。</summary>
    CodaWanderer = 11,

    // ── 诗人：确定性节拍的相位 ───────────────────────────────────────

    /// <summary>
    /// 全局诗心判定序号（歌的 3 秒计时器判过多少次，跨歌累计、不随换歌归零）。
    /// 它是 4/5 确定性节拍的相位：<c>序号 % 5 &lt; 4</c> 才给诗心；少了这一格，"下一拍给不给诗心"在状态上不可表达，
    /// 内核就只能把诗心当成永不增长。"当前这首歌判了几次"是派生量，不在这里再记一份。
    /// </summary>
    GlobalProcTicks = 12,
}
