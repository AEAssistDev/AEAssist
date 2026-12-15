using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Viper;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士统一控制面减伤、真北与防击退命名命令。</summary>
internal static class ViperCommands
{
    public const string CommandMitPartyFeint = "mit.party.feint";
    public const string CommandUtilTrueNorth = "util.true_north";
    public const string CommandUtilAntiKb = "util.anti_kb";

    /// <summary>命令规格：<c>mit.party.feint</c>。</summary>
    public static readonly CommandSpec SpecMitPartyFeint = AcrCommonCommands.MitigationSpec(
        "Apply Feint to the current hostile target within 10 yalms in the next oGCD weave window.",
        CommandMitPartyFeint);

    /// <summary>命令规格：<c>util.true_north</c>。</summary>
    public static readonly CommandSpec SpecUtilTrueNorth = AcrCommonCommands.UtilitySpec(
        "Trigger True North to ignore positional requirements for 10s in the next oGCD weave window.",
        CommandUtilTrueNorth);

    /// <summary>命令规格：<c>util.anti_kb</c>。</summary>
    public static readonly CommandSpec SpecUtilAntiKb = AcrCommonCommands.UtilitySpec(
        "Trigger Arm's Length knockback immunity in the next oGCD weave window.",
        CommandUtilAntiKb);

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!ViperPolicy.TryLevel(frame, out var level) || level < FeintLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!ViperPolicy.TryLevel(frame, out var level) || level < TrueNorthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ArmsLength, JobId.Viper, ArmsLengthLevel, MaxLevel);
}
