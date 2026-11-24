using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.WhiteMage.WhiteMageActions;
using static AEAssist4.JobPack.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>先裁决治疗与驱散，再把空余 GCD 和插槽交给输出策略。</summary>
internal static class WhiteMagePolicy
{
    public static ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new WhiteMageParty(frame);
        var heal = context.ReadBool(WhiteMageSettings.Heal);
        var lilies = frame.JobGauge?.WhiteMage;
        if (heal && frame.ExecutionWindow.CanSubmitOgcd && WhiteMageHealing.Ogcd(frame, allies) is not null)
            return ResolverResult.NoDecision;
        if (heal && WhiteMageHealing.Gcd(frame, allies, lilies, emergencyOnly: true) is { } emergency)
            return emergency;
        if (context.ReadBool(WhiteMageSettings.Esuna) && WhiteMageCleanse.Select(frame, allies) is { } cleanse)
            return cleanse;
        if (heal && WhiteMageHealing.Gcd(frame, allies, lilies, emergencyOnly: false) is { } healing)
            return healing;

        return WhiteMageDamage.Gcd(frame, level, lilies, context.ReadBool(WhiteMageSettings.Aoe));
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new WhiteMageParty(frame);
        if (context.ReadBool(WhiteMageSettings.Heal) && WhiteMageHealing.Ogcd(frame, allies) is { } healing)
            return healing;
        if (FrameQuery.MpPercent(frame.Player) is <= 80 && !HasStatus(frame, frame.Player.ObjectId, LucidStatus)
            && Ready(frame, Lucid))
            return IntentBuild.Ogcd(Lucid.Key, target: ActionTarget.Self);

        return WhiteMageDamage.Ogcd(frame, level, context.ReadBool(WhiteMageSettings.Burst));
    }

    internal static bool HasStatus(ICombatFrame frame, ulong target, uint id, long afterMs = 0) =>
        FrameQuery.Status(frame, target, id) is { } status && (status.RemainingMs is null || status.RemainingMs > afterMs);

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry entry) =>
        FrameQuery.Action(frame, entry.Key) is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: { } id }
        && (entry.RequiresReplacementResolution || id == entry.CanonicalId);

    internal static bool CanCast(ICombatFrame frame, ActionCatalogEntry entry) =>
        Ready(frame, entry) && (frame.Player.IsMoving != true
            || FrameQuery.Action(frame, entry.Key) is { CastTimeMs: 0 }
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    internal static bool TryLevel(ICombatFrame frame, out byte level)
    {
        var encounter = frame.Encounter;
        level = (encounter.IsLevelSynced == true ? encounter.SyncedLevel : frame.Player.Level) ?? 0;
        return frame.Player is { IsDead: false, JobId: JobId.WhiteMage } && encounter.IsPvp != true
            && level is >= 1 and <= 100;
    }
}
