using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlueMage.BlueMageActions;
using static AEAssist4.Jobs.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>青魔法师统一控制面与时间轴命名命令（附完整 <see cref="CommandSpec"/> 规格）。</summary>
internal static class BlueMageCommands
{
    public const string CommandAddle = "mit.party.addle";
    public const string CommandGobskin = "mit.party.gobskin";
    public const string CommandDiamondback = "mit.self.diamondback";
    public const string CommandExuviation = "util.cleanse.exuviation";
    public const string CommandSurecast = "util.anti_kb";

    public static readonly CommandSpec SpecAddle = new(
        "Apply Addle on the current hostile target within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.addle\");");

    public static readonly CommandSpec SpecGobskin = new(
        "Cast Gobskin to apply a party-wide barrier around the player.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.gobskin\");");

    public static readonly CommandSpec SpecDiamondback = new(
        "Cast Diamondback for 90% self damage reduction and knockback immunity.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.diamondback\");");

    public static readonly CommandSpec SpecExuviation = new(
        "Cast Exuviation to heal and cleanse one dispellable debuff from nearby allies.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.cleanse.exuviation\");");

    public static readonly CommandSpec SpecSurecast = new(
        "Activate Surecast for knockback immunity and uninterrupted spellcasting.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!BlueMagePolicy.TryLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Addle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, AttackRange)
            || !TargetQuery.CanReach(frame, Addle.Key, in target, AttackRange))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Addle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult MitPartyGobskin(ICombatFrame frame, INamedCommandContext context) =>
        SelfGcd(frame, Gobskin);

    public static NamedCommandResult MitSelfDiamondback(ICombatFrame frame, INamedCommandContext context) =>
        SelfGcd(frame, Diamondback);

    public static NamedCommandResult UtilCleanseExuviation(ICombatFrame frame, INamedCommandContext context) =>
        SelfGcd(frame, Exuviation);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!BlueMagePolicy.TryLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static NamedCommandResult SelfGcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!BlueMagePolicy.TryLevel(frame, out _)
            || !ActionReadyQuery.IsReady(frame, action))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Gcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
