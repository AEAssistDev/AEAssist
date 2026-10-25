namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 模型臂的**开窗时机**：爆发开关什么时候交。
/// **Auto（默认）**：由 <see cref="BardWindowPlanner"/> 算窗口起点 <c>t_w</c>，爆发开关只在
/// `[t_w − 250, t_w + 2000]` 里允许交。这样"这一窗早开还是晚开"第一次成为搜索的自由度。
/// **Off**：到期就交，用来做 A/B。
/// </summary>
public enum BardWindowPlan : byte
{
    Auto = 0,

    /// <summary>不规划：到期的爆发开关就交（P3b）。</summary>
    Off = 1,
}

/// <summary>
/// 模型臂的**歌轴**：放浪神（`wanderers-minuet`）按 120 秒复唱重唱，而不是三首各跑满 45 秒
/// （45 × 3 = 135 秒，周期被拉到约 136 秒；一就绪就切过去，周期约 121 秒）。
/// **Auto（出厂默认）**：束搜索在"没歌在唱时的歌"**之前**加一档——放浪神复唱就绪、且规划窗 <c>t_w</c>
/// 落在它的覆盖范围内时直接重唱（可以顶掉当前歌），爆发窗被覆盖的比例从三成升到接近全满。
/// **只在 `--window-plan=auto` 下有效**。**Off**：只在没有歌在唱时才唱歌（A/B 臂）。
/// **玩家手动关掉爆发（`BardControl.BurstBlocked`）时这一档整个退化成 Off 行为**：没有爆发窗要对齐，
/// 提前切歌只是白丢当前歌的剩余覆盖。`DotBlocked` 与歌轴无关。
/// </summary>
public enum BardSongPlan : byte
{
    /// <summary>不重唱放浪神（A/B 臂，与改造前逐位相同）。</summary>
    Off = 0,

    Auto = 1,
}
