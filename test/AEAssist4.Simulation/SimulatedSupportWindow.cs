namespace AEAssist4.Simulation;

/// <summary>
/// 一段绝对的队友支援窗：以"战斗开始"为 0 的毫秒区间。
///
/// 它存在的理由只有一个——「队友跟着我们的爆发走」。周期口径的
/// <see cref="SimulatedPartySpec.SupportStartMs"/> 描述的是"每 120 秒固定第 5 秒"，那种世界里
/// 我们无论把爆发排到哪儿都只能撞上或撞不上那条固定窗口；给一张绝对时刻表，支援窗才会随
/// 我们解出来的爆发时段一起挪。表由调用方声明（世界不认识职业，也不知道歌轴）。
/// </summary>
/// <param name="StartMs">窗口起点，含。</param>
/// <param name="EndMs">窗口终点，不含；必须大于 <paramref name="StartMs"/>。</param>
public readonly record struct SimulatedSupportWindow(long StartMs, long EndMs);
