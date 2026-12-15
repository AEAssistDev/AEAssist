using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Paladin.PaladinActions;
using static AEAssist4.Jobs.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>处理骑士手动触发的技能与统一控制面减伤/防击退命名命令。</summary>
internal static class PaladinCommands
{
    public static readonly CommandSpec SpecShirkOtherTank = new(
        "Shirk 25% enmity to the highest-priority reachable co-tank in combat.",
        Category: "enmity",
        UsageExample: "context.InvokeCommand(\"ShirkOtherTank\");");

    public static readonly CommandSpec SpecMitPartyReprisal = new(
        "Request Reprisal party mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.reprisal\");");

    public static readonly CommandSpec SpecMitPartyDivineVeil = new(
        "Request Divine Veil party barrier within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.divine_veil\");");

    public static readonly CommandSpec SpecMitPartyPassageOfArms = new(
        "Request Passage of Arms party mitigation cone within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.passage_of_arms\");");

    public static readonly CommandSpec SpecMitSelfRampart = new(
        "Request Rampart self mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.rampart\");");

    public static readonly CommandSpec SpecMitSelfSentinel = new(
        "Request Sentinel or Guardian self mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.sentinel\");");

    public static readonly CommandSpec SpecMitSelfSheltron = new(
        "Request Sheltron or Holy Sheltron self mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.sheltron\");");

    public static readonly CommandSpec SpecMitSelfBulwark = new(
        "Request Bulwark guaranteed block self mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.bulwark\");");

    public static readonly CommandSpec SpecMitSelfHallowedGround = new(
        "Request Hallowed Ground invulnerability within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.hallowed_ground\");");

    public static readonly CommandSpec SpecMitAllyIntervention = new(
        "Request Intervention on the current friendly target or lowest-HP reachable ally.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.intervention\");");

    public static readonly CommandSpec SpecMitAllyCover = new(
        "Request Cover on the current friendly target or lowest-HP reachable ally.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.cover\");");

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
        if (frame.Encounter.InCombat != true || !PaladinPolicy.TryLevel(frame, out _)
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

    public static NamedCommandResult MitPartyDivineVeil(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, DivineVeil);

    public static NamedCommandResult MitPartyPassageOfArms(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, PassageOfArms);

    public static NamedCommandResult MitSelfRampart(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Rampart);

    public static NamedCommandResult MitSelfSentinel(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Sentinel);

    public static NamedCommandResult MitSelfSheltron(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Sheltron);

    public static NamedCommandResult MitSelfBulwark(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Bulwark);

    public static NamedCommandResult MitSelfHallowedGround(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, HallowedGround);

    public static NamedCommandResult MitAllyIntervention(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Intervention, InterventionLevel, InterventionRange);

    public static NamedCommandResult MitAllyCover(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Cover, CoverLevel, CoverRange);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength);

    public static NamedCommandResult UtilInterrupt(ICombatFrame frame, INamedCommandContext context) =>
        PaladinPolicy.TryLevel(frame, out _)
        && InterruptQuery.TryInterrupt(frame, Interject, MeleeRange) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!PaladinPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult AllyOgcd(ICombatFrame frame, in ActionCatalogEntry action, byte minLevel, float maxRange)
    {
        if (!PaladinPolicy.TryLevel(frame, out var level)
            || level < minLevel
            || !FrameQuery.ActionReadyForExplicitTarget(frame, action.Key))
        {
            return NamedCommandResult.Rejected;
        }

        if (frame.CurrentTarget.ObjectId is { } explicitTarget && explicitTarget != frame.Player.ObjectId)
        {
            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && PartyQuery.IsAllyReachable(frame, member, maxRange))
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
            if (member.CurrentHp is not > 0
                || FrameQuery.HpPercent(member) is not { } hp
                || !PartyQuery.IsAllyReachable(frame, member, maxRange))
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
}
