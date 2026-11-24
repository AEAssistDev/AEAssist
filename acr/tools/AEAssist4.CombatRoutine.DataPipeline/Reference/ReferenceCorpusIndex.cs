using System.Globalization;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// v2 缓存的目录索引：递归找 `meta.json`，要求同目录 `events.jsonl` 与 `actors.json` 都在，
/// 按 `(report, fight)` 归组、组内按相对路径排序；不看目录名。
/// 与 <c>FactsDotClockCommand.DiscoverMetaFiles</c> 的唯一差别是这里保留同一场的全部候选。
/// </summary>
public static class ReferenceCorpusIndex
{
    /// <summary>建立索引。语料目录不存在抛 `InvalidDataException`。</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Build(string corpus)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(corpus);
        if (!Directory.Exists(corpus))
            throw new InvalidDataException($"corpus directory not found: {corpus}");

        var entries = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var candidates = Directory
            .EnumerateFiles(corpus, "meta.json", SearchOption.AllDirectories)
            .OrderBy(path => Relative(corpus, path), StringComparer.Ordinal);
        foreach (var metaPath in candidates)
        {
            var directory = Path.GetDirectoryName(metaPath)!;
            if (!File.Exists(Path.Combine(directory, "events.jsonl"))
                || !File.Exists(Path.Combine(directory, "actors.json")))
            {
                continue;
            }

            var meta = FflogsCacheReader.ReadMeta(metaPath, Relative(corpus, metaPath));
            var key = Key(meta.ReportCode, meta.FightId);
            if (!entries.TryGetValue(key, out var list))
            {
                list = [];
                entries[key] = list;
            }

            list.Add(directory);
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in entries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var sorted = pair.Value
                .OrderBy(directory => Relative(corpus, directory), StringComparer.Ordinal)
                .ToArray();
            result[pair.Key] = sorted;
        }

        return result;
    }

    /// <summary>索引键：`report/f&lt;fight&gt;`。</summary>
    public static string Key(string reportCode, int fightId) =>
        reportCode + "/f" + fightId.ToString(CultureInfo.InvariantCulture);

    /// <summary>索引键拆回 `(report, fight)`；形状不对抛 `InvalidDataException`。</summary>
    public static (string Report, int Fight) Split(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var slash = key.LastIndexOf('/');
        if (slash <= 0 || slash + 2 >= key.Length || key[slash + 1] != 'f')
            throw new InvalidDataException($"malformed corpus index key '{key}'.");

        var fightText = key[(slash + 2)..];
        if (!int.TryParse(fightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fight))
            throw new InvalidDataException($"malformed corpus index key '{key}'.");

        return (key[..slash], fight);
    }

    private static string Relative(string corpus, string path) =>
        Path.GetRelativePath(corpus, path).Replace('\\', '/');
}
