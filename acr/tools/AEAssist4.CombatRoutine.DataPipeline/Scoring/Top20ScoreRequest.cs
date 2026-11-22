using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Scoring;

/// <summary>`data score` 的输入：清单、两侧结果、可选的模型误差证书与 KPI 声明。</summary>
public sealed record Top20ScoreRequest(
    string ManifestPath,
    string ResultsPath,
    string GeneratedOn,
    string? OutPath = null,
    string? ModelErrorCertificatePath = null,
    string? KpiDeclarationsPath = null,
    double PartyWeight = 0d,
    Top20ScoreSettings? Settings = null,
    Top20ModelErrorCertificate? ModelErrorCertificate = null,
    Top20ScoreKpiDeclarations? KpiDeclarations = null);

/// <summary>
/// 模型误差证书：声明误差口径、适用域与两个相对误差上界。没有它就不许发布 damage 认证，
/// 只能发 in-model 读数——报告里 `model-error-certificate` 门是 `UNTESTED`。
/// </summary>
public sealed record Top20ModelErrorCertificate(
    string Domain,
    double AiRelativeError,
    double ReferenceRelativeError,
    string Evidence);

/// <summary>计分输出的 JSON 约定：camelCase、缩进、UTF-8 无 BOM、落盘走 staging 原子发布。</summary>
public static class Top20ScoreJson
{
    /// <summary>
    /// 序列化设置（与其它 Data 报告一致）。允许命名浮点字面量：样本被全部排除时区间是
    /// <see cref="double.NaN"/>，写成 JSON 字符串 <c>"NaN"</c>——不是数字，读的人一眼看出"没算出来"，
    /// 也不会被当成 0 参与后续计算。
    /// </summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static readonly System.Text.UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>发布报告：先写 `<out>.staging` 再原子替换，中断不会留下半份清单。</summary>
    public static Top20ScoreReport Publish(Top20ScoreReport report, string outPath)
    {
        var fullPath = Path.GetFullPath(outPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(report, Options);
        var staging = fullPath + ".staging";
        File.WriteAllText(staging, json, Utf8);
        File.Move(staging, fullPath, overwrite: true);
        return report;
    }

    /// <summary>读模型误差证书；字段缺失或非有限即输入错误。</summary>
    public static Top20ModelErrorCertificate ReadModelErrorCertificate(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"model-error certificate not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw new InvalidDataException($"{path} is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{path}: root must be an object.");

            var domain = Text(root, "domain", path);
            var evidence = Text(root, "evidence", path);
            var ai = Number(root, "aiRelativeError", path);
            var reference = Number(root, "referenceRelativeError", path);
            if (ai < 0 || reference < 0 || ai >= 1 || reference >= 1)
                throw new InvalidDataException($"{path}: relative error bounds must be in [0, 1).");

            return new Top20ModelErrorCertificate(domain, ai, reference, evidence);
        }
    }

    /// <summary>读 KPI 声明；方向与容差必须显式写出，没有默认值。</summary>
    public static Top20ScoreKpiDeclarations ReadKpiDeclarations(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"kpi declarations not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw new InvalidDataException($"{path} is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("kpis", out var kpisElement)
                || kpisElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{path}: expected an object with a 'kpis' array.");

            var kpis = new List<Top20ScoreKpiDeclaration>();
            var index = 0;
            foreach (var element in kpisElement.EnumerateArray())
            {
                index++;
                var origin = $"{path}: kpis[{index}]";
                if (element.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{origin} must be an object.");

                var id = Text(element, "id", origin);
                var direction = Text(element, "direction", origin);
                if (direction is not (Top20ScoreDirections.AtLeast or Top20ScoreDirections.AtMost))
                    throw new InvalidDataException($"{origin}: direction must be 'atLeast' or 'atMost' (no default).");

                var toleranceKind = element.TryGetProperty("toleranceKind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
                    ? kindElement.GetString()!
                    : Top20ScoreToleranceKinds.Absolute;
                if (toleranceKind is not (Top20ScoreToleranceKinds.Absolute or Top20ScoreToleranceKinds.ReferenceRelative))
                    throw new InvalidDataException($"{origin}: toleranceKind must be 'absolute' or 'referenceRelative'.");

                var tolerance = Number(element, "tolerance", origin);
                if (tolerance < 0)
                    throw new InvalidDataException($"{origin}: tolerance must be non-negative.");

                kpis.Add(new Top20ScoreKpiDeclaration(id, direction, toleranceKind, tolerance));
            }

            if (kpis.Count == 0)
                throw new InvalidDataException($"{path}: 'kpis' is empty; an empty declaration proves nothing.");

            var duplicate = kpis.GroupBy(kpi => kpi.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
            if (duplicate is not null)
                throw new InvalidDataException($"{path}: kpi '{duplicate.Key}' is declared more than once.");

            return new Top20ScoreKpiDeclarations(kpis);
        }
    }

    private static string Text(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"{origin}: missing string '{name}'.");
        var value = element.GetString();
        if (string.IsNullOrEmpty(value))
            throw new InvalidDataException($"{origin}: '{name}' must not be empty.");
        return value;
    }

    private static double Number(JsonElement root, string name, string origin)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number
            || !element.TryGetDouble(out var value) || !double.IsFinite(value))
            throw new InvalidDataException($"{origin}: missing finite number '{name}'.");
        return value;
    }
}
