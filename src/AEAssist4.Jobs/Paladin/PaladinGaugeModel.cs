using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Paladin.PaladinJobFacts;

namespace AEAssist4.Jobs.Paladin;

/// <summary>每个模拟世界独立持有的忠义量谱，随战斗内自动攻击节拍积攒忠义。</summary>
internal sealed class PaladinGaugeModel : JobGaugeModel
{
    internal const byte OathSlot = 0;
    internal const string OathFieldName = "oath";

    internal static readonly IReadOnlyList<CustomGaugeFieldMetadata> Fields =
        [new(OathSlot, OathFieldName, 0, OathCap)];

    private PaladinGauge? _gauge = new PaladinGauge(0);
    private long _autoAttackElapsedMs;

    public override JobGaugeKind Kind => JobGaugeKind.Paladin;
    public override GaugeTimeScope TimeScope => GaugeTimeScope.Timers;
    public override bool TimersRequireCombat => true;
    public override byte MinimumTimerLevel => SheltronLevel;
    public override IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => Fields;

    public override void SetPayload(in JobGaugePayload payload)
    {
        _gauge = payload.Kind == Kind && payload.Paladin is { } gauge
            ? new PaladinGauge(Math.Min(gauge.Oath, OathCap)) : null;
        _autoAttackElapsedMs = 0;
    }

    public override JobGaugePayload GetPayload() => new(Kind, 1, null) { Paladin = _gauge };

    public override void ResetToEmpty()
    {
        if (_gauge.HasValue)
            _gauge = new PaladinGauge(0);
        _autoAttackElapsedMs = 0;
    }

    public override void Apply(in SimulatedGaugeEffect effect) { }

    public override void AdvanceTime(long deltaMs, long nowMs, ulong procSeed, SimulatedProcScript? procScript)
    {
        if (_gauge is not { } gauge || deltaMs <= 0)
            return;

        _autoAttackElapsedMs += deltaMs;
        if (_autoAttackElapsedMs < AutoAttackIntervalMs)
            return;

        var hits = _autoAttackElapsedMs / AutoAttackIntervalMs;
        _autoAttackElapsedMs %= AutoAttackIntervalMs;
        var next = (byte)Math.Min(OathCap, gauge.Oath + hits * OathPerAutoAttack);
        _gauge = new PaladinGauge(next);
    }

    public override long NextTimerBoundaryAtMs(long nowMs) =>
        _gauge is { } gauge && gauge.Oath < OathCap
            ? nowMs + (AutoAttackIntervalMs - _autoAttackElapsedMs)
            : long.MaxValue;

    public override bool TryReadField(SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        return false;
    }

    public override bool TryReadCustomField(byte slot, out int value)
    {
        value = 0;
        if (_gauge is not { } gauge || slot != OathSlot)
            return false;
        value = gauge.Oath;
        return true;
    }

    public override bool TryWriteCustomField(byte slot, int value)
    {
        if (_gauge is not { } || slot != OathSlot || value < 0 || value > OathCap)
            return false;

        _gauge = new PaladinGauge((byte)value);
        return true;
    }

    public override JobGaugeModel Clone() => (PaladinGaugeModel)MemberwiseClone();
}
