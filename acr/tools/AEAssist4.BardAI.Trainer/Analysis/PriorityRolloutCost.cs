namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 单 episode 的 rollout 算力账：调了几次前向、织了几次边际探针、覆盖几个决策点、累计耗时多少。
///
/// <para>
/// <see cref="Rollouts"/> 是顶层前向评分次数（每个候选 + 每个 oGCD 候选各一次），
/// <see cref="Probes"/> 是前向内部为"这一格再织一发"做的单发边际探针次数，两者都计时、都算进
/// <see cref="ElapsedMs"/>，单列是为了能看出算力花在哪一层。
/// </para>
/// <para>
/// **耗时只打到控制台，不写进报告正文**：报告要逐字节可复现（同一命令跑两次必须一模一样），
/// 而墙钟读数天然不可复现。报告里只出现 <see cref="Rollouts"/> 这类整数计数。
/// </para>
/// </summary>
internal readonly record struct PriorityRolloutCost(int Rollouts, int Probes, int Decisions, double ElapsedMs)
{
    /// <summary>一次前向 / 探针的平均耗时（毫秒）；一次都没跑时是 0。</summary>
    public double MeanMs => Rollouts + Probes == 0 ? 0d : ElapsedMs / (Rollouts + Probes);
}
