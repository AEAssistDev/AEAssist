using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>联赛快照里的一个旋钮值：那一轮冠军在这个旋钮上的取值。</summary>
internal sealed record LeagueKnob(SearchKnob Knob, long Value);

/// <summary>
/// 联赛快照里的一行读数：某个集上冠军相对起点装配的配对差摘要（ΔRatio 中位、正负副本数、符号检验 p、
/// ΔPolicyPotency 与 ΔDamageDealt 的中位）。
///
/// 记的是相对起点、不是相对上一代冠军——这样每个成员都挂在同一个原点上，
/// PFSP 拿它算胜率时不会因为「谁先入库」而偏袒。
/// </summary>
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
/// 联赛快照：一轮冠军的不可变记录，供下一轮当对手、供报告画曲线。
///
/// 它不是 `PolicySnapshot` 的替代：装配正文原样嵌在 <c>policy</c> 里（仍是 `paired-assembly-v1`），
/// 读回冠军时只有一份解析器；这份快照额外记的是「它在哪些集上、相对起点赢了多少」，也就是 PFSP 的胜率原料。
/// </summary>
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
