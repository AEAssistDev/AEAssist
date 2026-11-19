using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Solver;

/// <summary>
/// 一份候选爆发窗表：把轴的爆发窗整体往后挪 <see cref="ShiftMs"/>、相邻窗按 <see cref="CycleMs"/> 等距重排，
/// 窗长沿用轴自己的读法（每窗多长是"这场战斗怎么打"的一部分，不该由求解器发明）。
/// </summary>
/// <param name="ShiftMs">第一窗相对轴的首窗起点偏移（毫秒）。</param>
/// <param name="CycleMs">相邻窗起点的间距（毫秒）。</param>
/// <param name="Windows">重排后的窗（升序、互不重叠、整窗落在可打段内）。</param>
internal sealed record WindowPlan(long ShiftMs, long CycleMs, IReadOnlyList<TimelineBurstWindow> Windows)
{
    /// <summary>账目行的短名：`shift=+5000 cycle=120000 windows=5`。</summary>
    public string Describe()
    {
        var shift = ShiftMs >= 0
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"+{ShiftMs}")
            : ShiftMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"shift={shift} cycle={CycleMs} windows={Windows.Count}");
    }
}

/// <summary>
/// 窗口落位：只动**爆发窗在哪**，不动窗长、不动战斗时长、不动目标表。
///
/// <para>
/// 为什么先搜这个：`burst-window-actions` 的短缺说明"窗开得不是地方"比"窗里打得不够"更根本，
/// 而窗位是唯一一个"换个队伍、换个打法就会变"的东西——也就是应对轴该管的那一类。
/// 求解器只给候选，判据在 <c>eval scenario</c> 的配对上。
/// </para>
/// <para>
/// 三条硬约束（都在 <see cref="Candidates"/> 里过滤，不靠调用方自觉）：
/// ① 每窗整体落在可打段内（不跨 <see cref="FightWindow.Untargetable"/> / <see cref="FightWindow.Invulnerable"/> /
///    <see cref="FightWindow.ActionLocked"/>）；② 不越过战斗时长；③ 相邻窗不重叠。
/// </para>
/// </summary>
internal static class WindowPlacer
{
    /// <summary>
    /// 生成候选。第一条永远是"原样"（`shift=0` + 轴自己的首窗间距），这样基准必然在候选集合里，
    /// 求解器的"冠军"才有意义：它至少不能比原轴差。
    /// </summary>
    /// <param name="axis">轴自己的爆发窗（升序）。</param>
    /// <param name="schedule">轴本体（用来判断可打段与总长）。</param>
    /// <param name="shifts">首窗偏移候选。</param>
    /// <param name="cycles">间距候选；轴自己的间距不足 2 窗时用 120000 兜底。</param>
    /// <param name="budget">最多返回多少个候选（含原样那条）。</param>
    public static IReadOnlyList<WindowPlan> Candidates(
        IReadOnlyList<TimelineBurstWindow> axis,
        FightSchedule schedule,
        IReadOnlyList<long> shifts,
        IReadOnlyList<long> cycles,
        int budget)
    {
        ArgumentNullException.ThrowIfNull(axis);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(shifts);
        ArgumentNullException.ThrowIfNull(cycles);
        if (budget <= 0)
            throw new ArgumentException("budget 必须为正。", nameof(budget));
        if (axis.Count == 0)
            return [];

        var lengths = new long[axis.Count];
        for (var index = 0; index < axis.Count; index++)
        {
            lengths[index] = axis[index].EndMs - axis[index].StartMs;
            if (lengths[index] <= 0)
                throw new ArgumentException("轴的爆发窗长度为 0 或负。", nameof(axis));
        }

        var baseStart = axis[0].StartMs;
        var plans = new List<WindowPlan>(budget);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var shift in shifts)
        {
            // 原样那条用轴自己的间距（多窗时取首两个窗的差）；其余用候选间距。
            var cycleChoices = shift == 0
                ? [axis.Count >= 2 ? axis[1].StartMs - axis[0].StartMs : 120_000L, .. cycles]
                : cycles;
            foreach (var cycle in cycleChoices)
            {
                if (cycle <= 0)
                    continue;
                var windows = new List<TimelineBurstWindow>(lengths.Length);
                var ok = true;
                for (var index = 0; index < lengths.Length; index++)
                {
                    var start = baseStart + shift + (cycle * index);
                    var end = start + lengths[index];
                    if (start < 0 || end > schedule.LengthMs)
                    {
                        ok = false;
                        break;
                    }

                    if (!IsAttackable(schedule, start, end))
                    {
                        ok = false;
                        break;
                    }

                    windows.Add(new TimelineBurstWindow(start, end, axis[index].Mode));
                }

                if (!ok || windows.Count == 0)
                    continue;

                var key = string.Join('|', windows.Select(window => $"{window.StartMs}-{window.EndMs}"));
                if (!seen.Add(key))
                    continue;

                plans.Add(new WindowPlan(shift, cycle, windows));
                if (plans.Count >= budget)
                    return plans;
            }
        }

        return plans;
    }

    /// <summary>整段都可打：不跨不可选中、免疫、锁行动、死亡四类窗口。</summary>
    /// <param name="schedule">轴本体。</param>
    /// <param name="startMs">起点（含）。</param>
    /// <param name="endMs">终点（不含）。</param>
    public static bool IsAttackable(FightSchedule schedule, long startMs, long endMs)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (startMs < 0 || endMs <= startMs || endMs > schedule.LengthMs)
            return false;

        var blocked = FightWindow.Untargetable | FightWindow.Invulnerable | FightWindow.ActionLocked | FightWindow.PlayerDead;
        foreach (var segment in schedule.Segments)
        {
            if (segment.EndMs <= startMs || segment.StartMs >= endMs)
                continue;
            if ((segment.Window & blocked) != 0)
                return false;
        }

        return true;
    }
}
