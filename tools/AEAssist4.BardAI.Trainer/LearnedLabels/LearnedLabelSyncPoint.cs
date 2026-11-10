namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 同步点（计划 §5 第 4 步）：下一个窗口结束 + 尾段。窗口 = 从 Raging Strikes（101）起 20 秒。
/// 同步点之后的伤害不计入标签；截断只在 DoT 残留层面有偏差，所有候选共享同一同步点，因此对比仍公平。
/// </summary>
public static class LearnedLabelSyncPoint
{
    /// <summary>爆发窗口长度（毫秒），与 <c>DirectiveFeatures.PartyBuffDurationMs</c> 同值。</summary>
    public const long WindowMs = 20_000;

    /// <summary>窗口结束后的尾段（毫秒）。</summary>
    public const long TailMs = 5_000;

    // Raging Strikes 的动作 id（窗口起点）。
    private const long RagingStrikesId = 101;

    /// <summary>
    /// 时刻 <paramref name="tMs"/> 所属或之后最近的窗口：第一个 结束时刻 &gt; tMs 的 Raging Strikes 窗口。
    /// <paramref name="sortedRows"/> 必须按时刻升序。没有这样的窗口时返回 Found=false。
    /// </summary>
    public static LearnedLabelWindow WindowAt(IReadOnlyList<FflogsReferenceSequence.ActionRow> sortedRows, long tMs, long durationMs)
    {
        ArgumentNullException.ThrowIfNull(sortedRows);
        foreach (var row in sortedRows)
        {
            if (row.Id != RagingStrikesId)
                continue;
            var end = row.T + WindowMs;
            if (end > tMs)
                return new LearnedLabelWindow(row.T, end, true);
        }

        return new LearnedLabelWindow(durationMs, durationMs, false);
    }

    /// <summary>同步点时刻：窗口结束 + 尾段，夹到 parse 时长；无窗口或结果不晚于切点时取 parse 时长。</summary>
    public static long SyncMs(LearnedLabelWindow window, long tMs, long durationMs)
    {
        if (!window.Found)
            return durationMs;
        var sync = Math.Min(window.EndMs + TailMs, durationMs);
        return sync > tMs ? sync : durationMs;
    }

    /// <summary>只保留时刻 &lt; <paramref name="syncMs"/> 的行，并把 DurationMs 设为同步点（尾段推进到同步点为止）。</summary>
    public static FflogsReferenceSequence Truncate(FflogsReferenceSequence parse, long syncMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var rows = parse.Actions.Where(row => row.T < syncMs).ToList();
        return parse with { Actions = rows, DurationMs = syncMs };
    }
}
