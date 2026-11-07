using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡恢复矩阵的时间轴构造：在一条 boss 轴上钉一段 <see cref="FightWindow.PlayerDead"/>，
/// 并给出同 boss / 同目标数 / 同时长的无死亡基线。
///
/// 规则（与 `FightSchedules.Normalize` 同一套口径）：
/// * 死亡窗 `[t, t + deathMs)` 优先：与已有窗口重叠时，把已有窗口裁成左右两段；
/// * 裁出来的残段短于 <see cref="MinimumSegmentMs"/> 就丢掉（构造器不允许重叠，残段也没有观测价值）；
/// * 未被死亡覆盖的段原样保留（包括一开头就短于 1.5 秒的声明段）；
/// * `TimelineSchedule` 的 `dotBlacklist` / `burstWindows` 原样带过去；目标数按矩阵切换。
///
/// 基线 = 只去掉死亡段（不裁任何原有窗口）。这不是"重跑一份干净轴"，而是"同一条轴、
/// 同一条推演时长、同一个观察窗，只少了死亡那几秒"——两场的 30 秒窗差分才是同口径。
/// </summary>
internal static class DeathScheduleFactory
{
    /// <summary>复活后的威力观察窗长度（与 `SimulatedCombatWorld.RecoveryWindowMs` 同口径）。</summary>
    internal const int RecoveryWindowMs = 30_000;

    /// <summary>恢复预算：复活后 120 秒内回到正常循环。</summary>
    internal const int RecoveryBudgetMs = 120_000;

    /// <summary>死亡窗结束之后的观测尾巴：120 秒恢复预算 + 5 秒余量。</summary>
    internal const int DefaultWatchTailMs = RecoveryBudgetMs + 5_000;

    /// <summary>裁切后短于这一段的残段直接丢掉（`FightSchedules.Normalize` 的同一条规则）。</summary>
    internal const int MinimumSegmentMs = 1_500;

    /// <summary>
    /// boss 轴声明的总长；0 = 未声明，退回 `FightSchedules.DurationFor` 的推算
    /// （boss 数据文件都显式声明了总长，这条只兜底合成轴）。
    /// </summary>
    internal static long TotalLengthMs(FightSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule.LengthMs > 0 ? schedule.LengthMs : FightSchedules.DurationFor(schedule);
    }

    /// <summary>
    /// 这一格要跑多长：`min(总长, t + deathMs + 120s + 5s)`。少于 120 秒恢复预算的格在矩阵里
    /// 直接跳过（总长不够，不能证明"120 秒内恢复"）。
    /// </summary>
    internal static int EpisodeDurationMs(FightSchedule schedule, long deathAtMs, int deathMs)
    {
        var tail = Math.Max(DefaultWatchTailMs, deathMs + RecoveryBudgetMs + 5_000);
        var total = TotalLengthMs(schedule);
        return (int)Math.Min(total, deathAtMs + tail);
    }

    /// <summary>带死亡窗的时间轴：死亡优先，重叠的原有窗口被裁掉 / 拆开。</summary>
    internal static FightSchedule BuildDeath(FightSchedule source, long deathAtMs, int deathMs, int targetCount)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (deathAtMs < 0)
            throw new ArgumentOutOfRangeException(nameof(deathAtMs), deathAtMs, "Death time cannot be negative.");
        if (deathMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(deathMs), deathMs, "Death window must be positive.");

        var deathEndMs = deathAtMs + deathMs;
        var segments = new List<FightSegment>(source.Segments.Count + 1);
        foreach (var segment in source.Segments)
        {
            // 不相交的段原样保留；死亡优先只对被覆盖的段生效。
            if (segment.EndMs <= deathAtMs || segment.StartMs >= deathEndMs)
            {
                segments.Add(segment);
                continue;
            }

            if (segment.StartMs < deathAtMs)
                AddClipped(segments, segment.StartMs, deathAtMs, segment.Window);
            if (segment.EndMs > deathEndMs)
                AddClipped(segments, deathEndMs, segment.EndMs, segment.Window);
        }

        segments.Add(new FightSegment(deathAtMs, deathEndMs, FightWindow.PlayerDead));
        // 原轴升序且死亡段与其余段不相交，按起点排序即可得到构造器要求的严格升序表。
        segments.Sort(static (left, right) => left.StartMs.CompareTo(right.StartMs));
        return new FightSchedule(BuildTimeline(source, segments, targetCount)).WithLayout(targetCount == 1 ? source.Layout : null);
    }

    /// <summary>无死亡基线：原有的窗口段与目标数之外，什么都不加、什么都不裁。</summary>
    internal static FightSchedule BuildBaseline(FightSchedule source, int targetCount)
    {
        ArgumentNullException.ThrowIfNull(source);
        var segments = new List<FightSegment>(source.Segments);
        return new FightSchedule(BuildTimeline(source, segments, targetCount)).WithLayout(targetCount == 1 ? source.Layout : null);
    }

    // 裁出来的残段：短于 1.5 秒直接丢（与生成器 `Normalize` 同一条规则）。
    private static void AddClipped(List<FightSegment> segments, long startMs, long endMs, FightWindow window)
    {
        if (endMs - startMs < MinimumSegmentMs)
            return;
        segments.Add(new FightSegment(startMs, endMs, window));
    }

    // 世界窗口表 → 统一时间轴。目标表按矩阵的 1/2 目标重建，黑名单与爆发时段原样保留。
    private static TimelineSchedule BuildTimeline(
        FightSchedule source, IReadOnlyList<FightSegment> segments, int targetCount)
    {
        var timelineSegments = new TimelineSegment[segments.Count];
        for (var index = 0; index < timelineSegments.Length; index++)
        {
            var segment = segments[index];
            timelineSegments[index] = new TimelineSegment(
                segment.StartMs, segment.EndMs, (TimelineWindowFlags)(byte)segment.Window);
        }

        return new TimelineSchedule(
            source.LengthMs,
            timelineSegments,
            source.Timeline.DotBlacklist,
            BuildTargets(source.Timeline.Targets, targetCount),
            source.Timeline.BurstWindows);
    }

    /// <summary>
    /// 目标表：1 目标沿用 boss 轴自己的声明（shipped 轴目前是空表 = 单目标 + 全局窗口）；
    /// 2 目标换成两个对称的 `focus`（id a/b，dataId 1/2，spawn 0，despawn null，targetable 空 = 全程可选中）。
    ///
    /// 用 `dataId 1` 是为了绑上训练跑道里那颗木桩（`TrainingWorld` 的 hostile 单位 dataId = 1）：
    /// 它的位置/血量/名字都沿用，第二个目标由世界新建——两个目标是同一个世界里的两份真实实体。
    /// </summary>
    private static IReadOnlyList<TimelineTarget> BuildTargets(
        IReadOnlyList<TimelineTarget> source, int targetCount) => targetCount switch
    {
        1 => source,
        2 =>
        [
            new TimelineTarget("a", 1, TimelineTargetRole.Focus, 0, null, []),
            new TimelineTarget("b", 2, TimelineTargetRole.Focus, 0, null, []),
        ],
        _ => throw new ArgumentOutOfRangeException(
            nameof(targetCount), targetCount, "The death matrix only runs with 1 or 2 targets."),
    };
}
