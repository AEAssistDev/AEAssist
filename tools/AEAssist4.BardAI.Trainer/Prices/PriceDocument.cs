using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D3 的 `prices.json` / `Prices.g.cs` 契约实现（schema `brd-prices-v1`，规则见
/// `docs/contracts/brd-prices-v1.md`）：规范 JSON、`pricesHash`、装载校验与确定性落盘。
///
/// **为什么哈希只在这一处实现**：拟合端写、评估端读、Codegen 若接上也要用同一份规范 JSON，
/// 三处各写一遍是最容易漂的一类重复。这里没有外部求解器、没有墙钟、没有 `System.Random`：
/// 同一组系数 + 同一份 `factsHash` → 逐字节相同的 `pricesHash` 与 `prices.json`。
/// </summary>
internal static class PriceDocument
{
    internal const string Schema = "brd-prices-v1";
    internal const int Version = 1;
    internal const string GameVersion = "7.5";
    internal const string Method = "nnls";

    /// <summary>五个系数键的**固定顺序**（v1 不许加第 6 个键）。</summary>
    internal static readonly string[] Keys =
    [
        "soulVoicePoint",
        "repertoireStack",
        "dotThreeSecondRemaining",
        "windowSecond",
        "gcdOpportunity",
    ];

    /// <summary>系数键 → 人类可读单位（报告用）。</summary>
    internal static string UnitOf(string key) => key switch
    {
        "soulVoicePoint" => "damage/point",
        "repertoireStack" => "damage/stack",
        "dotThreeSecondRemaining" => "damage/3s (standard 20-potency tick)",
        "windowSecond" => "damage/second",
        "gcdOpportunity" => "damage/GCD slot",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "unknown price key"),
    };

    /// <summary>把五个系数按契约键序折成字典（null = 未拟合，仍保留键）。</summary>
    internal static Dictionary<string, double?> ToCoefficients(BardPrices? prices) => new()
    {
        ["soulVoicePoint"] = prices?.SoulVoicePoint,
        ["repertoireStack"] = prices?.RepertoireStack,
        ["dotThreeSecondRemaining"] = prices?.DotThreeSecondRemaining,
        ["windowSecond"] = prices?.WindowSecond,
        ["gcdOpportunity"] = prices?.GcdOpportunity,
    };

    /// <summary>
    /// `pricesHash`：对**规范 JSON**（schema, version, factsHash, coefficients；null 键不参与）取
    /// UTF-8 SHA-256。浮点按 IEEE 双精度位模式的 16 位十六进制写出（契约 §pricesHash 第 3 条）。
    /// </summary>
    internal static string ComputeHash(string factsHash, IReadOnlyDictionary<string, double?> coefficients)
    {
        ArgumentNullException.ThrowIfNull(factsHash);
        ArgumentNullException.ThrowIfNull(coefficients);

        var builder = new StringBuilder(256);
        builder.Append("{\"schema\":");
        AppendJsonString(builder, Schema);
        builder.Append(",\"version\":").Append(Version.ToString(CultureInfo.InvariantCulture));
        builder.Append(",\"factsHash\":");
        AppendJsonString(builder, factsHash);
        builder.Append(",\"coefficients\":{");
        var first = true;
        foreach (var key in Keys)
        {
            if (!coefficients.TryGetValue(key, out var value) || value is null)
                continue;
            if (!first)
                builder.Append(',');
            first = false;
            AppendJsonString(builder, key);
            builder.Append(':');
            var bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(value.Value));
            builder.Append('"').Append(bits.ToString("X16", CultureInfo.InvariantCulture)).Append('"');
        }

        builder.Append("}}");
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>字符串最小转义（契约要求的 "minimal escaping"；键与 factsHash 都是 ASCII 安全字符）。</summary>
    private static void AppendJsonString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (var character in value)
        {
            switch (character)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (character < 0x20)
                        builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(character);
                    break;
            }
        }

        builder.Append('"');
    }

    /// <summary>评估端装载：schema / version / 五个键非空非负 / `factsHash` / `pricesHash` 全部对上才返回。</summary>
    internal static BardPrices Load(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"prices file not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"'{path}' is not valid JSON: {exception.Message}");
        }

        using var _ = document;
        var root = document.RootElement;
        var schema = root.TryGetProperty("schema", out var schemaElement) ? schemaElement.GetString() : null;
        if (!string.Equals(schema, Schema, StringComparison.Ordinal))
            throw new InvalidDataException($"'{path}' is not a {Schema} document (schema='{schema}').");
        var version = root.TryGetProperty("version", out var versionElement) ? versionElement.GetInt32() : 0;
        if (version != Version)
            throw new InvalidDataException($"'{path}' has version {version}; this build reads version {Version}.");
        var factsHash = root.TryGetProperty("factsHash", out var factsElement) ? factsElement.GetString() : null;
        if (string.IsNullOrEmpty(factsHash))
            throw new InvalidDataException($"'{path}' has no factsHash.");
        if (!string.Equals(factsHash, BardPrices.FactsHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"'{path}' was fitted on facts {factsHash}, but this build has {BardPrices.FactsHash}; "
                + "re-fit the prices (brd-prices-v1: a prices file is only valid for its factsHash).");
        }

        if (!root.TryGetProperty("coefficients", out var coefficientsElement)
            || coefficientsElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"'{path}' has no coefficients object.");
        }

        var coefficients = new Dictionary<string, double?>(Keys.Length, StringComparer.Ordinal);
        foreach (var key in Keys)
        {
            if (!coefficientsElement.TryGetProperty(key, out var element))
                throw new InvalidDataException($"'{path}' is missing coefficient '{key}' (v1 fixes all five keys).");
            if (element.ValueKind == JsonValueKind.Null)
            {
                coefficients[key] = null;
                continue;
            }

            coefficients[key] = element.GetDouble();
        }

        var expected = ComputeHash(factsHash, coefficients);
        var actual = root.TryGetProperty("pricesHash", out var hashElement) ? hashElement.GetString() : null;
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidDataException($"'{path}' pricesHash={actual} does not match the coefficients ({expected}).");

        var prices = new BardPrices(
            coefficients["soulVoicePoint"] ?? throw Unfitted(path, "soulVoicePoint"),
            coefficients["repertoireStack"] ?? throw Unfitted(path, "repertoireStack"),
            coefficients["dotThreeSecondRemaining"] ?? throw Unfitted(path, "dotThreeSecondRemaining"),
            coefficients["windowSecond"] ?? throw Unfitted(path, "windowSecond"),
            coefficients["gcdOpportunity"] ?? throw Unfitted(path, "gcdOpportunity"));
        if (!prices.IsValid)
            throw new InvalidDataException($"'{path}' has a negative or non-finite coefficient (NNLS requires >= 0).");
        return prices;
    }

    private static InvalidDataException Unfitted(string path, string key) =>
        new($"'{path}' leaves '{key}' null (unfitted); the leaf cannot be wired without all five prices.");

    /// <summary>
    /// 写 `prices.json`（契约形状），并在五个系数都非 null 时写 `Prices.g.cs`（确定性 C#，不参与编译：
    /// D3 的价格层是 opt-in）。有未拟合项时**不写** `Prices.g.cs` 并返回 false（B5 拒绝出包）。
    /// `payload` 的键顺序就是契约里的顺序；两次同输入 → 逐字节相同。
    /// </summary>
    internal static bool Write(
        string outputDirectory,
        double?[] coefficients,
        string factsHash,
        string pricesHash,
        string fittedOn,
        int samples,
        IReadOnlyDictionary<string, object?> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        if (coefficients.Length != Keys.Length)
            throw new ArgumentException($"Expected {Keys.Length} coefficients, got {coefficients.Length}.", nameof(coefficients));

        Directory.CreateDirectory(outputDirectory);
        var coefficientMap = new Dictionary<string, double?>(Keys.Length, StringComparer.Ordinal);
        var complete = true;
        for (var index = 0; index < Keys.Length; index++)
        {
            coefficientMap[Keys[index]] = coefficients[index];
            complete &= coefficients[index] is not null;
        }

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["schema"] = Schema,
            ["version"] = Version,
            ["gameVersion"] = GameVersion,
            ["pricesHash"] = pricesHash,
            ["factsHash"] = factsHash,
            ["fittedOn"] = fittedOn,
            ["samples"] = samples,
            ["method"] = Method,
            ["coefficients"] = coefficientMap,
            ["diagnostics"] = diagnostics,
        };
        var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(Path.Combine(outputDirectory, "prices.json"), JsonSerializer.Serialize(payload, jsonOptions));
        if (!complete)
        {
            // 未拟合就不该留一份旧的 `Prices.g.cs` 冒充"这一份出包了"。
            var stale = Path.Combine(outputDirectory, "Prices.g.cs");
            if (File.Exists(stale))
                File.Delete(stale);
            return false;
        }

        var source = new StringBuilder(512);
        source.AppendLine("// <auto-generated />");
        source.AppendLine("// 由 `eval prices` 从 prices.json 生成，勿手改。D3 价格层是 opt-in：本文件不参与默认路径。");
        source.AppendLine($"// pricesHash: {pricesHash}");
        source.AppendLine($"// factsHash: {factsHash}");
        source.AppendLine($"// schema: {Schema} v{Version}");
        source.AppendLine("#nullable enable");
        source.AppendLine();
        source.AppendLine("namespace AEAssist.ACR.BardAI.Ai;");
        source.AppendLine();
        source.AppendLine("public static class GeneratedPrices");
        source.AppendLine("{");
        source.AppendLine($"    public const string Schema = \"{Schema}\";");
        source.AppendLine($"    public const int Version = {Version.ToString(CultureInfo.InvariantCulture)};");
        source.AppendLine($"    public const string FactsHash = \"{factsHash}\";");
        source.AppendLine($"    public const string PricesHash = \"{pricesHash}\";");
        source.AppendLine();
        source.AppendLine("    /// <summary>这一份价格的五个系数（顺序 = `BardPrices` 的主构造器）。</summary>");
        source.AppendLine("    public static BardPrices Create() => new(");
        for (var index = 0; index < Keys.Length; index++)
        {
            var value = coefficients[index]
                        ?? throw new InvalidOperationException(
                            $"Coefficient '{Keys[index]}' is null; Prices.g.cs refuses to ship an unfitted price.");
            var suffix = index == Keys.Length - 1 ? ");" : ",";
            source.AppendLine($"        {value.ToString("R", CultureInfo.InvariantCulture)}d{suffix} // {Keys[index]} ({UnitOf(Keys[index])})");
        }

        source.AppendLine("}");
        File.WriteAllText(
            Path.Combine(outputDirectory, "Prices.g.cs"),
            source.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return true;
    }
}
