using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist4.Jobs.Ninja;

/// <summary>每个模拟世界独立持有的忍气与风缠量谱。</summary>
internal sealed class NinjaGaugeModel : JobGaugeModel
{
    internal const byte NinkiSlot = 0;
    internal const byte KazematoiSlot = 1;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(NinkiSlot, "ninki", 0, NinkiCap),
        new(KazematoiSlot, "kazematoi", 0, KazematoiCap)
    ];

    private NinjaGauge? _gauge = new NinjaGauge(0, 0);

    public override JobGaugeKind Kind => JobGaugeKind.Ninja;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Ninja is { } gauge
            ? new NinjaGauge(Math.Min(gauge.Ninki, NinkiCap), Math.Min(gauge.Kazematoi, KazematoiCap))
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Ninja = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = new NinjaGauge(0, 0);
    }

    public override void Apply(in SimulatedGaugeEffect effect) { }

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

    internal static byte Read(NinjaGauge gauge, byte slot) => slot switch
    {
        NinkiSlot => gauge.Ninki,
        KazematoiSlot => gauge.Kazematoi,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            NinkiSlot => gauge with { Ninki = (byte)value },
            _ => gauge with { Kazematoi = (byte)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (NinjaGaugeModel)MemberwiseClone();
}
