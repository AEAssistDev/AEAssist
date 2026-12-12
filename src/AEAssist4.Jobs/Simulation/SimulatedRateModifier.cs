namespace AEAssist4.Jobs;

/// <summary>
/// 暴击/直击发动率加法增益（区别于乘法伤害倍率）；直伤按判定时刻读取，DoT 在施加时刻快照。
/// </summary>
public readonly record struct SimulatedRateModifier(
    // 生效条件。
    SimulatedActionCondition Condition,
    // 暴击率增量（0.02 = +2%）。
    double CriticalHitRateBonus = 0,
    // 直击率增量（0.20 = +20%）。
    double DirectHitRateBonus = 0,
    // 是否同时作用于小队成员（团辅）。
    bool PartyWide = false);
