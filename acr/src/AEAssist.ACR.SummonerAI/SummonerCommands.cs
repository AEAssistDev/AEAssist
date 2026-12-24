using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师统一控制面与时间轴命名命令（附带 <see cref="CommandSpec"/> 声明）。</summary>
internal static class SummonerCommands
{
    public static readonly CommandSpec SpecAddle = AcrCommonCommands.MitigationSpec(
        "Apply Addle to the current hostile target within 25 yalms to reduce physical damage by 5% and magic damage by 10%.", "mit.party.addle");

    public static readonly CommandSpec SpecRadiantAegis = AcrCommonCommands.MitigationSpec(
        "Order Carbuncle to cast Radiant Aegis, granting a self barrier equal to 20% of maximum HP.", "mit.self.radiant_aegis");

    public static readonly CommandSpec SpecSurecast = AcrCommonCommands.UtilitySpec(
        "Activate Surecast for knockback immunity and uninterruptible spellcasting.", "util.anti_kb");

    public static NamedCommandResult MitPartyAddle(
        ICombatFrame frame,
        INamedCommandContext context,
        JobId expectedJob = JobId.Summoner,
        byte maxRuleLevel = MaxLevel) =>
        RoutineGuard.TryActiveLevel(frame, expectedJob, MinLevel, MaxLevel, out var level)
            && Math.Min(level, maxRuleLevel) >= AddleLevel
            ? CasterMitigationQuery.TryExecuteAddleCommand(frame, in Addle, AttackRange)
            : NamedCommandResult.Rejected;

    public static NamedCommandResult MitSelfRadiantAegis(
        ICombatFrame frame,
        INamedCommandContext context,
        JobId expectedJob = JobId.Summoner,
        byte maxRuleLevel = MaxLevel) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, RadiantAegis, expectedJob, MinLevel, maxRuleLevel);

    public static NamedCommandResult UtilAntiKb(
        ICombatFrame frame,
        INamedCommandContext context,
        JobId expectedJob = JobId.Summoner,
        byte maxRuleLevel = MaxLevel) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Surecast, expectedJob, MinLevel, maxRuleLevel);
}
