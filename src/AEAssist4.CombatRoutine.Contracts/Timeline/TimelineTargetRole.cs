namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>时间轴目标的角色：需要续 DoT 的焦点目标，还是只参与 AoE 的附加目标。</summary>
public enum TimelineTargetRole : byte
{
    /// <summary>焦点目标；同一时刻最多两个，两个对称，只是互相续 DoT。</summary>
    Focus = 0,

    /// <summary>附加目标；只参与 AoE 命中，不单独上 DoT。</summary>
    Aoe = 1,
}
