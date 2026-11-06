namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// <see cref="PlanTarget"/> 的形式。三档是契约要求的最小集合（自身/敌人身份/地面位置）。
/// </summary>
public enum PlanTargetKind : byte
{
    /// <summary>自身（或不需要目标）。</summary>
    Self = 0,
    /// <summary>某个敌人身份（生命周期身份，不是裸 ObjectId）。</summary>
    Enemy = 1,
    /// <summary>地面位置。</summary>
    Ground = 2
}
