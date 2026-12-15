using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士统一控制面减伤与防击退命名命令。</summary>
internal static class MachinistCommands
{
    public static readonly CommandSpec SpecTactician = new(
        "Trigger Tactician party mitigation (15% damage reduction for 15s).",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.tactician\");");

    public static readonly CommandSpec SpecDismantle = new(
        "Apply Dismantle to the current hostile target (10% damage dealt reduction for 10s).",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.dismantle\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Trigger Arm's Length for knockback and draw-in immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static readonly CommandSpec SpecUtilInterrupt = new(
        "Interrupt the current or nearest interruptible hostile cast with Head Graze within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.interrupt\");");

    public static NamedCommandResult MitPartyTactician(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, MachinistActions.Tactician);

    public static NamedCommandResult MitPartyDismantle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!MachinistPolicy.TryReadLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, MachinistActions.Dismantle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out var native, MachinistJobFacts.WeaponRangeYalms)
            || !TargetQuery.CanReach(frame, MachinistActions.Dismantle.Key, in target, MachinistJobFacts.WeaponRangeYalms)
            || !ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, MachinistActions.Dismantle.Key), native))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(MachinistActions.Dismantle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, MachinistActions.ArmsLength);

    public static NamedCommandResult UtilInterrupt(ICombatFrame frame, INamedCommandContext context) =>
        MachinistPolicy.TryReadLevel(frame, out _)
        && InterruptQuery.TryInterrupt(frame, MachinistActions.HeadGraze, MachinistJobFacts.WeaponRangeYalms) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!MachinistPolicy.TryReadLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
