using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist4.Jobs.Astrologian;

/// <summary>每个模拟世界独立持有的占星奥秘卡槽位、王冠卡与当前抽卡组。</summary>
internal sealed class AstrologianGaugeModel : JobGaugeModel
{
    internal const byte Card1Slot = 0;
    internal const byte Card2Slot = 1;
    internal const byte Card3Slot = 2;
    internal const byte CrownCardSlot = 3;
    internal const byte ActiveDrawSlot = 4;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(Card1Slot, "card1", 0, CardSlotCap),
        new(Card2Slot, "card2", 0, CardSlotCap),
        new(Card3Slot, "card3", 0, CardSlotCap),
        new(CrownCardSlot, "crownCard", 0, CardSlotCap),
        new(ActiveDrawSlot, "activeDraw", 0, ActiveDrawCap)
    ];

    private AstrologianGauge? _gauge = default(AstrologianGauge);

    public override JobGaugeKind Kind => JobGaugeKind.Astrologian;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Astrologian is { } gauge
            ? Normalize(gauge)
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Astrologian = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = default(AstrologianGauge);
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

    internal static byte Read(AstrologianGauge gauge, byte slot) => slot switch
    {
        Card1Slot => (byte)gauge.Card1,
        Card2Slot => (byte)gauge.Card2,
        Card3Slot => (byte)gauge.Card3,
        CrownCardSlot => (byte)gauge.CrownCard,
        ActiveDrawSlot => (byte)gauge.ActiveDraw,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
        {
            return false;
        }

        _gauge = slot switch
        {
            Card1Slot => gauge with { Card1 = (AstrologianCard)value },
            Card2Slot => gauge with { Card2 = (AstrologianCard)value },
            Card3Slot => gauge with { Card3 = (AstrologianCard)value },
            CrownCardSlot => gauge with { CrownCard = (AstrologianCard)value },
            _ => gauge with { ActiveDraw = (AstrologianDraw)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (AstrologianGaugeModel)MemberwiseClone();

    private static AstrologianGauge Normalize(AstrologianGauge gauge) =>
        new(
            ClampCard(gauge.Card1),
            ClampCard(gauge.Card2),
            ClampCard(gauge.Card3),
            ClampCard(gauge.CrownCard),
            gauge.ActiveDraw == AstrologianDraw.Umbral ? AstrologianDraw.Umbral : AstrologianDraw.Astral);

    private static AstrologianCard ClampCard(AstrologianCard card) =>
        (byte)card <= CardSlotCap ? card : AstrologianCard.None;
}
