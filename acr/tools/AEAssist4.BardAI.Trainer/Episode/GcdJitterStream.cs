namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// GCD 抖动的确定性流：每一格在基准复唱上再加 0..maxJitterMs。
/// 种子只由场景名与抖动幅度派生（ordinal FNV-1a + SplitMix64），同一 (场景, 幅度) 在任何机器、
/// 任何运行上逐位相同；不用墙钟、不用 `System.Random`。
/// </summary>
internal sealed class GcdJitterStream
{
    private readonly BardDeterministicRandom _random;
    private readonly int _maxJitterMs;

    private GcdJitterStream(BardDeterministicRandom random, int maxJitterMs)
    {
        _random = random;
        _maxJitterMs = maxJitterMs;
    }

    /// <summary>按场景名与抖动幅度建一条流；幅度必须为正（0 时调用方不建流）。</summary>
    public static GcdJitterStream For(string scenario, int maxJitterMs)
    {
        if (maxJitterMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxJitterMs), "Jitter must be positive.");
        ArgumentNullException.ThrowIfNull(scenario);

        var hash = 14_695_981_039_346_656_037UL;
        foreach (var character in scenario)
        {
            hash ^= character;
            hash *= 1_099_511_628_211UL;
        }

        hash ^= (uint)maxJitterMs;
        hash *= 1_099_511_628_211UL;
        return new GcdJitterStream(new BardDeterministicRandom(hash), maxJitterMs);
    }

    /// <summary>下一格 GCD 额外的毫秒数，落在 `[0, maxJitterMs]`。</summary>
    public int Next() => (int)(_random.NextUInt64() % (ulong)(_maxJitterMs + 1));
}
