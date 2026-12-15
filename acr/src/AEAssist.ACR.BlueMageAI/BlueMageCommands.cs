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

    public static readonly CommandSpec SpecAddle = AcrCommonCommands.MitigationSpec(
        "Apply Addle on the current hostile target within the next oGCD weave window.", CommandAddle);

    public static readonly CommandSpec SpecGobskin = AcrCommonCommands.MitigationSpec(
        "Cast Gobskin to apply a party-wide barrier around the player.", CommandGobskin);

    public static readonly CommandSpec SpecDiamondback = AcrCommonCommands.MitigationSpec(
        "Cast Diamondback for 90% self damage reduction and knockback immunity.", CommandDiamondback);

    public static readonly CommandSpec SpecExuviation = AcrCommonCommands.UtilitySpec(
        "Cast Exuviation to heal and cleanse one dispellable debuff from nearby allies.", CommandExuviation);

    public static readonly CommandSpec SpecSurecast = AcrCommonCommands.UtilitySpec(
        "Activate Surecast for knockback immunity and uninterrupted spellcasting.", CommandSurecast);

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context) =>
        BlueMagePolicy.TryLevel(frame, out _)
            ? CasterMitigationQuery.TryExecuteAddleCommand(frame, in Addle, AttackRange)
            : NamedCommandResult.Rejected;

    public static NamedCommandResult MitPartyGobskin(ICombatFrame frame, INamedCommandContext context) =>
        SelfGcd(frame, Gobskin);

    public static NamedCommandResult MitSelfDiamondback(ICombatFrame frame, INamedCommandContext context) =>
        SelfGcd(frame, Diamondback);

    public static NamedCommandResult UtilCleanseExuviation(ICombatFrame frame, INamedCommandContext context) =>
        SelfGcd(frame, Exuviation);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Surecast, JobId.BlueMage, MinLevel, MaxLevel);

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
