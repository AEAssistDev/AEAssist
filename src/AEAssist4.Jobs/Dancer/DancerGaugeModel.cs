using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist4.Jobs.Dancer;

/// <summary>每个模拟世界独立持有的舞者灵光、幻扇与舞步状态模型。</summary>
internal sealed class DancerGaugeModel : JobGaugeModel
{
    internal const byte EspritSlot = 0;
    internal const byte FeathersSlot = 1;
    internal const byte CompletedStepsSlot = 2;
    internal const byte IsDancingSlot = 3;
    internal const byte NextStepActionIdSlot = 4;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(EspritSlot, "esprit", 0, EspritCap),
        new(FeathersSlot, "feathers", 0, FeatherCap),
        new(CompletedStepsSlot, "completedSteps", 0, TechnicalStepsRequired),
        new(IsDancingSlot, "isDancing", 0, 1),
        new(NextStepActionIdSlot, "nextStepActionId", 0, (int)MaxStepActionId)
    ];

    private DancerGauge? _gauge = default(DancerGauge);

    public override JobGaugeKind Kind => JobGaugeKind.Dancer;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Dancer is { } gauge
            ? Normalize(gauge)
            : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Dancer = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = default(DancerGauge);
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

    internal static int Read(DancerGauge gauge, byte slot) => slot switch
    {
        EspritSlot => gauge.Esprit,
        FeathersSlot => gauge.Feathers,
        CompletedStepsSlot => gauge.CompletedSteps,
        IsDancingSlot => gauge.IsDancing ? 1 : 0,
        NextStepActionIdSlot => (int)Math.Min(gauge.NextStepActionId, MaxStepActionId),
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
            EspritSlot => gauge with { Esprit = (byte)value },
            FeathersSlot => gauge with { Feathers = (byte)value },
            CompletedStepsSlot => gauge with { CompletedSteps = (byte)value },
            IsDancingSlot => gauge with { IsDancing = value != 0 },
            _ => gauge with { NextStepActionId = (uint)value }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (DancerGaugeModel)MemberwiseClone();

    private static DancerGauge Normalize(DancerGauge gauge) =>
        new(
            Math.Min(EspritCap, gauge.Esprit),
            Math.Min(FeatherCap, gauge.Feathers),
            Math.Min(TechnicalStepsRequired, gauge.CompletedSteps),
            gauge.IsDancing,
            Math.Min(MaxStepActionId, gauge.NextStepActionId));
}
