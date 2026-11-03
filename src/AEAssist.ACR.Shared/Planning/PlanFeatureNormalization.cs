namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **归一化统计**：每列的均值与尺度，口径必须是"只用训练集算出来"。
///
/// <para>
/// 契约 §7.2 第一条："所有归一统计只用 train。"这条要求有一个容易被绕过的形态——
/// 把归一化写进前向、由调用方自己传均值，于是"这份统计是不是只用 train 算的"就
/// 无从检查。本类型把统计**进产物**，并在加载时逐列校验：均值有限、尺度为正。
/// </para>
/// <para>
/// <b>为什么尺度不能为 0。</b> 尺度为 0 的列会让 <c>(x − mean) / scale</c> 变成
/// 无穷或 NaN。第一层矩阵乘法会把它放大到整行，症状是"模型输出恒为 NaN"——
/// 而那一刻没有人会想到问题出在第 17 列的训练集方差恰好为 0（那在"这一列全是同一个值"
/// 时非常正常，例如一个从来没用过的量谱槽）。
/// </para>
/// </summary>
/// <param name="Mean">每列均值（长度 = 特征宽）。</param>
/// <param name="Scale">每列尺度（长度 = 特征宽，必须严格为正且有限）。</param>
public readonly record struct PlanFeatureNormalization(float[] Mean, float[] Scale)
{
    /// <summary>归一化之后允许的 z 上界（对称）。</summary>
    /// <remarks>
    /// <para>
    /// <b>为什么归一化要带一个上界。</b> `(x − mean) / scale` 在训练集里是好定义的，
    /// 在**生产**里不是：训练集只覆盖它见过的那些状态，第 2 列（GCD 时长）在训练集里
    /// 恒为 2500（`scale = 1`），而真机换一把速度不同的武器就是 2100 —— z = −400。
    /// 实测（2026-11-03，seeds 10000–10004，同一份产物）逐列探针在 390 万行上
    /// 查出 20 多列超过 |z| = 8，最高 400；把 z 夹到 1 之后端到端贡献从 77 684
    /// 回到 **106 926**（闭式基线 121 400），GCD 从 135 回到 239。
    /// </para>
    /// <para>
    /// <b>为什么这是契约而不是补丁。</b> 夹的是**输入**，两侧共用这一个 <see cref="Apply"/>：
    /// 训练时把训练集本身也夹一遍，于是"网络见到过的输入范围"与"生产能送进来的输入范围"
    /// 逐位相同。若只在推理侧夹，就是又一条"训练和考核不是同一个量"（第 82 条）。
    /// </para>
    /// <para>
    /// <b>为什么取 4。</b> 四档扫描（0/1/2/4）里 1 与 4 的端到端最接近，而 4 保留了
    /// 3 个标准差的可用信息量；取 1 会把 87 % 的行压成同一个值，等于把中间段的信息
    /// 也扔掉。上界是判据的一部分——改它等于换一份模型，旧产物必须重训。
    /// </para>
    /// </remarks>
    public const float MaximumAbsoluteZ = 4f;

    /// <summary>不做归一化（均值 0、尺度 1）。用于对账与"没训练归一"的夹具。</summary>
    public static PlanFeatureNormalization Identity { get; } =
        new(new float[PlanFeatures.Count], Filled(PlanFeatures.Count));

    /// <summary>把一行原始特征就地归一，并把 z 夹进 ±<see cref="MaximumAbsoluteZ"/>。</summary>
    public void Apply(Span<float> features)
    {
        if (features.Length != PlanFeatures.Count)
            throw new ArgumentOutOfRangeException(nameof(features), features.Length, $"a feature row is exactly {PlanFeatures.Count} wide");
        for (var index = 0; index < features.Length; index++)
        {
            var z = (features[index] - Mean[index]) / Scale[index];
            features[index] = z > MaximumAbsoluteZ ? MaximumAbsoluteZ
                : z < -MaximumAbsoluteZ ? -MaximumAbsoluteZ
                : z;
        }
    }

    /// <summary>校验：长度与有限性。**不修**，只拒。</summary>
    public void Validate()
    {
        if (Mean is null || Mean.Length != PlanFeatures.Count)
            throw new InvalidDataException($"Normalization mean must carry {PlanFeatures.Count} entries.");
        if (Scale is null || Scale.Length != PlanFeatures.Count)
            throw new InvalidDataException($"Normalization scale must carry {PlanFeatures.Count} entries.");
        for (var index = 0; index < PlanFeatures.Count; index++)
        {
            if (!float.IsFinite(Mean[index]))
                throw new InvalidDataException($"Normalization mean {index} is not finite.");
            if (!float.IsFinite(Scale[index]) || Scale[index] <= 0f)
                throw new InvalidDataException($"Normalization scale {index} must be finite and positive, got {Scale[index]}.");
        }
    }

    private static float[] Filled(int count)
    {
        var values = new float[count];
        Array.Fill(values, 1f);
        return values;
    }
}
