using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 伤害日志的威力口径：整场总威力与前缀威力。
///
/// <para>
/// 前缀 = <c>[0, untilMs)</c> 这段的威力，按<b>每条伤害事件的时刻</b>过滤，不截断重放。
/// 这一点是 M4 的前置条件：把副本在 170 秒处截断会让「战斗快结束了」的判据提前触发，
/// 量到的差值就变成截断的产物，而不是策略的偏差。
/// </para>
/// </summary>
internal static class DeviationPotency
{
    /// <summary>前缀威力：只累加事件时刻 &lt; <paramref name="untilMs"/> 的伤害；untilMs ≤ 0 时退化成整场。</summary>
    public static double Prefix(IReadOnlyList<DiagnosticDamageEvent> log, long untilMs)
    {
        ArgumentNullException.ThrowIfNull(log);

        var sum = 0d;
        foreach (var damage in log)
        {
            if (untilMs > 0 && damage.AtMs >= untilMs)
                continue;
            sum += damage.Potency;
        }

        return sum;
    }

    /// <summary>整场总威力。</summary>
    public static double Total(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        ArgumentNullException.ThrowIfNull(log);

        var sum = 0d;
        foreach (var damage in log)
            sum += damage.Potency;
        return sum;
    }
}
