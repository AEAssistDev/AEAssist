using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Ninja;

namespace AEAssist.ACR.NinjaAI;

/// <summary>忍者轻量调试遥测状态：缓存忍气、风缠、忍术充能、百雷铳/介毒冷却及近期决策轨迹。</summary>
internal sealed class NinjaDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Ninki { get; private set; }
    public byte Kazematoi { get; private set; }
    public long ShadowWalkerRemainingMs { get; private set; }
    public long KunaiCooldownMs { get; private set; }
    public long DokumoriCooldownMs { get; private set; }
    public uint MudraCharges { get; private set; }

    public void Reset()
    {
        Ninki = 0;
        Kazematoi = 0;
        ShadowWalkerRemainingMs = 0;
        KunaiCooldownMs = 0;
        DokumoriCooldownMs = 0;
        MudraCharges = 0;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Ninja;
        Ninki = gauge?.Ninki ?? 0;
        Kazematoi = gauge?.Kazematoi ?? 0;
        ShadowWalkerRemainingMs = Math.Max(
            0,
            FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, NinjaJobFacts.ShadowWalkerStatus) ?? 0);
        KunaiCooldownMs = Math.Max(0, FrameQuery.Action(frame, NinjaActions.TrickAttack.Key)?.CooldownRemainingMs ?? 0);
        DokumoriCooldownMs = Math.Max(0, FrameQuery.Action(frame, NinjaActions.Mug.Key)?.CooldownRemainingMs ?? 0);
        MudraCharges = FrameQuery.Action(frame, NinjaActions.Ten.Key)?.CurrentCharges ?? 0;
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
