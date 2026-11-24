using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一轮 receding-horizon 回放的读数：世界侧读数、前瞻的开销与改动量；耗时只进控制台，md 不渲染。
/// </summary>
/// <param name="Reading">这一次回放的世界读数。</param>
/// <param name="GcdDecisions">GCD 车道真正做过重解的决策数。</param>
/// <param name="CandidatesOffered">这些决策点上一共被问到多少条候选。</param>
/// <param name="ChangedFromGreedy">重解结果与贪心不同、并照着重解打出去的次数。</param>
/// <param name="OgcdFallbacks">oGCD 车道"有候选可问、却没交出自己答案"的次数；空候选与容量拒绝在车道入口另计。</param>
/// <param name="Regret">按被选中动作聚合的模型后悔值（Top 5）。</param>
/// <param name="Damage">这一把回放的伤害日志（逐来源对比用，不进报告正文）。</param>
/// <param name="OgcdResolveMisses">oGCD 车道模型认不出任何候选（缺动作或不合法）的次数。</param>
/// <param name="OgcdGreedyDeclined">oGCD 车道里生产贪心判"这一帧不该织"而照它退出的次数。</param>
/// <param name="OgcdSingleSlots">oGCD 车道里当帧只剩 1 个 weave 槽的决策点数。</param>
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
