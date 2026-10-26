using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一个分层桶：决策点数、与人类一致的发数、以及一句"这个桶怎么定义"。</summary>
internal sealed record StratumReading(string Bucket, int N, int Matches, string Definition)
{
    /// <summary>这个桶里的一致率（n = 0 时 0，并由 <see cref="Measured"/> 说明没测到）。</summary>
    internal double Agreement => N == 0 ? 0d : (double)Matches / N;

    /// <summary>false = 这个桶在参考集里没有样本（不是 0 %，是没测到）。</summary>
    internal bool Measured => N > 0;
}

/// <summary>
/// D2 的分层一致率：窗内/窗外、单/双目标、停手前后、死亡/复活之后。
/// **纯函数**：只吃 D1 已经录好的决策点 + 时间轴 + parse 的死亡表，不再重放、不建世界。
///
/// 口径（写进 `docs/contracts/brd-decisions-v1.md`）：
/// <list type="bullet">
/// <item>burst：**状态**里猛者 / 战斗之声 / 光明神任一剩余 &gt; 0 = 窗内。三根轴的
///       `Timeline.BurstWindows` 都是空的（轴没声明爆发时段），所以这一层按策略看到的 buff 事实切，
///       不按轴切；轴声明了爆发时段时另有一层。</item>
/// <item>targets：`HostileCount &gt;= 2` 或 `FocusTargetCount &gt;= 2` = 双目标。</item>
/// <item>stop：轴上的停手窗 = 不可选中 / 锁行动 / 死亡段。`in` = 落在窗内，`pre` = 起点前 10 秒，
///       `post` = 终点后 10 秒，其余 `none`。</item>
/// <item>death：`after-death` = 决策帧晚于该 parse 的第一次死亡。**`post-resurrection` 不在这份数据里**：
///       参考序列只带死亡时刻、不带复活时刻；三份参考集的 60 条 parse 也全部零死亡。</item>
/// </list>
/// </summary>
internal static class DecisionStrata
{
    /// <summary>停手窗两侧的归属半径（毫秒）：起点前 / 终点后各 10 秒。</summary>
    internal const long StopHorizonMs = 10_000;

    private const FightWindow StopMask = FightWindow.Untargetable | FightWindow.ActionLocked | FightWindow.PlayerDead;

    /// <summary>四个维度的分层一致率（每个副本用自己的 boss 轴）。</summary>
    internal static StrataReport Build(
        IReadOnlyList<(FightDecisionReading Fight, FightSchedule Schedule)> fights)
    {
        ArgumentNullException.ThrowIfNull(fights);
        var burst = new Counts("in", "out");
        var targets = new Counts("single", "double");
        var stop = new Counts("in", "pre", "post", "none");
        var axisBurst = new Counts("in", "out");
        var death = new Counts("after-death");
        foreach (var (fight, schedule) in fights)
        {
            var burstWindows = schedule.Timeline.BurstWindows;
            foreach (var parse in fight.Parses)
            {
                var firstDeath = FirstDeath(parse.Parse);
                foreach (var point in parse.Points)
                {
                    if (!point.HumanApplied)
                        continue;
                    var matched = point.Probe.Chosen == point.Human;
                    var state = point.Probe.State;
                    var inBurst = state.RagingRemainingMs > 0
                                  || state.BattleVoiceRemainingMs > 0
                                  || state.RadiantFinaleRemainingMs > 0;
                    burst.Add(inBurst ? "in" : "out", matched);
                    targets.Add(state.HostileCount >= 2 || state.FocusTargetCount >= 2 ? "double" : "single", matched);
                    stop.Add(StopBucket(schedule, point.LogAtMs), matched);
                    axisBurst.Add(DeclaredBurst(burstWindows, point.LogAtMs) ? "in" : "out", matched);
                    if (firstDeath is { } diedAt && point.LogAtMs >= diedAt)
                        death.Add("after-death", matched);
                }
            }
        }

        return new StrataReport(
            burst.Rows("burst-buffs: raging / battle-voice / radiant-finale remaining > 0 at the decision frame"),
            targets.Rows("double = hostileCount >= 2 or focusTargetCount >= 2"),
            stop.Rows(
                "stop windows = untargetable / action-locked / player-dead segments of the boss axis; pre = within "
                + $"{StopHorizonMs} ms before a window, post = within {StopHorizonMs} ms after one, in = inside; "
                + "in-window decisions are not expected (the replay waits for the world, or the cast is an exception)"),
            death.Rows(
                "after-death = the decision frame is later than the parse's first death. The reference sequences "
                + "carry death times only, so post-resurrection cannot be derived from them; these three sets have "
                + "zero bard deaths in all 60 parses, so both buckets are empty because the data has no deaths, "
                + "not because the analysis skips them"),
            axisBurst.Rows(
                "declared = schedule.Timeline.BurstWindows; all three reference axes declare none, so this layer is "
                + "all out and only becomes informative when an axis declares burst phases"));
    }

    private static long? FirstDeath(FflogsReferenceSequence parse)
    {
        if (parse.Deaths.Count == 0)
            return null;
        var earliest = long.MaxValue;
        foreach (var death in parse.Deaths)
            earliest = Math.Min(earliest, death.T);
        return earliest == long.MaxValue ? null : earliest;
    }

    private static string StopBucket(FightSchedule schedule, long atMs)
    {
        var inWindow = false;
        var pre = false;
        var post = false;
        var segments = schedule.Segments;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            if ((segment.Window & StopMask) == 0)
                continue;
            if (atMs >= segment.StartMs && atMs < segment.EndMs)
            {
                inWindow = true;
                break;
            }

            if (atMs >= segment.StartMs - StopHorizonMs && atMs < segment.StartMs)
            {
                pre = true;
                continue;
            }

            if (atMs >= segment.EndMs && atMs < segment.EndMs + StopHorizonMs)
                post = true;
        }

        if (inWindow)
            return "in";
        if (pre)
            return "pre";
        return post ? "post" : "none";
    }

    private static bool DeclaredBurst(IReadOnlyList<TimelineBurstWindow> windows, long atMs)
    {
        for (var index = 0; index < windows.Count; index++)
        {
            var window = windows[index];
            if (atMs >= window.StartMs && atMs < window.EndMs)
                return true;
        }

        return false;
    }

    /// <summary>一个维度的计数桶（固定桶名 → n / matches）。</summary>
    private sealed class Counts(params string[] buckets)
    {
        private readonly string[] _buckets = buckets;
        private readonly Dictionary<string, (int N, int Matches)> _counts = buckets.ToDictionary(
            static bucket => bucket, static _ => (0, 0), StringComparer.Ordinal);

        internal void Add(string bucket, bool matched)
        {
            if (!_counts.TryGetValue(bucket, out var current))
                return;
            _counts[bucket] = (current.N + 1, current.Matches + (matched ? 1 : 0));
        }

        internal IReadOnlyList<StratumReading> Rows(string definition)
        {
            var rows = new StratumReading[_buckets.Length];
            for (var index = 0; index < _buckets.Length; index++)
            {
                var (n, matches) = _counts[_buckets[index]];
                rows[index] = new StratumReading(_buckets[index], n, matches, definition);
            }

            return rows;
        }
    }
}

/// <summary>四个维度的分层一致率（`brd-decisions-v1` 的 `agreementStrata`）。</summary>
internal sealed record StrataReport(
    IReadOnlyList<StratumReading> Burst,
    IReadOnlyList<StratumReading> Targets,
    IReadOnlyList<StratumReading> StopWindow,
    IReadOnlyList<StratumReading> Death,
    IReadOnlyList<StratumReading> DeclaredBurst);
