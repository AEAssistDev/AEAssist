using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// critic 的 hard set 里的一行：一个决策点，以及换掉它最值钱的那条偏离。
/// 每行是「集/副本 rank + 分析类别 + 车道与序号 + 时刻 + 该格前缀威力百分比 + 换上的动作名」。
/// </summary>
internal sealed record HardSetEntry(
    string Set,
    int Rank,
    string Category,
    string Lane,
    int LaneIndex,
    long AtMs,
    double DeltaPercent,
    string Action)
{
    /// <summary>一行的稳定文字（日志与报告用）。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Set}#{Rank} {Category}/{Lane}[{LaneIndex}] at={AtMs} dPct={DeltaPercent:0.####}->{Action}");
}

/// <summary>一份 hard set 快照（schema `self-play-hard-set-v1`）：从 `analyze deviation` 挑出的硬点，按 Δ 降序。</summary>
internal sealed record HardSet(
    string GeneratedAt,
    string Tag,
    string SourceReport,
    string SourceCommand,
    long PrefixMs,
    IReadOnlyList<HardSetEntry> Entries)
{
    /// <summary>schema 版本。</summary>
    public const string SchemaVersion = "self-play-hard-set-v1";

    /// <summary>构造时校验：必填字段非空、entry 不重复、Δ 有限。</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(GeneratedAt);
        ArgumentException.ThrowIfNullOrWhiteSpace(SourceReport);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Set);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Category);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Lane);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Action);
            if (!double.IsFinite(entry.DeltaPercent))
                throw new InvalidDataException($"hard set entry {entry.Describe()} has a non-finite delta.");

            if (!seen.Add(EntryKey(entry)))
                throw new InvalidDataException($"hard set contains {entry.Describe()} twice.");
        }
    }

    /// <summary>去重用的键。</summary>
    public static string EntryKey(HardSetEntry entry) => string.Create(
        CultureInfo.InvariantCulture,
        $"{entry.Set}|{entry.Rank}|{entry.Lane}|{entry.LaneIndex}");
}
