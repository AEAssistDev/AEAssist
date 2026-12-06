namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 这次搜索在哪些维度上没收全（契约的 <c>truncatedDimensions</c>）。
///
/// <para>
/// 它存在的理由是"前沿空了"推不出"域穷尽"：节点可能因为候选装不下、步数到顶、收益读不出而没被展开，
/// 三者都会让前沿提前空掉，而把"砍了分支"读成"搜完了"会给出 <see cref="PlanSearchStopReason.Exhausted"/>，
/// 那是本仓唯一能当"结论"的档。
/// </para>
/// <para>
/// 三个维度必须分开记，因为处置不同：装不下扩容量（<see cref="PlanCapacity.CandidateActions"/>）、
/// 深度不够抬上限、收益读不出去补那条事实。挤成一个布尔会让"该扩哪一格"变成猜测。
/// </para>
/// </summary>
[Flags]
public enum PlanSearchTruncation : byte
{
    /// <summary>没有截断：前沿空真的等于域（在步数上限内）穷尽。</summary>
    None = 0,

    /// <summary>候选表装不下内核给出的候选（<see cref="IPlanningKernel.CandidateActions"/> 报了截断）。</summary>
    Candidates = 1,

    /// <summary>有分支撞到步数上限。轨迹长度不完整，不是域不完整。</summary>
    Depth = 2,

    /// <summary>某条转移的收益、或某个节点的估值读不出（<c>NaN</c>）。</summary>
    Information = 4,
}
