using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>`WORLD use` 行里的充能池读数：<c>chg=x/y</c>，<c>x</c> 是提交后的实时层数、<c>y</c> 是池上限。</summary>
internal readonly record struct WorldUseCharge(int Current, int Max);

/// <summary>
/// 一条 `WORLD use` 行（只保留库存账要用的列）。
/// <para>
/// <see cref="ChargesBefore"/> 是这一发打出前池里的层数，也就是账本判据里的 <c>c</c>；它缺失（旧探针、或该动作没有充能池、
/// 或读不到）时是 <c>null</c>，不是 0——`chg=` 与 `chgBefore=` 里的 <c>-</c> 都表示读不到，只有真的 0 才写 0。
/// </para>
/// </summary>
/// <param name="AtMs">战斗内毫秒（`t=`）；同一份日志里有多次战斗时按 <c>t</c> 回退切分（见 <see cref="WorldUseLogDocument.SessionStarts"/>）。</param>
/// <param name="ActionId">动作 id（`id=`）。</param>
/// <param name="Key">动作键（`key=`）。</param>
/// <param name="Ok">这一发是否真的打出（`ok=1`）；失败的发不消耗库存。</param>
/// <param name="ChargesBefore">`chgBefore=`；缺列、写 <c>-</c>、或整份日志早于该列上线时为 null（未知）。</param>
internal sealed record WorldUseRecord(
    long AtMs,
    uint ActionId,
    string Key,
    string Kind,
    string Lane,
    bool Ok,
    WorldUseCharge? Charges,
    int? ChargesBefore);

/// <summary>
/// 一段日志的解析计数，全部按行数、不做任何去重；<see cref="UnparsedLines"/> 是认出了 `WORLD use` 但字段读不出来的那些。
/// </summary>
/// <param name="TotalLines">日志总行数（末尾换行不算一行）。</param>
/// <param name="ChargesBeforeLines">带 <c>chgBefore=</c> 数值（不是 <c>-</c>）的行数：这些行才能当账本的 <c>c</c>。</param>
internal sealed record WorldUseLogStats(
    int TotalLines,
    int UseLines,
    int OkLines,
    int UnparsedLines,
    int ChargesBeforeLines);

/// <summary>
/// 一份日志的解析结果。<see cref="SessionStarts"/> 是必要的：模拟器的日志文件按小时追加，每次 `--combat-run` 都从
/// <c>t=100</c> 重新起算，所以同一份文件里会叠着多场战斗。`t` 一旦回退就开新的一段；不分段的话两场里同一毫秒的团辅
/// 会被并成同一个窗，窗数与窗内发数都会翻倍。每段从 <c>t</c> 的局部原点起算，段内单调。
/// </summary>
/// <param name="Records">按文件顺序解析出的施放行（同一段内 <see cref="WorldUseRecord.AtMs"/> 单调不减）。</param>
/// <param name="Stats">解析计数。</param>
/// <param name="SessionStarts">每一段在 <see cref="Records"/> 里的起始下标；第一段恒为 0。</param>
internal sealed record WorldUseLogDocument(
    IReadOnlyList<WorldUseRecord> Records,
    WorldUseLogStats Stats,
    IReadOnlyList<int> SessionStarts)
{
    /// <summary>日志里有几段战斗。</summary>
    public int SessionCount => SessionStarts.Count;

    /// <summary>第 <paramref name="index"/> 段在 <see cref="Records"/> 里的半开区间 <c>[Start, End)</c>。</summary>
    public (int Start, int End) SessionRange(int index)
    {
        if (index < 0 || index >= SessionStarts.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Log session index is out of range.");

        var start = SessionStarts[index];
        var end = index + 1 < SessionStarts.Count ? SessionStarts[index + 1] : Records.Count;
        return (start, end);
    }
}

/// <summary>
/// `WORLD use` 行的解析器：一段日志文本 → <see cref="WorldUseLogDocument"/>。
/// <para>
/// 按 <c>key=value</c> 拆而不按列位：探针的字段是逐年加出来的（<c>chgBefore</c> 就是后来补的），列位会随版本漂移，
/// 键名才是契约；认不出的键直接丢掉，所以加列不会破坏解析。也不抛——这是读真机产物的入口，截断行、半行、别的组件的输出
/// 都是常态，一行读不出来只记一笔 <see cref="WorldUseLogStats.UnparsedLines"/>。只认 `| WORLD use |` 行，
/// `status` / `gauge` / `cd` 等一律忽略（它们不是事件流）。
/// </para>
/// </summary>
internal static class WorldUseLog
{
    /// <summary>行内标记：探针把 `WORLD use` 写在消息中段，标记之前是时间与级别。</summary>
    public const string UseMarker = "| WORLD use |";

    private const string FieldTime = "t";
    private const string FieldId = "id";
    private const string FieldKey = "key";
    private const string FieldKind = "kind";
    private const string FieldLane = "lane";
    private const string FieldOk = "ok";
    private const string FieldCharges = "chg";
    private const string FieldChargesBefore = "chgBefore";

    /// <summary>读一份日志文件（UTF-8，按行）。读不到文件时抛 <see cref="IOException"/>，由命令层转成退出码。</summary>
    public static WorldUseLogDocument ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllText(path));
    }

    /// <summary>解析一段日志文本。</summary>
    public static WorldUseLogDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<WorldUseRecord> records = [];
        List<int> sessionStarts = [0];
        var totalLines = 0;
        var useLines = 0;
        var okLines = 0;
        var unparsedLines = 0;
        var chargesBeforeLines = 0;
        var sessionMaxMs = long.MinValue;
        var position = 0;
        while (position < text.Length)
        {
            var lineEnd = text.IndexOf('\n', position);
            if (lineEnd < 0)
                lineEnd = text.Length;

            var line = text.AsSpan(position, lineEnd - position);
            position = lineEnd + 1;
            totalLines++;

            if (line.Length > 0 && line[^1] == '\r')
                line = line[..^1];

            var marker = line.IndexOf(UseMarker, StringComparison.Ordinal);
            if (marker < 0)
                continue;

            useLines++;
            if (!TryParseUse(line[(marker + UseMarker.Length)..], out var record))
            {
                unparsedLines++;
                continue;
            }

            if (record.Ok)
                okLines++;
            if (record.ChargesBefore is not null)
                chargesBeforeLines++;

            // t 回退 = 探针进程重启（模拟器每次 --combat-run 都从 100 重新起算）；同一段内 t 可以相等（同一毫秒多发）。
            if (records.Count > 0 && record.AtMs < sessionMaxMs)
            {
                sessionStarts.Add(records.Count);
                sessionMaxMs = record.AtMs;
            }
            else if (records.Count == 0 || record.AtMs > sessionMaxMs)
            {
                sessionMaxMs = record.AtMs;
            }

            records.Add(record);
        }

        return new WorldUseLogDocument(
            records,
            new WorldUseLogStats(totalLines, useLines, okLines, unparsedLines, chargesBeforeLines),
            sessionStarts);
    }

    // 一条 use 行：`| t=... | key=... | ...`。只认键名，缺 t/id/key 的任何一条都算读不出来。
    private static bool TryParseUse(ReadOnlySpan<char> fields, out WorldUseRecord record)
    {
        record = null!;

        var atMs = long.MinValue;
        uint actionId = 0;
        string? key = null;
        var kind = "-";
        var lane = "-";
        var ok = false;
        WorldUseCharge? charges = null;
        int? chargesBefore = null;

        while (!fields.IsEmpty)
        {
            var separator = fields.IndexOf('|');
            var token = (separator < 0 ? fields : fields[..separator]).Trim();
            fields = separator < 0 ? default : fields[(separator + 1)..];

            if (token.IsEmpty)
            {
                if (separator < 0)
                    break;
                continue;
            }

            var equals = token.IndexOf('=');
            if (equals <= 0)
                return false;

            var name = token[..equals].Trim();
            var value = token[(equals + 1)..].Trim();

            if (name.SequenceEqual(FieldTime))
            {
                if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out atMs))
                    return false;
            }
            else if (name.SequenceEqual(FieldId))
            {
                if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out actionId))
                    return false;
            }
            else if (name.SequenceEqual(FieldKey))
            {
                key = value.ToString();
            }
            else if (name.SequenceEqual(FieldKind))
            {
                kind = value.ToString();
            }
            else if (name.SequenceEqual(FieldLane))
            {
                lane = value.ToString();
            }
            else if (name.SequenceEqual(FieldOk))
            {
                ok = value.SequenceEqual("1");
            }
            else if (name.SequenceEqual(FieldCharges))
            {
                if (!TryParseCharge(value, out charges))
                    return false;
            }
            else if (name.SequenceEqual(FieldChargesBefore))
            {
                if (!TryParseChargesBefore(value, out chargesBefore))
                    return false;
            }
        }

        if (atMs == long.MinValue || actionId == 0 || string.IsNullOrEmpty(key))
            return false;

        record = new WorldUseRecord(atMs, actionId, key, kind, lane, ok, charges, chargesBefore);
        return true;
    }

    // `chg=x/y`；`-` 与缺列都表示读不到。
    private static bool TryParseCharge(ReadOnlySpan<char> value, out WorldUseCharge? charge)
    {
        charge = null;
        if (value.SequenceEqual("-"))
            return true;

        var slash = value.IndexOf('/');
        if (slash <= 0)
            return false;

        if (!int.TryParse(value[..slash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var current)
            || !int.TryParse(value[(slash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var max)
            || current < 0
            || max < 1)
        {
            return false;
        }

        charge = new WorldUseCharge(current, max);
        return true;
    }

    // `chgBefore=n` 或 `-`；缺列由调用方按「没这个键」处理。`-` 落成 null 而不是 0：0 是池里真的空了。
    private static bool TryParseChargesBefore(ReadOnlySpan<char> value, out int? chargesBefore)
    {
        chargesBefore = null;
        if (value.SequenceEqual("-"))
            return true;

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            return false;

        chargesBefore = parsed;
        return true;
    }
}
