using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.HostTestKit;

// 合成职业包：只给宿主机制测试用（Pugilist / Monk），不是任何一个真实职业。
// 它把 `IJobPack` 的每个读取口都实现成"最小可用"：一个 GCD、一个 oGCD、一张空规则表、一个空量谱模型。
// 直接 `JobPackRegistry.Register` 它的测试要归 `JobPackRegistryCollection` 并在收尾 `Clear`——
// 注册表是进程级的，留着会让后面创建的 `SimulatedCombatWorld` 拿它回答量谱。
//
// 注：`JobGaugeKind` 没有 `None` 成员（封闭枚举从 Paladin 起），这里取 Pugilist 对应高级职业的 Monk
// 作为"本包没有量谱内容"的占位；`IJobClient.TryReadGauge` 永远报 false，所以它不会读出任何量谱。
public sealed class TestJobPack : IJobPack
{
    private readonly TestJobWorld _world = new();
    private readonly TestJobClient _client = new();

    public string Id => "test";

    public JobId Job => JobId.Pugilist;

    public JobGaugeKind GaugeKind => JobGaugeKind.Monk;

    public string FactsHash => string.Empty;

    public IJobWorld World => _world;

    public IJobClient Client => _client;
}

// 合成包的动作表：一个 GCD（威力 100）与一个 oGCD，其余规则表一律为空。
// 不密封：`GaugeBoundsJobPack` 要在这张表之上只改量谱字段读数（见 `GaugeBoundsJobPack.cs`）。
public class TestJobWorld : IJobWorld
{
    private static readonly SimulatedActionSpec[] Specs =
    [
        SimulatedActionSpec.Gcd(1) with { Potency = 100 },
        SimulatedActionSpec.Ogcd(2)
    ];

    public IReadOnlyList<SimulatedActionSpec> Actions => Specs;

    public SimulatedActionSpec? Potion => null;

    public JobWorldTiming Timing => new();

    public IReadOnlyList<SimulatedGaugeRule> GaugeRules => [];

    public IReadOnlyList<SimulatedDamageModifier> DamageModifiers => [];

    public IReadOnlyList<SimulatedRateModifier> RateModifiers => [];

    public IReadOnlyList<SimulatedPotencyScaling> PotencyScalings => [];

    public IReadOnlyList<SimulatedLinearPotencyScaling> LinearPotencyScalings => [];

    public IReadOnlyList<SimulatedHitScaling> HitScalings => [];

    public virtual JobGaugeModel CreateGaugeModel() => new TestGaugeModel();

    public virtual bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        return false;
    }

    public IReadOnlyList<SimulatedActionSpec> ActionsForLevel(byte level) =>
        [.. Specs.Where(action => action.Level <= level)];

    public bool TryGetActionId(string catalogKey, out uint? actionId)
    {
        actionId = null;
        return false;
    }
}

// 合成包的真机读数面：一律读不到，也不给任何调试字段。不密封的理由同上（钳位包要改上界表）。
public class TestJobClient : IJobClient
{
    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        payload = default;
        return false;
    }

    public virtual IReadOnlyList<JobGaugeBound> GaugeBounds => [];

    public IJobProbeTracker CreateProbeTracker() => new TestProbeTracker();

    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        return false;
    }

    public IReadOnlyList<JobStatsDebugField> StatsDebugFields => [];
}

// 空量谱模型：没有槽位、没有字段、没有效果；`Clone` 照样给一份新实例（世界的 fork 依赖它）。
public sealed class TestGaugeModel : JobGaugeModel
{
    public override JobGaugeKind Kind => JobGaugeKind.Monk;

    public override void SetPayload(in JobGaugePayload payload)
    {
    }

    public override JobGaugePayload GetPayload() => new(JobGaugeKind.Monk, 1, null);

    public override void Apply(in SimulatedGaugeEffect effect)
    {
    }

    public override bool TryReadField(SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        return false;
    }

    public override JobGaugeModel Clone() => new TestGaugeModel();
}

// 空探针记录器：观察即无操作，不写任何诊断行。
public sealed class TestProbeTracker : IJobProbeTracker
{
    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
    }
}
