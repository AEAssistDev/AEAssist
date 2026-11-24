using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次真实回放的三个数字：期望伤害（评分口径）、实际伤害（相位敏感，会凭空跳 6~8 %）、威力账，外加提交账与决策哈希。
/// 三者回答三个不同问题，谁也不能代写谁。
/// </summary>
internal sealed record PriorityReplayReading(
    double ExpectedDamage,
    long DamageDealt,
    double Potency,
    long DurationMs,
    int GcdSubmissions,
    int OgcdSubmissions,
    int NoneChoices,
    int TargetFallbacks,
    ulong DecisionHash)
{
    /// <summary>从场景读数里摘出这几个数（不另算，只搬运）。</summary>
    /// <param name="reading">一次 <c>ScenarioRunner.Run</c> 的读数。</param>
    public static PriorityReplayReading From(ScenarioReplicaReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return new PriorityReplayReading(
            reading.PolicyExpectedDamage,
            reading.PolicyDamageDealt,
            reading.PolicyPotency,
            reading.DurationMs,
            reading.GcdSubmissions,
            reading.OgcdSubmissions,
            reading.NoneChoices,
            reading.TargetFallbacks,
            reading.DecisionHash);
    }
}
