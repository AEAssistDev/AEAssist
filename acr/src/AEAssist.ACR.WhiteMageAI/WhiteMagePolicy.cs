using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.WhiteMage.WhiteMageActions;
using static AEAssist4.JobPack.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>先裁决治疗与驱散，再把空余 GCD 和插槽交给输出策略，并零分配维护时间轴视图。</summary>
internal sealed class WhiteMagePolicy
{
    private const long NeverMs = long.MinValue;
    private readonly ICombatTimeline? _timelineSource;
    private readonly AcrTimelineView _timeline = new();
    private long _lastObservedSampledAtMs = NeverMs;
    private long _combatStartSampledAtMs = NeverMs;

    public WhiteMagePolicy(ICombatTimeline? timelineSource = null)
    {
        _timelineSource = timelineSource;
        _timeline.Refresh(_timelineSource);
    }

    public void Reset()
    {
        _timeline.Reset();
        _timeline.Refresh(_timelineSource);
        _lastObservedSampledAtMs = NeverMs;
        _combatStartSampledAtMs = NeverMs;
    }

    public void ObserveFrame(ICombatFrame frame)
    {
        var sampledAtMs = frame.Header.SampledAtMs;
        if (_lastObservedSampledAtMs == sampledAtMs)
            return;

        _lastObservedSampledAtMs = sampledAtMs;
        _timeline.Refresh(_timelineSource);
        if (frame.Encounter.InCombat == true)
        {
            if (_combatStartSampledAtMs == NeverMs)
                _combatStartSampledAtMs = sampledAtMs;
        }
        else
        {
            _combatStartSampledAtMs = NeverMs;
        }
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new WhiteMageParty(frame);
        var heal = context.ReadBool(WhiteMageSettings.Heal);
        var lilies = frame.JobGauge?.WhiteMage;
        if (frame.ExecutionWindow.CanSubmitOgcd && WhiteMageHealing.Ogcd(frame, allies, heal) is not null)
            return ResolverResult.NoDecision;
        if (heal && WhiteMageHealing.Gcd(frame, allies, lilies, emergencyOnly: true) is { } emergency)
            return emergency;
        if (context.ReadBool(WhiteMageSettings.Esuna) && WhiteMageCleanse.Select(frame, allies) is { } cleanse)
            return cleanse;
        if (heal && WhiteMageHealing.Gcd(frame, allies, lilies, emergencyOnly: false) is { } healing)
            return healing;

        if (WhiteMageDamage.Gcd(frame, level, lilies, _timeline, GetTimelineNowMs(frame)) is { Outcome: not ResolverOutcome.NoDecision } damageGcd)
            return damageGcd;

        if (frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            if (WhiteMageHealing.Ogcd(frame, allies, heal) is { Outcome: ResolverOutcome.Execute } idleHeal)
                return ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true });

            if (WhiteMageDamage.Ogcd(frame, level, _timeline, GetTimelineNowMs(frame)) is { Outcome: ResolverOutcome.Execute } idleDamage)
                return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new WhiteMageParty(frame);
        if (WhiteMageHealing.Ogcd(frame, allies, context.ReadBool(WhiteMageSettings.Heal)) is { } healing)
            return healing;

        return WhiteMageDamage.Ogcd(frame, level, _timeline, GetTimelineNowMs(frame));
    }

    private long GetTimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;

        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);

        return _combatStartSampledAtMs == NeverMs
            ? 0
            : Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs);
    }

    internal static bool HasStatus(ICombatFrame frame, ulong target, uint id, long afterMs = 0) =>
        FrameQuery.Status(frame, target, id) is { } status && (status.RemainingMs is null || status.RemainingMs > afterMs);

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry entry) =>
        ActionReadyQuery.IsReady(frame, entry);

    internal static bool CanCast(ICombatFrame frame, ActionCatalogEntry entry) =>
        Ready(frame, entry) && (frame.Player.IsMoving != true
            || FrameQuery.Action(frame, entry.Key) is { CastTimeMs: 0 }
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.WhiteMage, 1, 100, out level);
}
