using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>先裁决治疗、驱散与减伤，再将空余 GCD 与能力技窗口交给输出及发卡策略（零分配）。</summary>
internal sealed class AstrologianPolicy
{
    private const long NeverMs = long.MinValue;
    private readonly ICombatTimeline? _timelineSource;
    private readonly AcrTimelineView _timeline = new();
    private long _lastObservedSampledAtMs = NeverMs;
    private long _combatStartSampledAtMs = NeverMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public AstrologianCard Card1 { get; private set; }
    public AstrologianCard Card2 { get; private set; }
    public AstrologianCard Card3 { get; private set; }
    public AstrologianCard CrownCard { get; private set; }
    public AstrologianDraw ActiveDraw { get; private set; }
    public uint PlayerMp { get; private set; }
    public long DivinationRemainingMs { get; private set; }
    public long DivinationCooldownMs { get; private set; }
    public bool OracleReady { get; private set; }
    public byte LightspeedCharges { get; private set; }
    public long LightspeedRemainingMs { get; private set; }

    public AstrologianPolicy(ICombatTimeline? timelineSource = null)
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
        Card1 = AstrologianCard.None;
        Card2 = AstrologianCard.None;
        Card3 = AstrologianCard.None;
        CrownCard = AstrologianCard.None;
        ActiveDraw = AstrologianDraw.Astral;
        PlayerMp = 0;
        DivinationRemainingMs = 0;
        DivinationCooldownMs = 0;
        OracleReady = false;
        LightspeedCharges = 0;
        LightspeedRemainingMs = 0;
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

        var gauge = frame.JobGauge?.Astrologian;
        Card1 = gauge?.Card1 ?? AstrologianCard.None;
        Card2 = gauge?.Card2 ?? AstrologianCard.None;
        Card3 = gauge?.Card3 ?? AstrologianCard.None;
        CrownCard = gauge?.CrownCard ?? AstrologianCard.None;
        ActiveDraw = gauge?.ActiveDraw ?? AstrologianDraw.Astral;
        PlayerMp = frame.Player.CurrentMp ?? 0;

        var self = frame.Player.ObjectId;
        DivinationRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, self, DivinationStatus) ?? 0);
        DivinationCooldownMs = Math.Max(0, FrameQuery.Action(frame, Divination.Key)?.CooldownRemainingMs ?? 0);
        OracleReady = HasStatus(frame, self, DiviningStatus);
        LightspeedCharges = FrameQuery.Action(frame, Lightspeed.Key)?.CurrentCharges ?? 0;
        LightspeedRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, self, LightspeedStatus) ?? 0);
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        var result = ResolveGcdCore(frame, context);
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "ast-gcd", result.Intent.ActionKey);
        return result;
    }

    private ResolverResult ResolveGcdCore(ICombatFrame frame, ICallbackContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new AstrologianParty(frame);
        var heal = context.ReadBool(AstrologianSettings.Heal);
        var timelineNowMs = GetTimelineNowMs(frame);

        if (frame.ExecutionWindow.CanSubmitOgcd && AstrologianHealing.Ogcd(frame, allies, heal, _timeline, timelineNowMs) is not null)
            return ResolverResult.NoDecision;
        if (heal && AstrologianHealing.Gcd(frame, allies, emergencyOnly: true, _timeline, timelineNowMs) is { } emergency)
            return emergency;
        if (context.ReadBool(AstrologianSettings.Esuna) && AstrologianCleanse.Select(frame, allies) is { } cleanse)
            return cleanse;
        if (heal && AstrologianHealing.Gcd(frame, allies, emergencyOnly: false, _timeline, timelineNowMs) is { } healing)
            return healing;

        if (AstrologianDamage.Gcd(frame, level, _timeline, timelineNowMs) is { Outcome: not ResolverOutcome.NoDecision } damageGcd)
            return damageGcd;

        if (frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            if (AstrologianHealing.Ogcd(frame, allies, heal, _timeline, timelineNowMs) is { Outcome: ResolverOutcome.Execute } idleHeal)
                return ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true });

            if (AstrologianDamage.Ogcd(frame, level, _timeline, timelineNowMs) is { Outcome: ResolverOutcome.Execute } idleDamage)
                return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new AstrologianParty(frame);
        var timelineNowMs = GetTimelineNowMs(frame);
        var result = AstrologianHealing.Ogcd(frame, allies, context.ReadBool(AstrologianSettings.Heal), _timeline, timelineNowMs)
            ?? AstrologianDamage.Ogcd(frame, level, _timeline, timelineNowMs);
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "ast-ogcd", result.Intent.ActionKey);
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
            || HasStatus(frame, frame.Player.ObjectId, LightspeedStatus)
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Astrologian, 1, 100, out level);
}
