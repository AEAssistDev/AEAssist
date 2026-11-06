using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>诊断变体：训练与闭环共用的特征置零维与权重模式。</summary>
/// <param name="Name">变体名（报告键）。</param>
/// <param name="Description">变体说明。</param>
/// <param name="MaskDims">置零的特征维（空 = 不消融）。</param>
/// <param name="UniformWeight">true = 权重恒为 1（Q5）；false = 沿用 max(regret, floor)。</param>
public sealed record P2DiagVariant(string Name, string Description, int[] MaskDims, bool UniformWeight)
{
    /// <summary>应用变体到一个样本：返回特征复制并置零后的新样本（不改原样本，标签行不被污染）。</summary>
    public LearnedPolicySample Apply(LearnedPolicySample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var features = (float[])sample.Features.Clone();
        foreach (var dim in MaskDims)
            features[dim] = 0f;
        return sample with
        {
            Features = features,
            Weight = UniformWeight ? 1d : sample.Weight,
        };
    }
}
