namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 日志跑道里**一段窗间**的逐发充能账：有几发能判、其中几发可无损攒、几发只能相位搬移。
///
/// <para>
/// <b>为什么它不截到缺口</b>：场景跑道的 <see cref="GapQueue.ChargeNumbers"/> 要把两列钳到
/// <c>headroom</c>（省下的层数超过缺的那几层没有意义）。日志里没有窗头快照，<c>headroom</c>
/// 本身是未知，钳一个 0 上去会把"可判两发、其中一发可攒"读成"一发都攒不了"——那正是这次要修的错。
/// 所以这里存的是**未截断**的逐发计数；截断留给知道缺口的跑道。
/// </para>
/// <para>
/// <b>为什么只数带 chgBefore 的施放</b>：判据要的是**这一发打出前**池里的层数 <c>c</c>。
/// <c>chg</c> 是提交后的读数，拿它减一是另一套算术（同帧两发会错），所以没有 <c>chgBefore</c>
/// 的那一发既不算 <see cref="JudgeableOutside"/>，也不猜一个 <c>c</c>。
/// </para>
/// </summary>
/// <param name="JudgeableOutside">窗间带 <c>chgBefore</c> 读数的充能施放数（含后面判成不可攒、只可搬移的）。</param>
/// <param name="BankableOutside">前者中满足无损判据（<see cref="InventoryChargeZone.IsBankable"/>）的发数。</param>
/// <param name="PhaseShiftOutside">前者中只能相位搬移（<see cref="InventoryChargeZone.IsPhaseShiftable"/>）的发数。</param>
/// <param name="PhaseShiftMinDistanceMs">相位搬移那几发里**最短**的位移（窗头 − 施放时刻）；没有则为 null。
/// 取最短是因为前提要求每一发都满足：只要有一发位移短于复唱，整列的"扣住 = 丢一发"就不成立。</param>
internal sealed record LogChargeTally(
    long JudgeableOutside,
    long BankableOutside,
    long PhaseShiftOutside,
    long? PhaseShiftMinDistanceMs)
{
    /// <summary>非充能资源（诗心 / 尾声 / DoT）：没有"攒层"这个概念。</summary>
    public static LogChargeTally None { get; } = new(0, 0, 0, null);
}
