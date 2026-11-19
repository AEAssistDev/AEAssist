using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 可达状态离线表：键 → 这三格的最优动作序列。只读、可落盘、可按哈希版本化。
///
/// <para>
/// **只收可达状态**：键不是全交叉枚举出来的，而是"某一集真的在某个决策点上出现过"的那一个
/// （`apex-spike.md` 的规模换算：可达 54 条 ≈ 1 小时，全交叉 91800 条 ≈ 73 天）。因此表里一行
/// 对应一条**实测**轨迹上的一个决策点，它的 <see cref="ApexTableEntry.BestPrefix"/> 是重放量出来的。
/// </para>
/// <para>
/// 一个键可能被多个决策点共用（不同集、不同施放号，甚至不同的点恰好同状态）。同键同序列算**重复**，
/// 同键不同序列算**冲突**：冲突是"这张表在状态定义上还不够细"的直接证据，必须报出来而不是静默取一个。
/// 索引取"先按集序、再按施放号"的第一条，保证同样的输入永远给出同一条。
/// </para>
/// </summary>
internal sealed class ApexTable
{
    /// <summary>表文件格式标识；改了键或行的含义就必须改它。</summary>
    internal const string Schema = "apex-table-v1";

    private readonly Dictionary<string, ApexTableEntry> _byKey;
    private readonly Dictionary<string, ApexTableEntry> _byCoarse;
    private readonly HashSet<string> _conflictKeys;

    private ApexTable(
        IReadOnlyList<ApexTableEntry> entries,
        IReadOnlyList<string> sets,
        long prefixMs,
        int advanceSlackMs,
        IReadOnlyList<ApexTablePhaseRow> phases)
    {
        Entries = entries;
        Sets = sets;
        PrefixMs = prefixMs;
        AdvanceSlackMs = advanceSlackMs;
        Phases = phases;

        _byKey = new Dictionary<string, ApexTableEntry>(StringComparer.Ordinal);
        _byCoarse = new Dictionary<string, ApexTableEntry>(StringComparer.Ordinal);
        _conflictKeys = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = 0;
        foreach (var entry in entries)
        {
            if (_byKey.TryGetValue(entry.Key, out var existing))
            {
                if (string.Equals(existing.SequenceToken, entry.SequenceToken, StringComparison.Ordinal))
                    duplicates++;
                else
                    _conflictKeys.Add(entry.Key);
                continue;
            }

            _byKey.Add(entry.Key, entry);
        }

        foreach (var entry in entries)
            _byCoarse.TryAdd(entry.CoarseKey, entry);

        DuplicateKeys = duplicates;
        Hash = ComputeHash(entries);
    }

    /// <summary>表里全部条目，已按（集序，施放号）排好。</summary>
    public IReadOnlyList<ApexTableEntry> Entries { get; }

    /// <summary>建表时覆盖的集（顺序即索引优先级）。</summary>
    public IReadOnlyList<string> Sets { get; }

    /// <summary>建表用的前缀窗口（毫秒）。</summary>
    public long PrefixMs { get; }

    /// <summary>建表用的整场推进余量（毫秒）。</summary>
    public int AdvanceSlackMs { get; }

    /// <summary>建表时每集的爆发窗（相位表的来源，报告用）。</summary>
    public IReadOnlyList<ApexTablePhaseRow> Phases { get; }

    /// <summary>规范行的 SHA-256（小写十六进制）；同参数两次建表必须逐位相同。</summary>
    public string Hash { get; }

    /// <summary>不同键的数量（表真实规模）。</summary>
    public int DistinctKeys => _byKey.Count;

    /// <summary>不同粗键的数量。</summary>
    public int DistinctCoarseKeys => _byCoarse.Count;

    /// <summary>同键同序列的条目数（说明键把不同点合并了，无害）。</summary>
    public int DuplicateKeys { get; }

    /// <summary>同键不同序列的键（说明键不够细，有害）。</summary>
    public IReadOnlyCollection<string> ConflictKeys => _conflictKeys;

    /// <summary>按完整键查表。</summary>
    public bool TryLookup(string key, out ApexTableEntry entry) => _byKey.TryGetValue(key, out entry!);

    /// <summary>按粗键查表（对照实验用）。</summary>
    public bool TryLookupCoarse(string coarseKey, out ApexTableEntry entry) => _byCoarse.TryGetValue(coarseKey, out entry!);

    /// <summary>某集条目数。</summary>
    public int CountFor(string set)
    {
        var count = 0;
        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Set, set, StringComparison.Ordinal))
                count++;
        }

        return count;
    }

    /// <summary>按（集序，施放号）规范排序后建表。</summary>
    internal static ApexTable Build(
        IEnumerable<ApexTableEntry> entries,
        IReadOnlyList<string> sets,
        long prefixMs,
        int advanceSlackMs,
        IReadOnlyList<ApexTablePhaseRow> phases)
    {
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < sets.Count; index++)
            rank[sets[index]] = index;

        var ordered = entries
            .OrderBy(entry => rank.TryGetValue(entry.Set, out var at) ? at : int.MaxValue)
            .ThenBy(static entry => entry.Cast)
            .ThenBy(static entry => entry.AtMs)
            .ToArray();
        return new ApexTable(ordered, sets, prefixMs, advanceSlackMs, phases);
    }

    /// <summary>规范行文本（哈希与逐位比较都用它）。</summary>
    internal static string ComputeHash(IEnumerable<ApexTableEntry> entries)
    {
        var builder = new StringBuilder();
        foreach (var entry in entries)
        {
            builder.Append(entry.Set).Append('|')
                .Append(entry.Cast.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(entry.Key).Append('|')
                .Append(entry.CoarseKey).Append('|')
                .Append(entry.AtMs.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(entry.BaselinePrefix.ToString("F4", CultureInfo.InvariantCulture)).Append('|')
                .Append(entry.BestPrefix.ToString("F4", CultureInfo.InvariantCulture)).Append('|')
                .Append(entry.LeafCount.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(entry.SequenceToken).Append('\n');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>序列化成表文件（缩进、稳定字段顺序、无时间戳——同参数两次落盘必须逐字节相同）。</summary>
    internal string Serialize()
    {
        var file = new ApexTableFile
        {
            Schema = Schema,
            Hash = Hash,
            PrefixMs = PrefixMs,
            AdvanceSlackMs = AdvanceSlackMs,
            Sets = Sets.ToArray(),
            Phases = Phases.ToArray(),
            Entries = Entries.Select(static entry => new ApexTableFileRow
            {
                Set = entry.Set,
                Cast = entry.Cast,
                AtMs = entry.AtMs,
                Key = entry.Key,
                CoarseKey = entry.CoarseKey,
                Domain = entry.Domain,
                BaselinePrefix = entry.BaselinePrefix,
                BestPrefix = entry.BestPrefix,
                LeafCount = entry.LeafCount,
                SlotAtMs = entry.SlotAtMs,
                Steps = entry.Steps.Select(static step => new ApexTableFileStep
                {
                    Catalog = DeviationExperiment.ActionToken(step.Catalog),
                    ActionId = step.ActionId,
                    Kind = step.Kind.ToString(),
                    Target = step.Target,
                    Gain = step.Gain,
                    Coverage = step.Coverage,
                    AtMs = step.AtMs,
                }).ToArray(),
            }).ToArray(),
        };

        return JsonSerializer.Serialize(file, ApexTableJson.Options);
    }

    /// <summary>从表文件重读；哈希对不上就抛（表被改过，不能拿它去对拍）。</summary>
    internal static ApexTable Load(string json)
    {
        var file = JsonSerializer.Deserialize<ApexTableFile>(json, ApexTableJson.Options)
            ?? throw new InvalidDataException("the apex table file is empty.");

        if (!string.Equals(file.Schema, Schema, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"the apex table file says schema '{file.Schema}' but this build reads '{Schema}'.");
        }

        var entries = file.Entries.Select(static row => new ApexTableEntry(
            row.Set,
            row.Cast,
            row.AtMs,
            row.Key,
            row.CoarseKey,
            row.Domain,
            row.BaselinePrefix,
            row.BestPrefix,
            row.LeafCount,
            row.SlotAtMs,
            row.Steps.Select(static step => new ApexTableStep(
                ApexTableJson.ParseCatalog(step.Catalog),
                step.ActionId,
                Enum.Parse<PlanActionKind>(step.Kind, ignoreCase: true),
                step.Target,
                step.Gain,
                step.Coverage,
                step.AtMs)).ToArray())).ToArray();

        var table = new ApexTable(entries, file.Sets, file.PrefixMs, file.AdvanceSlackMs, file.Phases);
        if (!string.Equals(table.Hash, file.Hash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"the apex table file hash is {file.Hash} but its rows hash to {table.Hash}.");
        }

        return table;
    }
}
