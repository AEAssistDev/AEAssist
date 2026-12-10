namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 宿主提供给 ACR 的当前战斗时间轴快照。
///
/// **只读、可跨 ALC 调用**：实现方返回的 <see cref="TimelineSchedule"/> 在发布后不再修改；
/// 没有时间轴时返回 null，由消费方退化成反应式，而不是拿一份猜的轴。
/// 时间轴 t=0 是**战斗开始**，不是 rotation 被选中的时刻。
/// </summary>
public interface ICombatTimeline
{
    /// <summary>当前生效的时间轴；null = 这一场没有可用时间轴。</summary>
    TimelineSchedule? Current { get; }

    /// <summary>当前阶段状态机快照；未启用阶段图或未进战斗时为默认值。</summary>
    TimelinePhaseState PhaseState => default;
}
