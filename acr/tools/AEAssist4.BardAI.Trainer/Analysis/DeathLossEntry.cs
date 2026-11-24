namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条归因条目（top 表的行）：比较的是两个分支的组均值损失，
/// `Delta = ChosenLoss − AlternativeLoss`（正 = 选中的分支更吃亏）。
/// </summary>
internal sealed record DeathLossEntry(
    string Category,
    string CellName,
    string KeyPoint,
    // 决策时刻（复活边）。
    long AtMs,
    string Chosen,
    string Alternative,
    double ChosenLoss,
    double AlternativeLoss,
    double CellLoss,
    double Delta,
    // `within-noise`（|Delta| ≤ 门槛，不给建议）/ `switch-to-<alt>` / `keep-<chosen>`。
    string Verdict,
    // 建议落点（既有 gate 的源码位置），不带参数值、不改默认值。
    string GateTarget);
