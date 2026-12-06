using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Bard;

/// <summary>
/// 诗人应对轴绑定的副本轴内容指纹：委托给职业无关的 <see cref="TimelineScheduleHash"/>。
/// </summary>
public static class BardResponseHash
{
    /// <summary>计算一份副本轴的内容哈希（十六进制小写，16 字符）。</summary>
    /// <param name="schedule">副本轴本体。</param>
    public static string Of(TimelineSchedule schedule) => TimelineScheduleHash.Of(schedule);
}
