namespace AEAssist4.CombatRoutine.Contracts;

// 诗人量谱相关纯值枚举与快照。

/// <summary>诗人当前战歌。</summary>
public enum BardSong : byte
{
    /// <summary>无战歌。</summary>
    None,
    /// <summary>贤者的叙事谣（Mage's Ballad）。</summary>
    MagesBallad,
    /// <summary>军神的赞美歌（Army's Paeon）。</summary>
    ArmysPaeon,
    /// <summary>放浪神的小步舞曲（The Wanderer's Minuet）。</summary>
    WanderersMinuet
}

/// <summary>诗人尾声（Coda）类型。</summary>
public enum BardCoda : byte
{
    /// <summary>无。</summary>
    None,
    /// <summary>贤者的尾声。</summary>
    Mage,
    /// <summary>军神的尾声。</summary>
    Army,
    /// <summary>放浪神的尾声。</summary>
    Wanderer
}

/// <summary>诗人量谱内容。</summary>
public readonly record struct BardGauge(
    // 当前战歌。
    BardSong ActiveSong,
    // 当前战歌剩余毫秒。
    long SongRemainingMs,
    // 诗心层数。
    byte Repertoire,
    // 灵魂之声（Soul Voice）。
    byte SoulVoice,
    // 尾声 1。
    BardCoda Coda1,
    // 尾声 2。
    BardCoda Coda2,
    // 尾声 3。
    BardCoda Coda3)
{
    // 新增字段走具名 init，不进主构造器（同 JobGaugePayload 的规矩）。

    /// <summary>上一首战歌；没唱过则为 <see cref="BardSong.None"/>。</summary>
    public BardSong LastSong { get; init; }
}
