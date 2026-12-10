using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Warrior.WarriorActions;
using static AEAssist4.JobPack.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>处理战士手动触发的技能与统一控制面减伤/防击退命名命令。</summary>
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

    public static NamedCommandResult MitPartyReprisal(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Reprisal);

    public static NamedCommandResult MitPartyShakeItOff(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Shake);

    public static NamedCommandResult MitSelfRampart(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Rampart);

    public static NamedCommandResult MitSelfVengeance(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Vengeance);

    public static NamedCommandResult MitSelfBloodwhetting(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Intuition);

    public static NamedCommandResult MitSelfThrill(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Thrill);

    public static NamedCommandResult MitSelfHolmgang(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Holmgang);

    public static NamedCommandResult MitAllyNascentFlash(ICombatFrame frame, INamedCommandContext context)
    {
        if (!WarriorPolicy.TryLevel(frame, out var level)
            || level < NascentFlashLevel
            || !FrameQuery.ActionReadyForExplicitTarget(frame, NascentFlash.Key))
        {
            return NamedCommandResult.Rejected;
        }

        if (frame.CurrentTarget.ObjectId is { } explicitTarget && explicitTarget != frame.Player.ObjectId)
        {
            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && PartyQuery.IsAllyReachable(frame, member, NascentFlashRange))
                {
                    return NamedCommandResult.Execute(
                        IntentBuild.Ogcd(NascentFlash.Key, target: ActionTarget.ForObjectId(member.ObjectId)).Intent);
                }
            }
        }

        PartyMemberSnapshot? bestAlly = null;
        var lowestHp = int.MaxValue;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.CurrentHp is not > 0
                || FrameQuery.HpPercent(member) is not { } hp
                || !PartyQuery.IsAllyReachable(frame, member, NascentFlashRange))
            {
                continue;
            }

            if (bestAlly is null || hp < lowestHp || (hp == lowestHp && member.Slot < bestAlly.Value.Slot))
            {
                bestAlly = member;
                lowestHp = hp;
            }
        }

        return bestAlly is { } chosen
            ? NamedCommandResult.Execute(IntentBuild.Ogcd(NascentFlash.Key, target: ActionTarget.ForObjectId(chosen.ObjectId)).Intent)
            : NamedCommandResult.Rejected;
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!WarriorPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
