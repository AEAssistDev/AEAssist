namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 单 episode 的 rollout 算力账：顶层前向次数、前向内部的单发边际探针次数、覆盖的决策点数与累计耗时。
/// 耗时只打到控制台，不进报告正文（报告要逐字节可复现）。
/// </summary>
internal readonly record struct PriorityRolloutCost(int Rollouts, int Probes, int Decisions, double ElapsedMs)
{
    /// <summary>一次前向 / 探针的平均耗时（毫秒）；一次都没跑时是 0。</summary>
    public double MeanMs => Rollouts + Probes == 0 ? 0d : ElapsedMs / (Rollouts + Probes);
}
