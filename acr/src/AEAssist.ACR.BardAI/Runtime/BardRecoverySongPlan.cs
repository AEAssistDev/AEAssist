using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 复活那一刻算出来的歌复唱网格摆位（只读值，一次一格）：先唱哪首、WM 摆到哪个团辅窗头、
/// 这次恢复被迫的无歌时长，以及 WM 落地后补填的对齐误差。
/// 缺省值即「没发生」：<see cref="WmTargetMs"/> 为 null = 还没算过摆位；
/// <see cref="WmAlignErrMs"/> 为 null = WM 还没落地（不是量到 0）。
/// </summary>
public readonly record struct BardRecoverySongPlan(
    // 选定的第一首；合法集为空时是 `BardSong.None`。
    BardSong FirstSong,
    // 网格希望 WM 落地的时刻（毫秒，观测层 NowMs 时钟）；null = 还没算。
    long? WmTargetMs,
    // 这次恢复被迫的无歌时长（毫秒）；0 = 无缝接上。
    long SongHoleMs,
    // 复活那一刻复唱已就绪的歌数（0..3）。
    int LegalCount,
    // 合法集为空：三首都在复唱，只能等最早那首就绪。
    bool NoLegalSong,
    // WM 真的起唱之后填：实际起唱时刻 − WmTargetMs（毫秒，可负）。
    long? WmAlignErrMs)
{
    /// <summary>
    /// 「对齐」的容差：1 个 GCD 槽（2500ms）。Runtime 层看不见事实表，所以写字面量，
    /// 与 <c>GeneratedFacts.GcdSlotMs</c> 的相等由 `RecoverySongGridTests` 钉住。
    /// </summary>
    public const long AlignToleranceMs = 2_500;

    /// <summary>还没算过摆位（`WmTargetMs` / `WmAlignErrMs` 都是 null）。</summary>
    public static BardRecoverySongPlan None => default;

    /// <summary>这一次恢复有没有算出摆位（复活边之后才为真）。</summary>
    public bool HasPlan => WmTargetMs is not null;

    /// <summary>WM 起唱之后才为真；用它把「没量」与「量到 0」分开。</summary>
    public bool HasWmAlign => WmAlignErrMs is not null;

    /// <summary>WM 落在网格 ±1 GCD 内（这一窗对齐成立、可以重锚）。</summary>
    public bool WmAligned => WmAlignErrMs is { } error && Math.Abs(error) <= AlignToleranceMs;

    /// <summary>
    /// 第一首推迟多久起唱（毫秒，0 = 复活当帧就唱）：只有自然时长撑不到下一首就绪时才推迟，
    /// 于是被迫等待挪到第一首开口之前（本来就没歌），接缝无缝；覆盖总秒数不变。
    /// </summary>
    public long StartDelayMs { get; init; }

    /// <summary>
    /// 复活当帧已经有歌在唱（剩余 ≥ 1 GCD），于是不改选、连切都不切：
    /// 强行按网格改选会把它的复唱整推一轮，计划改为把另外两首按住到它自然结束。
    /// </summary>
    public bool KeptSong { get; init; }

    /// <summary>被维持的那首还剩多久（毫秒）；0 = 没有维持（复活时没歌在唱）。</summary>
    public long KeptSongRemainingMs { get; init; }
}
