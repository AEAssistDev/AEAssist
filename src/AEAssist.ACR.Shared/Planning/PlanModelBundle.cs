namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **冻结的模型 bundle 的原始载体**：一次导出把「权重 + 特征表版本 + 归一统计 + 出处 +
/// 黄金向量 + 计算预算」绑在一起。
///
/// <para>
/// 契约 §7.3 的清单在这里逐条落地：网络拓扑/激活（<see cref="HiddenCount"/> /
/// <see cref="Activation"/>）、每个 tensor 的 shape（由 <see cref="PlanMlp.WeightCountFor"/>
/// 唯一决定，不需要逐 tensor 存）、输入上下界（<see cref="InputLowerBound"/> /
/// <see cref="InputUpperBound"/>）、标签/损失单位（<see cref="LabelUnit"/>）、
/// 计算时钟/节点预算方案（<see cref="ComputeBudgetMicroseconds"/> / <see cref="NodeBudget"/>）、
/// 动作表域（<see cref="FactsHash"/> / <see cref="MechanicsHash"/>）、
/// 编译来源与 dirty 快照标识（<see cref="Source"/> / <see cref="DirtySnapshot"/>）。
/// </para>
/// <para>
/// <b>这个类型是"一份文件被读进来的样子"，不是"一个能用的模型"。</b>
/// 它不校验任何数据——那件事**只**由 <see cref="PlanModelBundleLoader"/> 做，
/// 唯一的产物是 <see cref="LoadedPlanModel"/>。
/// </para>
/// <para>
/// 为什么不在构造期校验：校验写两遍就会有两套口径。我第一版把形状/有限性/版本都放在构造里，
/// 于是装载器里对应的分支**永远不会被执行**——它们看起来像检查，实际是装饰。
/// 本仓对这件事有明确态度：一条从不执行的判据不是判据。所以口径收敛到一处，
/// 构造器只保存，装载器只判定。
/// </para>
/// <para>
/// **它自己不读墙钟、不读文件系统**：<see cref="CreatedUtc"/> 只是元数据。
/// 内容哈希只取决于内容（<see cref="ToCanonicalString"/>），于是"同一份模型两次导出
/// 得到同一个哈希"可以在测试里钉住。
/// </para>
/// </summary>
public sealed class PlanModelBundle
{
    /// <summary>bundle 的语义版本。字段含义变化时加一。</summary>
    public const int CurrentVersion = 1;

    /// <summary>默认的黄金向量数值容差（绝对值）。</summary>
    public const float DefaultGoldenTolerance = 1e-4f;

    /// <summary>按字段原样构造。**不做任何数据校验**（见类注释）。</summary>
    /// <param name="version">产物版本。</param>
    /// <param name="createdUtc">导出时刻（ISO-8601，UTC）。只做追溯。</param>
    /// <param name="source">产出它的命令或实验标识。</param>
    /// <param name="dirtySnapshot">导出时工作区是否有未提交改动。进哈希。</param>
    /// <param name="hiddenCount">隐层宽度。</param>
    /// <param name="activation">隐层激活。</param>
    /// <param name="weights">规范顺序的权重。</param>
    /// <param name="normalization">归一统计（只用 train 算的那份）。</param>
    /// <param name="inputLowerBound">允许的原始特征下界。</param>
    /// <param name="inputUpperBound">允许的原始特征上界。</param>
    /// <param name="labelUnit">标签/损失单位。</param>
    /// <param name="computeBudgetMicroseconds">导出时使用的计算时钟预算（微秒）。</param>
    /// <param name="nodeBudget">导出时使用的节点预算。</param>
    /// <param name="factsHash">事实表哈希。</param>
    /// <param name="mechanicsHash">机制哈希。</param>
    /// <param name="goldenTolerance">导出时使用的容差（**只做追溯**；装载用环境声明的那个）。</param>
    /// <param name="golden">黄金向量。</param>
    /// <param name="certification">
    /// 这份产物被允许用在哪里（见 <see cref="PlanModelCertification"/>）。
    /// 默认 <see cref="PlanModelCertification.Development"/>：**没显式声明认证过的都是 dev**，
    /// 因为"忘了写"导致的错误方向应该是"少用"，不是"用错了还以为认证过"。
    /// </param>
    public PlanModelBundle(
        int version,
        string? createdUtc,
        string? source,
        bool dirtySnapshot,
        int hiddenCount,
        PlanActivation activation,
        IReadOnlyList<float>? weights,
        PlanFeatureNormalization normalization,
        float inputLowerBound,
        float inputUpperBound,
        string? labelUnit,
        long computeBudgetMicroseconds,
        int nodeBudget,
        string? factsHash,
        string? mechanicsHash,
        float goldenTolerance,
        IReadOnlyList<PlanGoldenVector>? golden,
        PlanModelCertification certification = PlanModelCertification.Development)
    {
        Version = version;
        CreatedUtc = createdUtc;
        Source = source;
        DirtySnapshot = dirtySnapshot;
        HiddenCount = hiddenCount;
        Activation = activation;
        Weights = weights;
        Normalization = normalization;
        InputLowerBound = inputLowerBound;
        InputUpperBound = inputUpperBound;
        LabelUnit = labelUnit;
        ComputeBudgetMicroseconds = computeBudgetMicroseconds;
        NodeBudget = nodeBudget;
        FactsHash = factsHash;
        MechanicsHash = mechanicsHash;
        GoldenTolerance = goldenTolerance;
        Golden = golden;
        Certification = certification;
    }

    /// <summary>
    /// 这份产物被允许用在哪里。**进哈希**：改了声明就是另一份产物，
    /// 否则"把 dev 标成 certified"会是一次不留痕迹的改动。
    /// </summary>
    public PlanModelCertification Certification { get; }

    /// <summary>bundle 的语义版本。</summary>
    public int Version { get; }

    /// <summary>导出时刻（ISO 8601，UTC）。只做追溯，不进哈希。</summary>
    public string? CreatedUtc { get; }

    /// <summary>产出它的命令或实验标识。</summary>
    public string? Source { get; }

    /// <summary>导出时工作区是否有未提交改动。**进哈希**：一份 dirty 快照不该被当成可复现。</summary>
    public bool DirtySnapshot { get; }

    /// <summary>隐层宽度。</summary>
    public int HiddenCount { get; }

    /// <summary>隐层激活。</summary>
    public PlanActivation Activation { get; }

    /// <summary>规范顺序的权重（未校验）。</summary>
    public IReadOnlyList<float>? Weights { get; }

    /// <summary>归一统计（未校验）。</summary>
    public PlanFeatureNormalization Normalization { get; }

    /// <summary>允许的原始特征下界（超界即拒载输入，不静默裁剪）。</summary>
    public float InputLowerBound { get; }

    /// <summary>允许的原始特征上界。</summary>
    public float InputUpperBound { get; }

    /// <summary>标签/损失单位（例如 <c>potency</c>）。</summary>
    public string? LabelUnit { get; }

    /// <summary>导出时使用的计算时钟预算（微秒）。0 表示没有预算。</summary>
    public long ComputeBudgetMicroseconds { get; }

    /// <summary>导出时使用的节点预算。</summary>
    public int NodeBudget { get; }

    /// <summary>事实表哈希（64 位小写十六进制）。</summary>
    public string? FactsHash { get; }

    /// <summary>机制哈希（64 位小写十六进制）。</summary>
    public string? MechanicsHash { get; }

    /// <summary>导出时使用的黄金向量容差。**只做追溯**——装载用 <see cref="PlanModelLoadEnvironment.GoldenTolerance"/>。</summary>
    public float GoldenTolerance { get; }

    /// <summary>黄金向量（未校验）。</summary>
    public IReadOnlyList<PlanGoldenVector>? Golden { get; }

    /// <summary>
    /// 内容哈希：规范串的 SHA-256。**不含 <see cref="CreatedUtc"/>**（导出时刻不是内容）。
    ///
    /// <para>
    /// 它在数据不合法时也照样算得出来——这是刻意的：装载器需要一条**稳定**的标识
    /// 去填拒绝理由（"这份文件的哈希是 X"），而不是在报错路径上再抛一次。
    /// </para>
    /// </summary>
    public string Hash => Convert.ToHexStringLower(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ToCanonicalString())));

    /// <summary>
    /// 规范串：内容哈希的输入。字段顺序固定、浮点走 IEEE 位模式，且**显式列出每一个字段**
    /// （漏一个字段的后果是"改了它但哈希不变"，而那正是拒载机制失效的形态）。
    /// </summary>
    public string ToCanonicalString()
    {
        var builder = new System.Text.StringBuilder();
        builder.Append("plan-model-v").Append(Version.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("source=").Append(Source ?? "<null>").Append(";dirty=").Append(DirtySnapshot ? '1' : '0').Append('\n');
        builder.Append("hidden=").Append(HiddenCount.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("activation=").Append((byte)Activation).Append('\n');
        builder.Append("features=").Append(PlanFeatures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("weights=").Append(HashOf(Weights)).Append('\n');
        builder.Append("mean=").Append(HashOfArray(Normalization.Mean)).Append('\n');
        builder.Append("scale=").Append(HashOfArray(Normalization.Scale)).Append('\n');
        builder.Append("bounds=").Append(Format(InputLowerBound)).Append(',').Append(Format(InputUpperBound)).Append('\n');
        builder.Append("label=").Append(LabelUnit ?? "<null>").Append('\n');
        builder.Append("budget=")
            .Append(ComputeBudgetMicroseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
            .Append(NodeBudget.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("facts=").Append(FactsHash ?? "<null>").Append(";mechanics=").Append(MechanicsHash ?? "<null>").Append('\n');
        // 认证等级进哈希：把 dev 标成 certified 必须改变产物身份，否则那会是一次
        // "改了声明但哈希不变"的改动——正是拒载机制最该覆盖的形态。
        builder.Append("certification=").Append((byte)Certification).Append('\n');
        builder.Append("goldenTolerance=").Append(Format(GoldenTolerance)).Append('\n');
        for (var index = 0; index < (Golden?.Count ?? 0); index++)
        {
            var vector = Golden![index];
            builder.Append("golden").Append(index.ToString(System.Globalization.CultureInfo.InvariantCulture))
                // 拓扑/激活那一档若属于未知值，也要在串里显式出现，不能因为"读不出来"就省略。
                .Append(":kind=").Append((byte)vector.Kind)
                .Append(";features=").Append(HashOfArray(vector.Features))
                .Append(";mask=").Append(vector.Mask is null ? "<null>" : Convert.ToHexStringLower(vector.Mask))
                .Append(";expected=").Append(Format(vector.Expected))
                .Append('\n');
        }

        return builder.ToString();
    }

    // 数组形态的哈希入口（均值/尺度/黄金向量特征都是 `float[]`）。
    private static string HashOfArray(float[]? values) =>
        values is null ? "<null>" : PlannerArtifactHeader.HashOfFloats(values);

    // 权重是 `IReadOnlyList`（拆分/切片都可能给出非数组实现），哈希前先摊平。
    private static string HashOf(IReadOnlyList<float>? values)
    {
        if (values is null)
            return "<null>";
        var flat = new float[values.Count];
        for (var index = 0; index < flat.Length; index++)
            flat[index] = values[index];
        return PlannerArtifactHeader.HashOfFloats(flat);
    }

    // 浮点的规范文本：`R` 在 .NET Core 3.0+ 是往返稳定的。
    private static string Format(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
}
