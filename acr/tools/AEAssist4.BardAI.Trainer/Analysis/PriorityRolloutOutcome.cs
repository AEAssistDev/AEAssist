using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一轮 receding-horizon 回放的读数：世界侧的三个数 + 前瞻本身的开销与改动量。
///
/// <para>
/// 耗时只打到控制台，**md 不渲染它**：报告要逐字节可复现，墙钟读数天然不可复现。
/// 报告里出现的只有 <see cref="Cost"/> 的整数计数（前向次数、决策点数）。
/// </para>
/// </summary>
/// <param name="Horizon">前瞻的 GCD 拍数。</param>
/// <param name="BeamWidth">续打序列数（1 = 纯贪心续打）。</param>
/// <param name="Reading">这一次回放的世界读数。</param>
/// <param name="GcdDecisions">GCD 车道真正做过重解的决策数。</param>
/// <param name="CandidatesOffered">这些决策点上一共被问到多少条候选（平均候选数 = 它 / 决策数）。</param>
/// <param name="ChangedFromGreedy">重解结果与贪心不同、并照着重解打出去的次数。</param>
/// <param name="OgcdFallbacks">oGCD 车道"有候选可问、却没交出自己答案"的次数（缺动作 / 贪心判不该织）；车道入口退出另计。</param>
/// <param name="Regret">按被选中动作聚合的模型后悔值（Top 5）。</param>
/// <param name="Damage">这一把回放的伤害日志（逐来源对比用，不进报告正文）。</param>
/// <param name="OgcdDecisions">oGCD 车道真正走到重解那一层的决策点数。</param>
/// <param name="OgcdResolved">oGCD 车道重解出结果（交给世界）的条数。</param>
/// <param name="OgcdChangedFromGreedy">oGCD 车道重解结果与贪心不同的条数。</param>
/// <param name="OgcdCapacityRejections">oGCD 车道被容量门拒绝的次数。</param>
/// <param name="OgcdResolveMisses">oGCD 车道模型缺动作 / 候选全不合法的次数。</param>
/// <param name="OgcdResolveMisses">oGCD 车道模型认不出任何候选（缺动作或不合法）的次数。</param>
/// <param name="OgcdEmptyCandidates">oGCD 车道候选为空的次数。</param>
/// <param name="OgcdGreedyDeclined">oGCD 车道里生产贪心判"这一帧不该织"而照它退出的次数（frame 没有可比的模型基线）。</param>
/// <param name="OgcdSingleSlots">oGCD 车道里当帧只剩 1 个 weave 槽的决策点数（容量读数确实被用到）。</param>
/// <param name="Ledger">逐决策点后悔值 ledger（默认档为空）。</param>
/// <param name="Cost">算力账：前向次数与累计耗时（耗时只进控制台）。</param>
/// <param name="Lanes">参与重解的车道写法（`Gcd` / `Gcd+Ogcd`）。</param>
internal sealed record PriorityRolloutOutcome(
    int Horizon,
    int BeamWidth,
    PriorityReplayReading Reading,
    int GcdDecisions,
    int CandidatesOffered,
    int ChangedFromGreedy,
    int OgcdFallbacks,
    IReadOnlyList<PriorityRegretRow> Regret,
    IReadOnlyList<DiagnosticDamageEvent> Damage,
    int OgcdDecisions,
    int OgcdResolved,
    int OgcdChangedFromGreedy,
    int OgcdCapacityRejections,
    int OgcdResolveMisses,
    int OgcdEmptyCandidates,
    int OgcdGreedyDeclined,
    int OgcdSingleSlots,
    PriorityRegretLedger Ledger,
    PriorityRolloutCost Cost,
    string Lanes)
{
    /// <summary>平均每次重解看到的候选数。</summary>
    public double MeanCandidates => GcdDecisions == 0 ? 0 : CandidatesOffered / (double)GcdDecisions;
}

/// <summary>
/// 一条"模型后悔值"：重解决策换掉贪心动作时，模型认为这一换多赚了多少（按动作聚合）。
/// </summary>
/// <param name="ActionId">被选中的动作 id。</param>
/// <param name="Key">动作键名（查不到给 `action:{id}`）。</param>
/// <param name="Count">被选中且与贪心不同的次数。</param>
/// <param name="MeanRegret">每次换掉的平均模型增量（期望伤害）。</param>
internal sealed record PriorityRegretRow(uint ActionId, string Key, int Count, double MeanRegret);
