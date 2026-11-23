namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>
/// 一条发动率增益：条件成立时，把暴击率/直击率按给定绝对值加上去（不乘）。
/// 与 `SimulatedDamageModifier` 分开：那个改"伤害倍率"，这个改"判定概率"，两者在真机上是两套 buff。
///
/// 条件用世界那份词汇表达，所以战歌（量谱）与战斗之声（状态）能用同一条声明：
///   * 放浪神的小步舞曲：暴击率 +2%（客户端说明原文）；
///   * 军神的赞美歌：直击率 +3%；
///   * 战斗之声：直击率 +20%。
/// 判定发生在每一次伤害事件上：直伤按判定那一刻的率，DoT 按施加那一刻的率（快照，见
/// `StatusRuntime`）。战斗之声里挂上去的 DoT，buff 到期之后每跳仍然吃那 20% 直击。
/// </summary>
public readonly record struct SimulatedRateModifier(
    // 生效条件；条件判定与技能表前提共用同一份实现。
    SimulatedActionCondition Condition,
    // 暴击率增量（0.02 = +2%）。
    double CriticalHitRateBonus = 0,
    // 直击率增量（0.20 = +20%）。
    double DirectHitRateBonus = 0,
    // 这条增益是否也作用在队友身上（团辅）。见 `SimulatedPartySpec`。
    bool PartyWide = false);
