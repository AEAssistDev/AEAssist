using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlackMage;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;
using static AEAssist4.Jobs.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>黑魔法师统一控制面减伤与防击退命名命令。</summary>
internal static class BlackMageCommands
{
    public const string CommandMitPartyAddle = "mit.party.addle";
    public const string CommandMitSelfManaward = "mit.self.manaward";
    public const string CommandUtilAntiKb = "util.anti_kb";

    public static readonly CommandSpec SpecMitPartyAddle = new(
        "Cast Addle on the current attack target to mitigate magic and physical damage.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.addle\");");

    public static readonly CommandSpec SpecMitSelfManaward = new(
        "Cast Manaward on self for a 30% max-HP damage barrier.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.manaward\");");

    public static readonly CommandSpec SpecUtilAntiKb = new(
        "Cast Surecast to gain knockback immunity and uninterruptible casting.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.BlackMage, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Addle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, AttackRange)
            || !TargetQuery.IsReachableOrUnknown(frame, Addle.Key, target.ObjectId))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Addle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult MitSelfManaward(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Manaward);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.BlackMage, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
