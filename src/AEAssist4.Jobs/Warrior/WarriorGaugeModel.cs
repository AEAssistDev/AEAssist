using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist4.Jobs.Warrior;

/// <summary>每个模拟世界独立持有的兽魂量谱。</summary>
internal sealed class WarriorGaugeModel : JobGaugeModel
{
    internal static readonly SimulatedGaugeField BeastField = new(SimulatedGaugeFieldId.Beast, "beast");
    private WarriorGauge? _gauge = new WarriorGauge(0);

    public override JobGaugeKind Kind => JobGaugeKind.Warrior;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Warrior is { } gauge
            ? new WarriorGauge(Math.Min(gauge.Beast, BeastCap)) : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Warrior = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = new WarriorGauge(0);
    }

    public override void Apply(in SimulatedGaugeEffect effect)
    {
        if (_gauge is not { } gauge || effect.Field.Id != BeastField.Id)
            return;

        _gauge = new WarriorGauge((byte)Math.Clamp(
            effect.Kind == SimulatedGaugeEffectKind.Add ? gauge.Beast + effect.Delta : effect.Value, 0, BeastCap));
    }

    public override bool TryReadField(SimulatedGaugeFieldId field, out int value) => TryRead(_gauge, field, out value);

    internal static bool TryRead(WarriorGauge? gauge, SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        if (field != BeastField.Id || gauge is not { } reading)
            return false;
        value = reading.Beast;
        return true;
    }

    public override JobGaugeModel Clone() => (WarriorGaugeModel)MemberwiseClone();
}
