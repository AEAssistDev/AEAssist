namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个场景名在 C3 相位源里的解析结果。`Matched = false` 表示报告里没有该场景的副本，
/// 这时 <see cref="SupportStartMs"/> 是**写明的默认值**（`SimulatedPartySpec.Default.SupportStartMs`），
/// 世界不再被改动。`Samples = 0` 的匹配副本同样退回默认（报告里有这场、但没有任何合格分布）。
/// </summary>
/// <param name="Scenario">场景短名（用于日志；与 `EpisodeScenario.Name` 同一份）。</param>
/// <param name="Fight">命中的副本 id；null = 没命中。</param>
/// <param name="Quantile">这一份相位源取的分位。</param>
/// <param name="SupportStartMs">要写进 `SimulatedPartySpec.SupportStartMs` 的值。</param>
/// <param name="Samples">参与分位的 parse 数；未命中 / 无合格样本时为 0。</param>
/// <param name="Statuses">通过样本下限的队友 status 数。</param>
/// <param name="FallbackReason">未命中或样本不足的原因（`no-matching-fight` / `no-qualifying-samples`）；命中且有样本时 null。</param>
public readonly record struct PartyBuffResolution(
    string Scenario,
    string? Fight,
    PartyBuffQuantile Quantile,
    long SupportStartMs,
    int Samples,
    int Statuses,
    string? FallbackReason)
{
    /// <summary>报告里有这个场景的副本（即使样本不足，也说明映射存在）。</summary>
    public bool Matched => Fight is not null;

    /// <summary>这一场的支援窗起点会被 C3 改写（有匹配副本且分位落在真实观测值上）。</summary>
    public bool Applied => Matched && Samples > 0;
}
