using System.Globalization;
using System.Text;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L2 的位策略：<see cref="DirectiveFeatures.Length"/> 维输入、<see cref="BardDirective.BitCount"/> 个逻辑回归头的线性模型。
///
/// <para>
/// 为什么是线性而不是 MLP：位级坐标搜索已经证明"10 个二值位"这个动作空间本身够用（上限 0.93+），
/// 而反事实 DAgger 的样本很贵（每个标签都要重跑一条闭环）。线性模型在几十到几百条样本上就能收敛，
/// 还能直接读到每个位的权重符号；等样本量到位再换 MLP（16–32 隐层是可行的容量）。
/// </para>
/// <para>
/// 序列化用纯文本（`directive-net-v1` + 10 行权重），不引入 JSON 依赖、跨机器逐位一致；所有浮点都用
/// invariant culture 往返。
/// </para>
/// </summary>
public sealed class DirectiveNet
{
    /// <summary>权重版本标识，写进产物第一行；格式改动必须换版本。</summary>
    public const string FormatTag = "directive-net-v1";

    /// <summary>输入维度，与 <see cref="DirectiveFeatures"/> 绑定。</summary>
    public const int InputCount = DirectiveFeatures.Length;

    /// <summary>输出位数，与 <see cref="BardDirective.BitCount"/> 绑定。</summary>
    public const int OutputCount = BardDirective.BitCount;

    private readonly float[] _weights;
    private readonly float[] _bias;

    /// <summary>构造零权重模型（全部位判定为关）。</summary>
    public DirectiveNet()
    {
        _weights = new float[OutputCount * InputCount];
        _bias = new float[OutputCount];
    }

    /// <summary>用给定权重构造；长度必须精确匹配。</summary>
    public DirectiveNet(ReadOnlySpan<float> weights, ReadOnlySpan<float> bias)
    {
        if (weights.Length != OutputCount * InputCount)
            throw new ArgumentException($"weights need {OutputCount * InputCount} values", nameof(weights));
        if (bias.Length != OutputCount)
            throw new ArgumentException($"bias needs {OutputCount} values", nameof(bias));

        _weights = weights.ToArray();
        _bias = bias.ToArray();
    }

    /// <summary>全零模型（测试与 G0 对照用）。</summary>
    public static DirectiveNet Zero { get; } = new();

    /// <summary>第 <paramref name="group"/> 位（0 起）的线性得分。</summary>
    public float Score(int group, ReadOnlySpan<float> features)
    {
        if ((uint)group >= OutputCount)
            throw new ArgumentOutOfRangeException(nameof(group));
        if (features.Length < InputCount)
            throw new ArgumentException($"features need {InputCount} slots", nameof(features));

        var offset = group * InputCount;
        var total = _bias[group];
        for (var index = 0; index < InputCount; index++)
            total += _weights[offset + index] * features[index];

        return total;
    }

    /// <summary>按得分正负决定位图：得分为正的点亮该位。</summary>
    public BardDirective Decide(ReadOnlySpan<float> features)
    {
        var bits = 0;
        for (var group = 0; group < OutputCount; group++)
        {
            if (Score(group, features) > 0f)
                bits |= 1 << group;
        }

        return BardDirective.FromBits((ushort)bits);
    }

    /// <summary>把权重拷进目标数组（训练器做 SGD 时用）。</summary>
    public void CopyParameters(Span<float> weights, Span<float> bias)
    {
        _weights.CopyTo(weights);
        _bias.CopyTo(bias);
    }

    /// <summary>读出权重副本（不可变视图，调试与对账用）。</summary>
    public float[] WeightsCopy() => (float[])_weights.Clone();

    /// <summary>读出偏置副本。</summary>
    public float[] BiasCopy() => (float[])_bias.Clone();

    /// <summary>序列化为确定性纯文本。</summary>
    public string Serialize()
    {
        var builder = new StringBuilder();
        builder.Append(FormatTag).Append('\n');
        builder.Append(InputCount.ToString(CultureInfo.InvariantCulture)).Append(' ')
            .Append(OutputCount.ToString(CultureInfo.InvariantCulture)).Append('\n');
        for (var group = 0; group < OutputCount; group++)
        {
            builder.Append(Float(_bias[group]));
            var offset = group * InputCount;
            for (var index = 0; index < InputCount; index++)
                builder.Append(' ').Append(Float(_weights[offset + index]));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>解析 <see cref="Serialize"/> 的产物；格式或维度不符时返回 false。</summary>
    public static bool TryParse(string text, out DirectiveNet? net)
    {
        net = null;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lines = text.Split('\n');
        var cursor = 0;
        while (cursor < lines.Length && string.IsNullOrWhiteSpace(lines[cursor]))
            cursor++;
        if (cursor >= lines.Length || lines[cursor].Trim() != FormatTag)
            return false;
        cursor++;

        while (cursor < lines.Length && string.IsNullOrWhiteSpace(lines[cursor]))
            cursor++;
        if (cursor >= lines.Length)
            return false;

        var header = lines[cursor].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        cursor++;
        if (header.Length != 2
            || !int.TryParse(header[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var inputs)
            || !int.TryParse(header[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var outputs))
        {
            return false;
        }

        if (inputs != InputCount || outputs != OutputCount)
            return false;

        var weights = new float[OutputCount * InputCount];
        var bias = new float[OutputCount];
        for (var group = 0; group < OutputCount; group++)
        {
            while (cursor < lines.Length && string.IsNullOrWhiteSpace(lines[cursor]))
                cursor++;
            if (cursor >= lines.Length)
                return false;

            var values = lines[cursor].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            cursor++;
            if (values.Length != InputCount + 1)
                return false;
            if (!float.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
                return false;

            bias[group] = b;
            for (var index = 0; index < InputCount; index++)
            {
                if (!float.TryParse(values[index + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var w))
                    return false;

                weights[group * InputCount + index] = w;
            }
        }

        net = new DirectiveNet(weights, bias);
        return true;
    }

    private static string Float(float value) =>
        value.ToString("R", CultureInfo.InvariantCulture);
}

