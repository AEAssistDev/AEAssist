using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist4.Jobs.RedMage;

/// <summary>每个模拟世界的黑白魔元与魔元化层数模型，字段与客户端量谱载荷一致。</summary>
internal sealed class RedMageGaugeModel : JobGaugeModel
{
    internal const byte WhiteManaSlot = 0;
    internal const byte BlackManaSlot = 1;
    internal const byte ManaStacksSlot = 2;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(WhiteManaSlot, "whiteMana", 0, ManaCap),
        new(BlackManaSlot, "blackMana", 0, ManaCap),
        new(ManaStacksSlot, "manaStacks", 0, ManaStacksCap)
    ];

    private RedMageGauge? _gauge = default(RedMageGauge);

    public override JobGaugeKind Kind => JobGaugeKind.RedMage;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.RedMage is { } gauge
            ? new RedMageGauge(
                Math.Min(ManaCap, gauge.WhiteMana),
                Math.Min(ManaCap, gauge.BlackMana),
                Math.Min(ManaStacksCap, gauge.ManaStacks))
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { RedMage = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = default(RedMageGauge);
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

    internal static byte Read(RedMageGauge gauge, byte slot) => slot switch
    {
        WhiteManaSlot => gauge.WhiteMana,
        BlackManaSlot => gauge.BlackMana,
        ManaStacksSlot => gauge.ManaStacks,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            WhiteManaSlot => gauge with { WhiteMana = (byte)value },
            BlackManaSlot => gauge with { BlackMana = (byte)value },
            _ => gauge with { ManaStacks = (byte)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (RedMageGaugeModel)MemberwiseClone();
}
