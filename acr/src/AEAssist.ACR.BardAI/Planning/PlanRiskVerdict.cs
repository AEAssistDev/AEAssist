namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 风险预算的判定结果。四档而不是两档，因为"活/死"这个二分会把最有用的一档压掉：
/// <see cref="AtRisk"/>（最好情况活、最坏情况死）归到"活"会让方案在"刚好够"的假设下被放行，归到"死"又会在明明有戏时毙掉，
/// 正确处置是报风险。它与 <see cref="Unknown"/> 的区别同样要紧：<see cref="AtRisk"/> 算得出但只有乐观情况成立，可进报告；
/// <see cref="Unknown"/> 是算不出，只能进缺口清单。
/// </summary>
public enum PlanRiskVerdict : byte
{
    /// <summary>算得出、但读不到数（三个量里至少一个未知）。不许当成安全。</summary>
    Unknown = 0,

    /// <summary>最坏情况下也活（剩余血量 &gt; 0）。唯一可以作为"安全证据"的一档。</summary>
    Survives = 1,

    /// <summary>最好情况下活、最坏情况下死。要报风险，且不许当安全证据。</summary>
    AtRisk = 2,

    /// <summary>最好情况下也死。方案不可行。</summary>
    Dies = 3
}
