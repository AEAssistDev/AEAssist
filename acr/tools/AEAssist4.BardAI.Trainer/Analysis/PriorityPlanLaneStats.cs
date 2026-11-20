namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条车道上计划被接受的记账：接受、过期、候选域里没有、退回贪心。</summary>
internal sealed class PriorityPlanLaneStats
{
    /// <summary>计划动作当帧确实在候选里，照打。</summary>
    public int Accepted { get; set; }

    /// <summary>计划条目已经过期（回放走到它后面一个容差以外）。</summary>
    public int Stale { get; set; }

    /// <summary>计划动作不在当帧候选里：世界不认（前提不满足／复唱没转好／被替代技顶掉）。</summary>
    public int NotCandidate { get; set; }

    /// <summary>本格没有可用计划，退回贪心。</summary>
    public int Fallback { get; set; }

    /// <summary>这一格被问到的总次数。</summary>
    public int Waits => Accepted + Fallback;

    /// <summary>计划接受率（分母是"被问到且计划有话说"的格子）。</summary>
    public double Acceptance => Waits == 0 ? 0 : (double)Accepted / Waits;
}
