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
    public static readonly CommandSpec SpecMitPartyFeint = new(
        "Apply Feint to the current hostile target within 10 yalms in the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.feint\");");

    /// <summary>命令规格：<c>util.true_north</c>。</summary>
    public static readonly CommandSpec SpecUtilTrueNorth = new(
        "Trigger True North to ignore positional requirements for 10s in the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.true_north\");");

    /// <summary>命令规格：<c>util.anti_kb</c>。</summary>
    public static readonly CommandSpec SpecUtilAntiKb = new(
        "Trigger Arm's Length knockback immunity in the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!ViperPolicy.TryLevel(frame, out var level)
            || level < FeintLevel
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Feint)
            || !TargetQuery.TryAttackTarget(frame, out var target, out var native, FeintRange)
            || !ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, Feint.Key), native)
            || !TargetQuery.IsReachableOrUnknown(frame, Feint.Key, target.ObjectId))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Feint.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context)
    {
        if (!ViperPolicy.TryLevel(frame, out var level)
            || level < TrueNorthLevel
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, TrueNorth))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(TrueNorth.Key, target: ActionTarget.Self).Intent);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context)
    {
        if (!ViperPolicy.TryLevel(frame, out var level)
            || level < ArmsLengthLevel
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, ArmsLength))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(ArmsLength.Key, target: ActionTarget.Self).Intent);
    }
}
