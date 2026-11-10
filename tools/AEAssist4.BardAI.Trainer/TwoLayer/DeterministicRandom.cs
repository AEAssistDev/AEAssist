namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>确定性随机源：SplitMix64 播种、xorshift64* 出数，同 seed 且同调用序列逐位一致。</summary>
internal sealed class DeterministicRandom
{
    private ulong _state;

    /// <summary>以 seed 播种。</summary>
    public DeterministicRandom(ulong seed)
    {
        _state = SplitMix64(seed);
        if (_state == 0)
            _state = 0x9E37_79B9_7F4A_7C15UL;
    }

    /// <summary>[0, exclusiveMax) 内的整数。</summary>
    public int Next(int exclusiveMax)
    {
        if (exclusiveMax <= 0)
            throw new ArgumentOutOfRangeException(nameof(exclusiveMax), exclusiveMax, "exclusiveMax must be positive.");
        unchecked
        {
            var x = _state;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            _state = x;
            return (int)(x * 0x2545_F491_4F6C_DD1DUL % (ulong)exclusiveMax);
        }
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
