namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **固定拓扑的两隐层 MLP**：<c>y = w₃ · relu(W₂ relu(W₁ x + b₁) + b₂) + b₃</c>，
/// 权重按**规范顺序**存成一维数组。
///
/// <para>
/// 契约 §7.3 要求产物带"网络拓扑/激活、每个 tensor 的名称/shape/dtype"。这里的做法是：
/// 拓扑是**常量**（输入宽 = <see cref="PlanFeatures.Count"/>，隐层宽 <see cref="HiddenCount"/>，
/// 激活固定 <see cref="PlanActivation.Relu"/>），于是"每个 tensor 的 shape"不需要逐 tensor 存，
/// 它由 <see cref="HiddenCount"/> 这一个整数**唯一决定**。
/// 少存一层元数据就少一处可能对不上的地方。
/// </para>
/// <para>
/// <b>为什么两层而不是一层</b>：固定特征<b>两层 64 单元 MLP</b>（输入宽 <see cref="PlanFeatures.Count"/> = 165 维，两隐层宽 64）。
/// 对照臂是 <see cref="PlanLinearValue"/>，两者在同一批留出样本上的验证误差由
/// <see cref="PlanValueModelSelection"/> 比。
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

    /// <summary>
    /// **每个隐层的宽度**。计划 §7.2 第 5 条写死 64：它不是从数据里选的，
    /// 于是"验证误差比线性好多少"不能靠改宽度解释。
    /// </summary>
    public const int HiddenCount = 64;

    /// <summary>层数（两隐层）。写成一常量是为了让循环上界与权重布局共用同一个来源。</summary>
    public const int HiddenLayerCount = 2;

    private readonly float[] _firstWeights;
    private readonly float[] _firstBias;
    private readonly float[] _secondWeights;
    private readonly float[] _secondBias;
    private readonly float[] _outputWeights;
    private readonly float _outputBias;
    private readonly float[] _scratch;
    private readonly float[] _scratchTwo;

    /// <summary>
    /// 用规范顺序的权重构造。<see cref="Weights"/> 的长度必须等于 <see cref="WeightCount"/>。
    /// </summary>
    /// <exception cref="InvalidDataException">权重条数不符，或含非有限值。</exception>
    public PlanMlp(ReadOnlySpan<float> weights)
    {
        if (weights.Length != WeightCount)
            throw new InvalidDataException($"The MLP carries {weights.Length} weights, this shape needs {WeightCount}.");
        for (var index = 0; index < weights.Length; index++)
        {
            if (!float.IsFinite(weights[index]))
                throw new InvalidDataException($"MLP weight {index} is not finite.");
        }

        var cursor = 0;
        _firstWeights = Slice(weights, ref cursor, HiddenCount * InputCount);
        _firstBias = Slice(weights, ref cursor, HiddenCount);
        _secondWeights = Slice(weights, ref cursor, HiddenCount * HiddenCount);
        _secondBias = Slice(weights, ref cursor, HiddenCount);
        _outputWeights = Slice(weights, ref cursor, HiddenCount);
        _outputBias = weights[cursor];
        _scratch = new float[HiddenCount];
        _scratchTwo = new float[HiddenCount];
    }

    /// <summary>
    /// **本 build 的固定激活**。装载器按它拒载，产物也按它声明——两处共用一个来源，
    /// 否则"产物说 tanh、推理按 relu"这种错在两侧都自洽、只在合起来时错。
    /// </summary>
    public const PlanActivation TopologyActivation = PlanActivation.Relu;

    /// <summary>激活（唯一一档，写死在这里供产物与指纹共用）。</summary>
    public PlanActivation Activation => TopologyActivation;

    /// <summary>
    /// **规范顺序**的权重条数：
    /// 由 <c>(HiddenCount, InputCount)</c> 派生，当前输入特征为 165 维，
    /// 权重数为 14 785（HiddenCount=64）：
    /// <c>64×165 + 64 + 64×64 + 64 + 64 + 1 = 14 785</c>。
    /// </summary>
    public static int WeightCount =>
        (HiddenCount * InputCount) + HiddenCount + (HiddenCount * HiddenCount) + HiddenCount + HiddenCount + 1;

    /// <summary>
    /// 前向：把一行（已归一化的）特征变成一个标量估值。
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

        var first = _scratch;
        for (var unit = 0; unit < HiddenCount; unit++)
        {
            var sum = _firstBias[unit];
            var row = unit * InputCount;
            for (var input = 0; input < InputCount; input++)
                sum += _firstWeights[row + input] * features[input];
            first[unit] = PlanActivations.Apply(PlanActivation.Relu, sum);
        }

        var second = _scratchTwo;
        for (var unit = 0; unit < HiddenCount; unit++)
        {
            var sum = _secondBias[unit];
            var row = unit * HiddenCount;
            for (var input = 0; input < HiddenCount; input++)
                sum += _secondWeights[row + input] * first[input];
            second[unit] = PlanActivations.Apply(PlanActivation.Relu, sum);
        }

        var output = _outputBias;
        for (var unit = 0; unit < HiddenCount; unit++)
            output += _outputWeights[unit] * second[unit];
        return output;
    }

    /// <summary>导出规范顺序的权重（用于逐位复核与黄金向量对账）。</summary>
    public float[] ToWeights()
    {
        var weights = new float[WeightCount];
        var cursor = 0;
        _firstWeights.CopyTo(weights, cursor); cursor += _firstWeights.Length;
        _firstBias.CopyTo(weights, cursor); cursor += _firstBias.Length;
        _secondWeights.CopyTo(weights, cursor); cursor += _secondWeights.Length;
        _secondBias.CopyTo(weights, cursor); cursor += _secondBias.Length;
        _outputWeights.CopyTo(weights, cursor); cursor += _outputWeights.Length;
        weights[cursor] = _outputBias;
        return weights;
    }

    private static float[] Slice(ReadOnlySpan<float> source, ref int cursor, int count)
    {
        var slice = source.Slice(cursor, count).ToArray();
        cursor += count;
        return slice;
    }
}
