namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>
/// 离线副本阶段规格脚本契约：由 <c>compose-encounter --phase-script</c> 在隔离可回收上下文中编译执行，
/// 通过 <see cref="Configure"/> 以强类型流式 DSL 声明副本阶段边界、锚点、停手探测目标与转移触发器。
/// </summary>
public interface IEncounterPhaseSpecScript
{
    /// <summary>向副本阶段规格构建器注册元信息、阶段列表、起点锚点与转移边。</summary>
    void Configure(EncounterPhaseSpecBuilder spec);
}
