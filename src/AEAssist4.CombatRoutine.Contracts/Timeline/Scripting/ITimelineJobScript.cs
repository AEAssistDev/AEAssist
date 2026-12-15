namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 受控阶段感知职业时间轴脚本契约：由宿主或离线校验器在可回收隔离上下文中实例化，
/// 并在加载期通过 <see cref="Configure"/> 以平坦静态可分析语句向 <see cref="ITimelineJobPlan"/> 注册阶段、状态与监听。
/// </summary>
public interface ITimelineJobScript
{
    /// <summary>向时间轴计划注册本脚本声明的阶段、标志/整数、阶段爆发窗与机制监听。</summary>
    void Configure(ITimelineJobPlan plan);
}
