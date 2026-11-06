namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个动作被**成功提交**过多少次。确定性 proc 节拍的唯一输入。
///
/// <para>
/// 它是"这个动作自己的第几次提交"，不是全局命中数：鹰眼的节拍是"每 3 次武器技能"，
/// 但重射的节拍是"每 5 次重射"——两条链的计数域不同，压成一个全局计数器会让它们互相干扰。
/// </para>
/// <para>
/// 存计数而不是"下一次该不该给"的布尔：布尔位在状态里多一个字段、少一半信息，
/// 而真正要回答的是"再打两次会不会给"。
/// </para>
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
