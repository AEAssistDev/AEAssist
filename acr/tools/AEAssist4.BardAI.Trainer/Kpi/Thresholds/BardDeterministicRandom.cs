namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 确定性伪随机流（bootstrap 用）：SplitMix64，一个 64 位状态、纯整数运算。
/// 不用 `System.Random`：它的实现跨 .NET 版本可变（同种子换运行时换序列），CI 与本地会算出不同区间；这里序列只由种子与这几十行算术决定。
/// </summary>
internal sealed class BardDeterministicRandom
{
    private ulong _state;

    /// <summary>用一个 64 位种子起一条流（种子由 <see cref="BardBootstrap.SeedFor"/> 按行键派生）。</summary>
    public BardDeterministicRandom(ulong seed) => _state = seed;

    /// <summary>下一个 64 位无符号数（SplitMix64）。</summary>
    public ulong NextUInt64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>`[0, count)` 的下标。取模的偏差在 n ≥ 10、10 000 次重采样下不影响 bootstrap 结论。</summary>
    public int NextIndex(int count)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "count must be positive.");
        return (int)(NextUInt64() % (ulong)count);
    }
}
