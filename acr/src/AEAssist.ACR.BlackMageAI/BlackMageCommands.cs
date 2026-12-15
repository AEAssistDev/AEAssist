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

    public static readonly CommandSpec SpecMitPartyAddle = AcrCommonCommands.MitigationSpec(
        "Cast Addle on the current attack target to mitigate magic and physical damage.", CommandMitPartyAddle);

    public static readonly CommandSpec SpecMitSelfManaward = AcrCommonCommands.MitigationSpec(
        "Cast Manaward on self for a 30% max-HP damage barrier.", CommandMitSelfManaward);

    public static readonly CommandSpec SpecUtilAntiKb = AcrCommonCommands.UtilitySpec(
        "Cast Surecast to gain knockback immunity and uninterruptible casting.", CommandUtilAntiKb);

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context) =>
        RoutineGuard.TryActiveLevel(frame, JobId.BlackMage, MinLevel, MaxLevel, out _)
            ? CasterMitigationQuery.TryExecuteAddleCommand(frame, in Addle, AttackRange)
            : NamedCommandResult.Rejected;

    public static NamedCommandResult MitSelfManaward(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Manaward, JobId.BlackMage, MinLevel, MaxLevel);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Surecast, JobId.BlackMage, MinLevel, MaxLevel);
}
