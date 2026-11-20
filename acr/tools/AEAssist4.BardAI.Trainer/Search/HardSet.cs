using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// critic 的 hard set：从 `analyze deviation` 的最贵偏离里挑出的决策点。
///
/// <para>
/// 它不是"再跑一遍三轴"，而是把"当前策略已知会被换掉的那个动作"钉成一组副本。
/// G4 只在这些副本上看候选有没有退步——联赛里赢得多、但在已知难点上掉威力，仍然拒。
/// </para>
/// </summary>
/// <param name="Set">集名（决定上哪份 parse）。</param>
/// <param name="Rank">副本 rank（与 `eval scenario` 的 rank 同义）。</param>
/// <param name="Category">`analyze deviation` 的类别代号。</param>
/// <param name="Lane">车道（`gcd` / `ogcd`）。</param>
/// <param name="LaneIndex">车道内决策序号。</param>
/// <param name="AtMs">决策时刻。</param>
/// <param name="DeltaPercent">换掉这一格能拿到的前缀威力百分比（越大越贵）。</param>
/// <param name="Action">偏离时换上的目录动作名。</param>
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

/// <summary>一份 hard set 快照（schema `self-play-hard-set-v1`）。</summary>
/// <param name="GeneratedAt">生成时刻（显式给，不读墙钟）。</param>
/// <param name="Tag">联赛/实验标签。</param>
/// <param name="SourceReport">`analyze deviation` 报告路径。</param>
/// <param name="SourceCommand">该报告的命令行。</param>
/// <param name="PrefixMs">报告的前缀截止（0 = 整场）。</param>
/// <param name="Entries">硬点，按 Δ 降序。</param>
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
