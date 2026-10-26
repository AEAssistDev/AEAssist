using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// B6 保真度阈值文件（`brd-fidelity-thresholds-v1`，默认 `config/fidelity-thresholds.json`）。
///
/// 这份文件是**裁定读数**，不是配置旋钮：值由「实测 − 2.0 个百分点、向下取到 0.1 %、夹在
/// [0.60, 0.99]」定出来（规则见 `docs/contracts/brd-fidelity-v1.md`），`fidelity` 只读它、不改它。
///
/// 校验刻意严格：未知副本 / 未知字段 / 值不在 (0,1] 一律抛 <see cref="InvalidDataException"/>
/// （`Program` 映射为退出码 2）。宽松解析的失效方式很隐蔽——字段拼错会被静默忽略、阈值退回默认，
/// 报告看起来仍是"通过"，只是通过的是另一套数。
/// </summary>
public sealed record FidelityThresholds
{
    /// <summary>schema 名（写进 JSON 的第一个字段）。</summary>
    public const string SchemaName = "brd-fidelity-thresholds-v1";

    /// <summary>默认路径（相对仓库根）。</summary>
    public const string DefaultPath = "config/fidelity-thresholds.json";

    /// <summary>每个副本必须给的三条门。顺序固定，报告与报错都按这个顺序印。</summary>
    public static readonly IReadOnlyList<string> MetricNames = ["cast", "dot", "buff"];

    /// <summary>认识的副本 id（与 `BardThresholdsCalculator.DefaultFightMap` 的值同一组）。</summary>
    public static readonly IReadOnlyList<string> FightNames = ["lindwurm", "m1s", "m2s"];

    /// <summary>schema 字段。</summary>
    public string Schema { get; init; } = SchemaName;

    /// <summary>游戏版本（例如 `7.5`）；只用于报告与文件名，不参与判定。</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>这份阈值是哪一天定的（`YYYY-MM-DD`）；不读墙钟。</summary>
    public string GeneratedOn { get; init; } = string.Empty;

    /// <summary>逐副本阈值（按副本 id ordinal 升序）。</summary>
    public IReadOnlyList<FidelityFightThresholds> Fights { get; init; } = [];

    /// <summary>取某个副本的三条阈值；没声明时抛（调用方应先校验需要的那几个副本都在）。</summary>
    public FidelityFightThresholds For(string fight)
    {
        for (var index = 0; index < Fights.Count; index++)
        {
            if (string.Equals(Fights[index].Fight, fight, StringComparison.Ordinal))
                return Fights[index];
        }

        throw new InvalidDataException($"fidelity thresholds have no entry for fight '{fight}'.");
    }

    /// <summary>按某个口径名取阈值（`cast` / `dot` / `buff`）。</summary>
    public double For(string fight, string metric)
    {
        var row = For(fight);
        return metric switch
        {
            "cast" => row.Cast,
            "dot" => row.Dot,
            "buff" => row.Buff,
            _ => throw new ArgumentOutOfRangeException(nameof(metric), $"unknown fidelity metric '{metric}'."),
        };
    }

    /// <summary>读一份阈值文件；路径不存在 / JSON 坏 / 形状不对都抛 <see cref="InvalidDataException"/>。</summary>
    public static FidelityThresholds Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new InvalidDataException($"fidelity thresholds file not found: {RepositoryPath.Display(path)}.");
        var text = File.ReadAllText(path);
        try
        {
            return Parse(text, RepositoryPath.Display(path));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"fidelity thresholds file is not a valid JSON document: {RepositoryPath.Display(path)}.", exception);
        }
    }

    /// <summary>解析并校验一份阈值 JSON（测试直接调这一条，不落文件）。</summary>
    public static FidelityThresholds Parse(string json, string source)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"fidelity thresholds must be a JSON object: {source}.");

        var known = new HashSet<string>(StringComparer.Ordinal) { "schema", "version", "generatedOn", "fights" };
        foreach (var property in root.EnumerateObject())
        {
            if (!known.Contains(property.Name))
                throw new InvalidDataException($"unknown field '{property.Name}' in fidelity thresholds: {source}.");
        }

        if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"fidelity thresholds has no schema field: {source}.");
        if (!string.Equals(schema.GetString(), SchemaName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"fidelity thresholds schema is '{schema.GetString()}', expected '{SchemaName}': {source}.");
        }

        var version = ReadOptionalString(root, "version", source);
        var generatedOn = ReadOptionalString(root, "generatedOn", source);
        if (!root.TryGetProperty("fights", out var fights) || fights.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"fidelity thresholds has no fights object: {source}.");

        var rows = new List<FidelityFightThresholds>();
        foreach (var fight in fights.EnumerateObject())
        {
            if (!FightNames.Contains(fight.Name, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"unknown fight '{fight.Name}' in fidelity thresholds "
                    + $"(known: {string.Join('|', FightNames)}): {source}.");
            }

            if (fight.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"fidelity thresholds fight '{fight.Name}' is not an object: {source}.");

            var metrics = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var metric in fight.Value.EnumerateObject())
            {
                if (!MetricNames.Contains(metric.Name, StringComparer.Ordinal))
                {
                    throw new InvalidDataException(
                        $"unknown field '{metric.Name}' in fidelity thresholds fight '{fight.Name}' "
                        + $"(known: {string.Join('|', MetricNames)}): {source}.");
                }

                if (metric.Value.ValueKind != JsonValueKind.Number || !metric.Value.TryGetDouble(out var value))
                {
                    throw new InvalidDataException(
                        $"fidelity threshold {fight.Name}.{metric.Name} is not a number: {source}.");
                }

                if (!(value > 0d && value <= 1d))
                {
                    throw new InvalidDataException(
                        $"fidelity threshold {fight.Name}.{metric.Name} is {Format(value)}, must be in (0, 1]: {source}.");
                }

                metrics[metric.Name] = value;
            }

            foreach (var name in MetricNames)
            {
                if (!metrics.ContainsKey(name))
                    throw new InvalidDataException($"fidelity thresholds fight '{fight.Name}' has no '{name}': {source}.");
            }

            rows.Add(new FidelityFightThresholds(fight.Name, metrics["cast"], metrics["dot"], metrics["buff"]));
        }

        if (rows.Count == 0)
            throw new InvalidDataException($"fidelity thresholds has no fights: {source}.");

        rows.Sort(static (left, right) => string.CompareOrdinal(left.Fight, right.Fight));
        return new FidelityThresholds
        {
            Schema = SchemaName,
            Version = version,
            GeneratedOn = generatedOn,
            Fights = rows,
        };
    }

    private static string ReadOptionalString(JsonElement root, string name, string source)
    {
        if (!root.TryGetProperty(name, out var value))
            return string.Empty;
        if (value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"fidelity thresholds field '{name}' is not a string: {source}.");
        return value.GetString() ?? string.Empty;
    }

    private static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>一个副本的三条保真度阈值。数值是比率（0.83 = 83 %）。</summary>
public sealed record FidelityFightThresholds(string Fight, double Cast, double Dot, double Buff);
