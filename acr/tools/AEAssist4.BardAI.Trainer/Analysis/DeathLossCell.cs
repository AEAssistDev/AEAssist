namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 死亡网格上一格的归因读数（兜底损失口径）：死亡族格子跑一遍、同轴无死亡孪生跑一遍，
/// 记下复活那一刻策略做了什么判定以及 `lossVsTwin`；判定分支直接进分组，不新增策略字段。
/// </summary>
internal sealed record DeathLossCell(
    // 格子名（来自 <c>DeathScenarioGrid</c>）。
    string Name,
    // 关键点标签（`window-tail` / `window-before` / `mages-landed` / 空 = 普通格）。
    string KeyPoint,
    // 复活边（= 死亡起点 + 死亡时长）。
    long ResurrectedAtMs,
    // 死前相位：`BurstJustOpened` / `BurstNotYet` / `BurstPassed`。
    string Phase,
    // 复活时网格选的第一首：`WM` / `MB` / `AP` / `none`。
    string FirstSong,
    // 复活当帧已有歌在响、网格决定维持（不切）。
    bool KeptSong,
    // 第一首的推迟起唱时长（毫秒）。
    long SongDelayMs,
    // 这次恢复被迫的无歌时长（毫秒）。
    long SongHoleMs,
    // WM 落地与网格的误差（毫秒）；null = 没量到。
    long? WmAlignErrMs,
    // 推演结束时爆发门还按着（= 整段都没补交）。
    bool BurstHeldAtEnd,
    // 复活后 10 秒内补交的爆发开关发数 / 补的 DoT 发数。
    int ReopenedBurst,
    int DotRefreshes,
    // 恢复窗内的 DoT 覆盖率。
    double DotUptime,
    // 恢复完成耗时（毫秒，-1 = 没完成）。
    long RecoveryElapsedMs,
    // 死亡场 / 孪生的目标值（120s 归一口径）。
    double Objective,
    double TwinObjective,
    // `孪生 − 死亡场`：正 = 死亡场更差。
    double Loss);
