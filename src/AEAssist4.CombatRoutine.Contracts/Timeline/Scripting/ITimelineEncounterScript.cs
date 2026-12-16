namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 受控副本机制感知脚本契约：由宿主或离线校验器在可回收隔离上下文中实例化，
/// 并在加载期通过 <see cref="Configure"/> 以平坦静态可分析语句向 <see cref="ITimelineEncounterPlan"/> 注册阶段、状态变量与感知监听。
/// </summary>
public interface ITimelineEncounterScript
{
    /// <summary>向副本感知计划注册本脚本声明的阶段、变量/标志/整数以及机制感知监听。</summary>
    void Configure(ITimelineEncounterPlan plan);
}
