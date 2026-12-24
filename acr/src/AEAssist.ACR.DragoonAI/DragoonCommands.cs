using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>龙骑士统一控制面减伤、真北与防击退命名命令。</summary>
internal static class DragoonCommands
{
    public const string CommandMitPartyFeint = "mit.party.feint";
    public const string CommandUtilTrueNorth = "util.true_north";
    public const string CommandUtilAntiKb = "util.anti_kb";

    public static readonly CommandSpec SpecFeint = AcrCommonCommands.MitigationSpec(
        "Cast Feint on the current hostile target to reduce physical damage by 10% and magic damage by 5%.",
        CommandMitPartyFeint);

    public static readonly CommandSpec SpecTrueNorth = AcrCommonCommands.UtilitySpec(
        "Cast True North to nullify directional positional requirements for 10s.",
        CommandUtilTrueNorth);

    public static readonly CommandSpec SpecArmsLength = AcrCommonCommands.UtilitySpec(
        "Cast Arm's Length to gain knockback immunity for 6s.",
        CommandUtilAntiKb);

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.Dragoon, byte maxRuleLevel = MaxLevel, bool allowMissingGauge = false)
    {
        if (!DragoonPolicy.TryState(frame, expectedJob, maxRuleLevel, allowMissingGauge, out var level, out _)
            || level < FeintLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.Dragoon, byte maxRuleLevel = MaxLevel, bool allowMissingGauge = false)
    {
        if (!DragoonPolicy.TryState(frame, expectedJob, maxRuleLevel, allowMissingGauge, out var level, out _)
            || level < TrueNorthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.Dragoon, byte maxRuleLevel = MaxLevel) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ArmsLength, expectedJob, ArmsLengthLevel, maxRuleLevel);
}
