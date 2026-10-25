using System.Text;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练日志的 CSV 序列化：一份列名 + 若干行，写出去时按 RFC 4180 转义。
/// <para>
/// 存在的理由是"手写对齐出过错"：旧的行是 22 个 `string.Format` 字段拼上 5 个手工带前导逗号的
/// ruler 列，表头 27 列与行 22+5 列两处独立维护；少一个逗号就把 `raw_potency` 与 `ruler_mean`
/// 粘成 `28410287.8`，行少一列而表头仍是 27 列，读数却"看着正常"。这里列数由 <see cref="AddRow"/>
/// 当场校验，那类 bug 变成构造期的异常，不再是日志里一个粘住的字段。
/// </para>
/// </summary>
internal sealed class CsvTable
{
    private static readonly char[] QuoteTriggers = [',', '"', '\r', '\n'];

    private readonly string[] _columns;
    private readonly List<string[]> _rows = [];

    /// <summary>表头写过没有：`WriteTo` 可多次调用，表头只写一次。</summary>
    private bool _headerWritten;

    /// <summary>已经写出去的行数；之后每次 `WriteTo` 只续写新增的行。</summary>
    private int _written;

    /// <summary>收列名。列名为空或重名当场抛——那种表头切不回同一组字段，读数没人对得上。</summary>
    public CsvTable(params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Length == 0)
            throw new ArgumentException("CSV table needs at least one column.", nameof(columns));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            if (string.IsNullOrWhiteSpace(column))
                throw new ArgumentException("CSV column name cannot be empty.", nameof(columns));
            if (!seen.Add(column))
                throw new ArgumentException($"Duplicate CSV column name '{column}'.", nameof(columns));
        }

        _columns = (string[])columns.Clone();
    }

    /// <summary>
    /// 加一行。字段数与列数不等当场抛（消息里带期望/实际列数）：少一个逗号**不会**再
    /// 悄悄写成一行 26 个字段。
    /// </summary>
    public void AddRow(params string[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != _columns.Length)
        {
            throw new InvalidOperationException(
                $"CSV row has {values.Length} fields, expected {_columns.Length} "
                + $"(columns: {string.Join('|', _columns)}).");
        }

        _rows.Add((string[])values.Clone());
    }

    /// <summary>
    /// 写表头再逐行。可多次调用：表头只写一次，之后只写还没写出去的行——训练循环每代调一次
    /// 就能把曲线刷到盘上，中途被杀不会丢整份日志。字段含 `,` / `"` / CR / LF 时整段加引号，
    /// 内部的 `"` 写成 `""`（RFC 4180）。
    /// </summary>
    public void WriteTo(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (!_headerWritten)
        {
            writer.WriteLine(FormatRow(_columns));
            _headerWritten = true;
        }

        for (; _written < _rows.Count; _written++)
            writer.WriteLine(FormatRow(_rows[_written]));
    }

    // 一行 = 字段按逗号连起来；转义只在这里做一次，表头与行走同一条路。
    private static string FormatRow(string[] fields)
    {
        var builder = new StringBuilder(64);
        for (var index = 0; index < fields.Length; index++)
        {
            if (index > 0)
                builder.Append(',');
            AppendEscaped(builder, fields[index]);
        }

        return builder.ToString();
    }

    // RFC 4180：需要引号就整段包起来，内部的引号翻倍；不需要就原样写（数字不加引号）。
    private static void AppendEscaped(StringBuilder builder, string field)
    {
        if (field.IndexOfAny(QuoteTriggers) < 0)
        {
            builder.Append(field);
            return;
        }

        builder.Append('"');
        foreach (var character in field)
        {
            if (character == '"')
                builder.Append('"');
            builder.Append(character);
        }

        builder.Append('"');
    }
}
