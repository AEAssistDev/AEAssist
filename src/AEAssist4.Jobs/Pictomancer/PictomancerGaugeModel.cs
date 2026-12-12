using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist4.Jobs.Pictomancer;

/// <summary>每个模拟世界的调色值、颜料与画布。比特位与客户端载荷一致。</summary>
internal sealed class PictomancerGaugeModel : JobGaugeModel
{
    internal const byte PaletteSlot = 0;
    internal const byte PaintSlot = 1;
    internal const byte CanvasSlot = 2;
    internal const byte CreatureSlot = 3;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(PaletteSlot, "palette", 0, PaletteCap),
        new(PaintSlot, "paint", 0, PaintCap),
        new(CanvasSlot, "canvasFlags", 0, 63),
        new(CreatureSlot, "creatureFlags", 0, 55)
    ];

    private PictomancerGauge? _gauge = default(PictomancerGauge);

    public override JobGaugeKind Kind => JobGaugeKind.Pictomancer;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Pictomancer is { } gauge
            ? gauge with { Palette = Math.Min(PaletteCap, gauge.Palette), Paint = Math.Min(PaintCap, gauge.Paint) }
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Pictomancer = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = default(PictomancerGauge);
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

    internal static byte Read(PictomancerGauge gauge, byte slot) => slot switch
    {
        PaletteSlot => gauge.Palette,
        PaintSlot => gauge.Paint,
        CanvasSlot => (byte)gauge.CanvasFlags,
        CreatureSlot => (byte)gauge.CreatureFlags,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            PaletteSlot => gauge with { Palette = (byte)value },
            PaintSlot => gauge with { Paint = (byte)value },
            CanvasSlot => gauge with { CanvasFlags = (PictomancerCanvasFlags)value },
            _ => gauge with { CreatureFlags = (PictomancerCreatureFlags)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (PictomancerGaugeModel)MemberwiseClone();
}
