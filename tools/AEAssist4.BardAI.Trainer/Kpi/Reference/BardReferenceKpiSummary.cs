using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi-reference` 的汇总 JSON（`schema = brd-kpi-reference-summary`、`version = 2`）：
/// 每个参考集一行样本数与逐指标统计，外加公式版本与公式面哈希（A6 的相对门槛吃这一份）。
///
/// `version = 2` 起每个指标 / 逐动作行带 `values`（逐份 measured 值，升序、6 位取整）：
/// A6 的 bootstrap 只能对**逐份值**重采样，不许从均值 / 分位数造样本。`n = 0` 时是空数组。
///
/// 确定性：字段名定长、集按命令行顺序、指标按契约顺序、跳过项按 rank；**没有时间戳、没有绝对路径、
/// 没有 GUID**，同一批数据跑两次逐位相同。浮点已按 6 位取整（在
/// <see cref="BardReferenceKpiMetricSummary"/> 里做）。
/// </summary>
internal sealed class BardReferenceKpiSummary
{
    /// <summary>汇总文件的 schema 名。</summary>
    public const string SchemaName = "brd-kpi-reference-summary";

    /// <summary>汇总文件的版本（字段增删改要升）：2 起带逐份 <c>values</c>。</summary>
    public const int SchemaVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>schema 名（机读区分用）。</summary>
    public string Schema { get; init; } = SchemaName;

    /// <summary>版本。</summary>
    public int Version { get; init; } = SchemaVersion;

    /// <summary>公式版本（与逐份报告同一份常量）。</summary>
    public string FormulaVersion { get; init; } = BardKpiCalculator.FormulaVersion;

    /// <summary>公式面哈希；一条都没测出来时为空串。</summary>
    public string FormulaHash { get; init; } = string.Empty;

    /// <summary>报告里的采样分辨率（毫秒）。</summary>
    public int ResolutionMs { get; init; } = 100;

    /// <summary>逐集汇总（顺序 = 命令行给的集顺序）。</summary>
    public IReadOnlyList<BardReferenceKpiSetSummary> Sets { get; init; } = [];

    /// <summary>序列化成确定性 JSON 文本。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
