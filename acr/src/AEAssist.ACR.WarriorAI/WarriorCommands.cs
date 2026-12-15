using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Warrior.WarriorActions;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>处理战士手动触发的技能与统一控制面减伤/防击退命名命令。</summary>
internal static class WarriorCommands
{
    public static readonly CommandSpec SpecShirkOtherTank = new(
        "Shirk 25% enmity to the highest-priority reachable co-tank in combat.",
        Category: "enmity",
        UsageExample: "context.InvokeCommand(\"ShirkOtherTank\");");

    public static readonly CommandSpec SpecMitPartyReprisal = new(
        "Request Reprisal party mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.reprisal\");");

    public static readonly CommandSpec SpecMitPartyShakeItOff = new(
        "Request Shake It Off party barrier within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.shake_it_off\");");

    public static readonly CommandSpec SpecMitSelfRampart = new(
        "Request Rampart personal mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.rampart\");");

    public static readonly CommandSpec SpecMitSelfVengeance = new(
        "Request Vengeance or Damnation personal mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.vengeance\");");

    public static readonly CommandSpec SpecMitSelfBloodwhetting = new(
        "Request Raw Intuition or Bloodwhetting personal mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.bloodwhetting\");");

    public static readonly CommandSpec SpecMitSelfThrill = new(
        "Request Thrill of Battle personal HP boost and heal within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.thrill\");");

    public static readonly CommandSpec SpecMitSelfHolmgang = new(
        "Request Holmgang invulnerability within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.holmgang\");");

    public static readonly CommandSpec SpecMitAllyNascentFlash = new(
        "Request Nascent Flash on the current friendly target or lowest-HP reachable ally.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.nascent_flash\");");

    public static readonly CommandSpec SpecUtilAntiKb = new(
        "Request Arm's Length knockback immunity within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static readonly CommandSpec SpecUtilInterrupt = new(
        "Interrupt the current or nearest interruptible hostile cast with Interject within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.interrupt\");");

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

    public static NamedCommandResult UtilInterrupt(ICombatFrame frame, INamedCommandContext context) =>
        WarriorPolicy.TryLevel(frame, out _)
        && InterruptQuery.TryInterrupt(frame, Interject, MeleeRange) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!WarriorPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
