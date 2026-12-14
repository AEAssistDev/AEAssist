using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师统一控制面与时间轴命名命令（附带 <see cref="CommandSpec"/> 声明）。</summary>
internal static class SummonerCommands
{
    public static readonly CommandSpec SpecAddle = new(
        "Apply Addle to the current hostile target within 25 yalms to reduce physical damage by 5% and magic damage by 10%.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.addle\");");

    public static readonly CommandSpec SpecRadiantAegis = new(
        "Order Carbuncle to cast Radiant Aegis, granting a self barrier equal to 20% of maximum HP.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.radiant_aegis\");");

    public static readonly CommandSpec SpecSurecast = new(
        "Activate Surecast for knockback immunity and uninterruptible spellcasting.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Summoner, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Addle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, AttackRange)
            || !TargetQuery.IsReachableOrUnknown(frame, Addle.Key, target.ObjectId))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Addle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult MitSelfRadiantAegis(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, RadiantAegis);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Summoner, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
