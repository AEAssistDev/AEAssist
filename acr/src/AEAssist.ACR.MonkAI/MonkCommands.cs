using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>武僧统一控制面减伤与职能命名命令。</summary>
internal static class MonkCommands
{
    public static readonly CommandSpec SpecFeint = AcrCommonCommands.MitigationSpec(
        "Trigger Feint on the current hostile target (10% physical / 5% magic damage down).",
        "mit.party.feint");

    public static readonly CommandSpec SpecMantra = AcrCommonCommands.MitigationSpec(
        "Trigger Mantra party healing-received boost (+10% for 15s).",
        "mit.party.mantra");

    public static readonly CommandSpec SpecRiddleOfEarth = AcrCommonCommands.MitigationSpec(
        "Trigger Riddle of Earth personal mitigation (20% for 10s), or Earth's Reply AoE heal if ready.",
        "mit.self.riddle_of_earth");

    public static readonly CommandSpec SpecTrueNorth = AcrCommonCommands.UtilitySpec(
        "Trigger True North to ignore directional positional requirements for 10s.",
        "util.true_north");

    public static readonly CommandSpec SpecArmsLength = AcrCommonCommands.UtilitySpec(
        "Request Arm's Length knockback immunity.",
        "util.anti_kb");

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, JobId expectedJob = JobId.Monk, byte maxRuleLevel = MaxLevel)
    {
        if (!RoutineGuard.TryActiveLevel(frame, expectedJob, MinLevel, MaxLevel, out var level)
            || Math.Min(level, maxRuleLevel) < FeintLevel)
        {
            return NamedCommandResult.Rejected;
        }

        return MeleeMitigationQuery.TryExecuteFeintCommand(frame, in Feint, FeintRange);
    }

    public static NamedCommandResult MitPartyMantra(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, in Mantra, JobId.Monk, MantraLevel, MaxLevel);

    public static NamedCommandResult MitSelfRiddleOfEarth(ICombatFrame frame, INamedCommandContext context)
    {
        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, EarthsRuminationStatus) > 0
            && AcrCommonCommands.ExecuteSelfOgcd(frame, in EarthsReply, JobId.Monk, RiddleOfEarthLevel, MaxLevel) is
                { Outcome: NamedCommandOutcome.Execute } reply)
        {
            return reply;
        }

        return AcrCommonCommands.ExecuteSelfOgcd(frame, in RiddleOfEarth, JobId.Monk, RiddleOfEarthLevel, MaxLevel);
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
        AcrCommonCommands.ExecuteSelfOgcd(frame, in ArmsLength, JobId.Monk, ArmsLengthLevel, MaxLevel);
}
