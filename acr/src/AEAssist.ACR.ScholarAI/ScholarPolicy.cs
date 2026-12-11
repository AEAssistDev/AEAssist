using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Scholar;
using static AEAssist4.JobPack.Scholar.ScholarActions;
using static AEAssist4.JobPack.Scholar.ScholarJobFacts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>先裁决紧急治疗、驱散与朝日小仙女补充，再把空余 GCD 与插槽交给输出策略，并零分配维护时间轴视图。</summary>
internal sealed class ScholarPolicy
{
    private const long NeverMs = long.MinValue;
    private readonly ICombatTimeline? _timelineSource;
    private readonly AcrTimelineView _timeline = new();
    private long _lastObservedSampledAtMs = NeverMs;
    private long _combatStartSampledAtMs = NeverMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Aetherflow { get; private set; }
    public byte FairyGauge { get; private set; }
    public long SeraphRemainingMs { get; private set; }
    public uint PlayerMp { get; private set; }
    public long AetherflowCooldownMs { get; private set; }
    public long ChainCooldownMs { get; private set; }
    public long ChainRemainingMs { get; private set; }
    public bool ImpactImminent { get; private set; }
    public bool SeraphismActive { get; private set; }

    public ScholarPolicy(ICombatTimeline? timelineSource = null)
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
        Aetherflow = 0;
        FairyGauge = 0;
        SeraphRemainingMs = 0;
        PlayerMp = 0;
        AetherflowCooldownMs = 0;
        ChainCooldownMs = 0;
        ChainRemainingMs = 0;
        ImpactImminent = false;
        SeraphismActive = false;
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

        var gauge = frame.JobGauge?.Scholar;
        Aetherflow = gauge?.Aetherflow ?? 0;
        FairyGauge = gauge?.FairyGauge ?? 0;
        SeraphRemainingMs = Math.Max(0, gauge?.SeraphRemainingMs ?? 0);
        PlayerMp = frame.Player.CurrentMp ?? 0;
        AetherflowCooldownMs = Math.Max(0, FrameQuery.Action(frame, ScholarActions.Aetherflow.Key)?.CooldownRemainingMs ?? 0);
        ChainCooldownMs = Math.Max(0, FrameQuery.Action(frame, ChainStratagem.Key)?.CooldownRemainingMs ?? 0);

        var chainOnTarget = frame.CurrentTarget.ObjectId is { } tid
            ? FrameQuery.OwnedStatusRemaining(frame, tid, ChainStratagemStatus)
            : null;
        ChainRemainingMs = Math.Max(0,
            chainOnTarget
            ?? FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, ChainStratagemAuraStatus)
            ?? 0);

        ImpactImminent = HasStatus(frame, frame.Player.ObjectId, ImpactImminentStatus);
        SeraphismActive = HasStatus(frame, frame.Player.ObjectId, SeraphismStatus);
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        var result = ResolveGcdCore(frame, context);
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "sch-gcd", result.Intent.ActionKey);
        return result;
    }

    private ResolverResult ResolveGcdCore(ICombatFrame frame, ICallbackContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new ScholarParty(frame);
        var heal = context.ReadBool(ScholarSettings.Heal);
        var gauge = frame.JobGauge?.Scholar;

        if (frame.ExecutionWindow.CanSubmitOgcd && ScholarHealing.Ogcd(frame, allies, gauge, heal) is not null)
            return ResolverResult.NoDecision;
        if (heal && ScholarHealing.Gcd(frame, allies, gauge, emergencyOnly: true) is { } emergency)
            return emergency;
        if (context.ReadBool(ScholarSettings.Esuna) && ScholarCleanse.Select(frame, allies) is { } cleanse)
            return cleanse;
        if (context.ReadBool(ScholarSettings.AutoFairy) && IsFairyMissing(frame, level, gauge) && CanCast(frame, SummonEos))
            return IntentBuild.Gcd(SummonEos.Key, ActionTarget.Self);
        if (heal && ScholarHealing.Gcd(frame, allies, gauge, emergencyOnly: false) is { } healing)
            return healing;

        if (ScholarDamage.Gcd(frame, level, gauge, _timeline, GetTimelineNowMs(frame)) is { Outcome: not ResolverOutcome.NoDecision } damageGcd)
            return damageGcd;

        if (frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            if (ScholarHealing.Ogcd(frame, allies, gauge, heal) is { Outcome: ResolverOutcome.Execute } idleHeal)
                return ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true });

            if (ScholarDamage.Ogcd(frame, level, gauge, in allies, heal, _timeline, GetTimelineNowMs(frame)) is { Outcome: ResolverOutcome.Execute } idleDamage)
                return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var allies = new ScholarParty(frame);
        var heal = context.ReadBool(ScholarSettings.Heal);
        var gauge = frame.JobGauge?.Scholar;

        var result = ScholarHealing.Ogcd(frame, allies, gauge, heal)
            ?? ScholarDamage.Ogcd(frame, level, gauge, in allies, heal, _timeline, GetTimelineNowMs(frame));
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "sch-ogcd", result.Intent.ActionKey);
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

    private static bool IsFairyMissing(ICombatFrame frame, byte level, ScholarGauge? gauge)
    {
        if (level < SummonEosLevel || FrameQuery.RecentlyUsedAction(frame, SummonEos.Key, 2000))
            return false;
        if (gauge is { SeraphRemainingMs: > 0 } || gauge is { DismissedFairy: not ScholarDismissedFairy.None })
            return false;
        if (HasStatus(frame, frame.Player.ObjectId, DissipationStatus))
            return false;

        return IsFairyAbilityBlocked(frame, WhisperingDawn)
            || IsFairyAbilityBlocked(frame, FeyIllumination)
            || IsFairyAbilityBlocked(frame, FeyBlessing)
            || IsFairyAbilityBlocked(frame, SummonSeraph);
    }

    private static bool IsFairyAbilityBlocked(ICombatFrame frame, ActionCatalogEntry entry) =>
        FrameQuery.Action(frame, entry.Key) is
        {
            Availability: Availability.Available,
            IsUnlocked: true,
            IsOffCooldown: true,
            IsUsable: false
        };

    internal static bool HasStatus(ICombatFrame frame, ulong target, uint id, long afterMs = 0) =>
        FrameQuery.Status(frame, target, id) is { } status && (status.RemainingMs is null || status.RemainingMs > afterMs);

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry entry) =>
        ActionReadyQuery.IsReady(frame, entry);

    internal static bool CanCast(ICombatFrame frame, ActionCatalogEntry entry) =>
        Ready(frame, entry) && (frame.Player.IsMoving != true
            || FrameQuery.Action(frame, entry.Key) is { CastTimeMs: 0 }
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Scholar, MinLevel, MaxLevel, out level);
}
