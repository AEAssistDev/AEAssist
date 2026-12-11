using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Viper;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士轻量调试遥测状态：缓存飞蛇之魂、灵力值、祖灵力、双 buff、蛇灵气冷却及近期决策轨迹。</summary>
internal sealed class ViperDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte RattlingCoilStacks { get; private set; }
    public byte SerpentOffering { get; private set; }
    public byte AnguineTribute { get; private set; }
    public ViperDreadCombo DreadCombo { get; private set; }
    public ViperSerpentCombo SerpentCombo { get; private set; }
    public long HuntersInstinctRemainingMs { get; private set; }
    public long SwiftscaledRemainingMs { get; private set; }
    public long ReawakenedRemainingMs { get; private set; }
    public long SerpentsIreCooldownMs { get; private set; }
    public uint VicewinderCharges { get; private set; }

    public void Reset()
    {
        RattlingCoilStacks = 0;
        SerpentOffering = 0;
        AnguineTribute = 0;
        DreadCombo = ViperDreadCombo.None;
        SerpentCombo = ViperSerpentCombo.None;
        HuntersInstinctRemainingMs = 0;
        SwiftscaledRemainingMs = 0;
        ReawakenedRemainingMs = 0;
        SerpentsIreCooldownMs = 0;
        VicewinderCharges = 0;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Viper;
        RattlingCoilStacks = gauge?.RattlingCoilStacks ?? 0;
        SerpentOffering = gauge?.SerpentOffering ?? 0;
        AnguineTribute = gauge?.AnguineTribute ?? 0;
        DreadCombo = gauge?.DreadCombo ?? ViperDreadCombo.None;
        SerpentCombo = gauge?.SerpentCombo ?? ViperSerpentCombo.None;

        var playerId = frame.Player.ObjectId;
        HuntersInstinctRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, ViperJobFacts.HuntersInstinctStatus) ?? 0);
        SwiftscaledRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, ViperJobFacts.SwiftscaledStatus) ?? 0);
        ReawakenedRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, ViperJobFacts.ReawakenedStatus) ?? 0);
        SerpentsIreCooldownMs = Math.Max(0, FrameQuery.Action(frame, ViperActions.SerpentsIre.Key)?.CooldownRemainingMs ?? 0);
        VicewinderCharges = FrameQuery.Action(frame, ViperActions.Vicewinder.Key)?.CurrentCharges ?? 0;
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
