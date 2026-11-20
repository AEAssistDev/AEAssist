using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次真实回放的三个数字：期望伤害（评分口径）、实际伤害、威力账，外加提交账与决策哈希。
///
/// <para>
/// 它们回答三个不同的问题，谁也不能代写谁：期望伤害是"这串决策值多少"，实际伤害是"这一把真的打出去多少"
/// （相位敏感的暴击/直击累加器会让它凭空跳 6~8 %），威力是"有没有把该打的打掉"。
/// </para>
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
