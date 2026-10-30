namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **固定拓扑的单隐层 MLP**：<c>y = w₂ · relu(W₁ x + b₁) + b₂</c>，权重按**规范顺序**存成一维数组。
///
/// <para>
/// 契约 §7.3 要求产物带"网络拓扑/激活、每个 tensor 的名称/shape/dtype"。这里的做法是：
/// 拓扑是**常量**（输入宽 = <see cref="PlanFeatures.Count"/>，隐层宽由 bundle 声明，
/// 激活固定 <see cref="PlanActivation.Relu"/>），于是"每个 tensor 的 shape"不需要逐 tensor 存，
/// 它由 <see cref="InputCount"/> / <see cref="HiddenCount"/> 两个整数**唯一决定**。
/// 少存一层元数据就少一处可能对不上的地方。
/// </para>
/// <para>
/// <b>为什么是 MLP 而不是"先用线性"</b>：计划 §7.1 末段的训练任务书点名"两层 64 MLP"。
/// 但同样重要的一点是<b>不要为了显得先进而选它</b>——线性版（<see cref="PlanLinearValue"/>）
/// 仍然在位，两者的验证误差由 <see cref="PlanValueModelSelection"/> 在同一批留出样本上比。
/// 本类型不声称自己更好，它只提供一个**可被拒载、可被逐位复核**的候选。
/// </para>
/// <para>
/// **前向是纯标量循环，不依赖任何数学库**。包必须单 DLL 且在 ALC 里跑，
/// 引入 <c>System.Numerics.Tensors</c> 会让"同一份权重在两个宿主上逐位相同"变成
/// 一个需要额外验证的命题；标量循环的求和顺序由代码固定，跨宿主只有浮点语义差异（
/// 契约 §7.2 明确不承诺不同 CPU/JIT/SIMD 逐位等价，但**承诺同一宿主上可复现**）。
/// </para>
/// </summary>
public sealed class PlanMlp
{
    /// <summary>输入宽度：恒等于特征表宽度。</summary>
    public const int InputCount = PlanFeatures.Count;

    /// <summary>隐层宽度上限（防止一个坏 bundle 让每帧分配几百 KB）。</summary>
    public const int MaxHiddenCount = 256;

    private readonly float[] _hiddenWeights;
    private readonly float[] _hiddenBias;
    private readonly float[] _outputWeights;
    private readonly float _outputBias;
    private readonly float[] _scratch;

    /// <summary>
    /// 用规范顺序的权重构造。<see cref="Weights"/> 的长度必须等于
    /// <see cref="WeightCountFor"/>（隐层宽）。
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">隐层宽越界或激活不认识。</exception>
    /// <exception cref="InvalidDataException">权重条数不符，或含非有限值。</exception>
    public PlanMlp(int hiddenCount, PlanActivation activation, ReadOnlySpan<float> weights)
    {
        if (hiddenCount <= 0 || hiddenCount > MaxHiddenCount)
            throw new ArgumentOutOfRangeException(nameof(hiddenCount), hiddenCount, $"the hidden width must be in 1..{MaxHiddenCount}");
        // 激活在这里先试一次：一个不认识的档要在**构造**时炸，而不是等到某次前向。
        _ = PlanActivations.Describe(activation);
        Activation = activation;

        var expected = WeightCountFor(hiddenCount);
        if (weights.Length != expected)
            throw new InvalidDataException($"The MLP carries {weights.Length} weights, this shape needs {expected}.");
        for (var index = 0; index < weights.Length; index++)
        {
            if (!float.IsFinite(weights[index]))
                throw new InvalidDataException($"MLP weight {index} is not finite.");
        }

        HiddenCount = hiddenCount;
        _hiddenWeights = weights[..(hiddenCount * InputCount)].ToArray();
        _hiddenBias = weights.Slice(hiddenCount * InputCount, hiddenCount).ToArray();
        _outputWeights = weights.Slice(hiddenCount * InputCount + hiddenCount, hiddenCount).ToArray();
        _outputBias = weights[hiddenCount * InputCount + hiddenCount + hiddenCount];
        _scratch = new float[hiddenCount];
    }

    /// <summary>隐层宽度。</summary>
    public int HiddenCount { get; }

    /// <summary>隐层激活。</summary>
    public PlanActivation Activation { get; }

    /// <summary>输入宽度（恒为 <see cref="InputCount"/>）。</summary>
    public int InputWidth => InputCount;

    /// <summary>
    /// 给定隐层宽时权重数组的长度：<c>hidden×input + hidden + hidden + 1</c>。
    /// 规范顺序是「隐层权重行优先、隐层偏置、输出权重、输出偏置」。
    /// </summary>
    public static int WeightCountFor(int hiddenCount) => hiddenCount * InputCount + hiddenCount + hiddenCount + 1;

    /// <summary>
    /// 前向：把一行特征变成一个标量估值。
    ///
    /// <para>
    /// <b>不做归一化</b>：归一统计在 bundle 里，由调用方先作用在特征行上。
    /// 把归一化藏进前向会让"同一个状态在训练与推理上被归一了两次"变得完全看不见。
    /// </para>
    /// </summary>
    public float Forward(ReadOnlySpan<float> features)
    {
        if (features.Length != InputCount)
            throw new ArgumentOutOfRangeException(nameof(features), features.Length, $"a feature row is exactly {InputCount} wide");

        var hidden = _scratch;
        for (var unit = 0; unit < HiddenCount; unit++)
        {
            var sum = _hiddenBias[unit];
            var row = unit * InputCount;
            for (var input = 0; input < InputCount; input++)
                sum += _hiddenWeights[row + input] * features[input];
            hidden[unit] = PlanActivations.Apply(Activation, sum);
        }

        var output = _outputBias;
        for (var unit = 0; unit < HiddenCount; unit++)
            output += _outputWeights[unit] * hidden[unit];
        return output;
    }

    /// <summary>导出规范顺序的权重（用于逐位复核与黄金向量对账）。</summary>
    public float[] ToWeights()
    {
        var weights = new float[WeightCountFor(HiddenCount)];
        _hiddenWeights.CopyTo(weights, 0);
        _hiddenBias.CopyTo(weights, _hiddenWeights.Length);
        _outputWeights.CopyTo(weights, _hiddenWeights.Length + _hiddenBias.Length);
        weights[^1] = _outputBias;
        return weights;
    }
}
