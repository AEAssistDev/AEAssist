using System.Globalization;
using System.Text.Json;

namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// **候选级线性先验**：给"这一帧该交哪个动作"直接打分，而不是给状态估值。
///
/// <para>
/// 它来自 <c>eval deviants --pairs</c> 的同一父局面标签（强制某一发之后**用生产搜索续跑**到底，
/// 记下实测回报），由 <c>eval fit-candidates</c> 拟合。与之前两次失败的状态级 V 不同，
/// 这里的标签回答的正是搜索要回答的问题——"这几个候选里挑哪个"。
/// </para>
/// <para>
/// <b>读数是它存在的理由</b>：同一批 846 个局面、413 个留出点，闭式估值挑中实测最优的比例
/// 只有 0.211（每组最优与最差的差额中位数上千），无上下文的静态动作表能到 0.679，
/// 而"动作 × 状态特征"的线性打分到 0.845、每点后悔值从 543 降到 37.8 威力。
/// 也就是说，**缺的是动作级先验，不是更深的函数逼近**——所以这里刻意保持线性。
/// </para>
/// <para>
/// 打分是标准的：<c>score = bias[key] + Σ w[key][i] · (f[i] − mean[i]) / std[i]</c>。
/// `mean` / `std` 是拟合时训练段的逐维统计量，必须与特征向量同源（<see cref="PlanFeatures"/>）。
/// </para>
/// </summary>
public sealed class BardCandidatePrior
{
    /// <summary>动作键 → 参数下标。</summary>
    private readonly Dictionary<string, int> _index;

    /// <summary>每个动作的偏置。</summary>
    private readonly float[] _bias;

    /// <summary>每个动作的权重（行优先，长度 = 动作数 × <see cref="FeatureCount"/>）。</summary>
    private readonly float[] _weights;

    /// <summary>逐维训练均值。</summary>
    private readonly float[] _mean;

    /// <summary>逐维训练标准差（拟合端已把 0 换成 1）。</summary>
    private readonly float[] _std;

    private BardCandidatePrior(
        Dictionary<string, int> index,
        float[] bias,
        float[] weights,
        float[] mean,
        float[] std,
        int featureCount,
        long lookAheadMs)
    {
        _index = index;
        _bias = bias;
        _weights = weights;
        _mean = mean;
        _std = std;
        FeatureCount = featureCount;
        LookAheadMs = lookAheadMs;
    }

    /// <summary>特征维数（当前 165）。</summary>
    public int FeatureCount { get; }

    /// <summary>拟合时特征用的视界；打分时必须用同一个，否则特征与参数不同源。</summary>
    public long LookAheadMs { get; }

    /// <summary>有参数的动作数。</summary>
    public int ActionCount => _bias.Length;

    /// <summary>
    /// 给一个候选动作打分。返回 false 表示**这个动作没有参数**（训练段里没出现过），
    /// 调用方应当把它当作"先验无意见"，而不是"分数为零"。
    /// </summary>
    public bool TryScore(in BardActionSpec spec, ReadOnlySpan<float> features, out float score)
    {
        score = 0f;
        if (!_index.TryGetValue(spec.Key, out var action))
            return false;
        if (features.Length < FeatureCount)
            return false;

        var sum = _bias[action];
        var offset = action * FeatureCount;
        for (var index = 0; index < FeatureCount; index++)
            sum += _weights[offset + index] * (features[index] - _mean[index]) / _std[index];

        if (!float.IsFinite(sum))
            return false;

        score = sum;
        return true;
    }

    /// <summary>
    /// 从 <c>eval fit-candidates</c> 的产物解析。形状不对时返回 <c>null</c>——
    /// 调用方据此当作"没有先验"，绝不能让一个坏产物把生产变成另一种行为。
    /// </summary>
    public static BardCandidatePrior? TryParse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var featureCount = root.GetProperty("featureCount").GetInt32();
            var lookAheadMs = root.GetProperty("lookAheadMs").GetInt64();
            if (featureCount <= 0 || featureCount > 1024 || lookAheadMs <= 0)
                return null;

            var mean = ReadFloats(root.GetProperty("featureMean"), featureCount);
            var std = ReadFloats(root.GetProperty("featureStd"), featureCount);
            if (mean is null || std is null)
                return null;

            var actions = root.GetProperty("actions");
            var count = actions.GetArrayLength();
            if (count is <= 0 or > 512)
                return null;

            var index = new Dictionary<string, int>(count, StringComparer.Ordinal);
            var bias = new float[count];
            var weights = new float[count * featureCount];
            var slot = 0;
            foreach (var action in actions.EnumerateArray())
            {
                var key = action.GetProperty("key").GetString();
                if (string.IsNullOrEmpty(key) || !index.TryAdd(key, slot))
                    return null;

                bias[slot] = action.GetProperty("bias").GetSingle();
                var row = ReadFloats(action.GetProperty("weights"), featureCount);
                if (row is null)
                    return null;

                Array.Copy(row, 0, weights, slot * featureCount, featureCount);
                slot++;
            }

            return new BardCandidatePrior(index, bias, weights, mean, std, featureCount, lookAheadMs);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException
            or InvalidOperationException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static float[]? ReadFloats(JsonElement element, int count)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != count)
            return null;

        var values = new float[count];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var value = item.GetSingle();
            if (!float.IsFinite(value))
                return null;

            values[index++] = value;
        }

        return values;
    }

    /// <summary>诊断用：把一个局面的先验排序写成短串（只在前几条，供读数与日志）。</summary>
    public string Describe(ReadOnlySpan<int> actionIds, ReadOnlySpan<float> features, int take = 3)
    {
        var entries = new List<(float Score, int ActionId)>();
        foreach (var actionId in actionIds)
        {
            var spec = BardActionTable.Find(actionId);
            if (spec is null || !TryScore(spec, features, out var score))
                continue;

            entries.Add((score, actionId));
        }

        entries.Sort(static (left, right) => right.Score.CompareTo(left.Score));
        var text = new System.Text.StringBuilder();
        for (var index = 0; index < entries.Count && index < take; index++)
        {
            if (index > 0)
                text.Append(", ");
            text.Append(entries[index].ActionId.ToString(CultureInfo.InvariantCulture));
            text.Append(':');
            text.Append(entries[index].Score.ToString("0.###", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }
}
