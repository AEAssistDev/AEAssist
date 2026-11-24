using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 基因组账目：声明维度 vs 可搜索维度的对比，外加离散组合与联合空间两个规模。
/// <see cref="DiscretePoints"/> 只乘有显式取值表的维；整数区间维的档数另乘进 <see cref="SearchablePoints"/>，两者不要混用。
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

    /// <summary>未接线维度的名字，逗号分隔；没有就是 <c>-</c>。</summary>
    public string DescribePending() =>
        PendingNames.Count == 0 ? "-" : string.Join(",", PendingNames);
}
