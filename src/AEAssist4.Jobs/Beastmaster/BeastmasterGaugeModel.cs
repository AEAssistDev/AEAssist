using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Beastmaster.BeastmasterJobFacts;

namespace AEAssist4.Jobs.Beastmaster;

/// <summary>驯兽师模拟世界量谱模型：维护 TP、魔兽 TP、活跃兽笛、兽心属性、连击计数与本能之心层数。</summary>
internal sealed class BeastmasterGaugeModel : JobGaugeModel
{
    internal const byte TpGaugeSlot = 0;
    internal const byte PetTpGaugeSlot = 1;
    internal const byte ActiveBattlehornSlot = 2;
    internal const byte CurrentAffinitySlot = 3;
    internal const byte ChainCountSlot = 4;
    internal const byte NaturalInstinctSlot = 5;
    internal const byte MasteredInstinctSlot = 6;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(TpGaugeSlot, "tpGauge", 0, TpCap),
        new(PetTpGaugeSlot, "petTpGauge", 0, PetTpCap),
        new(ActiveBattlehornSlot, "activeBattlehorn", 0, BattlehornCap),
        new(CurrentAffinitySlot, "currentAffinity", 0, AffinityCap),
        new(ChainCountSlot, "chainCount", 0, ChainCountCap),
        new(NaturalInstinctSlot, "naturalInstinct", 0, InstinctStackCap),
        new(MasteredInstinctSlot, "masteredInstinct", 0, InstinctStackCap)
    ];

    private BeastmasterGauge? _gauge = default(BeastmasterGauge);

    public override JobGaugeKind Kind => JobGaugeKind.Beastmaster;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Beastmaster is { } gauge
            ? gauge with
            {
                TpGauge = Math.Min(TpCap, gauge.TpGauge),
                PetTpGauge = Math.Min(PetTpCap, gauge.PetTpGauge),
                PetTpAtLastUse = Math.Min(PetTpCap, gauge.PetTpAtLastUse),
                ActiveBattlehorn = Math.Min(BattlehornCap, gauge.ActiveBattlehorn),
                CurrentAffinity = (byte)gauge.CurrentAffinity <= AffinityCap
                    ? gauge.CurrentAffinity
                    : BeastmasterAffinity.None,
                ChainCount = Math.Min(ChainCountCap, gauge.ChainCount)
            }
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Beastmaster = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = default(BeastmasterGauge);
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

    internal static byte Read(in BeastmasterGauge gauge, byte slot) => slot switch
    {
        TpGaugeSlot => gauge.TpGauge,
        PetTpGaugeSlot => gauge.PetTpGauge,
        ActiveBattlehornSlot => gauge.ActiveBattlehorn,
        CurrentAffinitySlot => (byte)gauge.CurrentAffinity,
        ChainCountSlot => gauge.ChainCount,
        NaturalInstinctSlot => gauge.NaturalInstinct,
        MasteredInstinctSlot => gauge.MasteredInstinct,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            TpGaugeSlot => gauge with { TpGauge = (byte)value },
            PetTpGaugeSlot => gauge with { PetTpGauge = (byte)value },
            ActiveBattlehornSlot => gauge with
            {
                ActiveBattlehorn = (byte)value,
                KinshipState = value == 0
                    ? (byte)0
                    : (byte)((value & 0x0F) | (((value & 0x0F) << 4)))
            },
            CurrentAffinitySlot => gauge with { CurrentAffinity = (BeastmasterAffinity)value },
            ChainCountSlot => gauge with { ChainCount = (byte)value },
            NaturalInstinctSlot => gauge with
            {
                InstinctState = (byte)((gauge.InstinctState & ~0x03) | (value & 0x03))
            },
            _ => gauge with
            {
                InstinctState = (byte)((gauge.InstinctState & ~0x0C) | ((value & 0x03) << 2))
            }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (BeastmasterGaugeModel)MemberwiseClone();
}
