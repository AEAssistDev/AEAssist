using System.Globalization;
using System.Text;
using System.Text.Json;

using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一张优先级表里的一行：某桶在 GCD 与 oGCD 两条车道上的动作序列（有序、去重）。</summary>
internal sealed class PriorityTableRow
{
    /// <summary>GCD 车道的动作 id 序列（高优先级在前）。</summary>
    public List<uint> Gcd { get; } = [];

    /// <summary>oGCD 车道的动作 id 序列（高优先级在前）。</summary>
    public List<uint> Ogcd { get; } = [];

    /// <summary>GCD 车道显式扣住：这一拍什么都不打（只在安全门允许时由搜索写入）。</summary>
    public bool GcdHeld { get; set; }

    /// <summary>oGCD 车道显式扣住：这一格 weave 空着，留给下一拍。</summary>
    public bool OgcdHeld { get; set; }

    /// <summary>两条车道都没有裁决（既没有序列也没有扣住标记；这样的行不落盘）。</summary>
    public bool IsEmpty => !GcdHeld && !OgcdHeld && Gcd.Count == 0 && Ogcd.Count == 0;
}

/// <summary>
/// 「状态桶 → 动作优先级」表：桶键 → 每条车道一份有序动作 id 列表。
///
/// <para>
/// 语义只有一条：<see cref="PriorityTablePolicy"/> 从列表头往后找，第一条当帧出现在候选域里的就是答案；
/// 一条都不在就退回宿主贪心。所以表里没有"收益""权重"这类需要再解释的数，只有次序。
/// </para>
/// <para>
/// 序列化是**逐字节稳定**的：桶键按序数升序、每桶一行、固定两空格缩进、`\n` 换行、UTF-8 无 BOM、
/// 不含时间戳与随机量。同一张表写两次得到同一个 SHA-256，这是"同 seed 同顺序 → 同一张表"的可核对面。
/// </para>
/// </summary>
internal sealed class PriorityTable
{
    /// <summary>文件里的类型标记（读盘时校验，防止把别的 JSON 当表喂进来）。</summary>
    public const string Kind = "priority-table";

    /// <summary>schema 版本。</summary>
    public const int Version = 1;

    /// <summary>每车道最多保留几条：足够表达"首选 + 三四条退路"，又不会把文件撑成日志。</summary>
    public const int MaxRowLength = 8;

    private readonly SortedDictionary<string, PriorityTableRow> _rows = new(StringComparer.Ordinal);

    /// <summary>
    /// 这张表是在哪个**候选侧**约束档下学出来的（`all` / `hard+order` / …）。
    ///
    /// <para>
    /// 基线侧永远用生产档，所以只记候选侧这一个值就够；不带这个字段的旧表按 `all` 读回。
    /// 写进 JSON 是为了让读数自证"这一次是宽域"——不记的话，`hard+order` 学出来的表
    /// 与 `all` 学出来的表长得一样，事后无法区分。
    /// </para>
    /// </summary>
    public string CandidateProfile { get; set; } = BardConstraintProfile.Default.ToString();

    /// <summary>表里出现的桶数（只算真的被写过动作的桶）。</summary>
    public int BucketCount => _rows.Count;

    /// <summary>全部车道条目数（桶 × 车道 × 动作）。</summary>
    public int EntryCount
    {
        get
        {
            var count = 0;
            foreach (var row in _rows.Values)
                count += row.Gcd.Count + row.Ogcd.Count;
            return count;
        }
    }

    /// <summary>桶键的稳定升序列表。</summary>
    public IReadOnlyList<string> Keys => [.. _rows.Keys];

    /// <summary>取某桶某车道的动作序列；没有这个桶就返回 false。</summary>
    public bool TryGet(PriorityBucket bucket, bool isGcd, out IReadOnlyList<uint> actions) =>
        TryGet(bucket, isGcd, out actions, out _);

    /// <summary>
    /// 取某桶某车道的裁决。桶存在即返回 true；<paramref name="held"/> 为真表示这一车道被**显式扣住**
    /// （空的序列不是"没有裁决"，而是"这一拍不打"）。
    /// </summary>
    public bool TryGet(PriorityBucket bucket, bool isGcd, out IReadOnlyList<uint> actions, out bool held)
    {
        if (_rows.TryGetValue(bucket.Key, out var row))
        {
            actions = isGcd ? row.Gcd : row.Ogcd;
            held = isGcd ? row.GcdHeld : row.OgcdHeld;
            return held || actions.Count > 0;
        }

        actions = [];
        held = false;
        return false;
    }

    /// <summary>表里是否已经有这个桶（两条车道任一非空）。</summary>
    public bool HasBucket(PriorityBucket bucket) => _rows.ContainsKey(bucket.Key);

    /// <summary>
    /// 写一整行：顺序就是优先级。去重、截到 <see cref="MaxRowLength"/>、丢掉 0；
    /// 两条车道都空时把整桶删掉（空行等于没有这个桶）。
    /// </summary>
    public void Set(PriorityBucket bucket, bool isGcd, IReadOnlyList<uint> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (!_rows.TryGetValue(bucket.Key, out var row))
        {
            // 键空间有 138240 个可能值，表只留走过的桶；到顶就**拒绝**而不是悄悄丢掉一行——
            // 静默丢行会让"表里没有这个桶"与"这个桶没学过"变成同一件事。
            if (_rows.Count >= PriorityBucket.MaxBuckets)
            {
                throw new InvalidOperationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"priority table already holds {_rows.Count} buckets (cap {PriorityBucket.MaxBuckets}); "
                    + $"refusing to add '{bucket.Key}'."));
            }

            row = new PriorityTableRow();
            _rows[bucket.Key] = row;
        }

        var lane = isGcd ? row.Gcd : row.Ogcd;
        if (isGcd)
            row.GcdHeld = actions.Count == 0;
        else
            row.OgcdHeld = actions.Count == 0;

        lane.Clear();
        for (var index = 0; index < actions.Count && lane.Count < MaxRowLength; index++)
        {
            var actionId = actions[index];
            if (actionId == 0 || lane.Contains(actionId))
                continue;
            lane.Add(actionId);
        }

        if (row.IsEmpty)
            _rows.Remove(bucket.Key);
    }

    /// <summary>复制一张表（坐标上升每一步都基于副本，接受才替换当前表）。</summary>
    public PriorityTable Clone()
    {
        var clone = new PriorityTable();
        clone.CandidateProfile = CandidateProfile;
        foreach (var pair in _rows)
        {
            var row = new PriorityTableRow
            {
                GcdHeld = pair.Value.GcdHeld,
                OgcdHeld = pair.Value.OgcdHeld,
            };
            row.Gcd.AddRange(pair.Value.Gcd);
            row.Ogcd.AddRange(pair.Value.Ogcd);
            clone._rows[pair.Key] = row;
        }

        return clone;
    }

    /// <summary>稳定 JSON（见类型注释里的三条格式约定）。</summary>
    public string ToJson()
    {
        var builder = new StringBuilder();
        builder.Append("{\n");
        builder.Append("  \"kind\": \"").Append(Kind).Append("\",\n");
        builder.Append("  \"version\": ").Append(Version.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        builder.Append("  \"candidateProfile\": \"").Append(CandidateProfile).Append("\",\n");

        if (_rows.Count == 0)
        {
            builder.Append("  \"buckets\": []\n");
        }
        else
        {
            builder.Append("  \"buckets\": [\n");
            var index = 0;
            foreach (var pair in _rows)
            {
                builder.Append("    { \"key\": \"").Append(pair.Key).Append("\", \"gcd\": ");
                AppendLane(builder, pair.Value.Gcd);
                builder.Append(", \"ogcd\": ");
                AppendLane(builder, pair.Value.Ogcd);
                AppendHolds(builder, pair.Value);
                builder.Append(" }");
                builder.Append(++index < _rows.Count ? ",\n" : "\n");
            }

            builder.Append("  ]\n");
        }

        builder.Append("}\n");
        return builder.ToString();
    }

    /// <summary>把表写到磁盘（父目录不存在就建），返回绝对路径。</summary>
    public string Write(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(full, ToJson(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return full;
    }

    /// <summary>从磁盘读回一张表；形状或版本不对抛 <see cref="InvalidDataException"/>。</summary>
    public static PriorityTable Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var text = File.ReadAllText(path);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"priority table '{path}' is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"priority table '{path}' is not a JSON object.");

            if (!root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String
                || !string.Equals(kind.GetString(), Kind, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"priority table '{path}' does not declare kind '{Kind}'.");
            }

            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || version.GetInt32() != Version)
            {
                throw new InvalidDataException($"priority table '{path}' has an unsupported version.");
            }

            if (!root.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"priority table '{path}' has no 'buckets' array.");

            var table = new PriorityTable();
            if (root.TryGetProperty("candidateProfile", out var candidateProfile))
            {
                if (candidateProfile.ValueKind != JsonValueKind.String
                    || !BardConstraintProfile.TryParse(candidateProfile.GetString(), out var parsedProfile))
                {
                    throw new InvalidDataException($"priority table '{path}' has an invalid 'candidateProfile'.");
                }

                table.CandidateProfile = parsedProfile.ToString();
            }

            foreach (var item in buckets.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String)
                {
                    throw new InvalidDataException($"priority table '{path}' has a bucket without a key.");
                }

                var keyText = key.GetString()!;
                if (PriorityBucket.BurstDistanceTierOfKey(keyText) >= PriorityBucket.BurstDistanceTierCount)
                {
                    throw new InvalidDataException(
                        $"priority table '{path}' has bucket '{keyText}' without the window-distance dimension; "
                        + "re-run `search table` to write a table in the current key shape.");
                }

                if (table._rows.ContainsKey(keyText))
                    throw new InvalidDataException($"priority table '{path}' repeats bucket '{keyText}'.");

                var row = new PriorityTableRow();
                ReadLane(item, "gcd", row.Gcd, path, keyText);
                ReadLane(item, "ogcd", row.Ogcd, path, keyText);
                ReadHolds(item, row, path, keyText);
                if (row.GcdHeld && row.Gcd.Count > 0 || row.OgcdHeld && row.Ogcd.Count > 0)
                    throw new InvalidDataException($"priority table '{path}' bucket '{keyText}' both holds and lists a lane.");
                if (row.IsEmpty)
                    throw new InvalidDataException($"priority table '{path}' has an empty bucket '{keyText}'.");

                table._rows[keyText] = row;
            }

            return table;
        }
    }

    private static void AppendLane(StringBuilder builder, List<uint> actions)
    {
        builder.Append('[');
        for (var index = 0; index < actions.Count; index++)
        {
            if (index > 0)
                builder.Append(", ");
            builder.Append(actions[index].ToString(CultureInfo.InvariantCulture));
        }

        builder.Append(']');
    }

    // 扣住标记只在真的有车道被扣住时出现：没有它的表与加这个字段之前的表逐字节相同。
    private static void AppendHolds(StringBuilder builder, PriorityTableRow row)
    {
        if (!row.GcdHeld && !row.OgcdHeld)
            return;

        builder.Append(", \"hold\": [");
        var first = true;
        foreach (var lane in new[] { ("gcd", row.GcdHeld), ("ogcd", row.OgcdHeld) })
        {
            if (!lane.Item2)
                continue;

            if (!first)
                builder.Append(", ");
            builder.Append('"').Append(lane.Item1).Append('"');
            first = false;
        }

        builder.Append(']');
    }

    private static void ReadHolds(JsonElement item, PriorityTableRow row, string path, string key)
    {
        if (!item.TryGetProperty("hold", out var hold))
            return;

        if (hold.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"priority table '{path}' bucket '{key}' has a non-array 'hold'.");

        foreach (var entry in hold.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"priority table '{path}' bucket '{key}' has a non-string 'hold' entry.");

            switch (entry.GetString())
            {
                case "gcd":
                    row.GcdHeld = true;
                    break;
                case "ogcd":
                    row.OgcdHeld = true;
                    break;
                default:
                    throw new InvalidDataException(
                        $"priority table '{path}' bucket '{key}' has an unknown hold lane '{entry.GetString()}'.");
            }
        }
    }

    private static void ReadLane(JsonElement item, string name, List<uint> lane, string path, string key)
    {
        if (!item.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"priority table '{path}' bucket '{key}' has no '{name}' array.");

        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetUInt32(out var actionId) || actionId == 0)
                throw new InvalidDataException($"priority table '{path}' bucket '{key}' has an invalid '{name}' entry.");

            if (lane.Count >= MaxRowLength)
                throw new InvalidDataException($"priority table '{path}' bucket '{key}' '{name}' is longer than {MaxRowLength}.");

            if (lane.Contains(actionId))
                throw new InvalidDataException($"priority table '{path}' bucket '{key}' repeats action {actionId} in '{name}'.");

            lane.Add(actionId);
        }
    }
}
