namespace AEAssist4.Jobs;

/// <summary>伤害修正挂载目标侧：<see cref="Player"/> 为自身增益，<see cref="Target"/> 为目标易伤。</summary>
public enum SimulatedDamageSide : byte
{
    /// <summary>挂在玩家自己身上。</summary>
    Player,
    /// <summary>挂在被伤害的目标身上。</summary>
    Target
}

/// <summary>
/// 伤害倍率修正声明：状态在身或条件成立时按 <c>Multiplier + PerStackBonus × 层数</c> 放大伤害；
/// DoT 在施加时快照，直伤与 DoT 每跳均按快照乘算。
/// </summary>
public readonly record struct SimulatedDamageModifier(
    // 状态 id；0 表示不查状态表（须配合 Condition 使用）。
    uint StatusId,
    // 挂在哪一侧。
    SimulatedDamageSide Side,
    // 基础倍率。
    float Multiplier,
    // 每层追加的倍率（层数取自 StatusSnapshot.Stacks；0 表示不按层数）。
    float PerStackBonus = 0,
    // 附加条件（可选）；状态与条件同时满足才生效。
    SimulatedActionCondition? Condition = null,
    // 是否同时作用于小队成员（团辅）。
    bool PartyWide = false);
