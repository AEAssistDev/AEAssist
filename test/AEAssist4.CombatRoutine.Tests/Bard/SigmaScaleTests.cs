using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// P2 的归一化与缓存。这里的每一条都钉**纯函数**：幅值怎么变成步长、均值到底等不等于 1、
// 缓存写出去再读回来是否逐位相同、坏了是不是当场拒绝。
public class SigmaScaleTests
{
    private const float Floor = 1f / 8f;
    private const float Cap = 8f;

    [Fact]
    public void WhitenMakesAStrongerDimensionTakeASmallerStep()
    {
        // 幅值越大 = 单位权重推得越远 = 步长该越小；死维（0）压到下限。
        double[] amplitudes = [0, 0, 1, 4, 100, 0];
        var scale = SigmaScale.Whiten(amplitudes);

        Assert.Equal(amplitudes.Length, scale.Length);
        Assert.True(scale[4] < scale[3], "the loudest dimension must move least");
        Assert.True(scale[3] < scale[2]);
        foreach (var index in new[] { 0, 1, 5 })
            Assert.True(scale[index] <= scale[3], "a dead dimension must not outrun a live one");
        foreach (var value in scale)
            Assert.InRange(value, Floor, Cap);

        // 没有顶到上限时均值恰好是 1：总采样预算不变。
        Assert.Equal(1.0, SigmaScale.Mean(scale), 3);
    }

    [Fact]
    public void WhitenRefusesAmplitudesThatAreAllZero()
    {
        // 一维都推不动 = 没量到东西。返回全 1 会把"量了个寂寞"伪装成"量过了"。
        Assert.Throws<InvalidOperationException>(() => SigmaScale.Whiten([0, 0, 0]));
        Assert.Throws<ArgumentException>(() => SigmaScale.Whiten([]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SigmaScale.Whiten([1, -1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SigmaScale.Whiten([1, double.NaN]));
    }

    [Fact]
    public void WhitenCapsTheRangeAndThenTheMeanIsAtMostOne()
    {
        // 极端幅值：弱的那些维本来要拿到天文数字的步长，必须被 8 夹住；夹掉的部分不补回来，
        // 所以均值**小于等于** 1（`Reading.Scale` 的注释与报告行都按这个口径写）。
        double[] amplitudes = [1e-9, 1e-8, 1, 1, 1e6];
        var scale = SigmaScale.Whiten(amplitudes);

        foreach (var value in scale)
            Assert.InRange(value, Floor, Cap);
        Assert.True(SigmaScale.Mean(scale) <= 1.0 + 1e-6, $"mean={SigmaScale.Mean(scale)} must not exceed 1");
    }

    [Fact]
    public void SaveAndLoadRoundTripEveryField()
    {
        float[] amps = [0f, 2.5f, 7f, 0.5f];
        float[] scale = [Floor, 1f, 2f, Cap];
        var reading = new SigmaScale.Reading(
            "0123456789abcdef", 0.05f, 0.05f, ["free", "burst", "banned"], amps, scale);

        var path = Path.Combine(AppContext.BaseDirectory, $"sigma-scale-{Guid.NewGuid():N}.json");
        try
        {
            SigmaScale.Save(reading, path);
            var loaded = SigmaScale.Load(path, new float[amps.Length]);

            Assert.Equal(reading.WeightsHash, loaded.WeightsHash);
            Assert.Equal(reading.Sigma, loaded.Sigma);
            Assert.Equal(reading.Delta, loaded.Delta);
            Assert.Equal(reading.Scenes, loaded.Scenes);
            Assert.Equal(reading.Amps, loaded.Amps);
            Assert.Equal(reading.Scale, loaded.Scale);
            // 缓存里记的均值与重新算出来的一致：读的人不用猜"总预算变了没有"。
            Assert.Equal(SigmaScale.Mean(scale), SigmaScale.Mean(loaded.Scale), 6);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadRejectsAFileWhoseArraysDoNotMatchItsDimensionCount()
    {
        // `dimensions` 与数组长度是两件事：声明 4 维却带 3 个 scale 的文件必须当场拒绝，
        // 不能等到 `EvolutionStrategy` 第一次采样才抛。
        var path = Path.Combine(AppContext.BaseDirectory, $"sigma-scale-bad-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
            {
              "schemaVersion": 1,
              "weightsHash": "abc",
              "dimensions": 4,
              "sigma": 0.05,
              "delta": 0.05,
              "scenes": ["free"],
              "amps": [1, 1, 1, 1],
              "scale": [1, 1, 1]
            }
            """);

            Assert.Throws<InvalidDataException>(() => SigmaScale.Load(path, new float[4]));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
