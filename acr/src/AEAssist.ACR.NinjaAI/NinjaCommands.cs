using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Ninja;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>忍者统一控制面减伤、真北与防击退命名命令。</summary>
internal static class NinjaCommands
{
    public const string CommandFeint = "mit.party.feint";
    public const string CommandShadeShift = "mit.self.shade_shift";
    public const string CommandTrueNorth = "util.true_north";
    public const string CommandAntiKb = "util.anti_kb";

    public static readonly CommandSpec SpecFeint = AcrCommonCommands.MitigationSpec(
        "Request Feint on the current attackable target within the next oGCD weave window.",
        CommandFeint);

    public static readonly CommandSpec SpecShadeShift = AcrCommonCommands.MitigationSpec(
        "Request Shade Shift personal shield within the next oGCD weave window.",
        CommandShadeShift);

    public static readonly CommandSpec SpecTrueNorth = AcrCommonCommands.UtilitySpec(
        "Request True North positional immunity within the next oGCD weave window.",
        CommandTrueNorth);

    public static readonly CommandSpec SpecAntiKb = AcrCommonCommands.UtilitySpec(
        "Request Arm's Length knockback immunity within the next oGCD weave window.",
        CommandAntiKb);

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!CanExecuteCommand(frame, FeintLevel))
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult MitSelfShadeShift(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, in ShadeShift, ShadeShiftLevel);

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!CanExecuteCommand(frame, TrueNorthLevel))
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, in ArmsLength, ArmsLengthLevel);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action, byte requiredLevel) =>
        CanExecuteMudraFree(frame)
            ? AcrCommonCommands.ExecuteSelfOgcd(frame, in action, JobId.Ninja, requiredLevel, MaxLevel)
            : NamedCommandResult.Rejected;

    private static bool CanExecuteMudraFree(ICombatFrame frame) =>
        !NinjaPolicy.HasStatus(frame, MudraStatus)
        && !NinjaPolicy.HasStatus(frame, TenChiJinStatus);

    private static bool CanExecuteCommand(ICombatFrame frame, byte requiredLevel) =>
        NinjaPolicy.TryLevel(frame, out var level)
        && level >= requiredLevel
        && CanExecuteMudraFree(frame);
}
