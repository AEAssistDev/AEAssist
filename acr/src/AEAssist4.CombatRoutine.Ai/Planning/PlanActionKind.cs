namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 规划动作的种类。与 <c>AEAssist4.CombatRoutine.Contracts.ActionKind</c> 不是同一件事：那边是 catalog 的声明，这边是搜索域的展开方式。
/// <see cref="Wait"/> 是一等动作，不是"没有动作"；<see cref="Item"/> 与 <see cref="Potion"/> 分开是因为复唱规则不同（普通倒计时 vs oGCD 槽）。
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
