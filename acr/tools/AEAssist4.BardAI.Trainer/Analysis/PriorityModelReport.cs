namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次 `analyze priority-model` 的全部读数：基线、保真门、beam、计划回放、判定。
///
/// <para>
/// 三段读数并列、不许互相代替：保真门回答「模型像不像世界」，beam 回答「模型说这条计划值多少」，
/// 计划回放回答「世界认不认这条计划」。
/// </para>
/// </summary>
internal sealed record PriorityModelReport(
    string Set,
    int Rank,
    // 副本原长（毫秒）——模型的时间视野就是它。
    long DurationMs,
    long DotPhaseMs,
    string Landscape,
    long EpochMs,
    int BeamWidth,
    PriorityReplayReading Baseline,
    // 模型吃基线的实际提交序列，对上世界的期望伤害。
    PriorityFidelityComparison Fidelity,
    PriorityBeamResult Beam,
    PriorityReplayReading Planned,
    PriorityStateOutcome State,
    IReadOnlyList<PrioritySourceDelta> Delta,
    // 主判据：每个 GCD 用当帧真实状态重解；RolloutBeam 是 1 步前瞻不达标时才跑的 beam 续打档。
    PriorityRolloutOutcome Rollout,
    PriorityRolloutOutcome? RolloutBeam,
    PriorityVerdict Verdict);

/// <summary>
/// 状态表在真实回放里的接受度：表有多少桶/行，GCD 与 oGCD 两条车道各被问到多少格、按表打出多少。
/// 时刻不参与索引，所以没有「过期」这一列；<see cref="PriorityStateLaneStats.NoBucket"/> 是轨迹没走过的状态，
/// <see cref="PriorityStateLaneStats.NoCandidate"/> 是表里那一行列出的动作当帧一条都不在候选域里。
/// </summary>
internal sealed record PriorityStateOutcome(
    int PlanDecisions,
    int Buckets,
    int Entries,
    PriorityStateLaneStats Gcd,
    PriorityStateLaneStats Ogcd);

/// <summary>
/// 验收判定：期望伤害增益是否达到 +1 %，以及同一把回放上的实际伤害与威力两个旁证。
/// 判据只看期望伤害——实际伤害会因暴击/直击累加器整体错位而跳 6~8 %，不能当验收口径。
/// </summary>
internal sealed record PriorityVerdict(
    bool Passed,
    // 期望伤害的绝对增益与百分比。
    double ExpectedGain,
    double ExpectedGainPercent,
    // 实际伤害与威力账的百分比变化（旁证，不参与判定）。
    double DealtGainPercent,
    double PotencyGainPercent,
    // 一句话结论（英文，进控制台与报告）。
    string Note)
{
    /// <summary>验收门槛：期望伤害增益 ≥ +1 %。</summary>
    public const double GainBar = 0.01d;
}
