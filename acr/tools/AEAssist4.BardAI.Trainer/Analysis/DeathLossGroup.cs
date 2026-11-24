namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 归因分组：`(决策类别 × 相位桶 × 分支)` 下的 `lossVsTwin` 均值与最差。同组格子的死亡时刻、时长与轴长都不同，
/// 所以组均值只用来比较两个分支，不当某一格的期望值；三类分支互不混算。
/// </summary>
internal sealed record DeathLossGroup(
    string Category,
    string Phase,
    string Branch,
    int Cells,
    double MeanLoss,
    double WorstLoss);
