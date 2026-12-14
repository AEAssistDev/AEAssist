using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>白魔法师统一控制面减伤与防击退命名命令。</summary>
internal static class WhiteMageCommands
{
    public static readonly CommandSpec SpecTemperance = new(
        "Activate Temperance for 10% party damage reduction and 20% healing magic potency boost.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.temperance\");");

    public static readonly CommandSpec SpecLiturgy = new(
        "Place Liturgy of the Bell at the player's current position, or detonate an active bell early.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.liturgy\");");

    public static readonly CommandSpec SpecPlenary = new(
        "Activate Plenary Indulgence to grant Confession stacks for bonus AoE healing.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.plenary\");");

    public static readonly CommandSpec SpecBenison = new(
        "Apply Divine Benison shield to the explicit party target or lowest-HP tank/ally in reach.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.benison\");");

    public static readonly CommandSpec SpecAquaveil = new(
        "Apply Aquaveil 15% damage reduction to the explicit party target or lowest-HP tank/ally in reach.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.aquaveil\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Activate Surecast for knockback immunity and uninterruptible casting.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyTemperance(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Temperance);

    public static NamedCommandResult MitPartyLiturgy(ICombatFrame frame, INamedCommandContext context)
    {
        if (!WhiteMagePolicy.TryLevel(frame, out _))
            return NamedCommandResult.Rejected;

        var state = FrameQuery.Action(frame, Bell.Key);
        if (WhiteMagePolicy.HasStatus(frame, frame.Player.ObjectId, BellStatus)
            && ActionReadyQuery.TryReadyResolved(state, Bell, frame.AoeDisabled, out var resolved)
            && resolved != Bell.CanonicalId)
        {
            return NamedCommandResult.Execute(IntentBuild.Ogcd(Bell.Key, target: ActionTarget.Self).Intent);
        }

        if (!ActionReadyQuery.IsOffCooldownForCommand(frame, Bell)
            || state?.ResolvedId != Bell.CanonicalId
            || frame.Player.PositionYalms is not { } pos
            || !Geometry.IsFinite(pos))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(Bell.Key, target: ActionTarget.ForLocation(pos)).Intent);
    }

    public static NamedCommandResult MitPartyPlenary(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Plenary);

    public static NamedCommandResult MitAllyBenison(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Benison);

    public static NamedCommandResult MitAllyAquaveil(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Aquaveil);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!WhiteMagePolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult AllyOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!WhiteMagePolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        if (frame.CurrentTarget.ObjectId is { } explicitTarget)
        {
            if (explicitTarget == frame.Player.ObjectId)
                return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);

            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && WhiteMageParty.InReach(frame, member))
                {
                    return NamedCommandResult.Execute(
                        IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(member.ObjectId)).Intent);
                }
            }
        }

        PartyMemberSnapshot? chosenTank = null;
        var lowestTankHp = int.MaxValue;
        PartyMemberSnapshot? chosenAny = null;
        var lowestAnyHp = int.MaxValue;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.CurrentHp is not > 0 || !WhiteMageParty.InReach(frame, member))
                continue;
            var hp = FrameQuery.HpPercent(member) ?? 100;
            if (member.Role == JobRole.Tank && (chosenTank is null || hp < lowestTankHp || (hp == lowestTankHp && member.Slot < chosenTank.Value.Slot)))
            {
                chosenTank = member;
                lowestTankHp = hp;
            }
            if (chosenAny is null || hp < lowestAnyHp || (hp == lowestAnyHp && member.Slot < chosenAny.Value.Slot))
            {
                chosenAny = member;
                lowestAnyHp = hp;
            }
        }

        var selected = chosenTank ?? chosenAny;
        if (selected is { } ally)
        {
            var target = ally.ObjectId == frame.Player.ObjectId ? ActionTarget.Self : ActionTarget.ForObjectId(ally.ObjectId);
            return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: target).Intent);
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
