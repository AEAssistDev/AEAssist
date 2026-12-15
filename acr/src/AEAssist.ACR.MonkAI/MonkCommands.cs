using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>武僧统一控制面减伤与职能命名命令。</summary>
internal static class MonkCommands
{
    public static readonly CommandSpec SpecFeint = new(
        "Trigger Feint on the current hostile target (10% physical / 5% magic damage down).",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.feint\");");

    public static readonly CommandSpec SpecMantra = new(
        "Trigger Mantra party healing-received boost (+10% for 15s).",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.mantra\");");

    public static readonly CommandSpec SpecRiddleOfEarth = new(
        "Trigger Riddle of Earth personal mitigation (20% for 10s), or Earth's Reply AoE heal if ready.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.riddle_of_earth\");");

    public static readonly CommandSpec SpecTrueNorth = new(
        "Trigger True North to ignore directional positional requirements for 10s.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.true_north\");");

    public static readonly CommandSpec SpecArmsLength = new(
        "Request Arm's Length knockback immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out var level)
            || level < FeintLevel)
        {
            return NamedCommandResult.Rejected;
        }

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult MitPartyMantra(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Mantra, MantraLevel);

    public static NamedCommandResult MitSelfRiddleOfEarth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out var level)
            || level < RiddleOfEarthLevel)
            return NamedCommandResult.Rejected;

        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, EarthsRuminationStatus) > 0
            && MeleeMitigationQuery.TryExecuteSelfDefense(frame, in EarthsReply) is { Outcome: NamedCommandOutcome.Execute } reply)
        {
            return reply;
        }

        return MeleeMitigationQuery.TryExecuteSelfDefense(frame, in RiddleOfEarth);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out var level)
            || level < TrueNorthLevel)
        {
            return NamedCommandResult.Rejected;
        }

        return MeleeMitigationQuery.TryExecuteTrueNorth(frame, in TrueNorth, TrueNorthStatus);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength, ArmsLengthLevel);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action, byte requiredLevel)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out var level)
            || level < requiredLevel)
            return NamedCommandResult.Rejected;

        return MeleeMitigationQuery.TryExecuteSelfDefense(frame, in action);
    }
}
