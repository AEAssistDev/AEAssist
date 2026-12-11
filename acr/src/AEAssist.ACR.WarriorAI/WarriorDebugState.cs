using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;

namespace AEAssist.ACR.WarriorAI;

/// <summary>战士轻量调试遥测状态：缓存兽魂、战场风暴、原初解放/战嚎冷却及近期决策轨迹。</summary>
internal sealed class WarriorDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Beast { get; private set; }
    public long TempestRemainingMs { get; private set; }
    public byte ReleaseStacks { get; private set; }
    public long InnerReleaseCooldownMs { get; private set; }
    public uint InfuriateCharges { get; private set; }
    public bool HasDefiance { get; private set; }

    public void Reset()
    {
        Beast = 0;
        TempestRemainingMs = 0;
        ReleaseStacks = 0;
        InnerReleaseCooldownMs = 0;
        InfuriateCharges = 0;
        HasDefiance = false;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        Beast = frame.JobGauge?.Warrior?.Beast ?? 0;
        TempestRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, WarriorJobFacts.TempestStatus) ?? 0);
        var release = FrameQuery.Status(frame, frame.Player.ObjectId, WarriorJobFacts.ReleaseStatus);
        ReleaseStacks = release is { RemainingMs: null or > 0 } ? release.Value.Stacks ?? 1 : (byte)0;
        InnerReleaseCooldownMs = Math.Max(0, FrameQuery.Action(frame, WarriorActions.Burst.Key)?.CooldownRemainingMs ?? 0);
        InfuriateCharges = FrameQuery.Action(frame, WarriorActions.Infuriate.Key)?.CurrentCharges ?? 0;
        HasDefiance = FrameQuery.Status(frame, frame.Player.ObjectId, WarriorJobFacts.DefianceStatus) is not null;
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
