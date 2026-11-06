namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **一份通过了全部拒载判据的模型**：可直接估值，且构造它的唯一途径是
/// <see cref="PlanModelBundleLoader.Load"/>。
///
/// <para>
/// 契约要求："初始化只做必要的格式、维度、版本/特征、hash 和有限值检查。……
/// 统一预期为'报错，ACR 不启动'。不为每种错误设计恢复分支。"
/// </para>
/// <para>
/// <b>为什么单独一个类型，而不是让 `PlanModelBundle` 带一个 `IsValid` 属性。</b>
/// 后者在类型系统里不成立：任何拿到 bundle 的代码仍然可以调它的前向。分出一个类型之后，
/// "能估值"这件事在**编译期**就等于"它已经过了装载"，而不是靠调用方记得先检查。
/// 依赖调用方记得先检查会被绕过：<c>PlanAdvantageDataset</c> 的构造器为 public 时，
/// "装载只有一个入口"只是文档里的意图。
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
    /// <para>
    /// <b>战斗状态不能直接调这一个。</b>特征是"这一帧看到的世界"，而战斗里合法出现的组合
    /// 远超训练集见过的那些：训练集的 `InputUpperBound` 是**训练行的最大值**，
    /// 一场里出现一个没见过的增益条数或量谱读数就会越界。越界抛异常是对的判据，
    /// 但把它当成"这一帧的出招选择"就等于让 ACR 在第一次遇到新情况时停下。
    /// 战斗路径用 <see cref="TryEvaluate"/>。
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

        GuardRange(features);

        var row = new float[PlanFeatures.Count];
        features.CopyTo(row);
        Bundle.Normalization.Apply(row);
        return Mlp.Forward(row);
    }

    /// <summary>
    /// 查界：非有限或越界都抛。"什么算合格输入"**只有这一处定义**——
    /// <see cref="TryEvaluate"/> 复用同一段循环，只是把"抛"换成"返回 false"。
    /// 分成两份查界代码时，改了一侧就会让校验与战斗对同一行特征给出不同结论。
    /// </summary>
    private void GuardRange(ReadOnlySpan<float> features)
    {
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
    }

    /// <summary>
    /// <b>战斗路径用的估值</b>：越界或非有限时返回 <c>false</c>，由调用方决定退到哪一支。
    ///
    /// <para>
    /// 与 <see cref="Evaluate"/> 的区别只在<b>失败怎么表达</b>，判据本身一个字没松：
    /// 同一个越界、同一个非有限、同一段查界循环。<see cref="Evaluate"/> 抛是因为它在
    /// "校验产物"的语境里用（装载、黄金向量、诊断），那里崩掉正是想要的；
    /// 这里返回 false，因为它在"这一帧该做什么"的语境里用，而那里没有"停下"这个选项。
    /// </para>
    /// <para>
    /// <paramref name="scratch"/> 由调用方提供（至少 <see cref="PlanFeatures.Count"/> 宽）。
    /// 本类型是<b>不可变</b>的（见类型注释），不持有任何可写缓冲；而这条路径每帧被问上千次，
    /// 每次新开一个行数组会把"估值"变成分配热点。缓冲的所有权因此归调用方。
    /// </para>
    /// </summary>
    /// <param name="features">一行原始特征（未归一）。</param>
    /// <param name="scratch">归一化用的临时行，长度须为 <see cref="PlanFeatures.Count"/>。</param>
    /// <param name="value">成功时为估值；失败时不写。</param>
    public bool TryEvaluate(ReadOnlySpan<float> features, Span<float> scratch, out float value)
    {
        value = 0f;
        if (features.Length != PlanFeatures.Count || scratch.Length < PlanFeatures.Count)
            return false;
        for (var index = 0; index < features.Length; index++)
        {
            var raw = features[index];
            if (!float.IsFinite(raw))
                return false;
            if (raw < InputLowerBound || raw > InputUpperBound)
                return false;
        }

        var row = scratch[..PlanFeatures.Count];
        features.CopyTo(row);
        Bundle.Normalization.Apply(row);
        value = Mlp.Forward(row);
        return true;
    }

    /// <summary>从产物装载（把构造权留给 loader）。</summary>
    internal static LoadedPlanModel Create(PlanModelBundle bundle, PlanMlp mlp) => new(bundle, mlp);
}
