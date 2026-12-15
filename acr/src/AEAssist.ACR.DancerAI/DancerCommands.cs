using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dancer.DancerActions;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist.ACR.DancerAI;

/// <summary>舞者统一控制面减伤与防击退命名命令。</summary>
internal static class DancerCommands
{
    public static readonly CommandSpec SpecShieldSamba = new(
        "Trigger Shield Samba party mitigation (15% damage reduction for 15s).",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.shield_samba\");");

    public static readonly CommandSpec SpecImprovisation = new(
        "Trigger Improvisation HoT channel, or Improvised Finish party barrier when already channeling.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.improvisation\");");

    public static readonly CommandSpec SpecCuringWaltz = new(
        "Trigger Curing Waltz AoE heal around self and Dance Partner.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.curing_waltz\");");

    public static readonly CommandSpec SpecArmsLength = new(
        "Request Arm's Length knockback immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static readonly CommandSpec SpecInterrupt = new(
        "Interrupt the current or nearest interruptible hostile cast with Head Graze within 25 yalms.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.interrupt\");");

    public static NamedCommandResult MitPartyShieldSamba(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ShieldSamba);

    public static NamedCommandResult MitPartyImprovisation(ICombatFrame frame, INamedCommandContext context)
    {
        if (!DancerPolicy.TryState(frame, out _, out var gauge))
            return NamedCommandResult.Rejected;

        var self = frame.Player.ObjectId;
        if (FrameQuery.OwnedStatusRemaining(frame, self, ImprovisationStatus) > 0)
        {
            if (ActionReadyQuery.IsOffCooldownForCommand(frame, ImprovisedFinish))
                return NamedCommandResult.Execute(IntentBuild.Ogcd(ImprovisedFinish.Key, target: ActionTarget.Self).Intent);
            if (FrameQuery.Action(frame, Improvisation.Key) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: ImprovisedFinishId })
                return NamedCommandResult.Execute(IntentBuild.Ogcd(Improvisation.Key, target: ActionTarget.Self).Intent);
            return NamedCommandResult.Rejected;
        }

        if (gauge.IsDancing || !ActionReadyQuery.IsOffCooldownForCommand(frame, Improvisation))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(Improvisation.Key, target: ActionTarget.Self).Intent);
    }

    public static NamedCommandResult MitPartyCuringWaltz(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, CuringWaltz);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, ArmsLength);

    public static NamedCommandResult UtilInterrupt(ICombatFrame frame, INamedCommandContext context) =>
        DancerPolicy.TryState(frame, out var level, out _)
        && level >= HeadGrazeLevel
        && InterruptQuery.TryInterrupt(frame, HeadGraze, AttackRange) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!DancerPolicy.TryState(frame, out _, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
