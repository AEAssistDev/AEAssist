using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Sage.SageActions;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者统一控制面与时间轴命名命令（团减、单体减伤与防击退）。</summary>
internal static class SageCommands
{
    public static readonly CommandSpec SpecKerachole = new(
        "Cast Kerachole for party mitigation and HoT (consumes 1 Addersgall).",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.kerachole\");");

    public static readonly CommandSpec SpecHolos = new(
        "Cast Holos for party heal, shield, and 10% damage reduction.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.holos\");");

    public static readonly CommandSpec SpecPanhaima = new(
        "Cast Panhaima for multi-hit party shields.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.panhaima\");");

    public static readonly CommandSpec SpecPhilosophia = new(
        "Cast Philosophia to boost healing magic and grant party Eudaimonia healing.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.philosophia\");");

    public static readonly CommandSpec SpecTaurochole = new(
        "Cast Taurochole on target ally (or lowest HP tank) for single-target heal and 10% mitigation.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.taurochole\");");

    public static readonly CommandSpec SpecHaima = new(
        "Cast Haima on target ally (or lowest HP tank) for multi-stack single-target barrier.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.haima\");");

    public static readonly CommandSpec SpecKrasis = new(
        "Cast Krasis on target ally (or lowest HP tank) to increase healing received by 20%.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.ally.krasis\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Cast Surecast for knockback and draw-in immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyKerachole(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Kerachole);

    public static NamedCommandResult MitPartyHolos(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Holos);

    public static NamedCommandResult MitPartyPanhaima(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Panhaima);

    public static NamedCommandResult MitPartyPhilosophia(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Philosophia);

    public static NamedCommandResult MitAllyTaurochole(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Taurochole);

    public static NamedCommandResult MitAllyHaima(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Haima);

    public static NamedCommandResult MitAllyKrasis(ICombatFrame frame, INamedCommandContext context) =>
        AllyOgcd(frame, Krasis);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!SagePolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult AllyOgcd(ICombatFrame frame, ActionCatalogEntry action)
    {
        if (!SagePolicy.TryLevel(frame, out _) || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        if (frame.CurrentTarget.ObjectId is { } explicitTarget)
        {
            if (explicitTarget == frame.Player.ObjectId)
                return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);

            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == explicitTarget && SageParty.InReach(frame, member))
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
            if (member.CurrentHp is not > 0 || !SageParty.InReach(frame, member))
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
