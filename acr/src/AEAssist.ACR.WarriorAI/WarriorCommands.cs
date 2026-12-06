using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Warrior.WarriorActions;
using static AEAssist4.JobPack.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>处理战士手动触发的技能，并按小队槽位锁定退避目标。</summary>
internal static class WarriorCommands
{
    public static NamedCommandResult ShirkOtherTank(ICombatFrame frame, INamedCommandContext context)
    {
        if (frame.Encounter.InCombat != true || !WarriorPolicy.TryLevel(frame, out _)
            || FrameQuery.Action(frame, Shirk.Key) is not
                { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true })
            return NamedCommandResult.Rejected;

        PartyMemberSnapshot? target = null;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.Role != JobRole.Tank
                || !PartyQuery.IsAllyReachable(frame, member, ShirkRange)
                || (target is { } best && member.Slot >= best.Slot))
                continue;

            target = member;
        }

        return target is { } tank
            ? NamedCommandResult.Execute(IntentBuild.Ogcd(Shirk.Key, target: ActionTarget.ForObjectId(tank.ObjectId)).Intent)
            : NamedCommandResult.Rejected;
    }
}
