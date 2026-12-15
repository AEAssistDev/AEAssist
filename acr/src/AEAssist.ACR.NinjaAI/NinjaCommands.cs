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

    public static readonly CommandSpec SpecFeint = new(
        "Request Feint on the current attackable target within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.feint\");");

    public static readonly CommandSpec SpecShadeShift = new(
        "Request Shade Shift personal shield within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.shade_shift\");");

    public static readonly CommandSpec SpecTrueNorth = new(
        "Request True North positional immunity within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.true_north\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Request Arm's Length knockback immunity within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyFeint(ICombatFrame frame, INamedCommandContext context)
    {
        if (!NinjaPolicy.TryLevel(frame, out var level)
            || level < FeintLevel
            || NinjaPolicy.HasStatus(frame, MudraStatus)
            || NinjaPolicy.HasStatus(frame, TenChiJinStatus)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Feint)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _)
            || !TargetQuery.CanReach(frame, Feint.Key, target, FeintRange))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Feint.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult MitSelfShadeShift(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ShadeShift, ShadeShiftLevel);

    public static NamedCommandResult UtilTrueNorth(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, TrueNorth, TrueNorthLevel);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength, ArmsLengthLevel);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action, byte requiredLevel)
    {
        if (!NinjaPolicy.TryLevel(frame, out var level)
            || level < requiredLevel
            || NinjaPolicy.HasStatus(frame, MudraStatus)
            || NinjaPolicy.HasStatus(frame, TenChiJinStatus)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
