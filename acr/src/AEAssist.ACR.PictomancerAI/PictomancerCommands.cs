using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Pictomancer.PictomancerActions;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>绘灵法师统一控制面减伤与防击退命名命令。</summary>
internal static class PictomancerCommands
{
    public const string CommandMitPartyAddle = "mit.party.addle";
    public const string CommandMitPartyTemperaGrassa = "mit.party.tempera_grassa";
    public const string CommandMitSelfTemperaCoat = "mit.self.tempera_coat";
    public const string CommandUtilAntiKb = "util.anti_kb";

    public static readonly CommandSpec SpecAddle = new(
        "Cast Addle on the current hostile target for 10% magic and 5% physical damage reduction.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.addle\");");

    public static readonly CommandSpec SpecTemperaGrassa = new(
        "Break Tempera Coat into Tempera Grassa party barrier, or cast Tempera Coat first when inactive.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.tempera_grassa\");");

    public static readonly CommandSpec SpecTemperaCoat = new(
        "Cast Tempera Coat on self for a personal damage barrier.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.self.tempera_coat\");");

    public static readonly CommandSpec SpecAntiKb = new(
        "Cast Surecast for knockback immunity and uninterruptible casting.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out _)
            ? CasterMitigationQuery.TryExecuteAddleCommand(frame, in Addle, AttackRange)
            : NamedCommandResult.Rejected;

    public static NamedCommandResult MitPartyTemperaGrassa(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out var level)
            || level < TemperaGrassaLevel)
        {
            return NamedCommandResult.Rejected;
        }

        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, TemperaCoatStatus) > 0)
        {
            if (ActionReadyQuery.IsOffCooldownForCommand(frame, TemperaGrassa))
                return NamedCommandResult.Execute(IntentBuild.Ogcd(TemperaGrassa.Key, target: ActionTarget.Self).Intent);
            if (FrameQuery.Action(frame, TemperaCoat.Key) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: 34686u } coatState
                && (coatState.IsUsable == true || (coatState.IsOffCooldown == true && coatState.IsResourceSufficient != false)))
                return NamedCommandResult.Execute(IntentBuild.Ogcd(TemperaCoat.Key, target: ActionTarget.Self).Intent);
            return NamedCommandResult.Rejected;
        }

        if (ActionReadyQuery.IsOffCooldownForCommand(frame, TemperaCoat))
            return NamedCommandResult.Execute(IntentBuild.Ogcd(TemperaCoat.Key, target: ActionTarget.Self).Intent);

        return NamedCommandResult.Rejected;
    }

    public static NamedCommandResult MitSelfTemperaCoat(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, TemperaCoat);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, Surecast);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out _)
            ? CasterMitigationQuery.TryExecuteSelfDefense(frame, in action)
            : NamedCommandResult.Rejected;
}
