namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个动作被成功提交过多少次，确定性 proc 节拍的唯一输入。
/// 计数按动作 id 分域，不是全局命中数——鹰眼按"每 3 次武器技能"、重射按"每 5 次重射"，压成一个全局计数器会互相干扰。
/// </summary>
public struct PlanActionUseCounter
{
    /// <summary>动作 id（0 表示这个槽位没用）。</summary>
    public int ActionId;

    /// <summary>已经成功提交的次数。</summary>
    public int Count;

    /// <summary>这个槽位是否承载一个真实动作。</summary>
    public readonly bool IsUsed => ActionId != 0;
}
