namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **这次搜索在哪些维度上没收全**（计划 §6.3 的 <c>truncatedDimensions</c>）。
///
/// <para>
/// 它存在的理由是"前沿空了"这个事实本身**不足以**推出"域穷尽"。前沿空只说明没有待展开节点，
/// 而节点可能因为三种完全不同的原因没被展开：候选表装不下、轨迹到了步数上限、
/// 某条转移的收益读不出。三者都会让前沿提前空掉，旧实现于是把"我砍掉了分支"
/// 读成"我把域搜完了"，并给出 <see cref="PlanSearchStopReason.Exhausted"/>——
/// 而 <c>Exhausted</c> 是本仓唯一能当"结论"的档。
/// </para>
/// <para>
/// 三个维度**必须分开记**，因为它们对下一步动作的含义不同：
/// 候选装不下要扩容量（<see cref="PlanCapacity.CandidateActions"/>），
/// 深度不够要把长度上限抬上去，收益读不出要去补那条事实（DoT 快照、战斗终点）。
/// 挤成一个布尔会让"该扩哪一格"变成猜测。
/// </para>
/// </summary>
[Flags]
public enum PlanSearchTruncation : byte
{
    /// <summary>没有截断：前沿空真的等于域（在步数上限内）穷尽。</summary>
    None = 0,

    /// <summary>候选表装不下内核给出的候选（<see cref="IPlanningKernel.CandidateActions"/> 报了截断）。</summary>
    Candidates = 1,

    /// <summary>有分支撞到步数上限。<b>轨迹长度</b>不完整，不是域不完整。</summary>
    Depth = 2,

    /// <summary>某条转移的收益、或某个节点的估值读不出（<c>NaN</c>）。</summary>
    Information = 4,
}
