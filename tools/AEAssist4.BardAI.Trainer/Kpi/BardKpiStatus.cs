namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条 KPI 指标的测量状态。报告里**未测不补零**：没有输入就写 <see cref="Untested"/>，
/// 这一场没有该指标的实例（例如一个爆发窗都没开）就写 <see cref="NotApplicable"/>；
/// 只有真的算出数才写 <see cref="Measured"/>，此时 <see cref="BardKpiMetric.Value"/> 必须非 null。
/// </summary>
public enum BardKpiStatus
{
    /// <summary>已测得：定义存在、输入齐全，<c>Value</c> 是这一场的读数。</summary>
    Measured,

    /// <summary>
    /// 未测：指标定义存在，但采集面没有算它所需的输入（例如 Army's Muse 状态没有暴露）。
    /// <c>Value = null</c>，<c>Detail</c> 写原因；不许用 0 或近似值顶替。
    /// </summary>
    Untested,

    /// <summary>
    /// 不适用：输入可用，但这一场没有该指标的实例（例如没有三 buff 交叠窗、没有 600 威力以上的 GCD）。
    /// <c>Value = null</c>，<c>Detail</c> 写具体原因（"no burst overlap window in this fight"）。
    /// </summary>
    NotApplicable,
}
