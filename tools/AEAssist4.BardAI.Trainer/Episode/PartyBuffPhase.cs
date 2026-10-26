namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份 `brd-party-buffs-v1` 报告里**一场**的相位读数：在 `--party-buffs-quantile` 这一档上落到
/// 世界的队友支援窗起点（`SimulatedPartySpec.SupportStartMs`）。
///
/// 样本口径（`docs/contracts/brd-party-buffs-v1.md` 的「训练读分布，评测读固定分位」）：
/// * 只采信 `firstStarts.n >= minSamples`（默认 10）的队友 status——`n < 10` 不是分布证据；
/// * 每份 parse 贡献**一个**样本：该 parse 里最早的那次「合格队友 buff 挂到诗人」的毫秒偏移；
/// * 分位是 nearest-rank，落在真实观测值上，不插值；`Samples = 0` 表示这场没有任何合格样本，
///   此时 <see cref="SupportStartMs"/> 是世界默认值，行为与不接 C3 相同。
/// </summary>
/// <param name="Fight">报告里的副本 id（`lindwurm` / `m1s` / `m2s`）。</param>
/// <param name="Quantile">取的是哪一档分位。</param>
/// <param name="SupportStartMs">落到世界支援窗起点的毫秒值（已钳在 `[0, CycleMs - SupportDurationMs]`）。</param>
/// <param name="Samples">参与分位的 parse 数（每 parse 一个样本，最多等于报告的 `parses.n`）。</param>
/// <param name="Statuses">通过 `n >= minSamples` 的队友 status 数。</param>
public sealed record PartyBuffPhase(
    string Fight,
    PartyBuffQuantile Quantile,
    long SupportStartMs,
    int Samples,
    int Statuses);
