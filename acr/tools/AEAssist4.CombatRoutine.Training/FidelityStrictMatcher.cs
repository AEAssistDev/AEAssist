namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 严格外部认证匹配器：与 <see cref="FidelityMeasurement"/> 的回归棘轮分开，因为两者的分母口径不一样，
/// 混用会让"棘轮没退步"被读成"世界复现了日志"。三条硬规则：
/// 按 (动作, 目标, 类别) 一对一，同一份事件不能匹配两次——只按 (actionId, lane) 配对会让
/// "打在 boss 上"和"打在自己身上"的同名动作互相顶替；precision 与 recall 各给分母，双向遗漏都要报；
/// ±100 ms 对 cast start，只许全局固定的 t=0 平移（`calibration` 拟合后冻结），不许逐 parse 平移。
/// 这个类只做纯计算：输入两组已解码的事件，输出配对与遗漏。
/// </summary>
public static class FidelityStrictMatcher
{
    /// <summary>严格口径的 cast 配对容差；与棘轮同一个数，但这里不许逐 parse 平移。</summary>
    public const long CastWindowMs = 100;

    /// <summary>参与严格匹配的一条日志动作：动作、类别、目标、时刻。</summary>
    public readonly record struct StrictLogEvent(uint ActionId, bool IsGcd, long TargetId, long AtMs);

    /// <summary>参与严格匹配的一条世界执行：动作、类别、目标、实际提交时刻。</summary>
    public readonly record struct StrictWorldEvent(uint ActionId, bool IsGcd, long TargetId, long AtMs);

    /// <summary>一条不能进分母的日志事件与原因：排除必须显式，`unknown` 不许当作"没有机会"。</summary>
    public readonly record struct StrictExclusion(StrictLogEvent Event, string Reason);

    /// <summary>配对本身（日志序号 → 世界序号），序号是调用方两张列表里的位置，行级对账表按它逐条记账。</summary>
    public readonly record struct StrictPair(int LogIndex, int WorldIndex);

    /// <summary>
    /// 严格配对结果。`LogTotal` / `WorldTotal` 是各自全部事件数（排除的另计），
    /// 于是 recall = matched / LogTotal、precision = matched / WorldTotal 都自带真实分母。
    /// </summary>
    public readonly record struct StrictMatch(
        int Matched,
        int LogTotal,
        int WorldTotal,
        int GcdMatched,
        int GcdLogTotal,
        int GcdWorldTotal,
        int OgcdMatched,
        int OgcdLogTotal,
        int OgcdWorldTotal,
        IReadOnlyList<StrictLogEvent> UnmatchedLog,
        IReadOnlyList<StrictWorldEvent> UnmatchedWorld,
        IReadOnlyList<StrictExclusion> Excluded)
    {
        /// <summary>日志侧被复现的比例；分母 0 时返回 0，不伪装成 1。</summary>
        public double Recall => LogTotal <= 0 ? 0d : (double)Matched / LogTotal;

        /// <summary>世界侧确实对应日志的比例；分母 0 时返回 0。</summary>
        public double Precision => WorldTotal <= 0 ? 0d : (double)Matched / WorldTotal;

        /// <summary>双向遗漏率：`recall` 单独看会让"世界少打很多"看起来无害，`precision` 单独看则相反。</summary>
        public double MissRate => LogTotal + WorldTotal <= 0
            ? 0d
            : (double)((LogTotal - Matched) + (WorldTotal - Matched)) / (LogTotal + WorldTotal);

        /// <summary>每一对成功的配对；默认空，行级对账表读这一项。</summary>
        public IReadOnlyList<StrictPair> Pairs { get; init; } = [];
    }

    /// <summary>
    /// 一对一严格配对。按日志事件的 `(AtMs, ActionId)` 顺序逐条找最近的未用世界事件；
    /// 动作、类别、目标三者必须全部相等，时间差在 <see cref="CastWindowMs"/> 以内。
    /// </summary>
    public static StrictMatch Match(
        IReadOnlyList<StrictLogEvent> log,
        IReadOnlyList<StrictWorldEvent> world,
        IReadOnlyList<StrictExclusion>? excluded = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(world);

        var used = new bool[world.Count];
        var unmatchedLog = new List<StrictLogEvent>();
        var pairs = new List<StrictPair>();
        var gcdMatched = 0;
        var ogcdMatched = 0;
        var gcdLogTotal = 0;
        var ogcdLogTotal = 0;
        var gcdWorldTotal = 0;
        var ogcdWorldTotal = 0;

        foreach (var entry in world)
        {
            if (entry.IsGcd)
                gcdWorldTotal++;
            else
                ogcdWorldTotal++;
        }

        for (var logIndex = 0; logIndex < log.Count; logIndex++)
        {
            var entry = log[logIndex];
            if (entry.IsGcd)
                gcdLogTotal++;
            else
                ogcdLogTotal++;

            var best = -1;
            var bestDelta = long.MaxValue;
            for (var candidate = 0; candidate < world.Count; candidate++)
            {
                if (used[candidate])
                    continue;
                var worldEvent = world[candidate];
                if (worldEvent.ActionId != entry.ActionId || worldEvent.IsGcd != entry.IsGcd)
                    continue;

                // 目标是键的一部分：同名动作打在 add 上与打在 boss 上是两件事，差 0 ms 也不算复现。
                // 没有记录目标的日志事件（`target: none`）由调用方显式列进 exclusions，不许在这里放宽。
                if (worldEvent.TargetId != entry.TargetId)
                    continue;

                var delta = Math.Abs(worldEvent.AtMs - entry.AtMs);
                if (delta > CastWindowMs || delta >= bestDelta)
                    continue;

                best = candidate;
                bestDelta = delta;
            }

            if (best < 0)
            {
                unmatchedLog.Add(entry);
                continue;
            }

            used[best] = true;
            pairs.Add(new StrictPair(logIndex, best));
            if (entry.IsGcd)
                gcdMatched++;
            else
                ogcdMatched++;
        }

        var unmatchedWorld = new List<StrictWorldEvent>();
        for (var index = 0; index < world.Count; index++)
        {
            if (!used[index])
                unmatchedWorld.Add(world[index]);
        }

        var matched = gcdMatched + ogcdMatched;
        return new StrictMatch(
            matched,
            log.Count,
            world.Count,
            gcdMatched,
            gcdLogTotal,
            gcdWorldTotal,
            ogcdMatched,
            ogcdLogTotal,
            ogcdWorldTotal,
            unmatchedLog,
            unmatchedWorld,
            excluded ?? [])
        {
            Pairs = pairs,
        };
    }

    /// <summary>
    /// 把一条带全局时间偏移的日志序列平移后再配对。偏移必须冻结（来自 calibration 拟合或 t=0 对齐），
    /// 不允许逐 parse 搜索最有利的偏移。
    /// </summary>
    public static StrictMatch MatchWithOffset(
        IReadOnlyList<StrictLogEvent> log,
        IReadOnlyList<StrictWorldEvent> world,
        long offsetMs,
        IReadOnlyList<StrictExclusion>? excluded = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (offsetMs == 0)
            return Match(log, world, excluded);

        var shifted = new StrictLogEvent[log.Count];
        for (var index = 0; index < log.Count; index++)
        {
            var entry = log[index];
            shifted[index] = entry with { AtMs = entry.AtMs + offsetMs };
        }

        return Match(shifted, world, excluded);
    }
}
