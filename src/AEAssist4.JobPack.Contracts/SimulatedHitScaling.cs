namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>分段次数的一个档：条件成立时这一发打这么多段。档按声明顺序取第一个成立的。</summary>
public readonly record struct SimulatedHitTier(SimulatedActionCondition Condition, int Hits);

/// <summary>
/// 一个动作的分段次数：真机上 纷乱箭（Barrage，128）让下一发单体武器技能打 3 段。
/// 它与 <see cref="SimulatedPotencyScaling"/> 是两件事，别合并：同一发可能"段数变多"或"威力变高"，
/// 纷乱箭对单体是前者、对影噬箭/百首龙牙箭是后者。条件与判定同威力表同一份（`ConditionMet`）；
/// 都不成立时按 1 段。段数只影响伤害事件的个数（每段单独判暴击/直击），不影响复唱与量谱。
/// </summary>
public readonly record struct SimulatedHitScaling(uint ActionId, IReadOnlyList<SimulatedHitTier> Tiers);
