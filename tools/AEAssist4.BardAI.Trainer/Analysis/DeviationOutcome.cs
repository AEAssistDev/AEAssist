using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次强制重放的结果：偏离后的前缀威力、决策哈希，以及强制是否精确命中。
///
/// <para>
/// <see cref="DeviatedPrefixPotency"/> 是 <c>[0, prefixMs)</c> 的威力，不是整场；
/// 整场威力另存一份，只用于说明「偏离确实改动了轨迹」与计算耗时。
/// </para>
/// </summary>
internal sealed record DeviationOutcome(
    DeviationWorkItem Item,
    double BaselinePrefixPotency,
    double DeviatedPrefixPotency,
    double DeviatedFullPotency,
    ScenarioReplicaReading? Reading,
    string? Error,
    bool ForceApplied,
    bool ForceApproximated,
    bool ForceMissed,
    double ElapsedSeconds)
{
    /// <summary>前缀威力差：偏离后 − 基线；重放失败时为 NaN。</summary>
    public double Delta => Reading is null ? double.NaN : DeviatedPrefixPotency - BaselinePrefixPotency;

    /// <summary>相对基线前缀威力的百分比变化；基线为 0 时为 NaN。</summary>
    public double DeltaPercent => BaselinePrefixPotency <= 0 ? double.NaN : Delta / BaselinePrefixPotency * 100d;
}
