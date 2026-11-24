using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>用国服状态确认团辅，按遭遇时间仅在预计开窗前短暂保留资源。</summary>
internal readonly record struct WarriorPartyBurst(long RemainingMs, long? ExpectedInMs)
{
    private const long CycleMs = 120_000;
    private const long ExpectedBuffStartMs = 9_000;
    private const long CarryHorizonMs = 15_000;

    public static WarriorPartyBurst Read(ICombatFrame frame, EntitySnapshot? target)
    {
        long remaining = 0;
        var playerId = frame.Player.ObjectId;
        var targetId = target?.ObjectId;
        foreach (ref readonly var status in frame.Statuses.Span)
        {
            if (status.RemainingMs is not { } duration || duration <= 0)
                continue;
            if (status.TargetObjectId == playerId && IsPlayerBuff(status.StatusId)
                || status.TargetObjectId == targetId && status.StatusId is 1221 or 3849)
                remaining = Math.Max(remaining, duration);
        }

        if (remaining > 0 || target is not ({ IsBoss: true } or { IsDummy: true }) || Phase(frame) is not { } phase)
            return new(remaining, null);

        var until = ExpectedBuffStartMs - phase;
        if (until <= 0)
            until += CycleMs;
        return new(0, until <= CarryHorizonMs && HasPartyBuffer(frame) ? until : null);
    }

    public bool ExpectedSoon(long gcdMs) => ExpectedInMs <= 2 * gcdMs;

    public bool CanCarry(long duration, long margin) =>
        ExpectedInMs is { } until && duration > until + margin;

    public static long? Phase(ICombatFrame frame) =>
        frame.Encounter.CombatElapsedMs is >= 0 and { } ms ? ms % CycleMs : null;

    // 战斗之声、宝石兽团辅、连祷等只在本地玩家身上生效时计入。
    private static bool IsPlayerBuff(uint id) =>
        id is 141 or 786 or 1185 or 1297 or 1822 or 1825 or 1878 or 2599 or 2703 or 2964 or 3685;

    private static bool HasPartyBuffer(ICombatFrame frame)
    {
        foreach (ref readonly var member in frame.Party.Span)
            if (member.IsDead == false && member.JobId is JobId.Bard or JobId.Dancer or JobId.Dragoon or JobId.Monk
                or JobId.Ninja or JobId.Reaper or JobId.Astrologian or JobId.Scholar or JobId.RedMage
                or JobId.Summoner or JobId.Pictomancer)
                return true;
        return false;
    }
}
