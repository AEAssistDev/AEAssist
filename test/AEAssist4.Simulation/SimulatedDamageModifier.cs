namespace AEAssist4.Simulation;

/// <summary>增伤/易伤来源挂在哪一侧：自己身上的 buff 用 <see cref="Player"/>，目标身上的 debuff 用 <see cref="Target"/>。</summary>
public enum SimulatedDamageSide : byte
{
    /// <summary>挂在玩家自己身上。</summary>
    Player,
    /// <summary>挂在被伤害的目标身上。</summary>
    Target
}

/// <summary>
/// 一条伤害修正：**某个状态在身（或某个条件成立）时，造成的伤害乘这个倍率**。世界不认识状态叫什么，
/// 只按状态 id / 条件查表；数值与 id 都是内容声明（诗人那几条在 `SimulatedActionSpecs.BardDamageModifiers`）。
///
/// 三种来源共用这一条声明：
///   * 纯状态：`SimulatedDamageModifier(125, Player, 1.15f)` —— 猛者强击 +15%；
///   * 纯条件：`SimulatedDamageModifier(0, Player, 1.01f, Condition: ActiveSongIs(MagesBallad))` ——
///     贤者的叙事谣 +1%。`StatusId == 0` 表示"不查状态表"，条件自己说清楚；
///   * 按层数：`SimulatedDamageModifier(2964, Player, 1f, PerStackBonus: 0.02f)` —— 光明神的最终乐章
///     +2%/层（1 种尾声 2%、3 种 6%）。有效倍率 = `Multiplier + PerStackBonus × 层数`。
///
/// 只在 DoT **施加的那一刻**用来拍快照（锁面板）；直伤与 DoT 每跳都用快照里的乘积。
/// </summary>
public readonly record struct SimulatedDamageModifier(
    // 状态 id；0 = 不查状态表（这时必须给 `Condition`，否则这条修正恒生效）。
    uint StatusId,
    // 挂在哪一侧。
    SimulatedDamageSide Side,
    // 基础倍率。
    float Multiplier,
    // 每层追加的倍率（层数取自 `StatusSnapshot.Stacks`；0 = 不按层数）。
    float PerStackBonus = 0,
    // 附加条件（可选）。状态与条件**同时**满足才生效。
    SimulatedSkillCondition? Condition = null,
    // 这条修正是否也作用在**队友**身上（团辅）。见 `SimulatedPartySpec`：只乘 `PartyWide` 那几条。
    bool PartyWide = false);
