using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Pictomancer;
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

    public static readonly ActionCatalogEntry Surecast = new(
        new("surecast"),
        ActionKind.Ogcd,
        7559,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    public static readonly ActionCatalog Catalog = BuildCatalog();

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

    public static NamedCommandResult MitPartyAddle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, Addle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, AttackRange)
            || !TargetQuery.CanReach(frame, Addle.Key, target, AttackRange))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(Addle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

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
            if (FrameQuery.Action(frame, TemperaCoat.Key) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: 34686u }
                && ActionReadyQuery.IsOffCooldownForCommand(frame, TemperaCoat))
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

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }

    private static ActionCatalog BuildCatalog()
    {
        var entries = PictomancerActions.Catalog.Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].CanonicalId == Surecast.CanonicalId)
                return PictomancerActions.Catalog;
        }

        var merged = new ActionCatalogEntry[entries.Count + 1];
        for (var i = 0; i < entries.Count; i++)
            merged[i] = entries[i];
        merged[entries.Count] = Surecast;
        return new ActionCatalog(merged);
    }
}
