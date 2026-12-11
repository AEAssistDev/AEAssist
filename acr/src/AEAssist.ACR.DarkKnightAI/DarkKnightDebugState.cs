using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.DarkKnight;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>暗黑骑士轻量调试遥测状态：缓存暗血、暗黑、掠影、暗技、血乱与深恶痛绝及近期决策轨迹。</summary>
internal sealed class DarkKnightDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Blood { get; private set; }
    public bool HasDarkArts { get; private set; }
    public long DarksideRemainingMs { get; private set; }
    public long ShadowRemainingMs { get; private set; }
    public DarkKnightDeliriumStep DeliriumStep { get; private set; }
    public byte DeliriumStacks { get; private set; }
    public long DeliriumCooldownMs { get; private set; }
    public long LivingShadowCooldownMs { get; private set; }
    public uint ShadowbringerCharges { get; private set; }
    public bool HasGrit { get; private set; }

    public void Reset()
    {
        Blood = 0;
        HasDarkArts = false;
        DarksideRemainingMs = 0;
        ShadowRemainingMs = 0;
        DeliriumStep = DarkKnightDeliriumStep.ScarletDelirium;
        DeliriumStacks = 0;
        DeliriumCooldownMs = 0;
        LivingShadowCooldownMs = 0;
        ShadowbringerCharges = 0;
        HasGrit = false;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.DarkKnight;
        Blood = gauge?.Blood ?? 0;
        HasDarkArts = gauge?.HasDarkArts ?? false;
        DarksideRemainingMs = Math.Max(0L, gauge?.DarksideRemainingMs ?? 0L);
        ShadowRemainingMs = Math.Max(0L, gauge?.ShadowRemainingMs ?? 0L);
        DeliriumStep = gauge?.DeliriumStep ?? DarkKnightDeliriumStep.ScarletDelirium;

        var delirium = FrameQuery.Status(frame, frame.Player.ObjectId, DarkKnightJobFacts.Delirium3836Status)
            ?? FrameQuery.Status(frame, frame.Player.ObjectId, DarkKnightJobFacts.Delirium1972Status);
        DeliriumStacks = delirium is { RemainingMs: null or > 0 } ? delirium.Value.Stacks ?? 1 : (byte)0;
        DeliriumCooldownMs = Math.Max(0L, FrameQuery.Action(frame, DarkKnightActions.BloodWeapon.Key)?.CooldownRemainingMs ?? 0L);
        LivingShadowCooldownMs = Math.Max(0L, FrameQuery.Action(frame, DarkKnightActions.LivingShadow.Key)?.CooldownRemainingMs ?? 0L);
        ShadowbringerCharges = FrameQuery.Action(frame, DarkKnightActions.Shadowbringer.Key)?.CurrentCharges ?? 0u;
        HasGrit = FrameQuery.Status(frame, frame.Player.ObjectId, DarkKnightJobFacts.GritStatus) is not null;
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
