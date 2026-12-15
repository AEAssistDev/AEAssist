using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerActions;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>处理绝枪战士手动触发技能与统一控制面减伤/防击退命名命令。</summary>
internal static class GunbreakerCommands
{
    public static readonly CommandSpec SpecShirkOtherTank = new(
        "Shirk 25% enmity to the highest-priority reachable co-tank while in combat.",
        Category: "enmity",
        UsageExample: "context.InvokeCommand(\"ShirkOtherTank\");");

    public static readonly CommandSpec SpecMitPartyReprisal = new(
        "Use Reprisal party damage reduction on nearby enemies.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.reprisal\");");

    public static readonly CommandSpec SpecMitPartyHeartOfLight = new(
        "Use Heart of Light party mitigation.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.heart_of_light\");");

    public static readonly CommandSpec SpecMitSelfRampart = new(
        "Use Rampart personal mitigation.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.rampart\");");

    public static readonly CommandSpec SpecMitSelfNebula = new(
        "Use Nebula or Great Nebula personal mitigation.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.nebula\");");

    public static readonly CommandSpec SpecMitSelfCamouflage = new(
        "Use Camouflage personal mitigation.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.camouflage\");");

    public static readonly CommandSpec SpecMitSelfHeartOfCorundum = new(
        "Use Heart of Stone or Heart of Corundum on self.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.heart_of_corundum\");");

    public static readonly CommandSpec SpecMitSelfAurora = new(
        "Use Aurora regeneration on self.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.aurora\");");

    public static readonly CommandSpec SpecMitSelfSuperbolide = new(
        "Use Superbolide invulnerability on self.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.superbolide\");");

    public static readonly CommandSpec SpecMitAllyHeartOfCorundum = new(
        "Use Heart of Stone or Heart of Corundum on the current ally target or lowest-HP reachable party member.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.heart_of_corundum\");");

    public static readonly CommandSpec SpecMitAllyAurora = new(
        "Use Aurora regeneration on the current ally target or lowest-HP reachable party member.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.aurora\");");

    public static readonly CommandSpec SpecUtilAntiKb = new(
        "Use Arm's Length knockback immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static readonly CommandSpec SpecUtilInterrupt = new(
        "Interrupt the current or nearest interruptible hostile cast with Interject within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.interrupt\");");

    public static NamedCommandResult ShirkOtherTank(ICombatFrame frame, INamedCommandContext context)
    {
        if (frame.Encounter.InCombat != true || !GunbreakerPolicy.TryLevel(frame, out _)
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

    public static NamedCommandResult MitPartyHeartOfLight(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, HeartOfLight);

    public static NamedCommandResult MitSelfRampart(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Rampart);

    public static NamedCommandResult MitSelfNebula(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Nebula);

    public static NamedCommandResult MitSelfCamouflage(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Camouflage);

    public static NamedCommandResult MitSelfHeartOfCorundum(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, HeartOfStone);

    public static NamedCommandResult MitSelfAurora(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Aurora);

    public static NamedCommandResult MitSelfSuperbolide(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Superbolide);

    public static NamedCommandResult MitAllyHeartOfCorundum(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, HeartOfStone, HeartOfStoneLevel);

    public static NamedCommandResult MitAllyAurora(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Aurora, AuroraLevel);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength);

    public static NamedCommandResult UtilInterrupt(ICombatFrame frame, INamedCommandContext context) =>
        GunbreakerPolicy.TryLevel(frame, out _)
        && InterruptQuery.TryInterrupt(frame, Interject, MeleeRange) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    private static NamedCommandResult AllyOgcd(ICombatFrame frame, in ActionCatalogEntry action, byte minLevel)
    {
        if (!GunbreakerPolicy.TryLevel(frame, out var level)
            || level < minLevel
            || !FrameQuery.ActionReadyForExplicitTarget(frame, action.Key))
        {
            return NamedCommandResult.Rejected;
        }

        if (frame.CurrentTarget.ObjectId is { } explicitTarget && explicitTarget != frame.Player.ObjectId)
        {
            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && PartyQuery.IsAllyReachable(frame, member, FriendlyRange))
                {
                    return NamedCommandResult.Execute(
                        IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(member.ObjectId)).Intent);
                }
            }
        }

        PartyMemberSnapshot? bestAlly = null;
        var lowestHp = int.MaxValue;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId == frame.Player.ObjectId
                || member.CurrentHp is not > 0
                || FrameQuery.HpPercent(member) is not { } hp
                || !PartyQuery.IsAllyReachable(frame, member, FriendlyRange))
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
            ? NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(chosen.ObjectId)).Intent)
            : NamedCommandResult.Rejected;
    }

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!GunbreakerPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
