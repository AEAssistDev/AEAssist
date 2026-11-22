namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 死亡网格上一格的归因读数（T10 兜底口径）：死亡族格子跑一遍，同轴无死亡孪生跑一遍，
/// 记下复活那一刻策略做了什么判定（首曲、是否维持、爆发开关交没交、DoT 补没补）以及
/// `lossVsTwin`。判定的三个分支标签直接进分组，不新增任何策略字段。
/// </summary>
/// <param name="Name">格子名（来自 <c>DeathScenarioGrid</c>）。</param>
/// <param name="KeyPoint">关键点标签（`window-tail` / `window-before` / `mages-landed` / 空 = 普通格）。</param>
/// <param name="ResurrectedAtMs">复活边（= 死亡起点 + 死亡时长）。</param>
/// <param name="Phase">死前相位（`BurstJustOpened` / `BurstNotYet` / `BurstPassed`）。</param>
/// <param name="FirstSong">复活时网格选的第一首（`WM` / `MB` / `AP` / `none`）。</param>
/// <param name="KeptSong">复活当帧已有歌在响、网格决定维持（不切）。</param>
/// <param name="SongDelayMs">第一首的推迟起唱时长。</param>
/// <param name="SongHoleMs">这次恢复被迫的无歌时长。</param>
/// <param name="WmAlignErrMs">WM 落地与网格的误差；null = 没量到。</param>
/// <param name="BurstHeldAtEnd">推演结束时爆发门还按着（= 整段都没补交）。</param>
/// <param name="ReopenedBurst">复活后 10 秒内补交的爆发开关发数。</param>
/// <param name="DotRefreshes">复活后 10 秒内补的 DoT 发数（`stormbite` / `caustic-bite`）。</param>
/// <param name="DotUptime">恢复窗内的 DoT 覆盖率。</param>
/// <param name="RecoveryElapsedMs">恢复完成耗时（-1 = 没完成）。</param>
/// <param name="Objective">死亡场目标值（120s 归一口径）。</param>
/// <param name="TwinObjective">孪生目标值（同口径）。</param>
/// <param name="Loss">`孪生 − 死亡场`：正 = 死亡场更差。</param>
internal sealed record DeathLossCell(
    string Name,
    string KeyPoint,
    long ResurrectedAtMs,
    string Phase,
    string FirstSong,
    bool KeptSong,
    long SongDelayMs,
    long SongHoleMs,
    long? WmAlignErrMs,
    bool BurstHeldAtEnd,
    int ReopenedBurst,
    int DotRefreshes,
    double DotUptime,
    long RecoveryElapsedMs,
    double Objective,
    double TwinObjective,
    double Loss);
