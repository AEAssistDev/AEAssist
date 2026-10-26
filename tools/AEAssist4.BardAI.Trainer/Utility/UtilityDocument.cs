using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D4 的 `utility.json` / `Utility.g.cs` 契约实现（schema `brd-utility-v1`，规则见
/// `docs/contracts/brd-utility-v1.md`）：规范 JSON、`utilityHash`、装载校验与确定性落盘。
///
/// **为什么哈希只在这一处实现**：拟合端写、评估端读、生成器若接上也要用同一份规范 JSON；
/// 三处各写一遍是最容易漂的一类重复。这里没有外部求解器、没有墙钟、没有 `System.Random`：
/// 同一组系数 + 同一份 `factsHash` + 同一份特征表 → 逐字节相同的 `utilityHash` 与 `utility.json`。
/// </summary>
internal static class UtilityDocument
{
    internal const string Schema = BardUtility.Schema;
    internal const int Version = BardUtility.Version;
    internal const string GameVersion = "7.5";
    internal const string Method = "fitted-value-iteration";
    internal const string AdvantageMethod = "action-conditioned-ridge";

    /// <summary>特征名（固定顺序 = 契约顺序 = 系数下标；第一轮的状态模型）。</summary>
    internal static IReadOnlyList<string> Features => BardUtilityFeatures.Names;

    /// <summary>一个模型的特征名（状态模型 = 44 个；优势模型 = 44 + 21 个动作特征）。</summary>
    internal static IReadOnlyList<string> FeaturesFor(BardUtilityModel model) =>
        BardUtility.FeatureNamesOf(model);

    /// <summary>
    /// 系数单位（报告用）：特征已经归一化，所以每个系数是"每**一个归一化单位**的伤害"；这里写出
    /// 那个单位是什么。单位与契约表逐条对应（`docs/contracts/brd-utility-v1.md`）。
    /// </summary>
    internal static string UnitOf(string feature) => feature switch
    {
        "bias" => "damage (intercept)",
        "soulVoiceOf100" => "damage / 100 soul voice",
        "repertoireOf3" => "damage / 3 repertoire",
        "repertoireCapOf4" => "damage / (cap/4)",
        "codaOf3" => "damage / 3 codas",
        "songWanderers" => "damage if Wanderer's Minuet",
        "songMages" => "damage if Mage's Ballad",
        "songArmys" => "damage if Army's Paeon",
        "songNone" => "damage if no song",
        "songRemainingOf45s" => "damage / 45 s of song left",
        "causticRemainingOf45s" => "damage / 45 s of Caustic Bite left",
        "stormRemainingOf45s" => "damage / 45 s of Stormbite left",
        "dotBothPresent" => "damage if both DoTs present",
        "dotMissing" => "damage if no DoT present",
        "offCausticRemainingOf45s" => "damage / 45 s of off-target Caustic left",
        "offStormRemainingOf45s" => "damage / 45 s of off-target Stormbite left",
        "causticSnapshotDelta" => "damage / +1.0 snapshot multiplier",
        "stormSnapshotDelta" => "damage / +1.0 snapshot multiplier",
        "blastReady" => "damage if Blast Arrow ready",
        "apexChargeOver80" => "damage / 20 soul voice above 80",
        "hawksEyeRemainingOf30s" => "damage / 30 s of Hawks Eye",
        "barrageRemainingOf10s" => "damage / 10 s of Barrage",
        "resonantReadyOf30s" => "damage / 30 s of Resonant Arrow",
        "encoreReadyOf30s" => "damage / 30 s of Radiant Encore",
        "encoreStacksOf3" => "damage / 3 encore stacks",
        "ragingRemainingOf20s" => "damage / 20 s of Raging Strikes",
        "battleVoiceRemainingOf20s" => "damage / 20 s of Battle Voice",
        "radiantFinaleRemainingOf20s" => "damage / 20 s of Radiant Finale",
        "radiantFinaleStacksOf3" => "damage / 3 Radiant Finale stacks",
        "partyBuffActive" => "damage while party support is active",
        "nextPartyBuffOf30s" => "damage / 30 s until party support",
        "museRemainingOf10s" => "damage / 10 s of Army's Muse",
        "museStacksOf4" => "damage / 4 Muse stacks",
        "gcdRemainingOf2500ms" => "damage / 2 500 ms of GCD recast",
        "nextDotTickOf3000ms" => "damage / 3 000 ms to next DoT tick",
        "songPhaseOf45s" => "damage / 45 s of song phase",
        "procPhaseOf5" => "damage / 5-step proc phase",
        "elapsedOf600s" => "damage / 600 s of fight elapsed",
        "fightRemainingOf600s" => "damage / 600 s to fight end",
        "fightEndKnown" => "damage if fight end is known",
        "targetLifeOf45s" => "damage / 45 s of target life",
        "offTargetLifeOf45s" => "damage / 45 s of off-target life",
        "hostileCountOf3" => "damage / 3 hostiles",
        "potionBuff" => "damage while potion buff is up",
        // 动作特征（`model = "advantage"`）：类别指示量 + 状态×动作交互。
        "isCausticRefresh" => "damage if this GCD refreshes Caustic Bite",
        "isStormRefresh" => "damage if this GCD refreshes Stormbite",
        "isIronJawsRefresh" => "damage if this GCD is Iron Jaws",
        "isFiller" => "damage if this GCD is a filler shot",
        "isProcSpender" => "damage if this GCD spends a proc",
        "isApexOrBlast" => "damage if this GCD is Apex Arrow / Blast Arrow",
        "isSong" => "damage if this GCD is a song (never sampled on the GCD lane)",
        "causticRemainingXIsCausticRefresh" => "damage / 45 s of Caustic left x Caustic refresh",
        "stormRemainingXIsStormRefresh" => "damage / 45 s of Stormbite left x Stormbite refresh",
        "minDotRemainingXIsIronJaws" => "damage / 45 s of the shorter DoT x Iron Jaws",
        "dotMissingOrLowXIsDotRefresh" => "damage if a DoT is missing or below 6 s x DoT refresh",
        "nextDotTickXIsDotRefresh" => "damage / 3 000 ms to the next tick x DoT refresh",
        "targetLifeXIsDotRefresh" => "damage / 45 s of target life x DoT refresh",
        "soulVoiceXIsProcSpender" => "damage / 100 soul voice x proc spender",
        "soulVoiceXIsApexOrBlast" => "damage / 100 soul voice x Apex/Blast",
        "repertoireXIsApexOrBlast" => "damage / 3 repertoire x Apex/Blast",
        "blastReadyXIsApexOrBlast" => "damage if Blast Arrow is ready x Apex/Blast",
        "burstRemainingXIsApexOrBlast" => "damage / 20 s of the longest burst buff x Apex/Blast",
        "partyBuffActiveXIsApexOrBlast" => "damage while party support is active x Apex/Blast",
        "hawksEyeXIsProcSpender" => "damage / 30 s of Hawks Eye x proc spender",
        "barrageRemainingXIsProcSpender" => "damage / 10 s of Barrage x proc spender",
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "unknown utility feature"),
    };

    /// <summary>
    /// `utilityHash`：对**规范 JSON**（schema, version[, model], factsHash, featureCount, features,
    /// coefficients）取 UTF-8 SHA-256。浮点按 IEEE 双精度位模式的 16 位十六进制写出（契约 §utilityHash 第 3 条）。
    /// **状态模型的规范输入逐字不变**（不写 `model`），所以第一轮的 `utilityHash` 仍能复算；优势模型在
    /// `version` 之后多一个 `"model":"advantage"`。
    /// </summary>
    internal static string ComputeHash(
        string factsHash,
        IReadOnlyList<double> coefficients,
        BardUtilityModel model = BardUtilityModel.State)
    {
        ArgumentNullException.ThrowIfNull(factsHash);
        ArgumentNullException.ThrowIfNull(coefficients);
        var features = FeaturesFor(model);
        if (coefficients.Count != features.Count)
        {
            throw new ArgumentException(
                $"Expected {features.Count} coefficients for the {BardUtility.ModelName(model)} model, "
                + $"got {coefficients.Count}.",
                nameof(coefficients));
        }

        var builder = new StringBuilder(4_096);
        builder.Append("{\"schema\":");
        AppendJsonString(builder, Schema);
        builder.Append(",\"version\":").Append(Version.ToString(CultureInfo.InvariantCulture));
        if (model != BardUtilityModel.State)
        {
            builder.Append(",\"model\":");
            AppendJsonString(builder, BardUtility.ModelName(model));
        }

        builder.Append(",\"factsHash\":");
        AppendJsonString(builder, factsHash);
        builder.Append(",\"featureCount\":").Append(features.Count.ToString(CultureInfo.InvariantCulture));
        builder.Append(",\"features\":[");
        for (var index = 0; index < features.Count; index++)
        {
            if (index > 0)
                builder.Append(',');
            AppendJsonString(builder, features[index]);
        }

        builder.Append("],\"coefficients\":{");
        for (var index = 0; index < features.Count; index++)
        {
            if (index > 0)
                builder.Append(',');
            AppendJsonString(builder, features[index]);
            builder.Append(':');
            var bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(coefficients[index]));
            builder.Append('"').Append(bits.ToString("X16", CultureInfo.InvariantCulture)).Append('"');
        }

        builder.Append("}}");
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>字符串最小转义（键与 factsHash 都是 ASCII 安全字符）。</summary>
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

    /// <summary>
    /// 评估端装载：schema / version / featureCount / 特征名顺序 / `factsHash` / `utilityHash` /
    /// 系数有限 全部对上才返回。任何一项不对都抛（退出码 2），不静默退回"没有价值层"。
    /// </summary>
    internal static BardUtility Load(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"utility file not found: {path}");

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

        // `model` 缺省 = 第一轮的 state（向后兼容：第一轮的 utility.json 一个字节都不用改）。
        var modelName = root.TryGetProperty("model", out var modelElement) ? modelElement.GetString() : null;
        if (!BardUtility.TryParseModel(modelName, out var model))
        {
            throw new InvalidDataException(
                $"'{path}' has model '{modelName}'; this build reads 'state' or 'advantage'.");
        }

        var features = FeaturesFor(model);
        var expectedFactsHash = BardUtility.FactsHashOf(model);
        var factsHash = root.TryGetProperty("factsHash", out var factsElement) ? factsElement.GetString() : null;
        if (string.IsNullOrEmpty(factsHash))
            throw new InvalidDataException($"'{path}' has no factsHash.");
        if (!string.Equals(factsHash, expectedFactsHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"'{path}' was fitted on features/facts {factsHash}, but this build has {expectedFactsHash}; "
                + "the feature list or the facts table changed, so the value function must be re-fitted.");
        }

        var featureCount = root.TryGetProperty("featureCount", out var countElement) ? countElement.GetInt32() : -1;
        if (featureCount != features.Count)
        {
            throw new InvalidDataException(
                $"'{path}' has featureCount {featureCount}; this build expects {features.Count} "
                + $"for the {BardUtility.ModelName(model)} model.");
        }

        if (!root.TryGetProperty("features", out var featuresElement) || featuresElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"'{path}' has no features array.");
        var declaredFeatures = featuresElement.EnumerateArray().Select(static item => item.GetString()).ToArray();
        if (declaredFeatures.Length != features.Count)
        {
            throw new InvalidDataException(
                $"'{path}' lists {declaredFeatures.Length} feature names; this build expects {features.Count}.");
        }

        for (var index = 0; index < features.Count; index++)
        {
            if (!string.Equals(declaredFeatures[index], features[index], StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"'{path}' feature #{index} is '{declaredFeatures[index]}'; this build expects '{features[index]}' "
                    + "(the order is part of the contract).");
            }
        }

        if (!root.TryGetProperty("coefficients", out var coefficientsElement)
            || coefficientsElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"'{path}' has no coefficients object.");
        }

        var coefficients = new double[features.Count];
        for (var index = 0; index < features.Count; index++)
        {
            var key = features[index];
            if (!coefficientsElement.TryGetProperty(key, out var element) || element.ValueKind != JsonValueKind.Number)
                throw new InvalidDataException($"'{path}' is missing a numeric coefficient for '{key}'.");
            var value = element.GetDouble();
            if (!double.IsFinite(value))
                throw new InvalidDataException($"'{path}' coefficient '{key}' is not finite ({value}).");
            coefficients[index] = value;
        }

        var expected = ComputeHash(factsHash, coefficients, model);
        var actual = root.TryGetProperty("utilityHash", out var hashElement) ? hashElement.GetString() : null;
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidDataException($"'{path}' utilityHash={actual} does not match the coefficients ({expected}).");

        return new BardUtility(model, coefficients);
    }

    /// <summary>
    /// 写 `utility.json` + `Utility.g.cs`（确定性 C#，**不参与编译**：D4 的价值层是 opt-in）。
    /// 同一组输入两次调用 → 逐字节相同。`payload` 的键顺序固定；`diagnostics` 里的字典按调用方
    /// 给的顺序写出，调用方负责用有序容器。
    /// </summary>
    internal static void Write(
        string outputDirectory,
        IReadOnlyList<double> coefficients,
        string factsHash,
        string utilityHash,
        string fittedOn,
        int iterations,
        int states,
        int transitions,
        IReadOnlyDictionary<string, object?> diagnostics,
        BardUtilityModel model = BardUtilityModel.State)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        var features = FeaturesFor(model);
        if (coefficients.Count != features.Count)
        {
            throw new ArgumentException(
                $"Expected {features.Count} coefficients for the {BardUtility.ModelName(model)} model, "
                + $"got {coefficients.Count}.",
                nameof(coefficients));
        }

        Directory.CreateDirectory(outputDirectory);
        var map = new Dictionary<string, double>(features.Count, StringComparer.Ordinal);
        for (var index = 0; index < features.Count; index++)
            map[features[index]] = coefficients[index];

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["schema"] = Schema,
            ["version"] = Version,
        };
        // 第一轮的 state 模型**不写 model 字段**：那一份 utility.json 因此逐字节不变（缺省即 state）。
        if (model != BardUtilityModel.State)
            payload["model"] = BardUtility.ModelName(model);
        payload["gameVersion"] = GameVersion;
        payload["utilityHash"] = utilityHash;
        payload["factsHash"] = factsHash;
        payload["featureCount"] = features.Count;
        payload["features"] = features;
        payload["fittedOn"] = fittedOn;
        payload["iterations"] = iterations;
        payload["states"] = states;
        payload["transitions"] = transitions;
        payload["method"] = model == BardUtilityModel.State ? Method : AdvantageMethod;
        payload["coefficients"] = map;
        payload["diagnostics"] = diagnostics;
        File.WriteAllText(
            Path.Combine(outputDirectory, "utility.json"),
            JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));

        var source = new StringBuilder(4_096);
        source.AppendLine("// <auto-generated />");
        source.AppendLine("// 由 `eval utility` 从 utility.json 生成，勿手改。D4 价值层是 opt-in：本文件不参与默认路径。");
        source.AppendLine($"// utilityHash: {utilityHash}");
        source.AppendLine($"// factsHash: {factsHash}");
        source.AppendLine(model == BardUtilityModel.State
            ? $"// schema: {Schema} v{Version}"
            : $"// schema: {Schema} v{Version} ({BardUtility.ModelName(model)})");
        source.AppendLine("#nullable enable");
        source.AppendLine();
        source.AppendLine("namespace AEAssist.ACR.BardAI.Ai;");
        source.AppendLine();
        source.AppendLine("public static class GeneratedUtility");
        source.AppendLine("{");
        source.AppendLine($"    public const string Schema = \"{Schema}\";");
        source.AppendLine($"    public const int Version = {Version.ToString(CultureInfo.InvariantCulture)};");
        source.AppendLine($"    public const string FactsHash = \"{factsHash}\";");
        source.AppendLine($"    public const string UtilityHash = \"{utilityHash}\";");
        source.AppendLine();
        source.AppendLine("    /// <summary>特征名（顺序 = 系数下标；进 utilityHash）。</summary>");
        source.AppendLine("    public static readonly string[] Features =");
        source.AppendLine("    [");
        foreach (var name in features)
            source.AppendLine($"        \"{name}\",");
        source.AppendLine("    ];");
        source.AppendLine();
        source.AppendLine($"    /// <summary>这一份价值函数的 {features.Count} 个系数（顺序 = Features）。</summary>");
        source.AppendLine(model == BardUtilityModel.State
            ? "    public static BardUtility Create() => new(new double[]"
            : "    public static BardUtility Create() => new(BardUtilityModel.Advantage, new double[]");
        source.AppendLine("    {");
        for (var index = 0; index < features.Count; index++)
        {
            var suffix = index == features.Count - 1 ? string.Empty : ",";
            source.AppendLine(
                $"        {coefficients[index].ToString("R", CultureInfo.InvariantCulture)}d{suffix} // {features[index]}");
        }

        source.AppendLine("    });");
        source.AppendLine("}");
        File.WriteAllText(
            Path.Combine(outputDirectory, "Utility.g.cs"),
            source.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
