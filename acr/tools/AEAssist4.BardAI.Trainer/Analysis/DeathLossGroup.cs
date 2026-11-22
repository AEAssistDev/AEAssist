namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 归因分组：`(决策类别 × 相位桶 × 分支)` 下的 `lossVsTwin` 均值与最差。
///
/// <para>
/// 三类分支互不混算：`burst-switch` 的 `commit` / `hold`、`first-song` 的 `WM` / `MB` / `AP` /
/// `none`、`dot-refresh` 的 `refresh` / `skip`。同一组里的格子除了这一个判定之外，死亡时刻、
/// 死亡时长与轴长都不同——所以组均值只用来**比较**两个分支，不当作某一格的期望值。
/// </para>
/// </summary>
/// <param name="Category">决策类别（`burst-switch` / `first-song` / `dot-refresh`）。</param>
/// <param name="Phase">相位桶（死前相位名）。</param>
/// <param name="Branch">这一组代表的分支。</param>
/// <param name="Cells">组内格子数。</param>
/// <param name="MeanLoss">组内 `lossVsTwin` 均值。</param>
/// <param name="WorstLoss">组内最差（最大）损失。</param>
internal sealed record DeathLossGroup(
    string Category,
    string Phase,
    string Branch,
    int Cells,
    double MeanLoss,
    double WorstLoss);
