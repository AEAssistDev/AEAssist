using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Samurai.SamuraiActions;
using static AEAssist4.JobPack.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士轻量调试遥测状态：缓存剑气、剑压、闪、燕回返、风月/风花与近期决策轨迹。</summary>
internal sealed class SamuraiDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Kenki { get; private set; }
    public byte Meditation { get; private set; }
    public SamuraiSen Sen { get; private set; }
    public SamuraiKaeshi Kaeshi { get; private set; }
    public long FugetsuRemainingMs { get; private set; }
    public long FukaRemainingMs { get; private set; }
    public uint MeikyoCharges { get; private set; }
    public long IkishotenCooldownMs { get; private set; }

    public void Reset()
    {
        Kenki = 0;
        Meditation = 0;
        Sen = SamuraiSen.None;
        Kaeshi = SamuraiKaeshi.None;
        FugetsuRemainingMs = 0;
        FukaRemainingMs = 0;
        MeikyoCharges = 0;
        IkishotenCooldownMs = 0;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Samurai;
        Kenki = gauge?.Kenki ?? 0;
        Meditation = gauge?.MeditationStacks ?? 0;
        Sen = gauge?.Sen ?? SamuraiSen.None;
        Kaeshi = gauge?.Kaeshi ?? SamuraiKaeshi.None;
        FugetsuRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, FugetsuStatus) ?? 0);
        FukaRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, FukaStatus) ?? 0);
        MeikyoCharges = FrameQuery.Action(frame, MeikyoShisui.Key)?.CurrentCharges ?? 0;
        IkishotenCooldownMs = Math.Max(0, FrameQuery.Action(frame, Ikishoten.Key)?.CooldownRemainingMs ?? 0);
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    public int SenCount() => BitOperations.PopCount((uint)Sen);
}
