using System.Globalization;
using System.Text.Json;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **模型 bundle 的落盘与读回**：JSON，只用 BCL。
///
/// <para>
/// 契约 §7.3 要求"导出/构建期验证完整性与保存/重载推理一致"。本类型只负责**字节**，
/// 不负责判定——读回来的产物仍要过 <see cref="PlanModelBundleLoader"/>。
/// 这条分工是刻意的：一个既能读又能自我认证的格式，等于让产物定义"它自己合不合格"。
/// </para>
/// <para>
/// <b>为什么用 <see cref="Utf8JsonWriter"/> 与 <see cref="JsonDocument"/> 手写，而不是
/// <c>JsonSerializer</c></b>：一次实测——接上包启动装载之后，
/// <c>ProductionAcceptanceTests</c> 的三条 ALC 回收用例立刻变红
/// （"collectible AI package context remained alive after the production session closed"）。
/// 根因是 <c>JsonSerializer</c> 的**反射**路径：它把每个被序列化类型的元数据缓存进
/// System.Text.Json 自己的静态表，而那张表活在**默认 ALC** 里。ACR 包是被装进可回收 ALC 的，
/// 于是默认 ALC 强引用着包里的 <c>Dto</c> 类型 ⇒ 整个 ALC 永远回收不掉。
/// 这条泄漏在读数上完全不显形，只表现为"重载包之后内存一直涨"。
/// 手写读写不缓存任何按类型索引的东西，因此可回收性得以保住。
/// </para>
/// <para>
/// <b>为什么不用二进制</b>：产物是要进代码评审的（权重、黄金向量、出处都要能被 diff）。
/// 浮点用最短可往返格式（<see cref="float"/> 的默认 <c>ToString</c>），
/// 所以"读回来逐位相同"是可以钉住的；而本类型**拒绝写** NaN/Infinity——
/// 那与"非有限值不许进产物"同向，坏数据连落盘都做不到，不必等到装载期。
/// </para>
/// <para>
/// **不读文件系统以外的东西**：<see cref="Save"/> / <see cref="LoadFile"/> 只碰一个路径，
/// 不做目录发现、不做回退查找。
/// </para>
/// </summary>
public static class PlanModelBundleSerializer
{
    // 字段名与 `PlanModelBundle` 一一对应，且与历史上的 camelCase 落盘格式逐字一致
    // （产物已经在 `artifacts/planner/` 与包资源里存在，改名就是换 schema）。
    private const string VersionName = "version";
    private const string CreatedUtcName = "createdUtc";
    private const string SourceName = "source";
    private const string DirtySnapshotName = "dirtySnapshot";
    private const string HiddenCountName = "hiddenCount";
    private const string ActivationName = "activation";
    private const string WeightsName = "weights";
    private const string NormalizationMeanName = "normalizationMean";
    private const string NormalizationScaleName = "normalizationScale";
    private const string InputLowerBoundName = "inputLowerBound";
    private const string InputUpperBoundName = "inputUpperBound";
    private const string LabelUnitName = "labelUnit";
    private const string ComputeBudgetName = "computeBudgetMicroseconds";
    private const string NodeBudgetName = "nodeBudget";
    private const string FactsHashName = "factsHash";
    private const string MechanicsHashName = "mechanicsHash";
    private const string GoldenToleranceName = "goldenTolerance";
    // 缺这个字段的产物（W4b 之前导出的）读成 Development——默认必须是最保守的那一档，
    // 否则"旧产物不写这个字段"会变成"旧产物自动被当成认证过"。
    private const string CertificationName = "certification";
    private const string GoldenName = "golden";
    private const string FeaturesName = "features";
    private const string MaskName = "mask";
    private const string ExpectedName = "expected";
    private const string KindName = "kind";

    /// <summary>序列化成 JSON 文本。</summary>
    /// <exception cref="ArgumentException">含 NaN/Infinity（不允许进产物）。</exception>
    public static string ToJson(PlanModelBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        using var buffer = new MemoryStream(capacity: 256 * 1024);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber(VersionName, bundle.Version);
            WriteNullableString(writer, CreatedUtcName, bundle.CreatedUtc);
            WriteNullableString(writer, SourceName, bundle.Source);
            writer.WriteBoolean(DirtySnapshotName, bundle.DirtySnapshot);
            writer.WriteNumber(HiddenCountName, bundle.HiddenCount);
            writer.WriteNumber(ActivationName, (byte)bundle.Activation);
            WriteFloatArray(writer, WeightsName, bundle.Weights, allowNonFinite: false);
            WriteFloatArray(writer, NormalizationMeanName, bundle.Normalization.Mean, allowNonFinite: false);
            WriteFloatArray(writer, NormalizationScaleName, bundle.Normalization.Scale, allowNonFinite: false);
            WriteFinite(writer, InputLowerBoundName, bundle.InputLowerBound);
            WriteFinite(writer, InputUpperBoundName, bundle.InputUpperBound);
            WriteNullableString(writer, LabelUnitName, bundle.LabelUnit);
            writer.WriteNumber(ComputeBudgetName, bundle.ComputeBudgetMicroseconds);
            writer.WriteNumber(NodeBudgetName, bundle.NodeBudget);
            WriteNullableString(writer, FactsHashName, bundle.FactsHash);
            WriteNullableString(writer, MechanicsHashName, bundle.MechanicsHash);
            WriteFinite(writer, GoldenToleranceName, bundle.GoldenTolerance);
            writer.WriteNumber(CertificationName, (byte)bundle.Certification);

            writer.WritePropertyName(GoldenName);
            if (bundle.Golden is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartArray();
                foreach (var vector in bundle.Golden)
                {
                    writer.WriteStartObject();
                    WriteFloatArray(writer, FeaturesName, vector.Features, allowNonFinite: false);
                    WriteByteArray(writer, MaskName, vector.Mask);
                    WriteFinite(writer, ExpectedName, vector.Expected);
                    writer.WriteNumber(KindName, (byte)vector.Kind);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// 从 JSON 读回产物。**只做反序列化**：形状/有限性/环境/黄金向量的判定全在装载器里。
    ///
    /// <para>
    /// 字段缺失一律读成 <c>null</c>/默认值，让装载器把"缺了什么"报成一条可读的拒绝，
    /// 而不是在这里炸出一个与判据无关的异常。
    /// </para>
    /// </summary>
    /// <exception cref="InvalidDataException">文本不是一份可解析的产物。</exception>
    public static PlanModelBundle FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The plan model bundle is not readable JSON: " + exception.Message, exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The plan model bundle JSON is not an object.");
            return Read(root);
        }
    }

    /// <summary>写一个文件（UTF-8，无 BOM）。</summary>
    public static void Save(PlanModelBundle bundle, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, ToJson(bundle), System.Text.Encoding.UTF8);
    }

    /// <summary>读一个文件。缺失文件抛 <see cref="FileNotFoundException"/>，不静默返回空。</summary>
    public static PlanModelBundle LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return FromJson(File.ReadAllText(path, System.Text.Encoding.UTF8));
    }

    private static PlanModelBundle Read(JsonElement root) =>
        new(
            GetInt(root, VersionName) ?? 0,
            GetString(root, CreatedUtcName),
            GetString(root, SourceName),
            GetBool(root, DirtySnapshotName) ?? false,
            GetInt(root, HiddenCountName) ?? 0,
            GetEnum(root, ActivationName),
            GetFloatArray(root, WeightsName),
            new PlanFeatureNormalization(
                GetFloatArray(root, NormalizationMeanName) ?? [],
                GetFloatArray(root, NormalizationScaleName) ?? []),
            GetFloat(root, InputLowerBoundName) ?? 0f,
            GetFloat(root, InputUpperBoundName) ?? 0f,
            GetString(root, LabelUnitName),
            GetLong(root, ComputeBudgetName) ?? 0L,
            GetInt(root, NodeBudgetName) ?? 0,
            GetString(root, FactsHashName),
            GetString(root, MechanicsHashName),
            GetFloat(root, GoldenToleranceName) ?? 0f,
            ReadGolden(root),
            // 缺字段 ⇒ Development（最保守那一档）。
            (PlanModelCertification)(GetInt(root, CertificationName) ?? (int)PlanModelCertification.Development));

    private static PlanGoldenVector[]? ReadGolden(JsonElement root)
    {
        if (!root.TryGetProperty(GoldenName, out var array) || array.ValueKind != JsonValueKind.Array)
            return null;

        var result = new PlanGoldenVector[array.GetArrayLength()];
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                result[index++] = default;
                continue;
            }

            result[index++] = new PlanGoldenVector(
                GetFloatArray(element, FeaturesName) ?? [],
                GetByteArray(element, MaskName) ?? [],
                GetFloat(element, ExpectedName) ?? 0f,
                GetGoldenKind(element, KindName));
        }

        return result;
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
            writer.WriteNull(name);
        else
            writer.WriteString(name, value);
    }

    private static void WriteFinite(Utf8JsonWriter writer, string name, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentException(
                $"the plan model bundle field '{name}' is {Describe(value)}; non-finite values never enter an artifact",
                nameof(name));
        writer.WriteNumber(name, value);
    }

    private static void WriteFloatArray(Utf8JsonWriter writer, string name, IReadOnlyList<float>? values, bool allowNonFinite)
    {
        writer.WritePropertyName(name);
        if (values is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (!allowNonFinite && !float.IsFinite(value))
                throw new ArgumentException(
                    $"the plan model bundle field '{name}' has a {Describe(value)} at index {index}; " +
                    "non-finite values never enter an artifact",
                    nameof(name));
            writer.WriteNumberValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteByteArray(Utf8JsonWriter writer, string name, IReadOnlyList<byte>? values)
    {
        // **base64 字符串**，不是数字数组：这是历史上 `JsonSerializer` 对 `byte[]` 的默认写法，
        // 包资源与 `artifacts/planner/` 里的产物都已经是这个形状。换成数组就是换 schema。
        if (values is null)
        {
            writer.WriteNull(name);
            return;
        }

        var bytes = new byte[values.Count];
        for (var index = 0; index < bytes.Length; index++)
            bytes[index] = values[index];
        writer.WriteString(name, Convert.ToBase64String(bytes));
    }

    private static string Describe(float value) => float.IsNaN(value) ? "NaN"
        : float.IsPositiveInfinity(value) ? "+Infinity"
        : "-Infinity";

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static int? GetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out var value)
            ? value
            : null;

    private static long? GetLong(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt64(out var value)
            ? value
            : null;

    private static bool? GetBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? element.GetBoolean()
            : null;

    private static float? GetFloat(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetSingle(out var value)
            ? value
            : null;

    private static PlanActivation GetEnum(JsonElement root, string name) =>
        GetInt(root, name) is { } raw ? (PlanActivation)unchecked((byte)raw) : PlanActivation.Relu;

    private static PlanGoldenVectorKind GetGoldenKind(JsonElement root, string name) =>
        GetInt(root, name) is { } raw ? (PlanGoldenVectorKind)unchecked((byte)raw) : PlanGoldenVectorKind.Sample;

    private static float[]? GetFloatArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
            return null;

        var result = new float[array.GetArrayLength()];
        var index = 0;
        foreach (var element in array.EnumerateArray())
            result[index++] = element.ValueKind == JsonValueKind.Number && element.TryGetSingle(out var value) ? value : 0f;
        return result;
    }

    private static byte[]? GetByteArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
            return null;

        var text = element.GetString();
        if (string.IsNullOrEmpty(text))
            return [];

        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            // 形状错留给装载器报（"9 字节掩码"那条），这里不替它编理由。
            return null;
        }
    }
}
