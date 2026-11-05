namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0-④ 前缀重放成本报告（机读 JSON，`artifacts/reports/state-injection/prefix-replay-cost.json`）。
/// 每个采样点 = 从零重放到切点的一次前缀运行；按集合与全体汇总中位耗时与 K 个采样点的估算总成本。
/// </summary>
public sealed class PrefixCostReport
{
    /// <summary>方法说明（写进报告，读者据此知道数字怎么来的）。</summary>
    public string Method { get; init; } = string.Empty;

    /// <summary>估算用的采样点数 K（plan §5：每轮 5000 个状态）。</summary>
    public int SamplePoints { get; init; }

    /// <summary>每份 parse 的切点个数。</summary>
    public int CutsPerParse { get; init; }

    /// <summary>实际测量的 parse 数。</summary>
    public int Measured { get; init; }

    /// <summary>同一前缀两次运行的逐位不一致数（须为 0）。</summary>
    public int SameRunMismatches { get; init; }

    /// <summary>前缀对整条重放在切点之前的历史不一致数（须为 0）。</summary>
    public int PrefixOfFullMismatches { get; init; }

    /// <summary>全体切点前缀耗时的中位数（毫秒）。</summary>
    public double MedianPrefixMs { get; init; }

    /// <summary>全体切点前缀耗时的算术均值（毫秒）；K 点总成本按它估。</summary>
    public double MeanPrefixMs { get; init; }

    /// <summary>估算的 K 个采样点总成本（单核秒）= K × 均值前缀耗时。</summary>
    public double EstimatedSecondsForSamplePoints { get; init; }

    /// <summary>估算的 K 个采样点总成本（20 核秒，plan §5 的并行假设）。</summary>
    public double EstimatedSecondsOn20Cores { get; init; }

    /// <summary>每个参考集的汇总。</summary>
    public List<PrefixCostSet> Sets { get; init; } = [];

    /// <summary>JSON 选项：缩进便于人读。</summary>
    public static System.Text.Json.JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
    };
}
