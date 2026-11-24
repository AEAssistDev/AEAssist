namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 日志跑道里**一段窗间**的逐发充能账：有几发能判、其中几发可无损攒、几发只能相位搬移。
/// <para>
/// 它不截到缺口：场景跑道要把两列钳到 <c>headroom</c>，而日志里没有窗头快照、headroom 本身未知，
/// 钳一个 0 上去会把「可判两发、其中一发可攒」读成「一发都攒不了」。截断留给知道缺口的跑道。
/// </para>
/// <para>
/// 只数带 <c>chgBefore</c> 的施放：判据要的是**这一发打出前**池里的层数 <c>c</c>，<c>chg</c> 是提交后的读数
/// （同帧两发会错），所以没有 <c>chgBefore</c> 的那一发既不算可判、也不猜一个 <c>c</c>。
/// </para>
/// </summary>
/// <param name="JudgeableOutside">窗间带 <c>chgBefore</c> 读数的充能施放数（含后面判成不可攒、只可搬移的）。</param>
/// <param name="BankableOutside">前者中满足无损判据（<see cref="InventoryChargeZone.IsBankable"/>）的发数。</param>
/// <param name="PhaseShiftOutside">前者中只能相位搬移（<see cref="InventoryChargeZone.IsPhaseShiftable"/>）的发数。</param>
/// <param name="PhaseShiftMinDistanceMs">相位搬移那几发里最短的位移（窗头 − 施放时刻）；没有则为 null。取最短是因为前提要求每一发都满足。</param>
internal sealed record LogChargeTally(
    long JudgeableOutside,
    long BankableOutside,
    long PhaseShiftOutside,
    long? PhaseShiftMinDistanceMs)
{
    /// <summary>非充能资源（诗心 / 尾声 / DoT）：没有"攒层"这个概念。</summary>
    public static LogChargeTally None { get; } = new(0, 0, 0, null);
}
