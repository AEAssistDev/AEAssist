namespace AEAssist4.CombatRoutine.DataPipeline.Scoring;

/// <summary>
/// 计分用的确定性伪随机流：SplitMix64，一个 64 位状态、纯整数运算、与 BCL 实现无关。
/// 认证区间必须两跑逐位相同，因此不用 <see cref="Random"/>；算法一旦发布就不能改
/// （改了所有历史区间都不可复现），改算法要走 <c>brd-top20-score-v1</c> 的版本升级。
/// </summary>
public sealed class ScoreRandom
{
    private ulong _state;

    /// <summary>用一个 64 位种子起一条流。</summary>
    public ScoreRandom(ulong seed) => _state = seed;

    /// <summary>`[0, count)` 的下标。取模偏差在 <c>count</c> ≤ 2^32 时可忽略。</summary>
    public int NextIndex(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        return (int)(Next() % (ulong)count);
    }

    /// <summary>`[0, 1)` 的均匀样本（只用于 p 值以外的诊断量）。</summary>
    public double NextDouble() => (Next() >> 11) * (1.0 / 9007199254740992.0);

    /// <summary>FNV-1a 64：把行键（UTF-8）折成种子；同键永远同种子。</summary>
    public static ulong SeedFor(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offsetBasis;
        foreach (var value in System.Text.Encoding.UTF8.GetBytes(key))
        {
            hash ^= value;
            hash *= prime;
        }

        return hash;
    }

    private ulong Next()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
