using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Samurai.SamuraiActions;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>处理武士统一控制面的团队减伤、自保与近战职能命名命令。</summary>
internal static class SamuraiCommands
{
    public const string CommandFeint = "mit.party.feint";
    public const string CommandTengentsu = "mit.self.tengentsu";
    public const string CommandTrueNorth = "util.true_north";
    public const string CommandAntiKb = "util.anti_kb";

    public static readonly CommandSpec SpecFeint = new(
        "Apply Feint to the current hostile target within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.feint\");");

    public static readonly CommandSpec SpecTengentsu = new(
        "Use Tengentsu (or Third Eye below Lv.82) within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.tengentsu\");");

    public static readonly CommandSpec SpecTrueNorth = new(
        "Use True North to ignore positional requirements within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.true_north\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Use Arm's Length for knockback immunity within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!SamuraiPolicy.TryLevel(frame, out var level) || level < FeintLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult MitSelfTengentsu(ICombatFrame frame, INamedCommandContext context)
    {
        if (!SamuraiPolicy.TryLevel(frame, out var level) || level < ThirdEyeLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteSelfDefense(frame, in ThirdEye);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!SamuraiPolicy.TryLevel(frame, out var level) || level < TrueNorthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context)
    {
        if (!SamuraiPolicy.TryLevel(frame, out var level) || level < ArmsLengthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteSelfDefense(frame, in ArmsLength);
    }
}
