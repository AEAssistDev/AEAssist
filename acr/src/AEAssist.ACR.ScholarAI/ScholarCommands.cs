using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Scholar.ScholarActions;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者统一控制面与时间轴命名命令（附带 <see cref="CommandSpec"/> 声明）。</summary>
internal static class ScholarCommands
{
    public static readonly CommandSpec SpecSacredSoil = new(
        "Place Sacred Soil at the player's current position for 10% party damage reduction and HoT.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.sacred_soil\");");

    public static readonly CommandSpec SpecExpedient = new(
        "Activate Expedient for 10% party damage reduction and movement speed boost.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.expedient\");");

    public static readonly CommandSpec SpecFeyIllumination = new(
        "Activate Fey Illumination for 5% party magic mitigation and 10% healing potency boost.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.fey_illumination\");");

    public static readonly CommandSpec SpecSeraph = new(
        "Summon Seraph to unlock Consolation shields and upgrade fairy heals.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.seraph\");");

    public static readonly CommandSpec SpecSeraphism = new(
        "Activate Seraphism for party HoT, instant Manifestation/Accession, and 1s Emergency Tactics.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.seraphism\");");

    public static readonly CommandSpec SpecExcogitation = new(
        "Apply Excogitation to the explicit party target or lowest-HP tank/ally in reach.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.excogitation\");");

    public static readonly CommandSpec SpecProtraction = new(
        "Apply Protraction to the explicit party target or lowest-HP tank/ally in reach.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.protraction\");");

    public static readonly CommandSpec SpecSurecast = new(
        "Activate Surecast for knockback immunity and uninterruptible casting.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartySacredSoil(ICombatFrame frame, INamedCommandContext context)
    {
        if (!ScholarPolicy.TryLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, SacredSoil)
            || frame.Player.PositionYalms is not { } pos
            || !Geometry.IsFinite(pos))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(SacredSoil.Key, target: ActionTarget.ForLocation(pos)).Intent);
    }

    public static NamedCommandResult MitPartyExpedient(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Expedient);

    public static NamedCommandResult MitPartyFeyIllumination(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, FeyIllumination);

    public static NamedCommandResult MitPartySeraph(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, SummonSeraph);

    public static NamedCommandResult MitPartySeraphism(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Seraphism);

    public static NamedCommandResult MitAllyExcogitation(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Excogitation);

    public static NamedCommandResult MitAllyProtraction(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Protraction);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!ScholarPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult AllyOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!ScholarPolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        if (frame.CurrentTarget.ObjectId is { } explicitTarget)
        {
            if (explicitTarget == frame.Player.ObjectId)
                return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);

            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && ScholarParty.InReach(frame, member))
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
            if (member.CurrentHp is not > 0 || !ScholarParty.InReach(frame, member))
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
