using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist4.Jobs.Gunbreaker;

/// <summary>每个模拟世界独立持有的绝枪战士晶壤与续剑连击阶段量谱。</summary>
internal sealed class GunbreakerGaugeModel : JobGaugeModel
{
    internal const byte AmmoSlot = 0;
    internal const byte AmmoComboStepSlot = 1;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(AmmoSlot, "ammo", 0, AmmoCap * 2),
        new(AmmoComboStepSlot, "ammoComboStep", 0, AmmoComboStepCap)
    ];

    private GunbreakerGauge? _gauge = new GunbreakerGauge(0, 0);

    public override JobGaugeKind Kind => JobGaugeKind.Gunbreaker;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Gunbreaker is { } gauge
            ? new GunbreakerGauge(
                Math.Min(gauge.Ammo, (byte)(AmmoCap * 2)),
                Math.Min(gauge.AmmoComboStep, AmmoComboStepCap))
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Gunbreaker = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = new GunbreakerGauge(0, 0);
    }

    public override void Apply(in SimulatedGaugeEffect effect) { }

    public override void OnPlayerStatusRemoved(uint statusId, byte level)
    {
        if (statusId == BloodfestCapStatus && _gauge is { } gauge)
            _gauge = gauge with { Ammo = Math.Min(gauge.Ammo, MaxAmmo(level)) };
    }

    public override bool TryReadField(SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        return false;
    }

    public override bool TryReadCustomField(byte slot, out int value)
    {
        value = 0;
        if (_gauge is not { } gauge || slot >= Fields.Count)
            return false;

        value = Read(gauge, slot);
        return true;
    }

    internal static byte Read(GunbreakerGauge gauge, byte slot) => slot switch
    {
        AmmoSlot => gauge.Ammo,
        AmmoComboStepSlot => gauge.AmmoComboStep,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            AmmoSlot => gauge with { Ammo = (byte)value },
            _ => gauge with { AmmoComboStep = (byte)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (GunbreakerGaugeModel)MemberwiseClone();
}
