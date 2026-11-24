using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.WhiteMage;

/// <summary>供模拟器读取的白魔法师动作表、量谱和时序。</summary>
internal sealed class WhiteMageJobWorld : IJobWorld
{
    internal static readonly JobWorldTiming SpellTiming = new()
    {
        HasteStatusId = WhiteMageJobFacts.PresenceStatus,
        HasteMultiplier = 0.8f
    };

    public IReadOnlyList<SimulatedActionSpec> Actions => ActionsForLevel(100);
    public SimulatedActionSpec? Potion => null;
    public JobWorldTiming Timing => SpellTiming;
    public IReadOnlyList<SimulatedGaugeRule> GaugeRules => [];
    public IReadOnlyList<SimulatedDamageModifier> DamageModifiers => [];
    public IReadOnlyList<SimulatedRateModifier> RateModifiers => [];
    public IReadOnlyList<SimulatedPotencyScaling> PotencyScalings => [];
    public IReadOnlyList<SimulatedLinearPotencyScaling> LinearPotencyScalings => [];
    public IReadOnlyList<SimulatedHitScaling> HitScalings => [];

    public JobGaugeModel CreateGaugeModel() => new WhiteMageGaugeModel();

    public bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value) =>
        WhiteMageGaugeModel.TryReadFieldOf(gauge.Kind == JobGaugeKind.WhiteMage ? gauge.WhiteMage : null, field, out value);

    public IReadOnlyList<SimulatedActionSpec> ActionsForLevel(byte level) => WhiteMageActionTable.ForLevel(level);

    public bool TryGetActionId(string catalogKey, out uint? actionId)
    {
        foreach (var entry in WhiteMageActions.Catalog.Entries)
        {
            if (!string.Equals(entry.Key.Value, catalogKey, StringComparison.Ordinal))
                continue;
            actionId = entry.CanonicalId;
            return true;
        }
        actionId = null;
        return false;
    }
}
