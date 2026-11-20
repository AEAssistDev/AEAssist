using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>联赛快照里的一个旋钮值。</summary>
/// <param name="Knob">旋钮。</param>
/// <param name="Value">那一轮冠军在这个旋钮上的值。</param>
internal sealed record LeagueKnob(SearchKnob Knob, long Value);

/// <summary>
/// 联赛快照里的一行读数：某个集上冠军相对**起点装配**的配对差摘要。
///
/// <para>
/// 记的是相对起点、不是相对上一代冠军——这样每个成员都挂在同一个原点上，
/// PFSP 拿它算胜率时不会因为"谁先入库"而偏袒。
/// </para>
/// </summary>
/// <param name="Set">集名。</param>
/// <param name="Copies">配对副本数。</param>
/// <param name="DecisionChanges">两侧决策哈希不同的副本数。</param>
/// <param name="DeltaRatioMedian">ΔRatio 的中位。</param>
/// <param name="RatioPositive">ΔRatio &gt; 0 的副本数。</param>
/// <param name="RatioNegative">ΔRatio &lt; 0 的副本数。</param>
/// <param name="RatioPValue">ΔRatio 的精确双侧符号检验 p。</param>
/// <param name="DeltaPotencyMedian">ΔPolicyPotency 的中位（原始威力）。</param>
/// <param name="DeltaDamageMedian">ΔDamageDealt 的中位（世界结算伤害）。</param>
internal sealed record LeagueReading(
    string Set,
    int Copies,
    int DecisionChanges,
    double DeltaRatioMedian,
    int RatioPositive,
    int RatioNegative,
    double RatioPValue,
    double DeltaPotencyMedian,
    double? DeltaDamageMedian)
{
    /// <summary>从一次配对评估折出一行。</summary>
    /// <param name="eval">配对评估结果。</param>
    public static LeagueReading From(SearchEval eval)
    {
        ArgumentNullException.ThrowIfNull(eval);
        return new LeagueReading(
            eval.Set,
            eval.Copies,
            eval.DecisionChanges,
            eval.RatioDelta.Median,
            eval.RatioDelta.Positive,
            eval.RatioDelta.Negative,
            eval.RatioDelta.SignTestPValue,
            eval.PotencyDelta.Median,
            eval.DamageDelta.Median);
    }
}

/// <summary>
/// 联赛快照：一轮冠军的**不可变记录**，供下一轮当对手、供报告画曲线。
///
/// <para>
/// 它不是 `PolicySnapshot` 的替代：装配正文原样嵌在 `policy` 里（仍然是
/// `paired-assembly-v1`），这样读回冠军时只有一份解析器；这份快照额外记的是
/// "它在哪些集上、相对起点赢了多少"，也就是 PFSP 要用的胜率原料。
/// </para>
/// </summary>
/// <param name="Schema">文件 schema。</param>
/// <param name="GeneratedOn">生成日（命令行给，不读时钟）。</param>
/// <param name="Tag">自对弈批次的标签，同一个 tag 的联赛互相比较。</param>
/// <param name="Fingerprint">装配指纹，等于 <see cref="Scenario.PolicyAssembly.Hash"/>。</param>
/// <param name="Assembly">装配本体。</param>
/// <param name="Knobs">这一代冠军的旋钮值（按 <see cref="SearchKnobs.All"/> 顺序）。</param>
/// <param name="Readings">逐集读数（按集名排序）。</param>
internal sealed record LeagueSnapshot(
    string Schema,
    string GeneratedOn,
    string Tag,
    string Fingerprint,
    PolicyAssembly Assembly,
    IReadOnlyList<LeagueKnob> Knobs,
    IReadOnlyList<LeagueReading> Readings)
{
    /// <summary>当前 schema。</summary>
    public const string SchemaVersion = "self-play-league-v1";

    /// <summary>折一份快照；读数为空是错的（没有读数就算不出胜率）。</summary>
    /// <param name="generatedOn">生成日。</param>
    /// <param name="tag">批次标签。</param>
    /// <param name="assembly">装配本体。</param>
    /// <param name="point">冠军点（用来记旋钮值）。</param>
    /// <param name="readings">逐集配对读数。</param>
    public static LeagueSnapshot Create(
        string generatedOn,
        string tag,
        PolicyAssembly assembly,
        SearchPoint point,
        IEnumerable<SearchEval> readings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(generatedOn);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(readings);

        var knobs = new List<LeagueKnob>();
        foreach (var knob in SearchKnobs.All)
        {
            if (point.TryGet(knob, out var value))
                knobs.Add(new LeagueKnob(knob, value));
        }

        var rows = readings
            .Select(LeagueReading.From)
            .OrderBy(row => row.Set, StringComparer.Ordinal)
            .ToList();

        var snapshot = new LeagueSnapshot(
            SchemaVersion,
            generatedOn,
            tag.Trim(),
            assembly.Hash,
            assembly,
            knobs,
            rows);
        snapshot.Validate();
        return snapshot;
    }

    /// <summary>自检：指纹与装配一致、读数非空且集名不重复。</summary>
    public void Validate()
    {
        if (!string.Equals(Schema, SchemaVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"league snapshot schema '{Schema}' is not '{SchemaVersion}'.");
        if (string.IsNullOrWhiteSpace(GeneratedOn))
            throw new InvalidDataException("league snapshot needs a generated-on date.");
        if (string.IsNullOrWhiteSpace(Tag))
            throw new InvalidDataException("league snapshot needs a tag.");
        if (!string.Equals(Fingerprint, Assembly.Hash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"league snapshot fingerprint '{Fingerprint}' does not match its assembly '{Assembly.Hash}'.");
        }

        if (Readings.Count == 0)
            throw new InvalidDataException("league snapshot has no readings; a member without a score cannot be an opponent.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Readings)
        {
            if (!seen.Add(row.Set))
                throw new InvalidDataException($"league snapshot repeats set '{row.Set}'.");
        }
    }

    /// <summary>一行人读摘要。</summary>
    public string Describe()
    {
        var parts = Readings.Select(row => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{row.Set}={row.DeltaRatioMedian:P3}"));
        return $"{Fingerprint[..Math.Min(8, Fingerprint.Length)]} tag={Tag} {string.Join(' ', parts)}";
    }
}
