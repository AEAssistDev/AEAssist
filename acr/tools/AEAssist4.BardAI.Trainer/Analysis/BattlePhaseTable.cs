using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次战斗的**爆发窗相位表**：把"现在离窗末还有几格 GCD"折成一个 0..8 的小整数。
///
/// <para>
/// 相位不是从重放结果里读的（那要等打完才知道），而是从轴文件的 <c>burstWindows</c> 直接派生的
/// 不可变窗表算出来的：<c>参考 m5-local-exact-design.md §3.4</c> 的结论——<see cref="PlannerState"/>
/// 没有"窗末时刻"字段，所以"现在离窗末几格"只能由"当前时刻 + 不可变窗表"现算，
/// 不能进表当独立维度，也不能靠新增事实（既不许臆造字段，也不许在 <see cref="PlannerState"/> 外面
/// 另立一套只有本命令认识的时间）。
/// </para>
/// <para>
/// 桶的定义与 §3.3 一致：窗外 = <see cref="OutsidePhase"/>；窗内 = 距窗末的 GCD 格数
/// （<c>ceil(剩余毫秒 / 名义 GCD)</c>，夹到 1..8，8 表示"还剩 8 格及以上"）；
/// 轴文件没声明任何 Allowed 窗 = <see cref="UndeclaredPhase"/>（此时"窗内窗外"没有事实依据，
/// 与"窗外"必须是两个桶，否则会把"不知道"冒充成"不在窗里"）。
/// </para>
/// <para>
/// 名义 GCD 取 <see cref="NominalGcdMs"/>（2.5 秒）而不是实际复唱：实际复唱会随唱歌/缪斯变化，
/// 拿它分桶会让同一个决策在不同轨迹上落进不同桶，表就永远命不中自己建过的键。
/// </para>
/// </summary>
internal sealed class BattlePhaseTable
{
    /// <summary>窗外。</summary>
    internal const int OutsidePhase = 0;

    /// <summary>轴文件没有声明任何 Allowed 窗。</summary>
    internal const int UndeclaredPhase = 9;

    /// <summary>分桶用的名义 GCD（毫秒）；只用于"距窗末几格"，不参与任何收益计算。</summary>
    internal const long NominalGcdMs = 2_500;

    // 窗表：按 StartMs 升序的 [Start, End) 半开区间，只收 Allowed。
    private readonly (long StartMs, long EndMs)[] _windows;

    private BattlePhaseTable((long StartMs, long EndMs)[] windows)
    {
        _windows = windows;
        Declared = windows.Length > 0;
    }

    /// <summary>轴文件是否声明了爆发窗（false 时所有时刻都是 <see cref="UndeclaredPhase"/>）。</summary>
    public bool Declared { get; }

    /// <summary>Allowed 窗（半开区间），按开始时刻升序。</summary>
    public IReadOnlyList<(long StartMs, long EndMs)> Windows => _windows;

    /// <summary>从轴文件的时间轴建表；没有时间轴时等价于 <see cref="Undeclared"/>。</summary>
    public static BattlePhaseTable FromTimeline(TimelineSchedule? timeline)
    {
        if (timeline is null)
            return Undeclared();

        var windows = new List<(long StartMs, long EndMs)>();
        foreach (var window in timeline.BurstWindows)
        {
            if (window.Mode != TimelineBurstMode.Allowed)
                continue;
            if (window.EndMs <= window.StartMs)
                continue;
            windows.Add((window.StartMs, window.EndMs));
        }

        windows.Sort(static (left, right) => left.StartMs.CompareTo(right.StartMs));
        return new BattlePhaseTable(windows.ToArray());
    }

    /// <summary>没有窗表的相位表（"不知道有没有窗"）。</summary>
    public static BattlePhaseTable Undeclared() => new([]);

    /// <summary>
    /// 某个时刻的相位桶：0 = 窗外，1..8 = 窗内距窗末的 GCD 格数，9 = 未声明。
    /// </summary>
    public int PhaseOf(long nowMs)
    {
        if (!Declared)
            return UndeclaredPhase;

        for (var index = 0; index < _windows.Length; index++)
        {
            var window = _windows[index];
            if (nowMs < window.StartMs || nowMs >= window.EndMs)
                continue;

            var remaining = window.EndMs - nowMs;
            var slots = (int)((remaining + NominalGcdMs - 1) / NominalGcdMs);
            return Math.Clamp(slots, 1, 8);
        }

        return OutsidePhase;
    }
}
