using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.ScholarAI.ScholarPolicy;
using static AEAssist4.JobPack.Scholar.ScholarActions;

namespace AEAssist.ACR.ScholarAI;

/// <summary>用康复驱散射程内小队成员身上的可净化减益状态。</summary>
internal static class ScholarCleanse
{
    public static ResolverResult? Select(ICombatFrame frame, in ScholarParty party)
    {
        if (!CanCast(frame, Esuna))
            return null;

        if (party.Lowest is { } lowest && FrameQuery.HasDispellableDebuff(frame, lowest.Id))
            return IntentBuild.Gcd(Esuna.Key, lowest.Target(frame));
        if (FrameQuery.HasDispellableDebuff(frame, frame.Player.ObjectId))
            return IntentBuild.Gcd(Esuna.Key, ActionTarget.Self);

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (ScholarParty.InReach(frame, member) && FrameQuery.HasDispellableDebuff(frame, member.ObjectId))
                return IntentBuild.Gcd(Esuna.Key, ActionTarget.ForObjectId(member.ObjectId));
        }

        return null;
    }
}
