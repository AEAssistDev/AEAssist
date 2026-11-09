using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 偏差 ledger里一条的判定词表。三档互斥：
/// * <see cref="Definition"/>：两侧口径 / 场景不同（参考侧拿不到的东西、单目标 vs 含 add、双目标 DoT 分开计），
///   差值来自定义而不是行为；
/// * <see cref="Advantage"/>：我们确实更好（少裁剪、少空转、覆盖率高），且有机制解释；
/// * <see cref="Defect"/>：我们确实更差，必须修，或写进 `negative-results.md` 说明为什么修不掉。
///
/// 没有第四档。ledger里不允许出现"待定"：一条 > 5 % 的偏差要么被解释，要么被当成缺陷。
/// </summary>
public static class BardKpiDeviationVerdict
{
    /// <summary>口径 / 场景差。</summary>
    public const string Definition = "definition";

    /// <summary>我方真实优势。</summary>
    public const string Advantage = "advantage";

    /// <summary>我方真实缺陷。</summary>
    public const string Defect = "defect";
}

/// <summary>
/// ledger里的一条：<c>fight</c> + <c>metric</c> 是唯一身份，<c>metric</c> 对逐动作行写成
/// <c>父指标[动作]</c>（例如 <c>idle-aligned[armys-paeon]</c>），与 `eval kpi` 打印的键一致。
/// </summary>
/// <param name="Fight">副本名（lindwurm / m1s / m2s）。</param>
/// <param name="Metric">指标 id，或 <c>父指标[动作]</c>。</param>
/// <param name="Verdict">判定，取 <see cref="BardKpiDeviationVerdict"/> 三档之一。</param>
/// <param name="Note">一句证据：指向代码 / 契约章节 / 实测读数，不写"待查"。</param>
public sealed class BardKpiDeviationEntry
{
    /// <summary>副本名。</summary>
    public string Fight { get; init; } = string.Empty;

    /// <summary>指标键。</summary>
    public string Metric { get; init; } = string.Empty;

    /// <summary>判定。</summary>
    public string Verdict { get; init; } = string.Empty;

    /// <summary>证据。</summary>
    public string Note { get; init; } = string.Empty;
}

/// <summary>
/// `config/kpi-deviation-ledger.json`（`brd-kpi-deviation-v1`）的读取与查表：
/// **>5 % 偏差必须逐条有判定**，这是用户 2026-11-09 的口径（"所有超过 5% 的指标都要严查"）。
///
/// <para>
/// 这个文件只放结论，不放读数：读数每次 `eval kpi` 都会变，ledger按 `(fight, metric)` 记住
/// "这一条为什么可以存在/为什么必须修"。`eval kpi` 结束时自动跑
/// <see cref="BardKpiDeviationAudit"/>，出现未登记行就判 2（`--audit-warn` 才降级为只提示）。
/// </para>
/// </summary>
public sealed class BardKpiDeviationLedger
{
    /// <summary>schema 名。</summary>
    public const string SchemaName = "brd-kpi-deviation-v1";

    /// <summary>默认相对仓库根的路径。</summary>
    public const string DefaultRelativePath = "config/kpi-deviation-ledger.json";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>schema 名（读入时校验）。</summary>
    public string Schema { get; init; } = SchemaName;

    /// <summary>schema 版本。</summary>
    public int Version { get; init; } = 1;

    /// <summary>判"需要解释"的偏差阈值（百分比），默认 5。</summary>
    public double ThresholdPercent { get; init; } = BardKpiDeviationAudit.DefaultThresholdPercent;

    /// <summary>条目。</summary>
    public IReadOnlyList<BardKpiDeviationEntry> Entries { get; init; } = [];

    /// <summary>空ledger：文件缺失时用它，于是任何 > 5 % 的偏差都算未登记（宁可判红，不可默认放过）。</summary>
    public static BardKpiDeviationLedger Empty { get; } = new();

    /// <summary>读文件；文件不存在返回 <see cref="Empty"/>（不抛，交给审计判定）。</summary>
    public static BardKpiDeviationLedger LoadOrEmpty(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return File.Exists(path) ? LoadFile(path) : Empty;
    }

    /// <summary>读默认路径（仓库根下 `config/kpi-deviation-ledger.json`）。</summary>
    public static BardKpiDeviationLedger LoadDefault() =>
        LoadOrEmpty(RepositoryPath.Resolve(DefaultRelativePath));

    /// <summary>读文件；坏 JSON / 坏 schema / 重复键 / 未知判定一律抛 <see cref="InvalidDataException"/>。</summary>
    public static BardKpiDeviationLedger LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllText(path));
    }

    /// <summary>解析 JSON 文本；校验同 <see cref="LoadFile"/>。</summary>
    public static BardKpiDeviationLedger Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        BardKpiDeviationLedger ledger;
        try
        {
            ledger = JsonSerializer.Deserialize<BardKpiDeviationLedger>(json, ReadOptions)
                ?? throw new InvalidDataException("deviation ledger is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"deviation ledger is not valid JSON: {exception.Message}", exception);
        }

        if (!string.Equals(ledger.Schema, SchemaName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"deviation ledger schema '{ledger.Schema}' does not match '{SchemaName}'.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < ledger.Entries.Count; index++)
        {
            var entry = ledger.Entries[index];
            if (string.IsNullOrWhiteSpace(entry.Fight) || string.IsNullOrWhiteSpace(entry.Metric))
                throw new InvalidDataException($"deviation ledger entry #{index} has no fight/metric.");
            if (entry.Verdict is not (BardKpiDeviationVerdict.Definition
                or BardKpiDeviationVerdict.Advantage
                or BardKpiDeviationVerdict.Defect))
            {
                throw new InvalidDataException(
                    $"deviation ledger entry '{entry.Fight}/{entry.Metric}' has unknown verdict '{entry.Verdict}'.");
            }

            if (string.IsNullOrWhiteSpace(entry.Note))
                throw new InvalidDataException(
                    $"deviation ledger entry '{entry.Fight}/{entry.Metric}' has no note (evidence is mandatory).");
            if (!seen.Add(entry.Fight + "\u0000" + entry.Metric))
                throw new InvalidDataException(
                    $"deviation ledger has a duplicate entry '{entry.Fight}/{entry.Metric}'.");
        }

        return ledger;
    }

    /// <summary>按 `(fight, metric)` 查判定；没有返回 null。</summary>
    public BardKpiDeviationEntry? Find(string fight, string metric)
    {
        for (var index = 0; index < Entries.Count; index++)
        {
            var entry = Entries[index];
            if (string.Equals(entry.Fight, fight, StringComparison.Ordinal)
                && string.Equals(entry.Metric, metric, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }
}
