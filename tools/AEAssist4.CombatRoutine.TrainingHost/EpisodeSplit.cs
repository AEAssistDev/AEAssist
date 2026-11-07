namespace AEAssist4.CombatRoutine.TrainingHost;

/// <summary>
/// episode 的种子分区。sealed / stress 只用于评测：它们不参与训练、不参与调参，
/// 否则"留出"就没有意义了（见 `EpisodeSplits.IsTuningAllowed` 与 `docs/contracts/trajectory-v1.md`）。
/// </summary>
public enum EpisodeSplit : byte
{
    /// <summary>训练：0–9999。</summary>
    Train,
    /// <summary>验证：10000–10999，可用来选超参，但不许反过来回填训练。</summary>
    Validation,
    /// <summary>封存：20000–21999，只在最后看一次，不许用于任何选择。</summary>
    Sealed,
    /// <summary>压力：30000–30999，长战斗/极端窗口，只报告。</summary>
    Stress,
}

/// <summary>种子 → 分区的唯一映射。同一个种子永远落同一个分区，不许按调用者改判。</summary>
public static class EpisodeSplits
{
    /// <summary>分区的半开区间 `[From, ToExclusive)`。</summary>
    public static (int From, int ToExclusive) Range(EpisodeSplit split) => split switch
    {
        EpisodeSplit.Train => (0, 10_000),
        EpisodeSplit.Validation => (10_000, 11_000),
        EpisodeSplit.Sealed => (20_000, 22_000),
        EpisodeSplit.Stress => (30_000, 31_000),
        _ => throw new ArgumentOutOfRangeException(nameof(split)),
    };

    /// <summary>种子落在哪个分区；落在空档（11000–19999 等）当场抛，不猜。</summary>
    public static EpisodeSplit Of(int seed) => seed switch
    {
        >= 0 and < 10_000 => EpisodeSplit.Train,
        >= 10_000 and < 11_000 => EpisodeSplit.Validation,
        >= 20_000 and < 22_000 => EpisodeSplit.Sealed,
        >= 30_000 and < 31_000 => EpisodeSplit.Stress,
        _ => throw new ArgumentOutOfRangeException(nameof(seed), seed, "seed does not belong to any split."),
    };

    /// <summary>这个分区能不能用来训练/调参。sealed 与 stress 永远不能。</summary>
    public static bool IsTuningAllowed(EpisodeSplit split) => split is EpisodeSplit.Train or EpisodeSplit.Validation;

    /// <summary>`train|validation|sealed|stress` → 枚举；写错当场抛。</summary>
    public static EpisodeSplit Parse(string name) => name.Trim().ToLowerInvariant() switch
    {
        "train" => EpisodeSplit.Train,
        "validation" => EpisodeSplit.Validation,
        "sealed" => EpisodeSplit.Sealed,
        "stress" => EpisodeSplit.Stress,
        _ => throw new ArgumentException($"Unknown split '{name}' (expected train|validation|sealed|stress)."),
    };
}
