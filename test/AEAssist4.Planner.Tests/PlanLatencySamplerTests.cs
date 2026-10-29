using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **延迟采样器**（`PlanLatencySampler`）。
///
/// <para>
/// 评审指出这个类型此前**零测试**——而它是 `bench` 读数的唯一来源，
/// 于是"p99 是多少"这件事没有任何东西在守护。一个算错的 p99 会让整个实时性讨论
/// 建立在一个错数上，而它看起来只是个统计工具，最容易被漏测。
/// </para>
/// <para>
/// 采用**最近秩法**（`ceil(q·n) − 1`，Hyndman–Fan type 1）：与 Excel 的 INC 同一约定。
/// 选它而不是插值，是因为这个数会被拿去和"一帧多少毫秒"比较——
/// **一个真实观测到的读数**比一个插值出来的数更适合当最坏情况。
/// </para>
/// </summary>
public sealed class PlanLatencySamplerTests
{
    /// <summary>**分位数必须落在真实观测值上**，不能是两点之间的插值。</summary>
    [Fact]
    public void QuantilesAreObservedValuesNotInterpolations()
    {
        // 10 个已知值：1..10。
        var samples = new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var distribution = PlanLatencySampler.Summarize(samples);

        // 最近秩：p50 = ceil(0.50*10)-1 = 4 ⇒ 5。
        Assert.True(distribution.P50Microseconds == 5, $"p50 must be 5, got {distribution.P50Microseconds}");

        // 每个分位数都必须是样本里真实存在的值。
        foreach (var quantile in new[] { distribution.P50Microseconds, distribution.P95Microseconds, distribution.P99Microseconds })
        {
            Assert.Contains(quantile, samples);
        }
    }

    /// <summary>
    /// **样本少时 p99 等于最大值**——这不是缺陷，但读数会因此有两列相同，须知道。
    /// </summary>
    [Fact]
    public void WithFewSamplesP99EqualsMax()
    {
        var distribution = PlanLatencySampler.Summarize([10, 20, 30]);

        Assert.True(distribution.P99Microseconds == 30, $"p99 must be the max here, got {distribution.P99Microseconds}");
        Assert.True(distribution.MaxMicroseconds == 30);
        Assert.True(distribution.Count == 3, $"count must be 3, got {distribution.Count}");
    }

    /// <summary>
    /// **分位数必须单调**：`p50 ≤ p95 ≤ p99 ≤ max`。
    ///
    /// <para>
    /// 这条是最容易因索引算错而失败的判据——`ceil(q·n)-1` 的边界处理若差一，
    /// 就会出现 `p95 &gt; p99` 这种不可能的读数。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(1000)]
    public void QuantilesAreMonotonic(int count)
    {
        var samples = new double[count];
        for (var index = 0; index < count; index++)
            samples[index] = index + 1;

        var distribution = PlanLatencySampler.Summarize(samples);

        Assert.True(distribution.P50Microseconds <= distribution.P95Microseconds, "p50 must not exceed p95");
        Assert.True(distribution.P95Microseconds <= distribution.P99Microseconds, "p95 must not exceed p99");
        Assert.True(distribution.P99Microseconds <= distribution.MaxMicroseconds, "p99 must not exceed max");
        Assert.True(distribution.Count == count, $"count must be {count}, got {distribution.Count}");
    }

    /// <summary>
    /// **空输入不崩，且分位数是 0 而不是未定义**。
    ///
    /// <para>
    /// 零样本时"p99 是多少"没有答案；返回 0 是刻意的选择——
    /// 调用方看到 `Count == 0` 就应当忽略这些数，而返回 `NaN` 会让格式化路径多一条分支。
    /// </para>
    /// </summary>
    [Fact]
    public void EmptyInputYieldsZeroesNotAThrow()
    {
        var distribution = PlanLatencySampler.Summarize([]);

        Assert.True(distribution.Count == 0);
        Assert.True(distribution.P50Microseconds == 0);
        Assert.True(distribution.MaxMicroseconds == 0);
    }

    /// <summary>
    /// **输入数组的顺序不能被这个函数改掉**——它可能在调用方还要用于别的统计。
    /// </summary>
    [Fact]
    public void TheInputArrayIsNotReordered()
    {
        double[] samples = [5, 1, 4, 2, 3];
        var before = (double[])samples.Clone();

        _ = PlanLatencySampler.Summarize(samples);

        Assert.Equal(before, samples);
    }

    /// <summary>
    /// **单个样本时五个分位数都等于它本身**，不能出现越界或 0。
    /// </summary>
    [Fact]
    public void ASingleSampleFillsEveryQuantile()
    {
        var distribution = PlanLatencySampler.Summarize([42.5]);

        Assert.True(distribution.P50Microseconds == 42.5);
        Assert.True(distribution.P95Microseconds == 42.5);
        Assert.True(distribution.P99Microseconds == 42.5);
        Assert.True(distribution.MaxMicroseconds == 42.5);
    }

    /// <summary>**分配量的平均值如实反映传入值**，不被分位数逻辑牵连。</summary>
    [Fact]
    public void MeanAllocationIsPassedThrough()
    {
        var distribution = PlanLatencySampler.Summarize([1, 2, 3], meanAllocatedBytes: 1234.5);
        Assert.True(distribution.MeanAllocatedBytes == 1234.5);
    }

    /// <summary>
    /// **读数串里包含五个字段**，否则 `bench` 的输出会静默丢项。
    /// </summary>
    [Fact]
    public void DescribeIncludesEveryField()
    {
        var distribution = PlanLatencySampler.Summarize([1000, 2000, 3000], meanAllocatedBytes: 512);
        var text = distribution.Describe();

        Assert.Contains("n=3", text, StringComparison.Ordinal);
        Assert.Contains("p50=", text, StringComparison.Ordinal);
        Assert.Contains("p95=", text, StringComparison.Ordinal);
        Assert.Contains("p99=", text, StringComparison.Ordinal);
        Assert.Contains("max=", text, StringComparison.Ordinal);
        Assert.Contains("alloc=512", text, StringComparison.Ordinal);
    }
}
