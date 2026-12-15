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
            || level < FeintLevel
            || !TargetQuery.TryAttackTarget(frame, out var target, out var native)
            || !TargetQuery.CanReach(frame, Feint.Key, target, FeintRange)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Feint)
            || !ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, Feint.Key), native))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Feint.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult MitPartyMantra(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Mantra);

    public static NamedCommandResult MitSelfRiddleOfEarth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out var level)
            || level < RiddleOfEarthLevel)
            return NamedCommandResult.Rejected;

        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, EarthsRuminationStatus) > 0
            && ActionReadyQuery.IsOffCooldownForCommand(frame, EarthsReply))
        {
            return NamedCommandResult.Execute(IntentBuild.Ogcd(EarthsReply.Key, target: ActionTarget.Self).Intent);
        }

        return SelfOgcd(frame, RiddleOfEarth);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, TrueNorth);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
