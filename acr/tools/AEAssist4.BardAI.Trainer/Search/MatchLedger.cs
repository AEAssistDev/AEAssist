using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一场自对弈的账：候选对某个联赛成员，同一批副本上配对，四道门各过没过。
///
/// <para>
/// 一行一场，追加写（`matches.jsonl`）。它既是对阵史，也是 PFSP 的胜率来源：
/// 成员"赢"= 这场候选被拒（<see cref="Accepted"/> 为 false）。
/// </para>
/// </summary>
/// <param name="GeneratedOn">批次日期（显式给）。</param>
/// <param name="Tag">联赛标签。</param>
/// <param name="Round">第几轮自对弈。</param>
/// <param name="Challenger">候选指纹。</param>
/// <param name="Opponent">对手（联赛成员）指纹。</param>
/// <param name="Set">集名。</param>
/// <param name="Copies">副本数。</param>
/// <param name="DecisionChanges">两侧决策哈希不同的副本数。</param>
/// <param name="Accepted">这一场候选是否被接受。</param>
/// <param name="PotencyPassed">G1。</param>
/// <param name="DamagePassed">G2。</param>
/// <param name="PrinciplesPassed">G3。</param>
/// <param name="HardSetPassed">G4；没跑 hard set 时为 null。</param>
/// <param name="Detail">三道门的读数摘要（一行）。</param>
internal sealed record MatchRecord(
    string GeneratedOn,
    string Tag,
    int Round,
    string Challenger,
    string Opponent,
    string Set,
    int Copies,
    int DecisionChanges,
    bool Accepted,
    bool PotencyPassed,
    bool DamagePassed,
    bool PrinciplesPassed,
    bool? HardSetPassed,
    string Detail)
{
    /// <summary>一行 JSON（不带换行）。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, MatchLedger.JsonOptions);
}

/// <summary>
/// `matches.jsonl` 的读写，以及从账里算 PFSP 需要的成员胜率。
///
/// <para>文件是追加账：同一场写两次就是两场，不做去重——重跑本来就该留下两次记录。</para>
/// </summary>
internal static class MatchLedger
{
    /// <summary>文件名。</summary>
    public const string FileName = "matches.jsonl";

    /// <summary>序列化选项（camelCase，缩进关闭：一行一条）。</summary>
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    /// <summary>联赛目录下的 ledger 路径。</summary>
    public static string PathFor(string directory) => Path.Combine(directory, FileName);

    /// <summary>追加一场；父目录不存在就建。</summary>
    public static void Append(string directory, MatchRecord record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(record);

        var full = RepositoryPath.Resolve(PathFor(directory));
        var parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        File.AppendAllText(full, record.ToJson() + "\n", new UTF8Encoding(false));
    }

    /// <summary>读整本账；文件不存在返回空表，坏行带行号抛出。</summary>
    public static IReadOnlyList<MatchRecord> Read(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var full = RepositoryPath.Resolve(PathFor(directory));
        if (!File.Exists(full))
            return [];

        var rows = new List<MatchRecord>();
        var lineNumber = 0;
        foreach (var line in File.ReadLines(full))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                var record = JsonSerializer.Deserialize<MatchRecord>(line, JsonOptions)
                    ?? throw new InvalidDataException($"match ledger {RepositoryPath.Display(directory)} line {lineNumber} is empty.");
                rows.Add(record);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"match ledger {RepositoryPath.Display(directory)} line {lineNumber} is not a match record: {exception.Message}",
                    exception);
            }
        }

        return rows;
    }

    /// <summary>
    /// 每个联赛成员的胜率：成员赢 = 候选在这一场被拒。
    /// 没打过任何一场的成员不出现在表里（采样器按 0.5 处理）。
    /// </summary>
    public static IReadOnlyDictionary<string, double> WinRates(IEnumerable<MatchRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var wins = new Dictionary<string, int>(StringComparer.Ordinal);
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            totals[record.Opponent] = totals.GetValueOrDefault(record.Opponent) + 1;
            if (!record.Accepted)
                wins[record.Opponent] = wins.GetValueOrDefault(record.Opponent) + 1;
        }

        var rates = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (opponent, total) in totals)
        {
            if (total > 0)
                rates[opponent] = wins.GetValueOrDefault(opponent) / (double)total;
        }

        return rates;
    }

    /// <summary>一行人读摘要（终端与报告共用）。</summary>
    public static string Describe(MatchRecord record) => string.Create(
        CultureInfo.InvariantCulture,
        $"{record.Opponent[..Math.Min(12, record.Opponent.Length)]} n={record.Copies} "
        + $"g1={(record.PotencyPassed ? "pass" : "fail")} g2={(record.DamagePassed ? "pass" : "fail")} "
        + $"g3={(record.PrinciplesPassed ? "pass" : "fail")} "
        + $"g4={(record.HardSetPassed is null ? "-" : record.HardSetPassed.Value ? "pass" : "fail")} "
        + $"verdict={(record.Accepted ? "accept" : "reject")}");
}
