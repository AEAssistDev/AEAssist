using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>先裁决治疗与驱散，再把空余 GCD 和插槽交给输出策略，并零分配维护时间轴视图。</summary>
internal sealed class WhiteMagePolicy
{
    private const long NeverMs = long.MinValue;
    private readonly ICombatTimeline? _timelineSource;
    private readonly AcrTimelineView _timeline = new();
    private long _lastObservedSampledAtMs = NeverMs;
    private long _combatStartSampledAtMs = NeverMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Lily { get; private set; }
    public byte BloodLily { get; private set; }
    public long LilyTimerMs { get; private set; }
    public uint PlayerMp { get; private set; }
    public byte SacredSightStacks { get; private set; }
    public long PresenceRemainingMs { get; private set; }
    public long PresenceCooldownMs { get; private set; }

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
        Lily = 0;
        BloodLily = 0;
        LilyTimerMs = 0;
        PlayerMp = 0;
        SacredSightStacks = 0;
        PresenceRemainingMs = 0;
        PresenceCooldownMs = 0;
        Trace.Clear();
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

        var gauge = frame.JobGauge?.WhiteMage;
        Lily = gauge?.Lily ?? 0;
        BloodLily = gauge?.BloodLily ?? 0;
        LilyTimerMs = Math.Max(0, gauge?.LilyRemainingMs ?? 0);
        PlayerMp = frame.Player.CurrentMp ?? 0;
        var sight = FrameQuery.Status(frame, frame.Player.ObjectId, SacredSightStatus);
        SacredSightStacks = sight is { RemainingMs: null or > 0 } ? sight.Value.Stacks ?? 1 : (byte)0;
        PresenceRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, PresenceStatus) ?? 0);
        PresenceCooldownMs = Math.Max(0, FrameQuery.Action(frame, Presence.Key)?.CooldownRemainingMs ?? 0);
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        var result = ResolveGcdCore(frame, context);
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "whm-gcd", result.Intent.ActionKey);
        return result;
    }

    private ResolverResult ResolveGcdCore(ICombatFrame frame, ICallbackContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new WhiteMageParty(frame);
        var heal = context.ReadBool(WhiteMageSettings.Heal);
        var lilies = frame.JobGauge?.WhiteMage;
        var timelineNowMs = GetTimelineNowMs(frame);
        if (frame.ExecutionWindow.CanSubmitOgcd && WhiteMageHealing.Ogcd(frame, allies, heal, _timeline, timelineNowMs) is not null)
            return ResolverResult.NoDecision;
        if (heal && WhiteMageHealing.Gcd(frame, allies, lilies, emergencyOnly: true, _timeline, timelineNowMs) is { } emergency)
            return emergency;
        if (context.ReadBool(WhiteMageSettings.Esuna) && WhiteMageCleanse.Select(frame, allies) is { } cleanse)
            return cleanse;
        if (heal && WhiteMageHealing.Gcd(frame, allies, lilies, emergencyOnly: false, _timeline, timelineNowMs) is { } healing)
            return healing;

        if (WhiteMageDamage.Gcd(frame, level, lilies, _timeline, timelineNowMs) is { Outcome: not ResolverOutcome.NoDecision } damageGcd)
            return damageGcd;

        if (frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            if (WhiteMageHealing.Ogcd(frame, allies, heal, _timeline, timelineNowMs) is { Outcome: ResolverOutcome.Execute } idleHeal)
                return ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true });

            if (WhiteMageDamage.Ogcd(frame, level, _timeline, timelineNowMs) is { Outcome: ResolverOutcome.Execute } idleDamage)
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
        var timelineNowMs = GetTimelineNowMs(frame);
        var result = WhiteMageHealing.Ogcd(frame, allies, context.ReadBool(WhiteMageSettings.Heal), _timeline, timelineNowMs)
            ?? WhiteMageDamage.Ogcd(frame, level, _timeline, timelineNowMs);
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "whm-ogcd", result.Intent.ActionKey);
        return result;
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
