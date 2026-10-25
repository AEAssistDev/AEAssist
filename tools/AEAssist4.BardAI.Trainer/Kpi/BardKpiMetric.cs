namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条五原则 KPI 读数。**不变式**：<see cref="Value"/> 非 null **当且仅当**
/// <see cref="Status"/> 是 <see cref="BardKpiStatus.Measured"/>；未测与不适用都写 null，
/// 原因放在 <see cref="Detail"/> 里（未测原因同时进报告的未测清单）。
/// 构造走 <see cref="Measured"/> / <see cref="Untested"/> / <see cref="NotApplicable"/> 三个工厂，
/// 保证这条不变式不会被手写构造绕开。
/// </summary>
/// <param name="Id">契约指标 id（例如 <c>dot-uptime</c>）。</param>
/// <param name="Direction">读数方向（越大 / 越小 / 只报）。</param>
/// <param name="Status">测量状态；决定 <paramref name="Value"/> 是否为 null。</param>
/// <param name="Value">读数；只有 Measured 时非 null。</param>
/// <param name="Unit">契约单位（ratio / casts / count / ms / potency / seconds/min）。</param>
/// <param name="Detail">给报告人看的细节；未测 / 不适用时就是原因。</param>
public readonly record struct BardKpiMetric(
    string Id,
    BardKpiDirection Direction,
    BardKpiStatus Status,
    double? Value,
    string Unit,
    string Detail)
{
    /// <summary>已测读数。</summary>
    public static BardKpiMetric Measured(
        string id, BardKpiDirection direction, double value, string unit, string detail = "") =>
        new(id, direction, BardKpiStatus.Measured, value, unit, detail);

    /// <summary>未测：value 恒 null，<paramref name="reason"/> 同时是对外可见的原因。</summary>
    public static BardKpiMetric Untested(
        string id, BardKpiDirection direction, string unit, string reason) =>
        new(id, direction, BardKpiStatus.Untested, null, unit, reason);

    /// <summary>不适用：value 恒 null，<paramref name="reason"/> 说明这一场为什么没有实例。</summary>
    public static BardKpiMetric NotApplicable(
        string id, BardKpiDirection direction, string unit, string reason) =>
        new(id, direction, BardKpiStatus.NotApplicable, null, unit, reason);
}
