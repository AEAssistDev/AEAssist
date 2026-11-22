namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 一项基因：一组同族的策略数据维度（design §4 的一行）。
///
/// <para>
/// 基因自身不带搜索语义，只负责把它们归族并记账：本族有几维、几维今天有消费者、几维还待接线。
/// 搜索器只认 <see cref="SearchableDimensions"/>，这是「不搜不生效的数」在数据面上的落点。
/// </para>
/// </summary>
internal sealed class StrategyGene
{
    /// <summary>造一项基因。</summary>
    /// <param name="kind">六项之一。</param>
    /// <param name="name">报告用的短名（英文小写 kebab）。</param>
    /// <param name="declared">design §4 里这一行声明的口径（英文一句话，避免与 i18n 规则冲突）。</param>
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

    /// <summary>design §4 里这一行声明的口径。</summary>
    public string Declared { get; }

    /// <summary>本族的全部维度，顺序即报告与穷举顺序。</summary>
    public IReadOnlyList<StrategyGeneDimension> Dimensions { get; }

    /// <summary>今天有消费者的维度（进搜索空间的只有这些）。</summary>
    public IReadOnlyList<StrategyGeneDimension> SearchableDimensions =>
        Dimensions.Where(d => d.Searchable).ToArray();

    /// <summary>今天没有消费者的维度（必须在报告里标 pending，搜索器拒绝使用）。</summary>
    public IReadOnlyList<StrategyGeneDimension> PendingDimensions =>
        Dimensions.Where(d => !d.Searchable).ToArray();

    /// <summary>本族是否已经有可写点：false 表示整族都是 pending。</summary>
    public bool HasConsumer => Dimensions.Any(d => d.Searchable);

    /// <summary>一行的右列：本族维度账目（几维声明、几维可搜、几维待接线）。</summary>
    public string Summary() =>
        $"declared={Dimensions.Count} searchable={SearchableDimensions.Count} pending={PendingDimensions.Count}";
}
