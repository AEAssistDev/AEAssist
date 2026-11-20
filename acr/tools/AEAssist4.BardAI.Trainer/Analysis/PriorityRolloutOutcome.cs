using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一轮 receding-horizon 回放的读数：世界侧的三个数 + 前瞻本身的开销与改动量。
///
/// <para>
/// 时间不进这里：报告要逐字节可复现，耗时只打到控制台，供人看"这一档配置跑得起不起"。
/// </para>
/// </summary>
/// <param name="Horizon">前瞻的 GCD 拍数。</param>
/// <param name="BeamWidth">续打序列数（1 = 纯贪心续打）。</param>
/// <param name="Reading">这一次回放的世界读数。</param>
/// <param name="GcdDecisions">GCD 车道真正做过重解的决策数。</param>
/// <param name="CandidatesOffered">这些决策点上一共被问到多少条候选（平均候选数 = 它 / 决策数）。</param>
/// <param name="ChangedFromGreedy">重解结果与贪心不同、并照着重解打出去的次数。</param>
/// <param name="OgcdFallbacks">oGCD 车道退回贪心的次数。</param>
/// <param name="Regret">按被选中动作聚合的模型后悔值（Top 5）。</param>
/// <param name="Damage">这一把回放的伤害日志（逐来源对比用，不进报告正文）。</param>
internal sealed record PriorityRolloutOutcome(
    int Horizon,
    int BeamWidth,
    PriorityReplayReading Reading,
    int GcdDecisions,
    int CandidatesOffered,
    int ChangedFromGreedy,
    int OgcdFallbacks,
    IReadOnlyList<PriorityRegretRow> Regret,
    IReadOnlyList<DiagnosticDamageEvent> Damage)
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
