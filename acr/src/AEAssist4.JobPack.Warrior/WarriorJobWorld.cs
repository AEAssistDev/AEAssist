using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Warrior;

/// <summary>模拟器使用的战士动作表与战场风暴增伤。</summary>
internal sealed class WarriorJobWorld : IJobWorld
{
    internal static IReadOnlyList<SimulatedDamageModifier> Damage { get; } =
        [new(WarriorJobFacts.TempestStatus, SimulatedDamageSide.Player, 1.1f)];

    public IReadOnlyList<SimulatedActionSpec> Actions => ActionsForLevel(100);
    public SimulatedActionSpec? Potion => null;
    public JobWorldTiming Timing { get; } = new();
    public IReadOnlyList<SimulatedGaugeRule> GaugeRules => [];
    public IReadOnlyList<SimulatedDamageModifier> DamageModifiers => Damage;
    public IReadOnlyList<SimulatedRateModifier> RateModifiers => [];
    public IReadOnlyList<SimulatedPotencyScaling> PotencyScalings => [];
    public IReadOnlyList<SimulatedLinearPotencyScaling> LinearPotencyScalings => [];
    public IReadOnlyList<SimulatedHitScaling> HitScalings => [];

    public JobGaugeModel CreateGaugeModel() => new WarriorGaugeModel();

    public bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value) =>
        WarriorGaugeModel.TryRead(gauge.Kind == JobGaugeKind.Warrior ? gauge.Warrior : null, field, out value);

    public IReadOnlyList<SimulatedActionSpec> ActionsForLevel(byte level) => WarriorActionTable.ForLevel(level);

    public bool TryGetActionId(string catalogKey, out uint? actionId)
    {
        if (catalogKey == WarriorActions.Defiance.Key.Value)
        {
            actionId = WarriorActions.Defiance.CanonicalId;
            return true;
        }
        foreach (var entry in WarriorActions.Catalog.Entries)
        {
            if (entry.Key.Value != catalogKey)
                continue;
            actionId = entry.Kind == ActionKind.Potion ? null : entry.CanonicalId;
            return true;
        }
        actionId = null;
        return false;
    }
}
