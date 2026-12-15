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
    private readonly HealerPartySnapshot _party = new(HealRange);
    private long _lastObservedSampledAtMs = NeverMs;
    private long _combatStartSampledAtMs = NeverMs;
    private string? _lastSubRuleId;

    public WhiteMageHealing Healing { get; } = new();

    public WhiteMagePolicy(ICombatTimeline? timelineSource = null)
    {
        _timelineSource = timelineSource;
        _timeline.Refresh(_timelineSource);
    }

    public void Reset()
    {
        Healing.Reset();
        _party.Invalidate();
        _timeline.Reset();
        _timeline.Refresh(_timelineSource);
        _lastObservedSampledAtMs = NeverMs;
        _combatStartSampledAtMs = NeverMs;
        _lastSubRuleId = null;
    }

    internal void SetSubRuleId(string? ruleId) => _lastSubRuleId = ruleId;

    public void ObserveFrame(ICombatFrame frame)
    {
        var sampledAtMs = frame.Header.SampledAtMs;
        if (_lastObservedSampledAtMs == sampledAtMs)
            return;

        _lastObservedSampledAtMs = sampledAtMs;
        _timeline.Refresh(_timelineSource);
        if (frame.Encounter.InCombat == true)
        {
            Healing.StackPlenary.Observe(frame);
            if (_combatStartSampledAtMs == NeverMs)
                _combatStartSampledAtMs = sampledAtMs;
        }
        else
        {
            Healing.Reset();
            _combatStartSampledAtMs = NeverMs;
        }
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context, out string? ruleId)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
        {
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        _party.Refresh(frame);
        var heal = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.Heal, true);
        var delayCaress = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.DelayCaress, false);
        var esuna = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.Esuna, true);
        var movingLily = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.MovingLily, true);
        var dungeonSaveBurst = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.DungeonSaveBurst, true);
        var lilies = frame.JobGauge?.WhiteMage;
        var timelineNowMs = GetTimelineNowMs(frame);
        // 关闭移动蓝花后，移动时仅满蓝花可用于攒血百合。输出侧仍检查血百合是否已满。
        var allowLilyForDamage = !(heal && Healing.StackPlenary.Active)
            && (!FrameQuery.CannotHardcast(frame) || lilies is { Lily: >= LilyCap } || movingLily);

        var ctx = new WhiteMageContext(
            this,
            frame,
            level,
            _party,
            lilies,
            _timeline,
            timelineNowMs,
            heal,
            delayCaress,
            esuna,
            allowLilyForDamage,
            dungeonSaveBurst);

        _lastSubRuleId = null;
        var result = WhiteMageGcdRules.Evaluate(in ctx, out var matchedRuleId);
        ruleId = _lastSubRuleId ?? matchedRuleId;
        _lastSubRuleId = null;
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, out string? ruleId)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
        {
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        _party.Refresh(frame);
        var timelineNowMs = GetTimelineNowMs(frame);
        var heal = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.Heal, true);
        var delayCaress = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.DelayCaress, false);
        var dungeonSaveBurst = SettingQuery.ReadBoolOrDefault(context, WhiteMageSettings.DungeonSaveBurst, true);

        var ctx = new WhiteMageContext(
            this,
            frame,
            level,
            _party,
            frame.JobGauge?.WhiteMage,
            _timeline,
            timelineNowMs,
            heal,
            delayCaress,
            esuna: false,
            allowLilyForDamage: false,
            dungeonSaveBurst);

        _lastSubRuleId = null;
        var result = WhiteMageOgcdRules.Evaluate(in ctx, out var matchedRuleId);
        ruleId = _lastSubRuleId ?? matchedRuleId;
        _lastSubRuleId = null;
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
        Ready(frame, entry) && (!FrameQuery.CannotHardcast(frame)
            || FrameQuery.Action(frame, entry.Key) is { CastTimeMs: 0 }
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.WhiteMage, 1, 100, out level);
}
