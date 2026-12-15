using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.DarkKnight.DarkKnightActions;
using static AEAssist4.Jobs.DarkKnight.DarkKnightJobFacts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>处理暗黑骑士手动触发的技能与统一控制面减伤/防击退命名命令。</summary>
internal static class DarkKnightCommands
{
    public static readonly CommandSpec SpecShirkOtherTank = new(
        "Shirk 25% of current enmity to the highest-priority reachable co-tank in combat.",
        Category: "enmity",
        UsageExample: "context.InvokeCommand(\"ShirkOtherTank\");");

    public static readonly CommandSpec SpecMitPartyReprisal = new(
        "Use Reprisal to reduce nearby enemies' damage dealt.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.reprisal\");");

    public static readonly CommandSpec SpecMitPartyDarkMissionary = new(
        "Use Dark Missionary to mitigate party-wide physical and magic damage.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.dark_missionary\");");

    public static readonly CommandSpec SpecMitSelfRampart = new(
        "Use Rampart to reduce personal damage taken.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.rampart\");");

    public static readonly CommandSpec SpecMitSelfShadowWall = new(
        "Use Shadow Wall (or Shadowed Vigil) to reduce personal damage taken.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.shadow_wall\");");

    public static readonly CommandSpec SpecMitSelfDarkMind = new(
        "Use Dark Mind to reduce personal physical and magic damage taken.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.dark_mind\");");

    public static readonly CommandSpec SpecMitSelfOblation = new(
        "Use Oblation on self to reduce damage taken by 10%.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.oblation\");");

    public static readonly CommandSpec SpecMitSelfBlackestNight = new(
        "Use The Blackest Night on self to grant a 25% max HP barrier.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.blackest_night\");");

    public static readonly CommandSpec SpecMitSelfLivingDead = new(
        "Use Living Dead to survive fatal damage.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.living_dead\");");

    public static readonly CommandSpec SpecMitAllyBlackestNight = new(
        "Use The Blackest Night on the current friendly target or lowest-HP reachable ally.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.blackest_night\");");

    public static readonly CommandSpec SpecMitAllyOblation = new(
        "Use Oblation on the current friendly target or lowest-HP reachable ally.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.oblation\");");

    public static readonly CommandSpec SpecUtilAntiKb = new(
        "Use Arm's Length to prevent most knockback and draw-in effects.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static readonly CommandSpec SpecUtilInterrupt = new(
        "Interrupt the current or nearest interruptible hostile cast with Interject within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.interrupt\");");

    public static NamedCommandResult ShirkOtherTank(ICombatFrame frame, INamedCommandContext context)
    {
        if (frame.Encounter.InCombat != true || !DarkKnightPolicy.TryLevel(frame, out _)
            || FrameQuery.Action(frame, Shirk.Key) is not
                { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true })
        {
            return NamedCommandResult.Rejected;
        }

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

    public static NamedCommandResult MitPartyDarkMissionary(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, DarkMissionary);

    public static NamedCommandResult MitSelfRampart(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Rampart);

    public static NamedCommandResult MitSelfShadowWall(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ShadowWall);

    public static NamedCommandResult MitSelfDarkMind(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, DarkMind);

    public static NamedCommandResult MitSelfOblation(ICombatFrame frame, INamedCommandContext context) =>
        SelfTargetedFriendlyOgcd(frame, Oblation);

    public static NamedCommandResult MitSelfBlackestNight(ICombatFrame frame, INamedCommandContext context) =>
        SelfTargetedFriendlyOgcd(frame, TheBlackestNight);

    public static NamedCommandResult MitSelfLivingDead(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, LivingDead);

    public static NamedCommandResult MitAllyBlackestNight(ICombatFrame frame, INamedCommandContext context) =>
        AllyTargetedOgcd(frame, TheBlackestNight, TheBlackestNightLevel);

    public static NamedCommandResult MitAllyOblation(ICombatFrame frame, INamedCommandContext context) =>
        AllyTargetedOgcd(frame, Oblation, OblationLevel);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength);

    public static NamedCommandResult UtilInterrupt(ICombatFrame frame, INamedCommandContext context) =>
        DarkKnightPolicy.TryLevel(frame, out _)
        && InterruptQuery.TryInterrupt(frame, Interject, MeleeRange) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!DarkKnightPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult SelfTargetedFriendlyOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!DarkKnightPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(frame.Player.ObjectId)).Intent);
    }

    private static NamedCommandResult AllyTargetedOgcd(ICombatFrame frame, in ActionCatalogEntry action, byte unlockLevel)
    {
        if (!DarkKnightPolicy.TryLevel(frame, out var level)
            || level < unlockLevel
            || !FrameQuery.ActionReadyForExplicitTarget(frame, action.Key))
        {
            return NamedCommandResult.Rejected;
        }

        if (frame.CurrentTarget.ObjectId is { } explicitTarget && explicitTarget != frame.Player.ObjectId)
        {
            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && PartyQuery.IsAllyReachable(frame, member, SupportRange))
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
                || !PartyQuery.IsAllyReachable(frame, member, SupportRange))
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
