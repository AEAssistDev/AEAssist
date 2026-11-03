using System.Text;
using System.Text.Json;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **认证凭据的落盘格式**（<see cref="PlanModelCertificate"/> 的 JSON 读写）。
///
/// <para>
/// 手写 <see cref="Utf8JsonWriter"/>/<see cref="JsonDocument"/>，不用 `JsonSerializer`。
/// 理由与 <see cref="PlanModelBundleSerializer"/> 逐字相同，且那次是真踩过的：
/// 反射序列化会把类型元数据缓存进**默认** `AssemblyLoadContext`，于是可回收的 ACR 包
/// 永远回收不掉（`docs/ai-acr/negative-results.md` 第 76 条）。凭据会被装载路径读到，
/// 不能成为那个泄漏的下一个入口。
/// </para>
/// <para>
/// **只做反序列化**：字段缺失读成 <c>null</c>/默认值，一致性判定全在
/// <see cref="PlanModelCertificateGate"/>。在这里提前抛会让"凭据缺了哪一栏"变成一条
/// 与判据无关的异常。
/// </para>
/// </summary>
public static class PlanModelCertificateSerializer
{
    // 字段名与 `PlanModelCertificate` 一一对应。
    private const string VersionName = "version";
    private const string CertifiedOnName = "certifiedOn";
    private const string BundleHashName = "bundleHash";
    private const string FactsHashName = "factsHash";
    private const string MechanicsHashName = "mechanicsHash";
    private const string ProfileIdName = "profileId";
    private const string LossName = "loss";
    private const string ExamplesName = "examples";
    private const string TruncatedName = "truncated";
    private const string ValidationRowsName = "validationRows";
    private const string RankingAgreementName = "rankingAgreement";
    private const string LinearAgreementName = "linearAgreement";
    private const string ProductionFramesName = "productionFrames";
    // 版本 2 起记增益而不是原始威力；旧名（productionPotency / baselinePotency）不再读，
    // 读它们会让一份量纲不同的旧记录混进新判据。版本号不同本来就会被判定器判 BundleMismatch。
    private const string ProductionGainName = "productionGain";
    private const string BaselineGainName = "baselineGain";
    private const string ProductionGcdCountName = "productionGcdCount";

    /// <summary>序列化成 JSON 文本。</summary>
    /// <exception cref="ArgumentException">含 NaN/Infinity（凭据是给人看的记录，不许有无定义值）。</exception>
    public static string ToJson(PlanModelCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        using var buffer = new MemoryStream(capacity: 1024);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber(VersionName, certificate.Version);
            WriteNullableString(writer, CertifiedOnName, certificate.CertifiedOn);
            WriteNullableString(writer, BundleHashName, certificate.BundleHash);
            WriteNullableString(writer, FactsHashName, certificate.FactsHash);
            WriteNullableString(writer, MechanicsHashName, certificate.MechanicsHash);
            WriteNullableString(writer, ProfileIdName, certificate.ProfileId);
            writer.WriteNumber(LossName, (byte)certificate.Loss);
            writer.WriteNumber(ExamplesName, certificate.Examples);
            writer.WriteNumber(TruncatedName, certificate.Truncated);
            writer.WriteNumber(ValidationRowsName, certificate.ValidationRows);
            WriteFinite(writer, RankingAgreementName, certificate.RankingAgreement);
            WriteFinite(writer, LinearAgreementName, certificate.LinearAgreement);
            writer.WriteNumber(ProductionFramesName, certificate.ProductionFrames);
            WriteFinite(writer, ProductionGainName, certificate.ProductionGain);
            WriteFinite(writer, BaselineGainName, certificate.BaselineGain);
            writer.WriteNumber(ProductionGcdCountName, certificate.ProductionGcdCount);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>从 JSON 读回凭据。字段缺失读成默认值，由判定器报告。</summary>
    /// <exception cref="InvalidDataException">文本不是一份可解析的凭据。</exception>
    public static PlanModelCertificate FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The plan model certificate is not readable JSON: " + exception.Message, exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The plan model certificate JSON is not an object.");

            return new PlanModelCertificate(
                GetInt(root, VersionName) ?? 0,
                GetString(root, CertifiedOnName),
                GetString(root, BundleHashName),
                GetString(root, FactsHashName),
                GetString(root, MechanicsHashName),
                GetString(root, ProfileIdName),
                (PlanTrainingLoss)unchecked((byte)(GetInt(root, LossName) ?? 0)),
                GetInt(root, ExamplesName) ?? 0,
                GetInt(root, TruncatedName) ?? 0,
                GetInt(root, ValidationRowsName) ?? 0,
                GetFloat(root, RankingAgreementName) ?? float.NaN,
                GetFloat(root, LinearAgreementName) ?? float.NaN,
                GetInt(root, ProductionFramesName) ?? 0,
                GetDouble(root, ProductionGainName) ?? double.NaN,
                GetDouble(root, BaselineGainName) ?? double.NaN,
                GetInt(root, ProductionGcdCountName) ?? 0);
        }
    }

    /// <summary>写一个文件（UTF-8，无 BOM）。目录必须已经存在。</summary>
    public static void Save(PlanModelCertificate certificate, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, ToJson(certificate), Encoding.UTF8);
    }

    /// <summary>读一个文件。缺失文件抛 <see cref="FileNotFoundException"/>，不静默返回空。</summary>
    public static PlanModelCertificate LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return FromJson(File.ReadAllText(path, Encoding.UTF8));
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
            writer.WriteNull(name);
        else
            writer.WriteString(name, value);
    }

    private static void WriteFinite(Utf8JsonWriter writer, string name, double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException(
                $"the plan model certificate field '{name}' is not finite; a certificate records measured values only",
                nameof(name));
        }

        writer.WriteNumber(name, value);
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static int? GetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out var value)
            ? value
            : null;

    private static float? GetFloat(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetSingle(out var value)
            ? value
            : null;

    private static double? GetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetDouble(out var value)
            ? value
            : null;
}
