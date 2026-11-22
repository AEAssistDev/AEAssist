using System.Globalization;
using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 基因组的一维：要么是一个已有消费者的可搜索旋钮，要么是一条「声明了但今天没有消费者」的待接线维度。
///
/// <para>
/// 这一层的存在意义是把「设计里写了什么」和「今天真能移动什么」分开记账：<see cref="Searchable"/> 为真时
/// <see cref="Knob"/> 指向 <see cref="SearchKnob"/>，值直接经 <see cref="SearchPoint"/> 写进排班面；
/// 为假时 <see cref="Pending"/> 写明缺哪个消费者，搜索器据此**拒绝**把它当维度，而不是静默当作已搜。
/// </para>
/// <para>
/// 离散（<see cref="Values"/> 非空且多于一项）与连续（只有区间）的区别只影响搜索器怎么用它：
/// 穷举要枚举 <see cref="Values"/>，CMA-ES 只在连续维上采样。
/// </para>
/// </summary>
internal sealed class StrategyGeneDimension
{
    private StrategyGeneDimension(
        string name,
        SearchKnob? knob,
        long current,
        string currentText,
        IReadOnlyList<long>? values,
        string? pending)
    {
        Name = name;
        Knob = knob;
        Current = current;
        CurrentText = currentText;
        Values = values;
        Pending = pending;
    }

    /// <summary>维度名：可搜索维用 <see cref="SearchKnobs.Name"/> 的 kebab 名，待接线维用 <c>gene.dim</c> 点分名。</summary>
    public string Name { get; }

    /// <summary>对应的搜索旋钮；待接线维为 null，搜索器据此拒绝它。</summary>
    public SearchKnob? Knob { get; }

    /// <summary>今天的生产取值（可搜索维）；待接线维记 0，人读的取值看 <see cref="CurrentText"/>。</summary>
    public long Current { get; }

    /// <summary>人读的今天取值：可搜索维是数字，待接线维是生产行为的简述。</summary>
    public string CurrentText { get; }

    /// <summary>离散取值域；连续维与待接线维都是 null。</summary>
    public IReadOnlyList<long>? Values { get; }

    /// <summary>待接线的理由（缺哪个消费者）；可搜索维为 null。</summary>
    public string? Pending { get; }

    /// <summary>今天能不能搜：只有装配里存在可写点（<see cref="Knob"/> 非 null）才算。</summary>
    public bool Searchable => Knob is not null;

    /// <summary>连续维：可搜索但没有离散取值域（或只有单一取值）。</summary>
    public bool Continuous => Knob is not null && Values is not { Count: > 1 };

    /// <summary>旋钮的合法区间（来自 <see cref="SearchKnobs.Range"/>）；待接线维退化成单点。</summary>
    public (long Min, long Max) Range =>
        Knob is { } knob ? SearchKnobs.Range(knob) : (Current, Current);

    /// <summary>造一个可搜索维：<paramref name="values"/> 为 null 表示连续维，否则是离散取值域。</summary>
    /// <param name="knob">搜索旋钮（决定名字与区间）。</param>
    /// <param name="current">今天在生产装配里的取值。</param>
    /// <param name="values">离散取值域；null 表示连续维。</param>
    public static StrategyGeneDimension ForKnob(
        SearchKnob knob,
        long current,
        IReadOnlyList<long>? values)
    {
        if (values is { Count: 0 })
        {
            throw new ArgumentException("empty value domain", nameof(values));
        }

        return new StrategyGeneDimension(
            SearchKnobs.Name(knob),
            knob,
            current,
            current.ToString(CultureInfo.InvariantCulture),
            values,
            pending: null);
    }

    /// <summary>造一个待接线维：声明在 design 里，但今天的生产装配没有对应可写点。</summary>
    /// <param name="name">点分维度名（<c>gene.dim</c>）。</param>
    /// <param name="currentText">生产行为简述（今天的取值）。</param>
    /// <param name="pending">缺哪个消费者，以及它按 design 落在哪个任务。</param>
    public static StrategyGeneDimension ForPending(string name, string currentText, string pending)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new StrategyGeneDimension(name, knob: null, 0, currentText, values: null, pending);
    }

    /// <summary>一行的右列：可搜索维给「今天值 + 离散域或区间」，待接线维给「pending: 理由」。</summary>
    public string Describe()
    {
        if (!Searchable)
        {
            return $"pending ({CurrentText}) -> {Pending}";
        }

        var (min, max) = Range;
        var kind = Continuous ? "continuous" : "discrete";
        var domain = Continuous
            ? $"range=[{min},{max}]"
            : $"values=[{string.Join(",", Values!)}]";
        return $"{Current} searchable {kind} {domain}";
    }
}
