using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>用统一团辅状态表确认团辅，按遭遇时间仅在预计开窗前短暂保留资源。</summary>
internal readonly record struct WarriorPartyBurst(long RemainingMs, long? ExpectedInMs)
{
    private const long CycleMs = RaidBuffQuery.CycleMs;
    private const long ExpectedBuffStartMs = 9_000;
    private const long CarryHorizonMs = 15_000;

    public static WarriorPartyBurst Read(ICombatFrame frame, EntitySnapshot? target)
    {
        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, target?.ObjectId);
        if (remaining > 0 || target is not ({ IsBoss: true } or { IsDummy: true }) || Phase(frame) is not { } phase)
            return new(remaining, null);

        var until = ExpectedBuffStartMs - phase;
        if (until <= 0)
            until += CycleMs;
        return new(0, until <= CarryHorizonMs && RaidBuffQuery.HasPartyBuffer(frame) ? until : null);
    }

    public bool ExpectedSoon(long gcdMs) => ExpectedInMs <= 2 * gcdMs;

    public bool CanCarry(long duration, long margin) =>
        ExpectedInMs is { } until && duration > until + margin;

    public static long? Phase(ICombatFrame frame) =>
        frame.Encounter.CombatElapsedMs is >= 0 and { } ms ? ms % CycleMs : null;
}
