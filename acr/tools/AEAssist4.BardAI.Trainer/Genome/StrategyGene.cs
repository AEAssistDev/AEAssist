namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 一项基因：一组同族的策略数据维度，报告里一项基因占一行。
/// 基因自身不带搜索语义，只负责归族与记账；搜索器只认 <see cref="SearchableDimensions"/>。
/// </summary>
internal sealed class StrategyGene
{
    /// <summary>造一项基因。</summary>
    /// <param name="kind">六项之一。</param>
    /// <param name="name">报告用的短名（英文小写 kebab）。</param>
    /// <param name="declared">这一族声明的口径。</param>
    /// <param name="dimensions">本族的维度，顺序即报告顺序。</param>
    public StrategyGene(
        StrategyGeneKind kind,
        string name,
        string declared,
        IReadOnlyList<StrategyGeneDimension> dimensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Kind = kind;
        Name = name;
        Declared = declared;
        Dimensions = dimensions;
    }

    /// <summary>六项之一。</summary>
    public StrategyGeneKind Kind { get; }

    /// <summary>报告用的短名：<c>song-axis</c> / <c>burst-axis</c> / <c>dot-policy</c> …</summary>
    public string Name { get; }

    /// <summary>这一族声明的口径。</summary>
    public string Declared { get; }

    /// <summary>本族的全部维度，顺序即报告与穷举顺序。</summary>
    public IReadOnlyList<StrategyGeneDimension> Dimensions { get; }

    /// <summary>今天有消费者的维度（进搜索空间的只有这些）。</summary>
    public IReadOnlyList<StrategyGeneDimension> SearchableDimensions =>
        Dimensions.Where(d => d.Searchable).ToArray();

    /// <summary>今天没有消费者的维度，只进报告。</summary>
    public IReadOnlyList<StrategyGeneDimension> PendingDimensions =>
        Dimensions.Where(d => !d.Searchable).ToArray();

    /// <summary>一行的右列：本族维度账目。</summary>
    public string Summary() =>
        $"declared={Dimensions.Count} searchable={SearchableDimensions.Count} pending={PendingDimensions.Count}";
}
