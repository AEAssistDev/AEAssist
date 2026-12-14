using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>响应宿主识别的团队伤害，在未覆盖牵制时对施法者自动施加牵制。</summary>
internal static class ViperMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || remaining <= MitigationApplicationMs
            || !ViperPolicy.TryLevel(frame, out var level)
            || level < FeintLevel
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, FeintStatus, remaining))
        {
            return null;
        }

        if (frame.JobGauge?.Viper?.SerpentCombo is ViperSerpentCombo.FirstLegacy
                or ViperSerpentCombo.SecondLegacy
                or ViperSerpentCombo.ThirdLegacy
                or ViperSerpentCombo.FourthLegacy
            && remaining > (frame.ExecutionWindow.GcdRemainingMs ?? 1_700) + MitigationApplicationMs + 600)
        {
            return null;
        }

        if (TargetSelection.Admit(frame, request.CasterObjectId) != TargetAdmission.Admitted
            || !TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster))
            return null;

        var native = caster.IsHostile == true ? (ulong?)null : caster.ObjectId;
        if (!ViperPolicy.Ready(frame, Feint, native))
            return null;

        var reachable = frame.IsActionTargetReachable(Feint.Key, caster.ObjectId)
            ?? (FrameQuery.HitboxDistanceYalms(frame.Player, caster) is <= FeintRange);
        return reachable ? new MitigationAction(Feint.Key, ActionTarget.ForObjectId(caster.ObjectId)) : null;
    }
}
