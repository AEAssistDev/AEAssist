namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// `search run` 的优化器三选一。
///
/// <para>
/// <see cref="Coordinate"/> 是今天的行为（坐标下降 + 成对评估），默认就是它，逐位不变；
/// <see cref="Discrete"/> 在可搜索的离散维上做确定性笛卡尔穷举；<see cref="CmaEs"/> 只在连续维上跑 CMA-ES。
/// 后两条走 episode 适能（一次评估是一个套餐的聚合目标），不是成对评估——账目里写清口径。
/// </para>
/// </summary>
internal enum GenomeOptimizer
{
    /// <summary>坐标下降（今天的 `search run`，默认）。</summary>
    Coordinate = 0,

    /// <summary>离散穷举：只枚举可搜索的离散基因。</summary>
    Discrete = 1,

    /// <summary>CMA-ES：只采样连续基因，离散基因固定在当前最优值。</summary>
    CmaEs = 2,
}
