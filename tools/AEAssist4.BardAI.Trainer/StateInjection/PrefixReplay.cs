using AEAssist4.BardAI.Trainer;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0-④ 前缀重放（方案 b）：把一份 parse 截成"只保留到第 <c>cutIndex</c> 行"的前缀。
///
/// <para>
/// 不建快照、不改 Simulation：前缀就是从零开始、按同一份记录重放到切点。截断后 `DurationMs` 收到切点之后 1 ms，
/// 所以尾段推进几乎不花时间——这正是"每个采样点的前缀成本"要测的量。
/// </para>
/// </summary>
public static class PrefixReplay
{
    /// <summary>切点在可执行施法行里均匀取样的默认个数（每份 parse）。</summary>
    public const int DefaultCutsPerParse = 10;

    /// <summary>
    /// 按 `DirectWorldReplay` 的同一排序（`OrderBy(T)`，稳定）取出的行序列；切点的下标指的是这个序列。
    /// </summary>
    public static IReadOnlyList<FflogsReferenceSequence.ActionRow> SortedRows(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        return parse.Actions.OrderBy(row => row.T).ToList();
    }

    /// <summary>
    /// 只保留排序后第 0..<paramref name="cutIndex"/> 行的前缀 parse；其余字段（gcd 另由调用方给）原样保留。
    /// </summary>
    public static FflogsReferenceSequence Truncate(FflogsReferenceSequence parse, int cutIndex)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var sorted = SortedRows(parse);
        if (cutIndex < 0 || cutIndex >= sorted.Count)
            throw new ArgumentOutOfRangeException(nameof(cutIndex), cutIndex, "cut index is outside the parse's rows");

        var rows = sorted.Take(cutIndex + 1).ToList();
        return parse with
        {
            Actions = rows,
            DurationMs = rows[^1].T + 1,
        };
    }

    /// <summary>
    /// 在可执行施法行（映射过、kind 为 gcd/ogcd、世界里可执行）里，按位置均匀取 <paramref name="count"/> 个切点，
    /// 返回它们在排序序列中的下标（升序）。可执行行不足时返回全部可执行行的下标。
    /// </summary>
    public static IReadOnlyList<int> CutIndices(FflogsReferenceSequence parse, int count)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var sorted = SortedRows(parse);
        var executable = new List<int>(sorted.Count);
        for (var index = 0; index < sorted.Count; index++)
        {
            var row = sorted[index];
            if (row.Mapped && (row.Kind is "gcd" or "ogcd") && DirectWorldReplay.IsExecutable(row.Id))
                executable.Add(index);
        }

        if (executable.Count <= count)
            return executable;

        var picked = new List<int>(count);
        for (var slot = 0; slot < count; slot++)
            picked.Add(executable[(int)((long)slot * (executable.Count - 1) / Math.Max(1, count - 1))]);
        return picked.Distinct().ToList();
    }
}
