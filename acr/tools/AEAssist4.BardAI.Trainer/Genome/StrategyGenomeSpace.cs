using System.Text.Json;

using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 搜索空间：基因组里「今天有消费者」的那些维，加上可选的 <see cref="SearchSpace"/> 覆盖。
///
/// <para>
/// 覆盖的规矩是**不静默**：space 文件给的取值域优先（它是运行时的唯一权威），但它与本基因组声明的域不一致时
/// 每条差异都进 <see cref="Overrides"/>，由调用方打出来；space 里出现基因组没有的旋钮直接报错——
/// 那说明搜索维度与基因组建模不是同一份世界。
/// </para>
/// <para>
/// 待接线维永远不会出现在这里：<see cref="Genome"/> 的 pending 维没有旋钮，本类也不提供按名字取域的入口。
/// </para>
/// </summary>
internal sealed class StrategyGenomeSpace
{
    private readonly Dictionary<SearchKnob, IReadOnlyList<long>> _values;
    private readonly List<string> _overrides = [];

    /// <summary>用基因组（与可选的 space 覆盖）造空间。</summary>
    /// <param name="genome">基因组。</param>
    /// <param name="space">可选的 space 文件；null 表示用基因组自己声明的域。</param>
    public StrategyGenomeSpace(StrategyGenome genome, SearchSpace? space = null)
    {
        Genome = genome;
        var declared = genome.SearchableDimensions
            .Where(d => d.Knob is not null)
            .ToDictionary(d => d.Knob!.Value, d => d);

        _values = [];
        foreach (var dim in declared.Values)
        {
            _values[dim.Knob!.Value] = dim.Values ?? [];
        }

        if (space is null)
        {
            return;
        }

        foreach (var range in space.Knobs)
        {
            // 这里不需要再判「是不是本基因组的维」：`space.Knobs` 只能来自 `SearchKnobs.All`，
            // 而可搜索维就是那 11 个旋钮，两边是同一份闭集。pending 维没有旋钮，压根进不到这一步
            // （它们会在 `RejectPendingKnobNames` 里被按「还没有消费者」单独报错）。
            var dim = declared[range.Knob];

            _values[range.Knob] = range.Values;
            var before = dim.Values is null ? "integer-range" : string.Join(",", dim.Values);
            var after = string.Join(",", range.Values);
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                _overrides.Add($"{SearchKnobs.Name(range.Knob)}: {before} -> {after}");
            }
        }
    }

    /// <summary>
    /// space 文件里出现「声明了但还没有消费者」的维名时，按 pending 单独报错。
    ///
    /// <para>
    /// 为什么要在 <see cref="SearchSpace.Load"/> 之前先看一眼：pending 维不是 <see cref="SearchKnob"/>，
    /// 直接交给空间解析器只会得到一句 `unknown knob`——那句话是给拼错的旋钮用的，把「design 里写了、消费者在 M4」
    /// 与「你打错字了」混成一句，是最容易让人把待接线维度当成已被搜的那种误导。
    /// </para>
    /// </summary>
    /// <param name="path">space 文件路径（经 <see cref="RepositoryPath"/> 解析）。</param>
    /// <param name="genome">用来查 pending 名单的基因组。</param>
    public static void RejectPendingKnobNames(string path, StrategyGenome genome)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resolved = RepositoryPath.Resolve(path);
        if (!File.Exists(resolved))
        {
            // 文件不存在交给 `SearchSpace.Load` 报它那句（同一条错误只该有一处出处）。
            return;
        }

        var origin = RepositoryPath.Display(resolved);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(resolved));
        }
        catch (JsonException)
        {
            // 坏 JSON 也交给 `SearchSpace.Parse`：它会带上自己的位置信息。
            return;
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("knobs", out var knobs)
                || knobs.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var entry in knobs.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("knob", out var name)
                    || name.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var text = name.GetString();
                if (text is not null && genome.PendingDimensions.Any(d => d.Name == text))
                {
                    throw new InvalidDataException(
                        $"{origin}: '{text}' is a declared gene dimension without a consumer yet "
                        + "(see 'search genome' pending list).");
                }
            }
        }
    }

    /// <summary>被描述的那份基因组。</summary>
    public StrategyGenome Genome { get; }

    /// <summary>全部可搜索旋钮，按 <see cref="SearchKnobs.All"/> 的声明序。</summary>
    public IReadOnlyList<SearchKnob> Knobs => Genome.Knobs;

    /// <summary>离散维（有效取值域多于一项）：穷举的对象。</summary>
    public IReadOnlyList<SearchKnob> DiscreteKnobs =>
        Knobs.Where(k => ValuesOf(k).Count > 1).ToArray();

    /// <summary>钉死维（space 只给了一个取值）：既不穷举也不采样，等于把这条基因钉在唯一合法值上。</summary>
    public IReadOnlyList<SearchKnob> PinnedKnobs =>
        Knobs.Where(k => ValuesOf(k).Count == 1).ToArray();

    /// <summary>区间维（没有离散域）：CMA-ES 的采样对象，按 <see cref="SearchKnobs.Range"/> 归一化。</summary>
    public IReadOnlyList<SearchKnob> IntegerRangeKnobs =>
        Knobs.Where(k => ValuesOf(k).Count == 0).ToArray();

    /// <summary>非离散维 = 区间维 + 钉死维；它们不参与穷举。</summary>
    public IReadOnlyList<SearchKnob> ContinuousKnobs =>
        Knobs.Where(k => ValuesOf(k).Count <= 1).ToArray();

    /// <summary>space 文件与基因组声明的差异（空表示一致）。</summary>
    public IReadOnlyList<string> Overrides => _overrides;

    /// <summary>某个旋钮的有效取值域；连续旋钮返回空表。</summary>
    /// <param name="knob">旋钮。</param>
    public IReadOnlyList<long> ValuesOf(SearchKnob knob) =>
        _values.TryGetValue(knob, out var values) ? values : [];

    /// <summary>有效账目：可搜维固定，离散/区间与两个规模按覆盖后的域重算。</summary>
    public StrategyGenomeCounts Counts()
    {
        var discrete = DiscreteKnobs.Count;
        var points = 1L;
        foreach (var knob in DiscreteKnobs)
        {
            points = Multiply(points, ValuesOf(knob).Count);
        }

        // 区间维的档数只由 `SearchKnobs.Range` 决定：space 不给值它们就不是离散维，给了值它们就进上面的乘积；
        // 只给一个取值就是钉死，既不进乘积也不进档数。
        var lattice = 1L;
        foreach (var knob in IntegerRangeKnobs)
        {
            var (min, max) = SearchKnobs.Range(knob);
            lattice = Multiply(lattice, Math.Max(1, max - min + 1));
        }

        return Genome.Counts() with
        {
            DiscreteDimensions = discrete,
            ContinuousDimensions = Knobs.Count - discrete,
            IntegerRangeDimensions = IntegerRangeKnobs.Count,
            DiscretePoints = points,
            SearchablePoints = Multiply(points, lattice),
        };
    }

    /// <summary>饱和乘法：档数只是账目，溢出时报 `long.MaxValue` 而不是绕成负数。</summary>
    private static long Multiply(long left, long right) =>
        left > long.MaxValue / Math.Max(1, right) ? long.MaxValue : left * right;
}
