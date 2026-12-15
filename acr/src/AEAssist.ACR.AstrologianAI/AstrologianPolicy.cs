using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>先裁决治疗、驱散与减伤，再将空余 GCD 与能力技窗口交给输出及发卡策略（零分配）。</summary>
internal sealed class AstrologianPolicy
{
    private const long TrashStandstillMs = 1_500;
    private const long TrashDungeonSettledMs = 1_000;
    private const long NeverMs = long.MinValue;
    private readonly ICombatTimeline? _timelineSource;
    private readonly AcrTimelineView _timeline = new();
    private readonly HealerPartySnapshot _party = new(HealRange);
    private long _lastObservedSampledAtMs = NeverMs;
    private long? _stationarySinceMs;
    private long _combatStartSampledAtMs = NeverMs;
    private string? _lastSubRuleId;

    public AstrologianPolicy(ICombatTimeline? timelineSource = null)
    {
        _timelineSource = timelineSource;
        _timeline.Refresh(_timelineSource);
    }

    // 真机 1224 和 1248 各 10 秒。只有实测到长于 10 秒的连续状态时，才兼容模拟器的单段 20 秒计时。
    private bool _combinedStarTimer;
    private long? _giantRemainingMs;

    private bool WaitOnTrash => _stationarySinceMs is not { } since || _lastObservedSampledAtMs - since < TrashStandstillMs;

    private AstrologianStar Star(ICombatFrame frame, ICallbackContext context, MotionStateTracker? motion) =>
        new(
            SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.DivinationStar, false),
            _giantRemainingMs,
            ShouldWaitOnTrash(frame, motion));

    private bool ShouldWaitOnTrash(ICombatFrame frame, MotionStateTracker? motion)
    {
        if (frame.Encounter.IsHighEndDuty == true || frame.Encounter.InBossBattle == true)
            return false;

        if (WaitOnTrash)
            return true;

        return motion is not null
            && TargetQuery.TryAttackTarget(frame, out var target, out _, HealRange)
            && DungeonTrashQuery.IsDungeonTrash(frame, in target)
            && !motion.IsSettled(frame, TrashDungeonSettledMs);
    }

    public NamedCommandResult PlaceOrDetonateStar(ICombatFrame frame, INamedCommandContext context)
    {
        ObserveFrame(frame);
        return AstrologianCommands.MitPartyEarthlyStar(frame, context, waitOnTrash: false);
    }

    public ResolverResult Countdown(ICombatFrame frame, IResolverContext context)
    {
        var countdown = frame.Encounter.CountdownRemainingMs ?? frame.ExecutionWindow.PrePullOpenMs ?? 0;
        if (countdown is <= 0 or > 10_000 || frame.Encounter.InCombat == true
            || !SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.DivinationStar, false))
            return ResolverResult.NoDecision;

        ObserveFrame(frame);
        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.AstrologianCollectiveUnconsciousStatus) is { } channelHold)
            return channelHold;

        var cooldown = FrameQuery.Action(frame, Divination.Key)?.CooldownRemainingMs ?? 0;
        return AstrologianStar.Preplace(frame, _timeline, 0, Math.Max(AstrologianDamage.OpenerDivinationMs, cooldown - countdown), countdown)
            ?? ResolverResult.NoDecision;
    }

    public void Reset()
    {
        _stationarySinceMs = null;
        _combinedStarTimer = false;
        _giantRemainingMs = null;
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

        // 只跟踪玩家自身，切换目标不影响计时。移动、死亡或无法确认静止时重新计时。
        if (frame.Player.IsMoving != false || frame.Player.IsDead == true)
            _stationarySinceMs = null;
        else if (_stationarySinceMs is null || sampledAtMs < _lastObservedSampledAtMs)
            _stationarySinceMs = sampledAtMs;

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

        var earthly = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, EarthlyDominanceStatus);
        _combinedStarTimer = earthly > EarthlyDominanceDurationMs || (_combinedStarTimer && earthly > 0);
        _giantRemainingMs = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GiantDominanceStatus)
            ?? (_combinedStarTimer && earthly <= GiantDominanceDurationMs ? earthly : null);
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context, MotionStateTracker? motion, out string? ruleId)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
        {
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        _party.Refresh(frame);
        var star = Star(frame, context, motion);
        var heal = SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.Heal, true);
        var esuna = SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.Esuna, true);
        var saveDungeonBurst = SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.DungeonSaveBurst, true);
        var holdDungeonBurst = IsDyingDungeonPack(frame, saveDungeonBurst);
        var timelineNowMs = GetTimelineNowMs(frame);

        var ctx = new AstrologianContext(
            this,
            frame,
            level,
            _party,
            star,
            _timeline,
            timelineNowMs,
            heal,
            esuna,
            saveDungeonBurst,
            holdDungeonBurst);

        _lastSubRuleId = null;
        var result = AstrologianGcdRules.Evaluate(in ctx, out var matchedRuleId);
        ruleId = _lastSubRuleId ?? matchedRuleId;
        _lastSubRuleId = null;
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, MotionStateTracker? motion, out string? ruleId)
    {
        ObserveFrame(frame);
        if (!TryLevel(frame, out var level))
        {
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        _party.Refresh(frame);
        var timelineNowMs = GetTimelineNowMs(frame);
        var star = Star(frame, context, motion);
        var heal = SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.Heal, true);
        var saveDungeonBurst = SettingQuery.ReadBoolOrDefault(context, AstrologianSettings.DungeonSaveBurst, true);
        var holdDungeonBurst = IsDyingDungeonPack(frame, saveDungeonBurst);

        var ctx = new AstrologianContext(
            this,
            frame,
            level,
            _party,
            star,
            _timeline,
            timelineNowMs,
            heal,
            esuna: false,
            saveDungeonBurst,
            holdDungeonBurst);

        _lastSubRuleId = null;
        var result = AstrologianOgcdRules.Evaluate(in ctx, out var matchedRuleId);
        ruleId = _lastSubRuleId ?? matchedRuleId;
        _lastSubRuleId = null;
        return result;
    }

    private static bool IsDyingDungeonPack(ICombatFrame frame, bool saveDungeonBurst) =>
        saveDungeonBurst
        && TargetQuery.TryAttackTarget(frame, out var target, out _, HealRange)
        && DungeonTrashQuery.Measure(frame, in target).IsDyingPack();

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
            || HasStatus(frame, frame.Player.ObjectId, LightspeedStatus)
            || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus));

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Astrologian, 1, 100, out level);
}
