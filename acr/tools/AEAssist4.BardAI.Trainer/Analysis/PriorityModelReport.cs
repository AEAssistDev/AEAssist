namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次 `analyze priority-model` 的全部读数：基线、保真门、beam、计划回放、判定。
///
/// <para>
/// 三段读数并列，不许互相代替：保真门回答"模型像不像世界"，beam 回答"模型说这条计划值多少"，
/// 计划回放回答"世界认不认这条计划"。三者差在哪一段，报告里要能一眼看出来。
/// </para>
/// </summary>
internal sealed record PriorityModelReport(
    // 参考集与副本序号。
    string Set,
    int Rank,
    // 副本原长（毫秒）——模型的时间视野就是它。
    long DurationMs,
    // 世界这条副本用的 DoT 全局相位（毫秒）。
    long DotPhaseMs,
    // 轴的名字（free / auto 解析出来的 bossId）。
    string Landscape,
    // beam 的 epoch 长度与宽度。
    long EpochMs,
    int BeamWidth,
    // 基线：贪心策略 + 默认排班的真实回放。
    PriorityReplayReading Baseline,
    // 保真门：模型吃基线的实际提交序列，对上世界的期望伤害。
    PriorityFidelityComparison Fidelity,
    // beam 的求解结果（预测总额 + 决策表）。
    PriorityBeamResult Beam,
    // 计划回放：只在本命令里用的状态表策略把求解结果塞回真实世界。
    PriorityReplayReading Planned,
    // 状态表被世界接受的程度（分车道）与表本身的规模。
    PriorityStateOutcome State,
    // 基线与计划逐来源的条数对比（按条数差降序，取前几条）。
    IReadOnlyList<PrioritySourceDelta> Delta,
    // 主产物：每个 GCD 用当帧真实状态重解（1 步前瞻 + 贪心续打）。
    PriorityRolloutOutcome Rollout,
    // 升档：同样的 horizon、续打换成 beam（1 步前瞻不达标时才跑，跑过才有值）。
    PriorityRolloutOutcome? RolloutBeam,
    // 判定（期望伤害增益是否 ≥ +1 %）。
    PriorityVerdict Verdict);

/// <summary>
/// 状态表在真实回放里的接受度：表有多少桶/行，GCD 与 oGCD 两条车道各被问到多少格、按表打出多少。
///
/// <para>
/// 状态表按"当帧真实投影状态"取动作，所以这里没有"过期"这一列——时刻不再参与索引。
/// <see cref="PriorityStateLaneStats.NoBucket"/> 是轨迹没走过的状态，<see cref="PriorityStateLaneStats.NoCandidate"/>
/// 是表里那一行列出的动作当帧一条都不在候选域里（模型缺了一条可用性判据）。
/// </para>
/// </summary>
internal sealed record PriorityStateOutcome(
    // 求解轨迹的总条数（表的来源）。
    int PlanDecisions,
    // 表里的桶数（桶 × 车道）。
    int Buckets,
    // 表里的行数（桶 × 车道 × 动作）。
    int Entries,
    // GCD 车道的接受记账。
    PriorityStateLaneStats Gcd,
    // oGCD 车道的接受记账。
    PriorityStateLaneStats Ogcd);

/// <summary>
/// 验收判定：期望伤害增益是否达到 +1 %，以及同一把回放上的实际伤害与威力两个旁证。
///
/// <para>
/// 判据只看期望伤害（相位不敏感）：实际伤害会因暴击/直击累加器整体错位而跳 6~8 %，
/// 拿它当验收口径等于把运气搬家当成变强。
/// </para>
/// </summary>
internal sealed record PriorityVerdict(
    // 是否达到 +1 %。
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
