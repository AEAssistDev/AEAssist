using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>能力技回包延迟建议采样器：最近 9 个有效样本的中位数与异常值过滤。</summary>
public sealed class ActionEffectLatencySamplerTests
{
    [Fact]
    public void ReturnsMedianOfRecentValidSamplesAndIgnoresOutliers()
    {
        var sampler = new ActionEffectLatencySampler();
        Assert.Null(sampler.MedianMs);

        sampler.Observe(300);
        Assert.Equal(300, sampler.MedianMs);
        sampler.Observe(120);
        Assert.Equal(210, sampler.MedianMs);
        sampler.Observe(160);
        Assert.Equal(160, sampler.MedianMs);

        sampler.Observe(0);
        sampler.Observe(-5);
        sampler.Observe(2_500);
        Assert.Equal(160, sampler.MedianMs);

        sampler.Observe(100);
        sampler.Observe(110);
        Assert.Equal(120, sampler.MedianMs);
    }
}
