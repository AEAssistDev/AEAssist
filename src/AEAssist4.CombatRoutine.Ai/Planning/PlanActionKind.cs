namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 规划动作的种类。与 <c>AEAssist4.CombatRoutine.Contracts.ActionKind</c> **不是**同一件事：
/// 那边是"catalog 怎么声明这个条目"，这边是"搜索域里这一格怎么展开"。
///
/// <para>
/// **<see cref="Wait"/> 是一等动作**，不是"没有动作"（<c>docs/contracts/planner-v1.md</c> "动作与等待"）。
/// 把等待写成一等动作，才能让"等待会错过硬截止点"这类风险作为**动作的后果**被评估，
/// 而不是在搜索外面用一种隐式的"什么都不做"掩盖掉。
/// </para>
/// <para>
/// <see cref="Item"/> 与 <see cref="Potion"/> 分开是因为两者的复唱规则不同（道具是普通倒计时、
/// 药水走 oGCD 槽），混成一类会让复唱组被算错。
/// </para>
/// </summary>
public enum PlanActionKind : byte
{
    /// <summary>GCD 技能。</summary>
    Gcd = 0,
    /// <summary>能力技（oGCD）。</summary>
    Ogcd = 1,
    /// <summary>物品（药水以外）。</summary>
    Item = 2,
    /// <summary>爆发药。</summary>
    Potion = 3,
    /// <summary>等待：一等动作，指定等到某个时刻或等到下一个有意义事件。</summary>
    Wait = 4
}
