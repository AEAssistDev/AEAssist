using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>占星术士统一控制面减伤与防击退命名命令。</summary>
internal static class AstrologianCommands
{
    public static readonly CommandSpec SpecCollectiveUnconscious = new(
        "Trigger Collective Unconscious party mitigation and HoT.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.collective_unconscious\");");

    public static readonly CommandSpec SpecNeutralSect = new(
        "Trigger Neutral Sect healing boost and barrier mode.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.neutral_sect\");");

    public static readonly CommandSpec SpecMacrocosmos = new(
        "Trigger Macrocosmos AoE damage and party damage-accumulation heal.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.macrocosmos\");");

    public static readonly CommandSpec SpecEarthlyStar = new(
        "Place Earthly Star at the current enemy or trigger a mature star outside Divination-linked mode.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.earthly_star\");");

    public static readonly CommandSpec SpecDetonateStar = new(
        "Detonate an existing Earthly Star in either phase. Never places a new star.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"ast.detonate_star\");");

    public static readonly CommandSpec SpecExaltation = new(
        "Apply Exaltation single-target mitigation and delayed heal to the current ally or lowest tank.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.exaltation\");");

    public static readonly CommandSpec SpecCelestialIntersection = new(
        "Apply Celestial Intersection heal and barrier to the current ally or lowest tank.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.celestial_intersection\");");

    public static readonly CommandSpec SpecSurecast = new(
        "Request Surecast knockback immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyCollectiveUnconscious(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, CollectiveUnconscious);

    public static NamedCommandResult MitPartyNeutralSect(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, NeutralSect);

    public static NamedCommandResult MitPartyMacrocosmos(ICombatFrame frame, INamedCommandContext context)
    {
        if (!AstrologianPolicy.TryLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Macrocosmos)
            || AstrologianPolicy.HasStatus(frame, frame.Player.ObjectId, MacrocosmosStatus))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Gcd(Macrocosmos.Key, target: ActionTarget.Self).Intent);
    }

    public static NamedCommandResult MitPartyEarthlyStar(ICombatFrame frame, INamedCommandContext context, bool waitOnTrash)
    {
        if (!AstrologianPolicy.TryLevel(frame, out _))
            return NamedCommandResult.Rejected;

        if (context.TryGetSetting(AstrologianSettings.DivinationStar, out _) && context.ReadBool(AstrologianSettings.DivinationStar))
            return NamedCommandResult.Rejected;
        if (AstrologianHealing.HasStarStatus(frame))
            return AstrologianPolicy.HasStatus(frame, frame.Player.ObjectId, GiantDominanceStatus)
                ? DetonateStar(frame, context) : NamedCommandResult.Rejected;

        if (!ActionReadyQuery.IsOffCooldownForCommand(frame, EarthlyStar)
            || FrameQuery.Action(frame, EarthlyStar.Key)?.ResolvedId != EarthlyStar.CanonicalId
            || AstrologianStar.TargetPosition(frame, waitOnTrash) is not { } pos)
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.ForLocation(pos)).Intent);
    }

    public static NamedCommandResult DetonateStar(ICombatFrame frame, INamedCommandContext context)
    {
        if (!AstrologianPolicy.TryLevel(frame, out _) || !AstrologianHealing.HasStarStatus(frame))
            return NamedCommandResult.Rejected;

        if (ActionReadyQuery.IsOffCooldownForCommand(frame, StellarDetonation))
            return NamedCommandResult.Execute(IntentBuild.Ogcd(StellarDetonation.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        if (FrameQuery.Action(frame, EarthlyStar.Key)?.ResolvedId == StellarDetonationId
            && ActionReadyQuery.IsOffCooldownForCommand(frame, EarthlyStar))
            return NamedCommandResult.Execute(IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        return NamedCommandResult.Rejected;
    }

    public static NamedCommandResult MitAllyExaltation(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Exaltation);

    public static NamedCommandResult MitAllyCelestialIntersection(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, CelestialIntersection);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!AstrologianPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult AllyOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!AstrologianPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        if (frame.CurrentTarget.ObjectId is { } explicitTarget)
        {
            if (explicitTarget == frame.Player.ObjectId)
                return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);

            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && AstrologianParty.InReach(frame, member))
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
            if (member.CurrentHp is not > 0 || !AstrologianParty.InReach(frame, member))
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
