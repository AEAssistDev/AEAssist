using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Sage;
using static AEAssist4.Jobs.Sage.SageActions;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者主调度策略：先裁决治疗与驱散，再把余下 GCD 与插槽交给输出策略，并零分配同步时间轴视图。</summary>
internal sealed class SagePolicy
{
    private const long NeverMs = long.MinValue;
    private readonly ICombatTimeline? _timelineSource;
    private readonly AcrTimelineView _timeline = new();
    private readonly SageParty _party = new();
    private long _lastObservedSampledAtMs = NeverMs;
    private long _combatStartSampledAtMs = NeverMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Addersgall { get; private set; }
    public byte Addersting { get; private set; }
    public bool EukrasiaActive { get; private set; }
    public long AddersgallTimerMs { get; private set; }
    public uint PlayerMp { get; private set; }
    public bool HasKardia { get; private set; }
    public byte PhlegmaCharges { get; private set; }
    public long PhlegmaNextChargeMs { get; private set; }
    public long PsycheCooldownMs { get; private set; }

    public SagePolicy(ICombatTimeline? timelineSource = null)
    {
        _timelineSource = timelineSource;
        _timeline.Refresh(_timelineSource);
    }

    public void Reset()
    {
        _party.Invalidate();
        _timeline.Reset();
        _timeline.Refresh(_timelineSource);
        _lastObservedSampledAtMs = NeverMs;
        _combatStartSampledAtMs = NeverMs;
        Addersgall = 0;
        Addersting = 0;
        EukrasiaActive = false;
        AddersgallTimerMs = 0;
        PlayerMp = 0;
        HasKardia = false;
        PhlegmaCharges = 0;
        PhlegmaNextChargeMs = 0;
        PsycheCooldownMs = 0;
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

        var gauge = frame.JobGauge?.Sage;
        Addersgall = gauge?.Addersgall ?? 0;
        Addersting = gauge?.Addersting ?? 0;
        EukrasiaActive = IsEukrasiaActive(frame, gauge);
        AddersgallTimerMs = Math.Max(0, gauge?.AddersgallRemainingMs ?? 0);
        PlayerMp = frame.Player.CurrentMp ?? 0;
        HasKardia = HasStatus(frame, frame.Player.ObjectId, KardiaStatus);

        var phlegma = FrameQuery.Action(frame, Phlegma.Key);
        PhlegmaCharges = phlegma?.CurrentCharges ?? 0;
        PhlegmaNextChargeMs = Math.Max(0, phlegma?.NextChargeRemainingMs ?? 0);
        PsycheCooldownMs = Math.Max(0, FrameQuery.Action(frame, Psyche.Key)?.CooldownRemainingMs ?? 0);
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        var result = ResolveGcdCore(frame, context);
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "sge-gcd", result.Intent.ActionKey);
        return result;
    }

    private ResolverResult ResolveGcdCore(ICombatFrame frame, ICallbackContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        _party.Refresh(frame);
        var allies = _party;
        var heal = SettingQuery.ReadBoolOrDefault(context, SageSettings.Heal, true);
        var autoKardia = SettingQuery.ReadBoolOrDefault(context, SageSettings.AutoKardia, true);
        var esuna = SettingQuery.ReadBoolOrDefault(context, SageSettings.Esuna, true);
        var dungeonSaveBurst = SettingQuery.ReadBoolOrDefault(context, SageSettings.DungeonSaveBurst, true);
        var gauge = frame.JobGauge?.Sage;
        var timelineNowMs = GetTimelineNowMs(frame);

        if (frame.ExecutionWindow.CanSubmitOgcd
            && SageHealing.Ogcd(frame, level, allies, gauge, heal, autoKardia, urgentOnly: true, _timeline, timelineNowMs, dungeonSaveBurst) is not null)
        {
            return ResolverResult.NoDecision;
        }

        if (heal && SageHealing.Gcd(frame, level, allies, gauge, emergencyOnly: true, _timeline, timelineNowMs) is { } emergency)
            return emergency;
        if (esuna && SageCleanse.Select(frame, allies) is { } cleanse)
            return cleanse;
        if (heal && SageHealing.Gcd(frame, level, allies, gauge, emergencyOnly: false, _timeline, timelineNowMs) is { } healing)
            return healing;

        if (SageDamage.Gcd(frame, level, gauge, _timeline, timelineNowMs, dungeonSaveBurst) is { Outcome: not ResolverOutcome.NoDecision } damageGcd)
            return damageGcd;

        if (frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            if (SageHealing.Ogcd(frame, level, allies, gauge, heal, autoKardia, urgentOnly: false, _timeline, timelineNowMs, dungeonSaveBurst) is { Outcome: ResolverOutcome.Execute } idleHeal)
                return ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true });

            if (SageDamage.Ogcd(frame, level, _timeline, timelineNowMs, dungeonSaveBurst) is { Outcome: ResolverOutcome.Execute } idleDamage)
                return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        _party.Refresh(frame);
        var allies = _party;
        var heal = SettingQuery.ReadBoolOrDefault(context, SageSettings.Heal, true);
        var autoKardia = SettingQuery.ReadBoolOrDefault(context, SageSettings.AutoKardia, true);
        var dungeonSaveBurst = SettingQuery.ReadBoolOrDefault(context, SageSettings.DungeonSaveBurst, true);
        var gauge = frame.JobGauge?.Sage;
        var timelineNowMs = GetTimelineNowMs(frame);
        var result = SageHealing.Ogcd(frame, level, allies, gauge, heal, autoKardia, urgentOnly: false, _timeline, timelineNowMs, dungeonSaveBurst)
            ?? SageDamage.Ogcd(frame, level, _timeline, timelineNowMs, dungeonSaveBurst);

        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "sge-ogcd", result.Intent.ActionKey);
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

    internal static bool IsEukrasiaActive(ICombatFrame frame, SageGauge? gauge) =>
        gauge?.Eukrasia == true || HasStatus(frame, frame.Player.ObjectId, EukrasiaStatus);

    internal static bool HasStatus(ICombatFrame frame, ulong target, uint id, long afterMs = 0) =>
        FrameQuery.Status(frame, target, id) is { } status && (status.RemainingMs is null || status.RemainingMs > afterMs);

    internal static bool HasOwnedStatus(ICombatFrame frame, ulong targetObjectId, uint statusId)
    {
        if (FrameQuery.OwnedStatusRemaining(frame, targetObjectId, statusId) is not null)
            return true;

        var player = frame.Player.ObjectId;
        var statuses = frame.Statuses.Span;
        var slot = frame.StatusIndex.First(statuses, targetObjectId, statusId);
        if (slot >= 0)
        {
            for (var current = slot; current >= 0; current = frame.StatusIndex.Next(current))
            {
                if ((uint)current >= (uint)statuses.Length)
                    break;
                if (statuses[current].SourceObjectId == player)
                    return true;
            }

            return false;
        }

        if (!frame.StatusIndex.IsEmpty)
            return false;
        foreach (ref readonly var status in statuses)
        {
            if (status.TargetObjectId == targetObjectId && status.StatusId == statusId && status.SourceObjectId == player)
                return true;
        }

        return false;
    }

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry entry) =>
        ActionReadyQuery.IsReady(frame, entry);

    internal static bool CanCast(ICombatFrame frame, ActionCatalogEntry entry) =>
        Ready(frame, entry) && (!FrameQuery.CannotHardcast(frame)
            || FrameQuery.Action(frame, entry.Key) is { CastTimeMs: 0 }
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    // 真机上由 GetAdjustedActionId 将基础技替换为均衡变招，离线模拟器则使用显式变招条目。
    internal static ResolverResult? CastEukrasianDosis(ICombatFrame frame, ActionTarget target, ulong? nativeTarget)
    {
        var baseState = FrameQuery.Action(frame, Dosis.Key);
        if (baseState is { ResolvedId: 24293u or 24308u or 24314u }
            && CanCast(frame, Dosis)
            && ActionReadyQuery.AcceptsNativeTarget(baseState, nativeTarget))
        {
            return IntentBuild.Gcd(Dosis.Key, target);
        }

        if (CanCast(frame, EukrasianDosis)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, EukrasianDosis.Key), nativeTarget))
        {
            return IntentBuild.Gcd(EukrasianDosis.Key, target);
        }

        return null;
    }

    internal static ResolverResult? CastEukrasianDyskrasia(ICombatFrame frame)
    {
        if (FrameQuery.Action(frame, Dyskrasia.Key) is { ResolvedId: 37032u } && CanCast(frame, Dyskrasia))
            return IntentBuild.Gcd(Dyskrasia.Key, ActionTarget.Self);
        if (CanCast(frame, EukrasianDyskrasia))
            return IntentBuild.Gcd(EukrasianDyskrasia.Key, ActionTarget.Self);
        return null;
    }

    internal static ResolverResult? CastEukrasianDiagnosis(ICombatFrame frame, ActionTarget target)
    {
        if (FrameQuery.Action(frame, Diagnosis.Key) is { ResolvedId: 24291u } && CanCast(frame, Diagnosis))
            return IntentBuild.Gcd(Diagnosis.Key, target);
        if (CanCast(frame, EukrasianDiagnosis))
            return IntentBuild.Gcd(EukrasianDiagnosis.Key, target);
        return null;
    }

    internal static ResolverResult? CastEukrasianPrognosis(ICombatFrame frame)
    {
        if (FrameQuery.Action(frame, Prognosis.Key) is { ResolvedId: 24292u or 37034u } && CanCast(frame, Prognosis))
            return IntentBuild.Gcd(Prognosis.Key, ActionTarget.Self);
        if (CanCast(frame, EukrasianPrognosis))
            return IntentBuild.Gcd(EukrasianPrognosis.Key, ActionTarget.Self);
        return null;
    }

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Sage, 1, 100, out level);
}
