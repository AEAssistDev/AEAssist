namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 训练场景生成器专用的确定性随机源：SplitMix64 把 seed 散开成非零状态，再以 xorshift64* 出数。
/// 不用 <c>System.Random</c>（训练世界内禁用）；同 seed 且同调用序列得到逐位一致的输出。
/// 每次调用都消耗状态，所以生成器内部的抽取顺序就是场景形状的一部分，改顺序即改分布的实现。
/// </summary>
public sealed class LearnedScenarioRandom
{
    private ulong _state;

    /// <summary>以 seed 播种。</summary>
    public LearnedScenarioRandom(ulong seed)
    {
        _state = SplitMix64(seed);
        if (_state == 0)
            _state = 0x9E37_79B9_7F4A_7C15UL;
    }

    /// <summary>下一个 64 位无符号数（xorshift64*）。</summary>
    public ulong NextU64()
    {
        unchecked
        {
            var x = _state;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            _state = x;
            return x * 0x2545_F491_4F6C_DD1DUL;
        }
    }

    /// <summary>`[0, exclusiveMax)` 内的整数。</summary>
    public int Next(int exclusiveMax)
    {
        if (exclusiveMax <= 0)
            throw new ArgumentOutOfRangeException(nameof(exclusiveMax), exclusiveMax, "exclusiveMax must be positive.");
        return (int)(NextU64() % (ulong)exclusiveMax);
    }

    /// <summary>以 <paramref name="percent"/>% 的概率返回 true（取值 0..100）。</summary>
    public bool Percent(int percent) => Next(100) < percent;

    /// <summary>`[minInclusive, maxInclusive]` 内、以 <paramref name="step"/> 为步长的整数（从 minInclusive 起算，两端都可取到）。</summary>
    public long RangeStep(long minInclusive, long maxInclusive, long step)
    {
        if (step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step), step, "step must be positive.");
        if (maxInclusive < minInclusive)
            throw new ArgumentOutOfRangeException(nameof(maxInclusive), maxInclusive, "maxInclusive must not be below minInclusive.");
        var steps = (maxInclusive - minInclusive) / step;
        return minInclusive + step * Next((int)steps + 1);
    }

    private static ulong SplitMix64(ulong seed)
    {
        unchecked
        {
            var z = seed + 0x9E37_79B9_7F4A_7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }
    }
}
