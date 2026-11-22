using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Machinist;

namespace AEAssist.ACR.MachinistAI;

// 优先用策动；策动不可用时，可对能选中且在射程内的施法者使用武装解除。
internal static class MachinistMitigation
{
    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var tacticianReady = FrameQuery.ActionReady(frame, MachinistActions.Tactician.Key);
        var dismantleReady = FrameQuery.ActionReady(frame, MachinistActions.Dismantle.Key);
        if (!tacticianReady && !dismantleReady)
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        foreach (ref readonly var status in frame.Statuses.Span)
        {
            if (status.RemainingMs is not { } duration || duration <= remaining)
                continue;
            if (status.TargetObjectId == frame.Player.ObjectId && status.StatusId is
                    MachinistJobFacts.TacticianStatus or MachinistJobFacts.TroubadourStatus or MachinistJobFacts.ShieldSambaStatus
                || status.TargetObjectId == request.CasterObjectId && status.StatusId == MachinistJobFacts.DismantledStatus)
                return null;
        }

        if (tacticianReady)
            return new(MachinistActions.Tactician.Key, ActionTarget.Self);

        if (dismantleReady
            && TargetSelection.Admit(frame, request.CasterObjectId) == TargetAdmission.Admitted
            && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster)
            && FrameQuery.HitboxDistanceYalms(frame.Player, caster) is <= MachinistJobFacts.WeaponRangeYalms)
            return new(MachinistActions.Dismantle.Key, ActionTarget.ForObjectId(request.CasterObjectId));
        return null;
    }
}
