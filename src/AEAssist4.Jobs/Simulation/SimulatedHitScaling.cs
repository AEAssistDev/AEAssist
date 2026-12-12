namespace AEAssist4.Jobs;

/// <summary>分段命中次数档位：条件成立时按指定段数结算（按声明顺序取首个成立项）。</summary>
public readonly record struct SimulatedHitTier(SimulatedActionCondition Condition, int Hits);

/// <summary>
/// 动作的分段命中次数表（各段独立判定暴击/直击，不影响复唱与量谱）；未命中任何档位时按 1 段。
/// </summary>
public readonly record struct SimulatedHitScaling(uint ActionId, IReadOnlyList<SimulatedHitTier> Tiers);
