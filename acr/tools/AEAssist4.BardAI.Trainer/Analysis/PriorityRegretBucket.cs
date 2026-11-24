namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 后悔值 ledger 的一个聚合桶：决策类型（车道 + 动作族）× 相位桶，连同条数、两种"没有可比基线"的条数与三个 regret 读数。
/// 三个 regret 读数只在可评条目上算；一条可评都没有时记 NaN（报告写 `n/a`）。
/// </summary>
internal sealed record PriorityRegretBucket(
    string Type,
    string Phase,
    int Count,
    int ScoredCount,
    double MeanRegret,
    double MaxRegret,
    double TotalRegret,
    int IdleCount,
    int UnscoredCount)
{
    /// <summary>桶键（报告第一列的写法）。</summary>
    public string Key => Type + " " + Phase;

    /// <summary>这一桶里"生产贪心这一帧没出手（真弃权）"的条数（<c>GreedyActionId == 0</c>）。</summary>
    public int Idle => IdleCount;

    /// <summary>这一桶里"贪心出手了、它的动作在模型里拿不到分"的条数（不进 regret 均值）。</summary>
    public int Unscored => UnscoredCount;
}
