using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Paladin;
using static AEAssist4.JobPack.Paladin.PaladinActions;
using static AEAssist4.JobPack.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>骑士轻量调试遥测状态：缓存忠义、战逃反应、安魂祈祷、神圣魔法效果提高、赎罪剑段数及近期决策轨迹。</summary>
internal sealed class PaladinDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Oath { get; private set; }
    public long FightOrFlightRemainingMs { get; private set; }
    public long FightOrFlightCooldownMs { get; private set; }
    public byte RequiescatStacks { get; private set; }
    public long RequiescatCooldownMs { get; private set; }
    public long DivineMightRemainingMs { get; private set; }
    public byte AtonementStep { get; private set; }
    public bool HasIronWill { get; private set; }

    public void Reset()
    {
        Oath = 0;
        FightOrFlightRemainingMs = 0;
        FightOrFlightCooldownMs = 0;
        RequiescatStacks = 0;
        RequiescatCooldownMs = 0;
        DivineMightRemainingMs = 0;
        AtonementStep = 0;
        HasIronWill = false;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        Oath = frame.JobGauge?.Paladin?.Oath ?? 0;
        FightOrFlightRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, PaladinJobFacts.FightOrFlightStatus) ?? 0);
        FightOrFlightCooldownMs = Math.Max(0, FrameQuery.Action(frame, PaladinActions.FightOrFlight.Key)?.CooldownRemainingMs ?? 0);

        var req = FrameQuery.Status(frame, frame.Player.ObjectId, PaladinJobFacts.RequiescatStatus);
        RequiescatStacks = req is { RemainingMs: null or > 0 } ? req.Value.Stacks ?? 1 : (byte)0;
        RequiescatCooldownMs = Math.Max(0, FrameQuery.Action(frame, PaladinActions.Requiescat.Key)?.CooldownRemainingMs ?? 0);
        DivineMightRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, PaladinJobFacts.DivineMightStatus) ?? 0);

        AtonementStep = FrameQuery.Status(frame, frame.Player.ObjectId, PaladinJobFacts.SepulchreReadyStatus) is { RemainingMs: null or > 0 }
            ? (byte)3
            : FrameQuery.Status(frame, frame.Player.ObjectId, PaladinJobFacts.SupplicationReadyStatus) is { RemainingMs: null or > 0 }
                ? (byte)2
                : FrameQuery.Status(frame, frame.Player.ObjectId, PaladinJobFacts.AtonementReadyStatus) is { RemainingMs: null or > 0 }
                    ? (byte)1
                    : (byte)0;
        HasIronWill = FrameQuery.Status(frame, frame.Player.ObjectId, PaladinJobFacts.IronWillStatus) is not null;
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
