using System.Text.Json;
using System.Text.Json.Serialization;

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
/// <b>为什么不用二进制</b>：产物是要进代码评审的（权重、黄金向量、出处都要能被 diff）。
/// JSON 的浮点用 <c>"R"</c> 往返格式，所以"读回来逐位相同"是可以钉住的；
/// 而 <see cref="JsonSerializer"/> 默认**拒绝**写 NaN/Infinity，这恰好与
/// "非有限值不许进产物"同向——坏数据连落盘都做不到，不必等到装载期。
/// </para>
/// <para>
/// **不读文件系统以外的东西**：<see cref="Save"/> / <see cref="LoadFile"/> 只碰一个路径，
/// 不做目录发现、不做回退查找。包内嵌一个冻结模型（契约 §7.3 末段），
/// 而"运行时不读任意权重文件"这条由**调用方**保证——本类型不为此增加能力。
/// </para>
/// </summary>
public static class PlanModelBundleSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        // 落盘要能被 diff 阅读，且不能因为"某个字段恰好是默认值"就被省略——
        // 省略一个字段会让"它到底是 0 还是没写"变成两义。
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    /// <summary>序列化成 JSON 文本。</summary>
    /// <exception cref="InvalidOperationException">含 NaN/Infinity（BCL 拒绝写）。</exception>
    public static string ToJson(PlanModelBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return JsonSerializer.Serialize(Dto.From(bundle), Options);
    }

    /// <summary>
    /// 从 JSON 读回产物。**只做反序列化**：形状/有限性/环境/黄金向量的判定全在装载器里。
    /// </summary>
    /// <exception cref="InvalidDataException">文本不是一份可解析的产物。</exception>
    public static PlanModelBundle FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        Dto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The plan model bundle is not readable JSON: " + exception.Message, exception);
        }

        if (dto is null)
            throw new InvalidDataException("The plan model bundle JSON is empty.");
        return dto.ToBundle();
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

    /// <summary>
    /// 线上格式：字段名与 <see cref="PlanModelBundle"/> 一一对应，但**全部可空**——
    /// 让"字段缺失"由装载器报成一条可读的拒绝，而不是在反序列化时炸出一个
    /// 与判据无关的异常。
    /// </summary>
    private sealed class Dto
    {
        public int Version { get; set; }

        public string? CreatedUtc { get; set; }

        public string? Source { get; set; }

        public bool DirtySnapshot { get; set; }

        public int HiddenCount { get; set; }

        public byte Activation { get; set; }

        public float[]? Weights { get; set; }

        public float[]? NormalizationMean { get; set; }

        public float[]? NormalizationScale { get; set; }

        public float InputLowerBound { get; set; }

        public float InputUpperBound { get; set; }

        public string? LabelUnit { get; set; }

        public long ComputeBudgetMicroseconds { get; set; }

        public int NodeBudget { get; set; }

        public string? FactsHash { get; set; }

        public string? MechanicsHash { get; set; }

        public float GoldenTolerance { get; set; }

        public GoldenDto[]? Golden { get; set; }

        public static Dto From(PlanModelBundle bundle) => new()
        {
            Version = bundle.Version,
            CreatedUtc = bundle.CreatedUtc,
            Source = bundle.Source,
            DirtySnapshot = bundle.DirtySnapshot,
            HiddenCount = bundle.HiddenCount,
            Activation = (byte)bundle.Activation,
            Weights = ToArray(bundle.Weights),
            NormalizationMean = bundle.Normalization.Mean,
            NormalizationScale = bundle.Normalization.Scale,
            InputLowerBound = bundle.InputLowerBound,
            InputUpperBound = bundle.InputUpperBound,
            LabelUnit = bundle.LabelUnit,
            ComputeBudgetMicroseconds = bundle.ComputeBudgetMicroseconds,
            NodeBudget = bundle.NodeBudget,
            FactsHash = bundle.FactsHash,
            MechanicsHash = bundle.MechanicsHash,
            GoldenTolerance = bundle.GoldenTolerance,
            Golden = ToGolden(bundle.Golden)
        };

        public PlanModelBundle ToBundle() => new(
            Version,
            CreatedUtc,
            Source,
            DirtySnapshot,
            HiddenCount,
            (PlanActivation)Activation,
            Weights,
            new PlanFeatureNormalization(NormalizationMean!, NormalizationScale!),
            InputLowerBound,
            InputUpperBound,
            LabelUnit,
            ComputeBudgetMicroseconds,
            NodeBudget,
            FactsHash,
            MechanicsHash,
            GoldenTolerance,
            ToVectors(Golden));

        private static float[]? ToArray(IReadOnlyList<float>? values)
        {
            if (values is null)
                return null;
            var array = new float[values.Count];
            for (var index = 0; index < array.Length; index++)
                array[index] = values[index];
            return array;
        }

        private static GoldenDto[]? ToGolden(IReadOnlyList<PlanGoldenVector>? vectors)
        {
            if (vectors is null)
                return null;
            var array = new GoldenDto[vectors.Count];
            for (var index = 0; index < array.Length; index++)
            {
                var vector = vectors[index];
                array[index] = new GoldenDto
                {
                    Features = vector.Features,
                    Mask = vector.Mask,
                    Expected = vector.Expected,
                    Kind = (byte)vector.Kind
                };
            }

            return array;
        }

        private static PlanGoldenVector[]? ToVectors(GoldenDto[]? vectors)
        {
            if (vectors is null)
                return null;
            var array = new PlanGoldenVector[vectors.Length];
            for (var index = 0; index < array.Length; index++)
            {
                var vector = vectors[index];
                array[index] = new PlanGoldenVector(
                    vector.Features!,
                    vector.Mask!,
                    vector.Expected,
                    (PlanGoldenVectorKind)vector.Kind);
            }

            return array;
        }
    }

    /// <summary>黄金向量的线上形状。</summary>
    private sealed class GoldenDto
    {
        public float[]? Features { get; set; }

        public byte[]? Mask { get; set; }

        public float Expected { get; set; }

        public byte Kind { get; set; }
    }
}
