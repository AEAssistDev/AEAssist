using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>赤魔法师统一控制面减伤与防击退命名命令。</summary>
internal static class RedMageCommands
{
    public static readonly CommandSpec SpecAddle = new(
        "Cast Addle on the current hostile target for 10% magic and 5% physical damage reduction.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.addle\");");

    public static readonly CommandSpec SpecMagickBarrier = new(
        "Cast Magick Barrier to reduce party magic damage taken by 10% and boost healing received by 5%.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.magick_barrier\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Cast Surecast for knockback and draw-in immunity.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RedMagePolicy.TryState(frame, out _, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Addle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, SpellRange)
            || !TargetQuery.IsReachableOrUnknown(frame, Addle.Key, target.ObjectId))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Addle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult MitPartyMagickBarrier(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, MagickBarrier);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!RedMagePolicy.TryState(frame, out _, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
