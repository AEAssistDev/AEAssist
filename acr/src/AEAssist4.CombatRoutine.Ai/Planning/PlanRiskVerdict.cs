namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 风险预算的判定结果。**四档而不是两档**，因为"活/死"这个二分会把最有用的那一档压掉。
///
/// <para>
/// <see cref="AtRisk"/> 是这里最要紧的一档：**最好情况下活、最坏情况下死**。
/// 把它归到"活"会让方案在"刚好够"的假设下被放行；归到"死"又会在明明有戏时把方案毙掉。
/// 它的正确处置是**报风险**——继续搜，但不许把这个方案当成"已证明安全"。
/// </para>
/// <para>
/// 与 <see cref="PlanRiskVerdict.Unknown"/> 的区别同样要紧：<see cref="AtRisk"/> 是
/// "算得出、但只有乐观情况下成立"，<see cref="Unknown"/> 是"算不出"。
/// 前者可以进报告，后者只能进缺口清单——把两者合并就是契约禁止的"把未知当已知"。
/// </para>
/// </summary>
public enum PlanRiskVerdict : byte
{
    /// <summary>算得出、但读不到数（三个量里至少一个未知）。**不许当成安全。**</summary>
    Unknown = 0,

    /// <summary>最坏情况下也活（剩余血量 &gt; 0）。唯一可以作为"安全证据"的一档。</summary>
    Survives = 1,

    /// <summary>最好情况下活、最坏情况下死。**要报风险**，且不许当安全证据。</summary>
    AtRisk = 2,

    /// <summary>最好情况下也死。方案不可行。</summary>
    Dies = 3
}
