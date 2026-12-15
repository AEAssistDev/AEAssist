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

    public static readonly CommandSpec SpecFeint = new(
        "Cast Feint on the current hostile target to reduce physical damage by 10% and magic damage by 5%.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.feint\");");

    public static readonly CommandSpec SpecTrueNorth = new(
        "Cast True North to nullify directional positional requirements for 10s.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.true_north\");");

    public static readonly CommandSpec SpecArmsLength = new(
        "Cast Arm's Length to gain knockback immunity for 6s.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!DragoonPolicy.TryState(frame, out var level, out _) || level < FeintLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!DragoonPolicy.TryState(frame, out var level, out _) || level < TrueNorthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context)
    {
        if (!DragoonPolicy.TryState(frame, out var level, out _) || level < ArmsLengthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteSelfDefense(frame, in ArmsLength);
    }
}
