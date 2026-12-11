using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Scholar.ScholarJobFacts;

namespace AEAssist4.JobPack.Scholar;

/// <summary>每个模拟世界独立持有的以太超流、异想以太与炽天使倒计时。</summary>
internal sealed class ScholarGaugeModel : JobGaugeModel
{
    internal const byte AetherflowSlot = 0;
    internal const byte FairyGaugeSlot = 1;
    internal const byte SeraphTimerSlot = 2;

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
    [
        new(AetherflowSlot, "aetherflow", 0, AetherflowCap),
        new(FairyGaugeSlot, "fairyGauge", 0, FairyGaugeCap),
        new(SeraphTimerSlot, "seraphTimerMs", 0, (int)SeraphMaxDurationMs)
    ];

    private ScholarGauge? _gauge = new ScholarGauge(0, 0, 0, ScholarDismissedFairy.None);

    public override JobGaugeKind Kind => JobGaugeKind.Scholar;
    public override GaugeTimeScope TimeScope => GaugeTimeScope.Timers;
    public override bool TimersRequireCombat => false;
    public override byte MinimumTimerLevel => SeraphLevel;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload) =>
        _gauge = payload.Kind == Kind && payload.Scholar is { } gauge ? Normalize(gauge) : null;

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Scholar = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = new ScholarGauge(0, 0, 0, ScholarDismissedFairy.None);
    }

    public override void Apply(in SimulatedGaugeEffect effect) { }

    public override void AdvanceTime(long deltaMs, long nowMs, ulong procSeed, SimulatedProcScript? procScript)
    {
        if (_gauge is not { SeraphRemainingMs: > 0 } gauge || deltaMs <= 0)
            return;

        var nextRemaining = Math.Max(0L, gauge.SeraphRemainingMs - deltaMs);
        _gauge = gauge with
        {
            SeraphRemainingMs = nextRemaining,
            DismissedFairy = nextRemaining == 0 ? ScholarDismissedFairy.None : gauge.DismissedFairy
        };
    }

    public override long NextTimerBoundaryAtMs(long nowMs) =>
        _gauge is { SeraphRemainingMs: > 0 } gauge ? nowMs + gauge.SeraphRemainingMs : long.MaxValue;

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

    internal static int Read(ScholarGauge gauge, byte slot) => slot switch
    {
        AetherflowSlot => gauge.Aetherflow,
        FairyGaugeSlot => gauge.FairyGauge,
        SeraphTimerSlot => (int)Math.Clamp(gauge.SeraphRemainingMs, 0, SeraphMaxDurationMs),
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } gauge || slot >= Fields.Count
            || value < Fields[slot].MinValue || value > Fields[slot].MaxValue)
            return false;

        _gauge = slot switch
        {
            AetherflowSlot => gauge with { Aetherflow = (byte)value },
            FairyGaugeSlot => gauge with { FairyGauge = (byte)value },
            _ => gauge with
            {
                SeraphRemainingMs = value,
                DismissedFairy = value > 0 ? ScholarDismissedFairy.Eos : ScholarDismissedFairy.None
            }
        };
        return true;
    }

    public override JobGaugeModel Clone() => (ScholarGaugeModel)MemberwiseClone();

    private static ScholarGauge Normalize(ScholarGauge gauge) =>
        new(
            Math.Min(gauge.Aetherflow, AetherflowCap),
            Math.Min(gauge.FairyGauge, FairyGaugeCap),
            Math.Clamp(gauge.SeraphRemainingMs, 0, SeraphMaxDurationMs),
            gauge.DismissedFairy);
}
