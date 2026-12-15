using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Reaper;
using static AEAssist4.Jobs.Reaper.ReaperActions;
using static AEAssist4.Jobs.Reaper.ReaperJobFacts;

namespace AEAssist.ACR.ReaperAI;

/// <summary>钐镰客统一控制面减伤、真北与防击退命名命令。</summary>
internal static class ReaperCommands
{
    public const string CommandMitPartyFeint = "mit.party.feint";
    public const string CommandMitSelfArcaneCrest = "mit.self.arcane_crest";
    public const string CommandUtilTrueNorth = "util.true_north";
    public const string CommandUtilAntiKb = "util.anti_kb";

    public static readonly CommandSpec SpecMitPartyFeint = AcrCommonCommands.MitigationSpec(
        "Cast Feint on the current attack target to reduce physical and magical damage dealt.",
        CommandMitPartyFeint);

    public static readonly CommandSpec SpecMitSelfArcaneCrest = AcrCommonCommands.MitigationSpec(
        "Cast Arcane Crest for a 10% max-HP barrier (evolves to Crest of Time Returned at Lv84+).",
        CommandMitSelfArcaneCrest);

    public static readonly CommandSpec SpecUtilTrueNorth = AcrCommonCommands.UtilitySpec(
        "Cast True North to ignore positional requirements for 10s.",
        CommandUtilTrueNorth);

    public static readonly CommandSpec SpecUtilAntiKb = AcrCommonCommands.UtilitySpec(
        "Cast Arm's Length to gain knockback immunity.",
        CommandUtilAntiKb);

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Reaper, MinLevel, MaxLevel, out var level)
            || level < FeintLevel)
        {
            return NamedCommandResult.Rejected;
        }

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult MitSelfArcaneCrest(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ArcaneCrest, JobId.Reaper, ArcaneCrestLevel, MaxLevel);

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Reaper, MinLevel, MaxLevel, out var level)
            || level < TrueNorthLevel)
        {
            return NamedCommandResult.Rejected;
        }

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ArmsLength, JobId.Reaper, ArmsLengthLevel, MaxLevel);
}
