namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// C3 队友 buff 相位要取的**固定分位**（`train --party-buffs-quantile=`）。枚举值就是 nearest-rank 的百分位，
/// 所以 `(int)PartyBuffQuantile.P50 == 50`，报告与日志都按它打印 `p25|p50|p75`。
/// 训练侧只允许这三档：更细的分位没有样本量撑腰（`n >= 10` 才出线），也没有对应的 CLI 语法。
/// </summary>
public enum PartyBuffQuantile
{
    /// <summary>第一四分位（升序第 `ceil(0.25 × n)` 个观测值）。</summary>
    P25 = 25,

    /// <summary>中位数（默认档；升序第 `ceil(0.50 × n)` 个观测值）。</summary>
    P50 = 50,

    /// <summary>第三四分位（升序第 `ceil(0.75 × n)` 个观测值）。</summary>
    P75 = 75,
}
