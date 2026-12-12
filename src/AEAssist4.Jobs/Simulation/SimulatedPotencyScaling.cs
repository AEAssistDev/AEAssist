namespace AEAssist4.Jobs;

/// <summary>分段威力档位：条件成立时使用该威力（按声明顺序取首个成立项）。</summary>
public readonly record struct SimulatedPotencyTier(SimulatedActionCondition Condition, float Potency);

/// <summary>
/// 动作的离散分段威力表；所有档位均不成立时回退到 <see cref="SimulatedActionSpec.Potency"/>。
/// </summary>
public readonly record struct SimulatedPotencyScaling(uint ActionId, IReadOnlyList<SimulatedPotencyTier> Tiers);
