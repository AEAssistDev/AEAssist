namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一份通过了全部拒载判据的模型**：可直接估值，且构造它的唯一途径是
/// <see cref="PlanModelBundleLoader.Load"/>。
///
/// <para>
/// 契约 §7.3："初始化只做必要的格式、维度、版本/特征、hash 和有限值检查。……
/// 统一预期为'报错，ACR 不启动'。不为每种错误设计恢复分支。"
/// </para>
/// <para>
/// <b>为什么单独一个类型，而不是让 `PlanModelBundle` 带一个 `IsValid` 属性。</b>
/// 后者在类型系统里不成立：任何拿到 bundle 的代码仍然可以调它的前向。分出一个类型之后，
/// "能估值"这件事在**编译期**就等于"它已经过了装载"，而不是靠调用方记得先检查。
/// 本仓已经在这上面错过一次（<c>PlanAdvantageDataset</c> 的构造器曾是 public，
/// 于是"装载只有一个入口"只是文档里的意图）。
/// </para>
/// <para>
/// **它是不可变的**：所有字段在装载时定下来，前向不分配（<see cref="PlanMlp"/> 持有 scratch）。
/// </para>
/// </summary>
public sealed class LoadedPlanModel
{
    /// <summary>**私有**：唯一入口是 <see cref="PlanModelBundleLoader.Load"/>。</summary>
    private LoadedPlanModel(PlanModelBundle bundle, PlanMlp mlp)
    {
        Bundle = bundle;
        Mlp = mlp;
    }

    /// <summary>装载它的那份产物（保留以便追溯与再哈希）。</summary>
    public PlanModelBundle Bundle { get; }

    /// <summary>实例化的网络。</summary>
    public PlanMlp Mlp { get; }

    /// <summary>内容哈希（来自产物）。</summary>
    public string Hash => Bundle.Hash;

    /// <summary>隐层宽度。</summary>
    public int HiddenCount => Bundle.HiddenCount;

    /// <summary>允许的原始特征下界。</summary>
    public float InputLowerBound => Bundle.InputLowerBound;

    /// <summary>允许的原始特征上界。</summary>
    public float InputUpperBound => Bundle.InputUpperBound;

    /// <summary>
    /// 估值：先查界、再归一、再前向。**任何一步不合格都抛**，不返回 0。
    ///
    /// <para>
    /// 超界之所以要抛而不是裁剪：把超界输入悄悄夹到边界上，会让"模型没见过这种输入"
    /// 完全消失，而输出看起来仍然合理。
    /// </para>
    /// </summary>
    /// <exception cref="InvalidDataException">输入宽不符、超界或非有限。</exception>
    public float Evaluate(ReadOnlySpan<float> features)
    {
        if (features.Length != PlanFeatures.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(features), features.Length, $"a feature row is exactly {PlanFeatures.Count} wide");
        }

        for (var index = 0; index < features.Length; index++)
        {
            var value = features[index];
            if (!float.IsFinite(value))
                throw new InvalidDataException($"Model input rejected: feature {index} is not finite ({value:R}).");
            if (value < InputLowerBound || value > InputUpperBound)
            {
                throw new InvalidDataException(
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"Model input rejected: feature {index} = {value:R} is outside the declared range [{InputLowerBound:R}, {InputUpperBound:R}]."));
            }
        }

        var row = new float[PlanFeatures.Count];
        features.CopyTo(row);
        Bundle.Normalization.Apply(row);
        return Mlp.Forward(row);
    }

    /// <summary>从产物装载（把构造权留给 loader）。</summary>
    internal static LoadedPlanModel Create(PlanModelBundle bundle, PlanMlp mlp) => new(bundle, mlp);
}
