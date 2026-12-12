using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist4.Simulation;

// 世界时间口径：`IJobWorld.Timing` 在模拟世界中的消费入口。setup 阶段按玩家职业从 `JobCatalog` 解析并缓存，热路径零查找开销。
public sealed partial class SimulatedCombatWorld
{
    // 基础职业等没有对应定义的玩家使用中立时序。
    private static readonly JobWorldTiming NeutralTiming = new();

    // 只覆盖本世界指定职业，不改共享目录，也不共享量谱模型。
    private readonly (JobId Job, IJobWorld World)? _override;
    private IJobWorld? _jobWorld;
    private IJobSimulationHooks? _simulationHooks;

    // 缓存 DoT 节拍，避免每帧重新查表。
    private JobWorldTiming _timing = NeutralTiming;
    private long _dotTickIntervalMs = SimulatedActionTiming.DefaultDotTickMs;

    private float ActionSpeedMultiplier => (_gaugeModel?.ActionSpeedMultiplier ?? 1f)
        * (HasActionStatus(_timing.HasteStatusId) ? _timing.HasteMultiplier : 1f);

    // 构造、重置和切换玩家时同步解析时序与钩子。
    private void ResolveJobTiming()
    {
        _jobWorld = _override is { } local && local.Job == _player.Job
            ? local.World : JobCatalog.For(_player.Job)?.World;
        _simulationHooks = _jobWorld?.SimulationHooks;
        _timing = _jobWorld?.Timing ?? NeutralTiming;
        _dotTickIntervalMs = Math.Max(1, _timing.DotTickMs);
    }
}
