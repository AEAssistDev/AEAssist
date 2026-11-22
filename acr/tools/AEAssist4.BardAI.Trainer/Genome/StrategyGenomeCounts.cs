using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 基因组账目：声明维度 vs 可搜索维度的对比，外加「离散组合」与「联合空间」两个规模。
///
/// <para>
/// 这张表就是报告里「搜索到底覆盖了多少」的那一行：<see cref="DeclaredDimensions"/> 是 design §4 写下的口径，
/// <see cref="SearchableDimensions"/> 是今天真有消费者的口径，<see cref="PendingDimensions"/> 是两者之差。
/// </para>
/// <para>
/// 两个规模必须分开看，别把 <see cref="DiscretePoints"/> 当成搜索空间大小：
/// 它只是「有显式取值表的那些维」的笛卡尔积；四个爆发窗头偏移是**整数区间**维（今天是 [0,3]），
/// 各有 <see cref="IntegerRangeDimensions"/> 条、每条 4 档，联合空间是
/// <see cref="SearchablePoints"/> = <see cref="DiscretePoints"/> × 4⁴。写成一行账目就是为了不让读者把
/// 32000 当成 8192000。
/// </para>
/// </summary>
internal sealed record StrategyGenomeCounts(
    int Genes,
    int DeclaredDimensions,
    int SearchableDimensions,
    int PendingDimensions,
    int DiscreteDimensions,
    int ContinuousDimensions,
    int IntegerRangeDimensions,
    long DiscretePoints,
    long SearchablePoints,
    IReadOnlyList<string> PendingNames)
{
    /// <summary>一行账目（固定顺序、固定小数位，便于两次运行逐字节比对）。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"genes={Genes} declared={DeclaredDimensions} searchable={SearchableDimensions} pending={PendingDimensions} "
        + $"discrete={DiscreteDimensions} continuous={ContinuousDimensions} integerRange={IntegerRangeDimensions} "
        + $"discretePoints={DiscretePoints} searchablePoints={SearchablePoints}");

    /// <summary>待接线维度的名字，逗号分隔；没有就是 <c>-</c>。</summary>
    public string DescribePending() =>
        PendingNames.Count == 0 ? "-" : string.Join(",", PendingNames);
}
