using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 复活那一刻算出来的**歌复唱网格摆位**（只读值，一次一格）：先唱哪首、把 WM 摆到哪个团辅窗头、
/// 这次恢复被迫的无歌时长，以及 WM 真的落地之后补填的对齐误差。
///
/// <para>
/// 为什么它是独立类型、而不是往 <see cref="BardSongPlan"/> 里加状态：`BardSongPlan` 是玩家设置档
/// （`Off` / `Auto` 两个值，回答"复活后要不要按歌循环续"），本类型是**一次恢复算出来的摆位读数**
/// （回答"这一格该先唱哪首、WM 落在哪"），两者的生命期与读者都不同。摆位只由当帧的三个可算量决定：
/// 各歌复唱就绪时刻、团辅窗网格 (5 + 120k)、以及 <see cref="Bard.BardSongCycle.LayoutFor"/> 给出的
/// 三首歌段时长——它不新增策略面，也不改任何已有判据。
/// </para>
///
/// <para>
/// 三处语义按"需要时才成立"设计，缺省值即"没发生"：
/// <list type="bullet">
/// <item><description><see cref="WmTargetMs"/> 为 null = 还没算过摆位；</description></item>
/// <item><description><see cref="WmAlignErrMs"/> 为 null = WM 还没落地（或不算这一格）；</description></item>
/// <item><description><see cref="NoLegalSong"/> 为真时 <see cref="FirstSong"/> 是
/// <see cref="BardSong.None"/>，<see cref="SongHoleMs"/> 记的是"从复活边到最早一首就绪"的被迫空档。</description></item>
/// </list>
/// </para>
/// </summary>
public readonly record struct BardRecoverySongPlan(
    // 选定的第一首；合法集为空时是 `BardSong.None`。
    BardSong FirstSong,
    // 网格希望 WM 落地的时刻（毫秒，观测层 `NowMs` 时钟）；null = 还没算。
    long? WmTargetMs,
    // 这次恢复被迫的无歌时长（毫秒）；0 = 无缝接上。
    long SongHoleMs,
    // 复活那一刻复唱已就绪的歌数（0..3）。
    int LegalCount,
    // 合法集为空：三首都在复唱，只能等最早那首就绪。
    bool NoLegalSong,
    // WM 真的起唱之后填：`实际起唱时刻 − WmTargetMs`（毫秒，可负）。
    long? WmAlignErrMs)
{
    /// <summary>
    /// "对齐"的容差：1 个 GCD 槽（<c>GeneratedFacts.GcdSlotMs</c> = 2500ms）。
    ///
    /// <para>
    /// 这里写字面量是为了让 Runtime 层不引事实表（那一层看不见 `GeneratedFacts`）；两者相等由
    /// `RecoverySongGridTests`（`acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/RecoverySongGridTests.cs`）
    /// 逐位钉住，改 GCD 槽时那条测试会先红。
    /// </para>
    /// </summary>
    public const long AlignToleranceMs = 2_500;

    /// <summary>还没算过摆位（`WmTargetMs` / `WmAlignErrMs` 都是 null）。</summary>
    public static BardRecoverySongPlan None => default;

    /// <summary>这一次恢复有没有算出摆位（复活边之后才为真）。</summary>
    public bool HasPlan => WmTargetMs is not null;

    /// <summary>WM 起唱之后才为真；用它把"没量"与"量到 0"分开。</summary>
    public bool HasWmAlign => WmAlignErrMs is not null;

    /// <summary>WM 落在网格 ±1 GCD 内（= 这一窗对齐成立、可以重锚）。</summary>
    public bool WmAligned => WmAlignErrMs is { } error && Math.Abs(error) <= AlignToleranceMs;

    /// <summary>
    /// 第一首**推迟多久起唱**（毫秒，0 = 复活当帧就唱）。
    ///
    /// <para>
    /// 非 0 的唯一原因：这一首的自然时长（<see cref="Bard.BardSongCycle.SongDurationMs"/>）撑不到
    /// 下一首就绪。照原样立刻起唱，它的效果会在下一首就绪**之前**就掉光（`SongHoleMs` 就是那一段），
    /// 而下一首的复唱不会被这一段等待推后、只会干等着——把起唱推迟到"自然结束正好接上下一首"，
    /// 同一段被迫等待就挪到了第一首开口之前（本来就没有歌），接缝本身无缝。
    /// 覆盖总秒数不变（还是一首的自然时长），变的是它盖在哪 45 秒上。
    /// </para>
    /// </summary>
    public long StartDelayMs { get; init; }

    /// <summary>
    /// 复活当帧**已经有歌在唱**（剩余 ≥ 1 GCD），于是不改选、连切都不切。
    ///
    /// <para>
    /// T1 精化的第二条：歌单只回答"这首唱完之后唱哪首"。复活时正在响的那首如果还有至少一个
    /// GCD，强行按网格改选会把它的复唱整推一轮（`death-song` 的 21 秒空档就是这么来的），
    /// 所以这一格不动它：计划把另外两首按住，直到被维持的这首自然结束再放开
    /// （见 <see cref="KeptSongRemainingMs"/>）。
    /// </para>
    /// </summary>
    public bool KeptSong { get; init; }

    /// <summary>被维持的那首还剩多久（毫秒）；0 = 没有维持（复活时没歌在唱）。</summary>
    public long KeptSongRemainingMs { get; init; }
}
