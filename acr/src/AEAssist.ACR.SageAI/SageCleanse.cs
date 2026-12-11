using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Sage.SageActions;

namespace AEAssist.ACR.SageAI;

/// <summary>用康复驱散射程内队员身上的可净化减益状态。</summary>
internal static class SageCleanse
{
    public static ResolverResult? Select(ICombatFrame frame, in SageParty party)
    {
        if (!SagePolicy.CanCast(frame, Esuna))
            return null;

        if (party.Lowest is { } lowest && FrameQuery.HasDispellableDebuff(frame, lowest.Id))
            return IntentBuild.Gcd(Esuna.Key, lowest.Target(frame));
        if (FrameQuery.HasDispellableDebuff(frame, frame.Player.ObjectId))
            return IntentBuild.Gcd(Esuna.Key, ActionTarget.Self);
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (SageParty.InReach(frame, member) && FrameQuery.HasDispellableDebuff(frame, member.ObjectId))
                return IntentBuild.Gcd(Esuna.Key, ActionTarget.ForObjectId(member.ObjectId));
        }

        return null;
    }
}
