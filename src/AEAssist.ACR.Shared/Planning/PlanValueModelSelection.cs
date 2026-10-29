namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一个候选估值器在训练集与 validation 集上的误差读数。**
///
/// <para>
/// 存在的理由：`PlanDatasetSplit` 早就把数据分成了 train / validation / sealed 三桶，
/// 但**没有任何一处代码读过 validation 桶去做决定**——分桶成了一个只用来数条数的读数。
/// "分出来了"与"用来做过一次决定"是两件事，前者可以靠一个 `foreach` 冒充后者。
/// 这个类型承载后者需要的那对数：同一个模型在两个互不重叠的集合上的误差。
/// </para>
/// <para>
/// `TrainError` 只用于**说明**，不参与选择：在训练集上挑模型等于让模型自己批改自己。
/// `NaN` 表示该集合里没有可用标签（全 NaN 或为空），不是"误差为零"。
/// </para>
/// </summary>
public readonly record struct PlanValueModelReading(string Name, float TrainError, float ValidationError)
{
    /// <summary>**这一行有没有资格参与选择**：validation 误差必须是可读的实数。</summary>
    public bool IsSelectable => !float.IsNaN(ValidationError);

    /// <summary>**训练误差与验证误差的差**：正值说明在训练集上更好看，即过拟合的方向。</summary>
    public float GeneralizationGap => float.IsNaN(TrainError) || float.IsNaN(ValidationError)
        ? float.NaN
        : ValidationError - TrainError;

    /// <summary>读数的一句话形式，供 CLI 与测试共用，避免两处各拼一遍。</summary>
    public string Describe()
    {
        var train = float.IsNaN(TrainError) ? "NaN" : TrainError.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        var validation = float.IsNaN(ValidationError)
            ? "NaN"
            : ValidationError.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        return $"{Name}:train={train},validation={validation}";
    }
}

/// <summary>
/// **用 validation 集在候选估值器之间挑一个。**
///
/// <para>
/// 候选按<b>从简到繁</b>排列，平局取<b>下标最小</b>的那个。这条规则不是风格问题：
/// "不用模型"必须排在第一个，于是"线性模型要胜出就得在 validation 上**严格**更好"，
/// 而不是"只要不更差就换上去"。反过来的排序会让一个毫无用处的模型凭一次浮点抖动上位。
/// </para>
/// <para>
/// 这里刻意**不做**任何"挑不到就退回默认"的兜底：挑不到（全部 `NaN`）就抛，
/// 因为那种情况意味着拆分或标签出了问题，静默退回会把一个坏数据集变成一条绿色读数。
/// </para>
/// </summary>
public static class PlanValueModelSelection
{
    /// <summary>**盲搜**（估值恒等于零）这个候选的名字，也是排序里的第一个。</summary>
    public const string BlindName = "blind";

    /// <summary>**在训练集上拟合出来的线性估值**这个候选的名字。</summary>
    public const string LinearName = "linear";

    /// <summary>
    /// **线性模型在一个样本集上的均方误差。**
    /// 标签为 `NaN` 的行跳过（那个样本没有真值，不是误差为零）；一行可用的都没有则返回 `NaN`。
    /// </summary>
    public static float MeanSquaredError(
        PlanLinearValue model,
        ReadOnlySpan<float[]> features,
        ReadOnlySpan<float> targets)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (features.Length != targets.Length)
            throw new ArgumentOutOfRangeException(nameof(targets), targets.Length, "features and targets must be the same length");

        var total = 0.0;
        var used = 0;
        for (var index = 0; index < features.Length; index++)
        {
            var target = targets[index];
            if (float.IsNaN(target))
                continue;
            var predicted = model.ValueOf(features[index]);
            var error = predicted - target;
            total += error * error;
            used++;
        }

        return used == 0 ? float.NaN : (float)(total / used);
    }

    /// <summary>
    /// **"不用模型"这个候选在一个样本集上的均方误差**：预测恒为 0，于是误差就是
    /// `target²` 的均值。它必须由同一个函数算出来，否则"线性赢了多少"是两个口径相减。
    /// </summary>
    public static float BlindMeanSquaredError(ReadOnlySpan<float> targets)
    {
        var total = 0.0;
        var used = 0;
        for (var index = 0; index < targets.Length; index++)
        {
            var target = targets[index];
            if (float.IsNaN(target))
                continue;
            total += (double)target * target;
            used++;
        }

        return used == 0 ? float.NaN : (float)(total / used);
    }

    /// <summary>
    /// **被选中的那个候选给出的估值**：`blind` 恒 0，`linear` 走模型自己的权重。
    ///
    /// <para>
    /// 这个函数存在的理由是一个**分支死角**：把选择写进 CLI 的局部函数
    /// （`usesValue ? linearValue.ValueOf(s, h) : 0f`）时，`blind` 那一支在真实运行里
    /// 永远走不到——实测盲搜的 validation 误差是线性模型的 29 倍
    /// （`443760.0000` vs `15195.4346`），所以选择永远落在 `linear` 上。
    /// 于是"选了 blind 就用 0"这条路径**一次都没有被执行过**，
    /// 它只是看起来在那里。把这一分支挪进这里，两侧都可以由单元测试直接走到。
    /// </para>
    /// </summary>
    public static float ValueOf(PlanValueModelReading chosen, PlanLinearValue linear, ReadOnlySpan<float> features)
    {
        ArgumentNullException.ThrowIfNull(linear);
        return chosen.Name == BlindName ? 0f : linear.ValueOf(features);
    }

    /// <summary>
    /// **按 validation 误差挑出下标**。`NaN` 永远不赢（当作正无穷），平局取下标最小者。
    /// 全部不可选时抛 <see cref="ArgumentException"/>——见类注释里"不做兜底"的理由。
    /// </summary>
    public static int ChooseByValidation(ReadOnlySpan<PlanValueModelReading> readings)
    {
        if (readings.Length == 0)
            throw new ArgumentException("at least one candidate is required", nameof(readings));

        var chosen = -1;
        var best = float.PositiveInfinity;
        for (var index = 0; index < readings.Length; index++)
        {
            var error = readings[index].ValidationError;
            if (float.IsNaN(error))
                continue;

            // 严格小于：平局保留先出现的那个，于是"从简到繁"的排序决定平局归属。
            if (error < best)
            {
                best = error;
                chosen = index;
            }
        }

        if (chosen < 0)
            throw new ArgumentException("no candidate has a usable validation error", nameof(readings));

        return chosen;
    }
}
