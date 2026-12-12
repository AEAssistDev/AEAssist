using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Warrior.WarriorGaugeModel;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist4.Jobs.Warrior;

/// <summary>职业定义通过帧快照向时间轴和诊断提供兽魂。</summary>
internal sealed class WarriorJobClient : IJobClient
{
    public (uint ActionId, uint StatusId)? TankStance => (WarriorActions.Defiance.CanonicalId, DefianceStatus);

    public IReadOnlyList<JobGaugeBound> GaugeBounds { get; } = [new(BeastField.Id, BeastField.Name, BeastCap)];

    public IReadOnlyList<JobStatsDebugField> StatsDebugFields { get; } =
        [new(BeastField.Name, gauge => gauge.Warrior?.Beast)];

    public IReadOnlyList<string> TimelineGaugeFields { get; } = [BeastField.Name];

    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        payload = new(JobGaugeKind.Warrior, 1, null) { Warrior = source.Warrior };
        return true;
    }

    public IJobProbeTracker CreateProbeTracker() => new WarriorProbeTracker();

    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        if (field != BeastField.Name || gauge.Kind != JobGaugeKind.Warrior || gauge.Warrior is not { } warrior)
            return false;
        value = warrior.Beast;
        return true;
    }
}
