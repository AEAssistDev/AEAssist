using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WhiteMageAI.WhiteMagePolicy;
using static AEAssist4.JobPack.WhiteMage.WhiteMageActions;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>用康复驱散射程内的可驱散状态。</summary>
internal static class WhiteMageCleanse
{
    public static ResolverResult? Select(ICombatFrame frame, in WhiteMageParty party)
    {
        if (!CanCast(frame, Esuna))
            return null;

        // 同样能驱散时先处理最低血量队员，其次是自己和小队顺序中的其他成员。
        if (party.Lowest is { } lowest && FrameQuery.HasDispellableDebuff(frame, lowest.Id))
            return IntentBuild.Gcd(Esuna.Key, lowest.Target(frame));
        if (FrameQuery.HasDispellableDebuff(frame, frame.Player.ObjectId))
            return IntentBuild.Gcd(Esuna.Key, ActionTarget.Self);
        foreach (ref readonly var member in frame.Party.Span)
            if (WhiteMageParty.InReach(frame, member) && FrameQuery.HasDispellableDebuff(frame, member.ObjectId))
                return IntentBuild.Gcd(Esuna.Key, ActionTarget.ForObjectId(member.ObjectId));
        return null;
    }
}
