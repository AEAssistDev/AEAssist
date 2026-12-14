using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

// 优先用策动；策动不可用时，可对能选中且在射程内的施法者使用武装解除。
internal static class MachinistMitigation
{
    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var tacticianReady = FrameQuery.ActionReady(frame, MachinistActions.Tactician.Key);
        var dismantleReady = FrameQuery.ActionReady(frame, MachinistActions.Dismantle.Key);
        if ((!tacticianReady && !dismantleReady)
            || !RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || RangedMitigationQuery.IsCoveredByRangedPartyMitigation(frame, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, MachinistJobFacts.DismantledStatus, remaining))
            return null;

        if (tacticianReady)
            return new(MachinistActions.Tactician.Key, ActionTarget.Self);

        if (dismantleReady
            && TargetSelection.Admit(frame, request.CasterObjectId) == TargetAdmission.Admitted
            && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster)
            && TargetQuery.CanReach(frame, MachinistActions.Dismantle.Key, in caster, MachinistJobFacts.WeaponRangeYalms))
            return new(MachinistActions.Dismantle.Key, ActionTarget.ForObjectId(request.CasterObjectId));
        return null;
    }
}
