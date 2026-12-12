using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist4.Jobs.Viper;

/// <summary>每个模拟世界独立持有的蝰蛇剑士量谱（缠蛇、蛇之献祭、祖灵力、恐惧连击、蛇连击）。</summary>
internal sealed class ViperGaugeModel : JobGaugeModel
{
    internal const byte RattlingCoilSlot = 0;
    internal const byte SerpentOfferingSlot = 1;
    internal const byte AnguineTributeSlot = 2;
    internal const byte DreadComboSlot = 3;
    internal const byte SerpentComboSlot = 4;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(RattlingCoilSlot, "rattlingCoil", 0, RattlingCoilCap),
        new(SerpentOfferingSlot, "serpentOffering", 0, SerpentOfferingCap),
        new(AnguineTributeSlot, "anguineTribute", 0, AnguineTributeCap),
        new(DreadComboSlot, "dreadCombo", 0, (int)ViperDreadCombo.SwiftskinsDen),
        new(SerpentComboSlot, "serpentCombo", 0, (int)ViperSerpentCombo.FourthLegacy)
    ];

    private ViperGauge? _gauge = default(ViperGauge);

    public override JobGaugeKind Kind => JobGaugeKind.Viper;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Viper is { } gauge
            ? new ViperGauge(
                Math.Min(RattlingCoilCap, gauge.RattlingCoilStacks),
                Math.Min(SerpentOfferingCap, gauge.SerpentOffering),
                Math.Min(AnguineTributeCap, gauge.AnguineTribute),
                (byte)gauge.DreadCombo <= (byte)ViperDreadCombo.SwiftskinsDen ? gauge.DreadCombo : ViperDreadCombo.None,
                (byte)gauge.SerpentCombo <= (byte)ViperSerpentCombo.FourthLegacy ? gauge.SerpentCombo : ViperSerpentCombo.None)
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Viper = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = default(ViperGauge);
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

    internal static int Read(in ViperGauge gauge, byte slot) => slot switch
    {
        RattlingCoilSlot => gauge.RattlingCoilStacks,
        SerpentOfferingSlot => gauge.SerpentOffering,
        AnguineTributeSlot => gauge.AnguineTribute,
        DreadComboSlot => (int)gauge.DreadCombo,
        SerpentComboSlot => (int)gauge.SerpentCombo,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            RattlingCoilSlot => gauge with { RattlingCoilStacks = (byte)value },
            SerpentOfferingSlot => gauge with { SerpentOffering = (byte)value },
            AnguineTributeSlot => gauge with { AnguineTribute = (byte)value },
            DreadComboSlot => gauge with { DreadCombo = (ViperDreadCombo)value },
            _ => gauge with { SerpentCombo = (ViperSerpentCombo)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (ViperGaugeModel)MemberwiseClone();
}
