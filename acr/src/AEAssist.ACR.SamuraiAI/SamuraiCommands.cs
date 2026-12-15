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

    public static readonly CommandSpec SpecFeint = AcrCommonCommands.MitigationSpec(
        "Apply Feint to the current hostile target within the next oGCD weave window.",
        CommandFeint);

    public static readonly CommandSpec SpecTengentsu = AcrCommonCommands.MitigationSpec(
        "Use Tengentsu (or Third Eye below Lv.82) within the next oGCD weave window.",
        CommandTengentsu);

    public static readonly CommandSpec SpecTrueNorth = AcrCommonCommands.UtilitySpec(
        "Use True North to ignore positional requirements within the next oGCD weave window.",
        CommandTrueNorth);

    public static readonly CommandSpec SpecAntiKb = AcrCommonCommands.UtilitySpec(
        "Use Arm's Length for knockback immunity within the next oGCD weave window.",
        CommandAntiKb);

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!SamuraiPolicy.TryLevel(frame, out var level) || level < FeintLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult MitSelfTengentsu(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ThirdEye, JobId.Samurai, ThirdEyeLevel, MaxLevel);

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!SamuraiPolicy.TryLevel(frame, out var level) || level < TrueNorthLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ArmsLength, JobId.Samurai, ArmsLengthLevel, MaxLevel);
}
