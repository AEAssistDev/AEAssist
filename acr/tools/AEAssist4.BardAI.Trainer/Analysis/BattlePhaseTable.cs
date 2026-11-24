using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次战斗的爆发窗相位表：把「现在离窗末还有几格 GCD」折成一个 0..8 的小整数。
/// 相位由轴文件的 <c>burstWindows</c>（不可变窗表）现算：<see cref="PlannerState"/> 没有窗末字段，也不许为它另立事实。
/// 桶：0 = 窗外；1..8 = 距窗末的 GCD 格数（<c>ceil(剩余毫秒 / 名义 GCD)</c> 夹到 1..8）；9 = 轴文件没声明窗（"不知道"必须与"不在窗里"分开）。
/// 名义 GCD 取 <see cref="NominalGcdMs"/> 而不是实际复唱，否则同一决策会随唱歌落进不同桶，表就永远命不中自己建过的键。
/// </summary>
internal sealed class BattlePhaseTable
{
    /// <summary>窗外。</summary>
    internal const int OutsidePhase = 0;

    /// <summary>轴文件没有声明任何 Allowed 窗。</summary>
    internal const int UndeclaredPhase = 9;

    /// <summary>分桶用的名义 GCD（毫秒）；只用于"距窗末几格"，不参与收益计算。</summary>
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

    /// <summary>从轴文件建表；没有时间轴时等价于 <see cref="Undeclared"/>。</summary>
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

    /// <summary>某个时刻的相位桶：0 = 窗外，1..8 = 窗内距窗末的 GCD 格数，9 = 未声明。</summary>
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
