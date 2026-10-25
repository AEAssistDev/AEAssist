using System.Text.Encodings.Web;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 相对门槛文件（`schema = brd-thresholds-v1`、`version = 1`）：一份版本 × 副本 × 指标（含逐动作行）
/// 的参考值 `R`、样本数与 95 % bootstrap CI。契约见 `docs/contracts/brd-thresholds-v1.md`。
///
/// 确定性：`generatedOn` 由命令行给（不读墙钟）、没有路径 / 随机数，同一份输入两次落盘逐字节相同。
/// 这是 A7 的 CI 只读的那份（镜像进 `config/thresholds-&lt;version&gt;.json`）。
/// </summary>
internal sealed class BardThresholds
{
    /// <summary>门槛文件的 schema 名。</summary>
    public const string SchemaName = "brd-thresholds-v1";

    /// <summary>门槛文件的版本（字段形状一变就升）。</summary>
    public const int SchemaVersion = 1;

    /// <summary>样本下限：`n ≥ 10` 才出线（计划 A6 的 `explicit_rule`）。</summary>
    public const int MinimumSamples = 10;

    /// <summary>measured：有足够的逐份样本，`r` 是一份可用门槛。</summary>
    public const string MeasuredStatus = "measured";

    /// <summary>样本不足：`n &lt; 10`，读数全部置 null，不许当门槛。</summary>
    public const string InsufficientSamplesStatus = "insufficient-samples";

    /// <summary>掩码：参考侧拿不到这个指标的输入（汇总里 measured = 0 且 untested &gt; 0）。</summary>
    public const string MaskedStatus = "masked";

    /// <summary>两侧都未测：世界与参考侧都没有这条的观测面（不是参考侧掩码，也不是样本问题）。</summary>
    public const string UntestedStatus = "untested";

    /// <summary>不适用：这一集没有可判实例（汇总里 measured = 0 且 notApplicable &gt; 0）。</summary>
    public const string NotApplicableStatus = "not-applicable";

    /// <summary>只报：`direction = report` 的指标没有单一 `R`，不设门槛。</summary>
    public const string ReportOnlyStatus = "report-only";

    /// <summary>掩码行的固定原因（不编新文案；逐条原因见 `docs/contracts/brd-kpi-v1.md`）。</summary>
    public const string MaskedReason =
        "the reference side cannot carry this metric's inputs; it is masked in brd-kpi-reference-summary "
        + "(see docs/contracts/brd-kpi-v1.md)";

    /// <summary>两侧都未测行的固定原因（现状表见 `docs/contracts/brd-kpi-v1.md` 的未测清单）。</summary>
    public const string UntestedReason =
        "not measurable on either side; see the untested table in docs/contracts/brd-kpi-v1.md";

    /// <summary>不适用行的固定原因。</summary>
    public const string NotApplicableReason = "no applicable instance in this reference set";

    /// <summary>只报行的固定原因：`direction = report` 没有单一 `R`，分项读数不当门槛。</summary>
    public const string ReportOnlyReason =
        "the report-direction metric has no single R; its breakdown is reported, not thresholded";

    /// <summary>样本不足行的固定原因（`n` 是实际样本数，写在行上）。</summary>
    public const string InsufficientSamplesReason =
        "n below the sample floor of 10; a threshold needs n >= 10 (see docs/contracts/brd-thresholds-v1.md)";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions ReadOptions = new(WriteOptions)
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>schema 名（机读区分用）。</summary>
    public string Schema { get; init; } = SchemaName;

    /// <summary>版本。</summary>
    public int Version { get; init; } = SchemaVersion;

    /// <summary>游戏版本（只用于文件名 `thresholds-&lt;version&gt;.json` 与这个字段）。</summary>
    public string GameVersion { get; init; } = string.Empty;

    /// <summary>生成日期（`YYYY-MM-DD`，由命令行给，不读墙钟）。</summary>
    public string GeneratedOn { get; init; } = string.Empty;

    /// <summary>公式版本（与 KPI 报告同一份常量）。</summary>
    public string FormulaVersion { get; init; } = BardKpiCalculator.FormulaVersion;

    /// <summary>公式面哈希（与参考侧汇总、线上侧逐份报告同一个）。</summary>
    public string FormulaHash { get; init; } = string.Empty;

    /// <summary>采样分辨率（毫秒），与 KPI 报告同一口径。</summary>
    public int ResolutionMs { get; init; } = 100;

    /// <summary>样本下限（= 10；写进 JSON 让读方不用猜）。</summary>
    public int MinSamples { get; init; } = MinimumSamples;

    /// <summary>bootstrap 设置。</summary>
    public BootstrapSettings Bootstrap { get; init; } = new();

    /// <summary>逐副本门槛（顺序 = `--sets` / 汇总里的集顺序）。</summary>
    public IReadOnlyList<BardThresholdsFight> Fights { get; init; } = [];

    /// <summary>序列化成确定性 JSON 文本（同输入两次逐字节相同）。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, WriteOptions);

    /// <summary>从 JSON 文本读回（`--against` 的旧 thresholds 分支用）。</summary>
    public static BardThresholds FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return JsonSerializer.Deserialize<BardThresholds>(json, ReadOptions)
            ?? throw new InvalidDataException("thresholds JSON is empty or not an object.");
    }

    /// <summary>bootstrap 的两个参数（重采样次数 / 置信水平）。</summary>
    public sealed class BootstrapSettings
    {
        /// <summary>重采样次数。</summary>
        public int Resamples { get; init; } = BardBootstrap.Resamples;

        /// <summary>置信水平。</summary>
        public double Level { get; init; } = BardBootstrap.Level;
    }
}
