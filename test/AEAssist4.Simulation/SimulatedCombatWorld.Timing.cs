using AEAssist4.JobPack;

namespace AEAssist4.Simulation;

// 世界的时间口径：`IJobWorld.Timing` 在模拟世界里的唯一消费面。
//
// 之前这几个数直接写在世界的字段初始化器与 `Declare` 里（`SimulatedActionTiming` 的静态常量），
// 于是 `IJobWorld.Timing` 声明了却没人读——职业包改自己的复唱组/DoT 节拍对世界没有任何影响。
// 现在世界在 setup 阶段按当前玩家的职业取一次包的口径，之后热路径只读字段。
public sealed partial class SimulatedCombatWorld
{
    // 没装包、包没声明或包加载失败时的回落：与 `JobWorldTiming` 的默认值同源（GCD 2500ms、
    // 公共复唱组 57、DoT 3000ms）。它是"职业中立"的那一份，不是诗人的那一份。
    private static readonly JobWorldTiming NeutralTiming = new();

    // 当前职业包的世界数据与可选模拟钩子；未注册职业包或未声明钩子时为 null，热路径零开销。
    private IJobWorld? _jobWorld;
    private IJobSimulationHooks? _simulationHooks;

    // 当前职业包声明的时间口径。`_dotTickIntervalMs` 是它的 DoT 节拍副本：`Advance` 每帧取模，
    // 不为了一个常量去查注册表。
    private JobWorldTiming _timing = NeutralTiming;
    private long _dotTickIntervalMs = SimulatedActionTiming.DefaultDotTickMs;

    private float ActionSpeedMultiplier => (_gaugeModel?.ActionSpeedMultiplier ?? 1f)
        * (HasActionStatus(_timing.HasteStatusId) ? _timing.HasteMultiplier : 1f);

    // 按当前玩家的职业取包的时间口径与模拟钩子。只在 setup 阶段调用（构造、`Reset` 与 `SetPlayer`）：
    // 换职业要连同技能表、量谱一起换，那是 setup 的事，不是运行中的事。
    // 注册表是宿主与模拟器共用的那一份（`JobPackCatalog` 装包时写它），这里只读。
    private void ResolveJobTiming()
    {
        _jobWorld = JobPackRegistry.For(_player.Job)?.World;
        _simulationHooks = _jobWorld?.SimulationHooks;
        _timing = _jobWorld?.Timing ?? NeutralTiming;
        _dotTickIntervalMs = Math.Max(1, _timing.DotTickMs);
    }
}
