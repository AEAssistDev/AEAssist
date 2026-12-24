using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>白魔法师统一控制面减伤与防击退命名命令。</summary>
internal static class WhiteMageCommands
{
    public static readonly CommandSpec SpecTemperance = AcrCommonCommands.MitigationSpec(
        "Activate Temperance for 10% party damage reduction and 20% healing magic potency boost.",
        "mit.party.temperance");

    public static readonly CommandSpec SpecLiturgy = AcrCommonCommands.MitigationSpec(
        "Place Liturgy of the Bell at the player's current position, or detonate an active bell early.",
        "mit.party.liturgy");

    public static readonly CommandSpec SpecPlenary = AcrCommonCommands.MitigationSpec(
        "Activate Plenary Indulgence to grant Confession stacks for bonus AoE healing.",
        "mit.party.plenary");

    public static readonly CommandSpec SpecBenison = AcrCommonCommands.MitigationSpec(
        "Apply Divine Benison shield to the explicit party target or lowest-HP tank/ally in reach.",
        "mit.ally.benison");

    public static readonly CommandSpec SpecAquaveil = AcrCommonCommands.MitigationSpec(
        "Apply Aquaveil 15% damage reduction to the explicit party target or lowest-HP tank/ally in reach.",
        "mit.ally.aquaveil");

    public static readonly CommandSpec SpecAntiKb = AcrCommonCommands.UtilitySpec(
        "Activate Surecast for knockback immunity and uninterruptible casting.",
        "util.anti_kb");

    public static NamedCommandResult MitPartyTemperance(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.WhiteMage, byte maxRuleLevel = WhiteMagePolicy.MaxLevel) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Temperance, expectedJob,
            maxLevel: Math.Min(WhiteMagePolicy.MaxLevel, maxRuleLevel));

    public static NamedCommandResult MitPartyLiturgy(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.WhiteMage, byte maxRuleLevel = WhiteMagePolicy.MaxLevel)
    {
        if (!WhiteMagePolicy.TryLevel(frame, expectedJob, maxRuleLevel, out _))
            return NamedCommandResult.Rejected;

        var state = FrameQuery.Action(frame, Bell.Key);
        if (WhiteMagePolicy.HasStatus(frame, frame.Player.ObjectId, BellStatus)
            && ActionReadyQuery.TryReadyResolved(state, Bell, frame.AoeDisabled, out var resolved)
            && resolved != Bell.CanonicalId)
        {
            return NamedCommandResult.Execute(IntentBuild.Ogcd(Bell.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        if (!ActionReadyQuery.IsOffCooldownForCommand(frame, Bell)
            || state?.ResolvedId != Bell.CanonicalId
            || frame.Player.PositionYalms is not { } pos
            || !Geometry.IsFinite(pos))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(IntentBuild.Ogcd(Bell.Key, target: ActionTarget.ForLocation(pos)).Intent with { AllowIdleOgcd = true });
    }

    public static NamedCommandResult MitPartyPlenary(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.WhiteMage, byte maxRuleLevel = WhiteMagePolicy.MaxLevel) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Plenary, expectedJob,
            maxLevel: Math.Min(WhiteMagePolicy.MaxLevel, maxRuleLevel));

    public static NamedCommandResult MitAllyBenison(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.WhiteMage, byte maxRuleLevel = WhiteMagePolicy.MaxLevel) =>
        AcrCommonCommands.ExecuteAllyMitigation(frame, Benison, HealRange, expectedJob,
            maxLevel: Math.Min(WhiteMagePolicy.MaxLevel, maxRuleLevel), preferTankAndSelfFallback: true);

    public static NamedCommandResult MitAllyAquaveil(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.WhiteMage, byte maxRuleLevel = WhiteMagePolicy.MaxLevel) =>
        AcrCommonCommands.ExecuteAllyMitigation(frame, Aquaveil, HealRange, expectedJob,
            maxLevel: Math.Min(WhiteMagePolicy.MaxLevel, maxRuleLevel), preferTankAndSelfFallback: true);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context,
        JobId expectedJob = JobId.WhiteMage, byte maxRuleLevel = WhiteMagePolicy.MaxLevel) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Surecast, expectedJob,
            maxLevel: Math.Min(WhiteMagePolicy.MaxLevel, maxRuleLevel));
}
