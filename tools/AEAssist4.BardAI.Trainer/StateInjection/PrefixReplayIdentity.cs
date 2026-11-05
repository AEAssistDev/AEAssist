namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0-④ 逐位比较器：判断两次重放在哪个字段上不同。全部比较都是逐元素的结构相等，不做近似。
/// </summary>
public static class PrefixReplayIdentity
{
    /// <summary>
    /// 两次**同输入**的整条或前缀重放的全部可比字段。返回第一处不等的字段名；全部相等返回 null。
    /// </summary>
    public static string? FirstMismatch(PrefixReplayRun left, PrefixReplayRun right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (!left.Rows.SequenceEqual(right.Rows))
            return "rows";
        if (left.Result.TotalDamageDealt != right.Result.TotalDamageDealt)
            return "totalDamageDealt";
        if (!left.Result.DamageLog.SequenceEqual(right.Result.DamageLog))
            return "damageLog";
        if (!left.Result.StatusTimeline.SequenceEqual(right.Result.StatusTimeline))
            return "statusTimeline";
        if (!left.Result.Attempts.SequenceEqual(right.Result.Attempts))
            return "attempts";
        if (!left.Result.QueuedFires.SequenceEqual(right.Result.QueuedFires))
            return "queuedFires";
        return null;
    }

    /// <summary>
    /// 前缀在切点时刻 <paramref name="cutMs"/> 之前（严格小于）的历史，是否与整条重放的同一段逐位相等：
    /// 伤害日志、状态时间轴（按 AtMs &lt; cutMs 截）与前缀覆盖的那些逐行状态读数。
    /// 严格小于是因果边界：同一毫秒的后续行可能在 cutMs 上产生事件，不属于"切点之前"的历史。
    /// 返回第一处不等的字段名；相等返回 null。
    /// </summary>
    public static string? PrefixMismatch(PrefixReplayRun prefix, PrefixReplayRun full, long cutMs)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(full);
        if (prefix.Rows.Count > full.Rows.Count
            || !prefix.Rows.SequenceEqual(full.Rows.Take(prefix.Rows.Count)))
            return "rows";
        var prefixDamage = prefix.Result.DamageLog.Where(entry => entry.AtMs < cutMs);
        var fullDamage = full.Result.DamageLog.Where(entry => entry.AtMs < cutMs);
        if (!prefixDamage.SequenceEqual(fullDamage))
            return "damageLog";
        var prefixStatus = prefix.Result.StatusTimeline.Where(entry => entry.AtMs < cutMs);
        var fullStatus = full.Result.StatusTimeline.Where(entry => entry.AtMs < cutMs);
        if (!prefixStatus.SequenceEqual(fullStatus))
            return "statusTimeline";
        return null;
    }
}
