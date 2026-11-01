namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// R1.4 的**严格**外部认证匹配器：与 <see cref="FidelityMeasurement"/> 的回归棘轮分开，因为两者的分母
/// 口径不一样，混用会让"棘轮没退步"被读成"世界复现了日志"。
///
/// 三条硬规则（`docs/plans/2026-10-30-bard-top20-refactor-review.md` §4.4）：
/// 1. **按 (动作, 目标, 成功事件类型) 一对一**。同一份日志事件不能匹配两个世界事件，反之亦然；
///    只用 `(actionId, lane)` 配对会让"打在 boss 上"和"打在自己身上"的同名动作互相顶替。
/// 2. **双向遗漏都要报**：precision（世界多出来的）与 recall（日志没被复现的）分别给分母，
///    不能只统计"已映射记录的召回率"——那等于把世界漏掉的动作从分母里删掉。
/// 3. **±100 ms 是对 cast start**，与棘轮同一个锚点，但这里不许对每个 parse 自由平移：
///    允许的平移只有全局固定的 t=0 对齐（`calibration` 拟合后冻结）。
///
/// 这个类只做纯计算，不读日志、不读世界：输入两组已解码的事件，输出配对与遗漏。
/// </summary>
public static class FidelityStrictMatcher
{
    /// <summary>严格口径的 cast 配对容差；与棘轮同一个数，但这里不许逐 parse 平移。</summary>
    public const long CastWindowMs = 100;

    /// <summary>参与严格匹配的一条日志动作：动作、目标、类别。</summary>
    public readonly record struct StrictLogEvent(uint ActionId, bool IsGcd, long TargetId, long AtMs);

    /// <summary>参与严格匹配的一条世界执行：动作、目标、类别、实际提交时刻。</summary>
    public readonly record struct StrictWorldEvent(uint ActionId, bool IsGcd, long TargetId, long AtMs);

    /// <summary>
    /// 一条不能进分母的日志事件与原因。**排除必须显式**：`unknown` 不许当作"没有机会"，
    /// 排除了什么、排了多少都要能数出来（§4.4 最后一条）。
    /// </summary>
    public readonly record struct StrictExclusion(StrictLogEvent Event, string Reason);

    /// <summary>
    /// 配对本身（日志序号 → 世界序号）。计数只回答"多少条"，行级对账表要的是**哪一条配哪一条**：
    /// 计划 §4.1 要求逐条记 `世界事件 ID` 与 `匹配关系`，没有这一层就只能报汇总数。
    /// 序号是调用方两张列表里的位置，不在这里重新编号。
    /// </summary>
    public readonly record struct StrictPair(int LogIndex, int WorldIndex);

    /// <summary>
    /// 严格配对结果。`LogTotal` / `WorldTotal` 是**各自全部**事件数（排除的另计），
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
        /// <summary>日志侧被复现的比例。分母 0 时返回 0（不伪装成 1）。</summary>
        public double Recall => LogTotal <= 0 ? 0d : (double)Matched / LogTotal;

        /// <summary>世界侧确实对应日志的比例。分母 0 时返回 0。</summary>
        public double Precision => WorldTotal <= 0 ? 0d : (double)Matched / WorldTotal;

        /// <summary>
        /// 双向遗漏率：两个方向都不许藏。`recall` 单独看会让"世界少打很多"看起来无害
        /// （分母是日志），`precision` 单独看又会让"世界漏打"看起来无害（分母是世界）。
        /// </summary>
        public double MissRate => LogTotal + WorldTotal <= 0
            ? 0d
            : (double)((LogTotal - Matched) + (WorldTotal - Matched)) / (LogTotal + WorldTotal);

        /// <summary>
        /// 每一对成功的配对（日志序号 → 世界序号）。默认空：手写 <see cref="StrictMatch"/> 的调用点
        /// 不该被迫多传一个列表。行级对账表读这一项，见 <see cref="StrictPair"/>。
        /// </summary>
        public IReadOnlyList<StrictPair> Pairs { get; init; } = [];
    }

    /// <summary>
    /// 一对一严格配对。按日志事件的 `(AtMs, ActionId)` 顺序逐条找**最近**的未用世界事件；
    /// 动作、车道、目标三者必须全部相等，时间差在 <see cref="CastWindowMs"/> 以内。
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

                // 目标是**键的一部分**，不是偏好项：同名动作打在 add 上与打在 boss 上是两件事，
                // 差 0 ms 也不能算复现。没有记录目标的日志事件（`target: none`）由调用方
                // 显式列进 exclusions，不许在这里放宽成"目标随便对"——放宽了就没有人看得见。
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
    /// 把一条带全局时间偏移的日志序列平移后再配对。**这个偏移必须是冻结的**：
    /// 正式认证里它来自 calibration 拟合或 t=0 对齐，不允许逐 parse 搜索最有利的偏移
    /// （那等于给每个 parse 单独挑一个能过的尺子）。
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
