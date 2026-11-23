namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>分段威力的一个档：条件成立时用这个威力。档按声明顺序取第一个成立的。</summary>
public readonly record struct SimulatedPotencyTier(SimulatedActionCondition Condition, float Potency);

/// <summary>
/// 一个动作的分段威力：真机上 Apex Arrow 按灵魂之声、Pitch Perfect 按诗心档数、Radiant Encore 按尾声数
/// 改变威力。条件是这份技能表能判定的量谱/状态事实，世界只照着取档，不认识"诗人"。
/// 档按顺序判；都不成立时退回 `SimulatedActionSpec.Potency`。
/// </summary>
public readonly record struct SimulatedPotencyScaling(uint ActionId, IReadOnlyList<SimulatedPotencyTier> Tiers);
