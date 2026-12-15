using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlueMage.BlueMageActions;
using static AEAssist4.Jobs.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>
/// 青魔法师 1–80 级 PvE 纯优先级循环：动态识别已装载的 24 格青魔法，
/// 协调月之笛 15 秒爆发窗口、蛮神能力技、穿甲散弹四连、怒发冲冠快照 DoT、治疗驱散与时间轴前瞻。
/// </summary>
internal sealed class BlueMagePolicy(ICombatTimeline? timelineSource = null)
{
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeHoldBurstMs = 15_000;
    private const long DowntimeDumpMs = 4_500;
    internal const long BreathRefreshMs = 6_000;
    private const long SongOfTormentRefreshMs = 3_000;
    internal const long StatusLandGuardMs = 2_500;
    internal const long WaxingExitSafetyMs = 900;
    internal const long TargetExitSafetyMs = 200;
    private const float PreQueueMeleeRangeBufferYalms = 0.75f;

    private readonly AcrTimelineView _timeline = new();
    public BlueMageMitigation Mitigation { get; } = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _packMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    public void Reset()
    {
        _timeline.Reset();
        Mitigation.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMemo.Reset();
        _raidMemo.Reset();
    }

    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (!inCombat || !frame.AutoMitigationEnabled || frame.Player.IsDead == true
            || frame.Encounter.DutyState == DutyState.Complete || frame.Encounter.IsBetweenAreas == true)
            Mitigation.Reset();
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;
    }

    public ResolverResult Pull(ICombatFrame frame, ICallbackContext? context = null) =>
        PickPull(frame, context);

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context) =>
        Gcd(frame, context, out _);

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context, out string? matchedRuleId) =>
        TrySuggested(frame, context, ActionKind.Gcd, out var suggested, out matchedRuleId)
            ? suggested
            : PickGcd(frame, aimedAt: null, circleHits: null, forecast: false, context: context, out matchedRuleId);

    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext context) =>
        Ogcd(frame, context, out _);

    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext context, out string? matchedRuleId) =>
        TrySuggested(frame, context, ActionKind.Ogcd, out var suggested, out matchedRuleId)
            ? suggested
            : PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out matchedRuleId);

    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context = null) =>
        IdleOgcd(frame, context, out _);

    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context, out string? matchedRuleId)
    {
        var result = PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out matchedRuleId);
        if (result.Outcome == ResolverOutcome.Execute && result.Intent.AllowIdleOgcd)
            return result;

        matchedRuleId = null;
        return ResolverResult.NoDecision;
    }

    private bool TrySuggested(ICombatFrame frame, ICallbackContext context, ActionKind kind,
        out ResolverResult result, out string? matchedRuleId)
    {
        result = ResolverResult.NoDecision;
        matchedRuleId = null;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !BlueMageTargeting.CanAim(frame, candidate, advice.ActionKey))
        {
            return false;
        }

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, circleHits: null, forecast: false, context: context, out matchedRuleId)
            : PickOgcd(frame, candidate, circleHits: null, context: context, out matchedRuleId);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
        {
            matchedRuleId = null;
            return false;
        }

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false, ICallbackContext? context = null) =>
        PickGcd(frame, aimedAt, circleHits, forecast, context, out _);

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt,
        int? circleHits, bool forecast, ICallbackContext? context, out string? matchedRuleId)
    {
        matchedRuleId = null;
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryLevel(frame, out _))
            return ResolverResult.NoDecision;

        if (HasStatus(frame, WaningNocturneStatus) || HasStatus(frame, DiamondbackStatus))
            return ResolverResult.NoDecision;

        if (HasStatus(frame, PhantomFlurryStatus))
            return ResolverResult.NoDecision;

        // 穿甲散弹连击中且仍有剩余可用层数时，不提前切 GCD 打断连击。
        if (!forecast && HasStatus(frame, SurpanakhaFuryStatus) && IsReadyToChainSurpanakha(frame))
            return ResolverResult.NoDecision;

        var healEnabled = ReadBoolSetting(context, BlueMageSettings.Heal);
        var cleanseEnabled = ReadBoolSetting(context, BlueMageSettings.Cleanse);
        var moonFluteEnabled = ReadBoolSetting(context, BlueMageSettings.MoonFlute) && !frame.BurstDisabled;
        var finalStingEnabled = ReadBoolSetting(context, BlueMageSettings.FinalSting, fallback: false);
        var dungeonSaveBurst = ReadBoolSetting(context, BlueMageSettings.DungeonSaveBurst);

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
            return PickPrecombatGcd(frame, healEnabled, cleanseEnabled, out matchedRuleId);

        var waxingLeft = Remaining(frame, WaxingNocturneStatus);
        var shouldUseGobskin = !forecast && Mitigation.ShouldUseGobskin(frame);
        var hasTarget = TryAttackTarget(frame, aimedAt, out var target, out var native);

        var fightRemainingMs = 0L;
        var nextDowntimeInMs = 0L;
        var fightEnding = false;
        var downtimeImminent = false;
        var timelineBurstHold = false;
        var downtimeBurstHold = false;
        var gcdLeadMs = 0L;
        var targetAvailableMs = 0L;
        var swiftcastActive = false;
        var cannotHardcastWithoutSwiftcast = false;
        var aoe = false;
        var cleave2 = false;
        var holdBurst = false;
        var dotBlacklisted = false;
        var bristleActive = false;
        var bristlePending = false;
        var harmonizeActive = false;
        var harmonizePending = false;
        var tingleActive = false;
        var tinglePending = false;
        var canOpenMoonFlute = false;
        var needsBreath = false;
        var needsMortalFlame = false;
        var needsSongOfTorment = false;
        var tripleReadySoon = false;
        var moonFluteSoon = false;
        var reserveMpForRestore = false;

        if (hasTarget)
        {
            _timeline.Refresh(timelineSource);
            var nowMs = TimelineNowMs(frame);
            fightRemainingMs = _timeline.FightRemainingMs(nowMs);
            nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
            fightEnding = fightRemainingMs <= FightEndDumpMs;
            downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
            timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
            downtimeBurstHold = nextDowntimeInMs is > 0 and <= DowntimeHoldBurstMs;

            gcdLeadMs = forecast ? 0L : QueueLeadMs(frame, ActionKind.Gcd);
            targetAvailableMs = TargetAvailableRemainingMs(timelineSource?.Current, in target, nowMs, nextDowntimeInMs);
            swiftcastActive = HasStatus(frame, SwiftcastStatus);
            cannotHardcastWithoutSwiftcast = FrameQuery.CannotHardcast(frame) && !swiftcastActive;

            var hits = CircleHits(frame, in target, circleHits);
            aoe = hits >= 3;
            cleave2 = hits >= 2;
            var pack = MeasurePack(frame, in target);
            var saveBurstOnDyingTrash = dungeonSaveBurst && pack.IsDyingPack();
            var isUntimedDungeonBossFinish = dungeonSaveBurst
                && frame.Encounter.IsDungeon == true
                && !pack.IsDungeonTrash
                && target.IsDummy != true
                && fightRemainingMs == long.MaxValue
                && (FrameQuery.HpPercent(target) ?? 100) <= 5;
            holdBurst = saveBurstOnDyingTrash || isUntimedDungeonBossFinish;
            dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
            bristleActive = HasStatus(frame, BristleStatus);
            bristlePending = FrameQuery.RecentlyUsedAction(frame, Bristle.Key, StatusLandGuardMs);
            harmonizeActive = HasStatus(frame, HarmonizeStatus);
            harmonizePending = FrameQuery.RecentlyUsedAction(frame, Whistle.Key, StatusLandGuardMs);
            tingleActive = HasStatus(frame, TingleStatus);
            tinglePending = FrameQuery.RecentlyUsedAction(frame, Tingle.Key, StatusLandGuardMs);

            canOpenMoonFlute = moonFluteEnabled
                && waxingLeft == 0
                && !holdBurst
                && !FrameQuery.RecentlyUsedAction(frame, MoonFlute.Key, 5_000)
                && !timelineBurstHold
                && !downtimeBurstHold
                && fightRemainingMs > 18_000
                && HasMajorBurstReady(frame, in target, dotBlacklisted)
                && CanCastGcdAction(frame, MoonFlute, forecast, swiftcastActive, gcdLeadMs, waxingLeft, targetAvailableMs);

            var canApplyLongDot = !dotBlacklisted && !holdBurst && fightRemainingMs >= 18_000 && nextDowntimeInMs > 12_000;
            var breathRemainingMs = TargetStatusRemaining(frame, target.ObjectId, BreathOfMagicStatus);
            var breathNeedsForMoonFlute = canOpenMoonFlute
                && canApplyLongDot
                && IsTargetInSelfAoe(frame, in target, BreathOfMagicRadius)
                && IsSpellAvailable(frame, BreathOfMagic)
                && !FrameQuery.RecentlyUsedAction(frame, BreathOfMagic.Key, StatusLandGuardMs)
                && breathRemainingMs <= WaxingNocturneDurationMs + WaningNocturneDurationMs + gcdLeadMs;
            needsBreath = breathNeedsForMoonFlute || (canApplyLongDot
                && IsTargetInSelfAoe(frame, in target, BreathOfMagicRadius)
                && IsSpellAvailable(frame, BreathOfMagic)
                && !FrameQuery.RecentlyUsedAction(frame, BreathOfMagic.Key, StatusLandGuardMs)
                && breathRemainingMs <= BreathRefreshMs + gcdLeadMs);
            needsMortalFlame = canApplyLongDot
                && fightRemainingMs >= 24_000
                && IsSpellAvailable(frame, MortalFlame)
                && !FrameQuery.RecentlyUsedAction(frame, MortalFlame.Key, StatusLandGuardMs)
                && TargetStatusRemaining(frame, target.ObjectId, MortalFlameStatus) <= 0;
            var nightbloomImminent = IsSpellAvailable(frame, Nightbloom)
                && IsTargetInSelfAoe(frame, in target, NightbloomRadius)
                && CooldownRemaining(frame, Nightbloom) <= 6_000
                && !timelineBurstHold
                && !downtimeBurstHold;
            needsSongOfTorment = !dotBlacklisted
                && !holdBurst
                && !aoe
                && fightRemainingMs >= 15_000
                && nextDowntimeInMs > 10_000
                && !nightbloomImminent
                && IsSpellAvailable(frame, SongOfTorment)
                && !FrameQuery.RecentlyUsedAction(frame, SongOfTorment.Key, StatusLandGuardMs)
                && TargetStatusRemaining(frame, target.ObjectId, BleedingStatus) <= SongOfTormentRefreshMs + gcdLeadMs;

            tripleReadySoon = IsSpellAvailable(frame, TripleTrident)
                && CooldownRemaining(frame, TripleTrident) <= 5_000
                && IsTargetReachable(frame, TripleTrident, in target, MeleeRange, !forecast && gcdLeadMs > 0);
            moonFluteSoon = moonFluteEnabled && !holdBurst && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 18_000
                && IsSpellAvailable(frame, MoonFlute) && HasMajorBurstReadySoon(frame, in target, dotBlacklisted, 8_000);
            reserveMpForRestore = frame.Player.CurrentMp < 800
                && ((IsSpellAvailable(frame, MagicHammer) && CooldownRemaining(frame, MagicHammer) <= 6_000)
                    || (IsSpellAvailable(frame, CandyCane) && CooldownRemaining(frame, CandyCane) <= 6_000));
        }

        var ctx = new BlueMageGcdContext(
            frame,
            forecast,
            healEnabled,
            cleanseEnabled,
            moonFluteEnabled,
            finalStingEnabled,
            waxingLeft,
            shouldUseGobskin,
            hasTarget,
            in target,
            native,
            fightRemainingMs,
            nextDowntimeInMs,
            fightEnding,
            downtimeImminent,
            timelineBurstHold,
            downtimeBurstHold,
            gcdLeadMs,
            targetAvailableMs,
            swiftcastActive,
            cannotHardcastWithoutSwiftcast,
            aoe,
            cleave2,
            holdBurst,
            dotBlacklisted,
            bristleActive,
            bristlePending,
            harmonizeActive,
            harmonizePending,
            tingleActive,
            tinglePending,
            canOpenMoonFlute,
            needsBreath,
            needsMortalFlame,
            needsSongOfTorment,
            tripleReadySoon,
            moonFluteSoon,
            reserveMpForRestore);

        return BlueMageGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, ICallbackContext? context = null) =>
        PickOgcd(frame, aimedAt, circleHits, context, out _);

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt,
        int? circleHits, ICallbackContext? context, out string? matchedRuleId)
    {
        matchedRuleId = null;
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (HasStatus(frame, WaningNocturneStatus) || HasStatus(frame, DiamondbackStatus))
            return ResolverResult.NoDecision;

        var ogcdLeadMs = QueueLeadMs(frame, ActionKind.Ogcd);
        var waxingLeft = Remaining(frame, WaxingNocturneStatus);
        if (waxingLeft > 0 && waxingLeft <= ogcdLeadMs + WaxingExitSafetyMs)
            return ResolverResult.NoDecision;

        // 鬼宿脚引导中不提前打断；仅在最后 0.7 秒尝试收尾技（若已替换为终结技）。
        if (HasStatus(frame, PhantomFlurryStatus))
        {
            var remaining = Remaining(frame, PhantomFlurryStatus);
            if (remaining is > 0 and <= 700
                && FrameQuery.Action(frame, PhantomFlurry.Key) is
                {
                    Availability: Availability.Available,
                    IsUnlocked: true,
                    IsUsable: true,
                    ResolvedId: { } resolvedId
                }
                && resolvedId != PhantomFlurry.CanonicalId
                && !frame.AoeDisabled)
            {
                matchedRuleId = "blu.ogcd.phantom-flurry-finish";
                return IntentBuild.Ogcd(PhantomFlurry.Key, target: ActionTarget.Self);
            }

            return ResolverResult.NoDecision;
        }

        var healEnabled = ReadBoolSetting(context, BlueMageSettings.Heal);
        var hasTarget = TryAttackTarget(frame, aimedAt, out var target, out var native);
        var canRunSurpanakhaChain = hasTarget
            && !(waxingLeft == 0 && FrameQuery.RecentlyUsedAction(frame, MoonFlute.Key, 3_000));

        var canRunCombatOgcd = false;
        var fightRemainingMs = 0L;
        var nextDowntimeInMs = 0L;
        var fightEnding = false;
        var downtimeImminent = false;
        var timelineBurstHold = false;
        var downtimeBurstHold = false;
        var holdBurst = false;
        var dotBlacklisted = false;
        var moonFluteAvailable = false;
        var holdForMoonFlute = false;
        var spendMajorBurst = false;
        var aoeEnabled = !frame.AoeDisabled;

        if (canRunSurpanakhaChain)
        {
            _timeline.Refresh(timelineSource);
            var nowMs = TimelineNowMs(frame);
            fightRemainingMs = _timeline.FightRemainingMs(nowMs);
            nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
            var targetAvailableMs = TargetAvailableRemainingMs(timelineSource?.Current, in target, nowMs, nextDowntimeInMs);
            if (targetAvailableMs > ogcdLeadMs + TargetExitSafetyMs)
            {
                canRunCombatOgcd = true;
                fightEnding = fightRemainingMs <= FightEndDumpMs;
                downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
                timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
                downtimeBurstHold = nextDowntimeInMs is > 0 and <= DowntimeHoldBurstMs;
                var moonFluteEnabled = ReadBoolSetting(context, BlueMageSettings.MoonFlute) && !frame.BurstDisabled;
                var dungeonSaveBurst = ReadBoolSetting(context, BlueMageSettings.DungeonSaveBurst);
                var pack = MeasurePack(frame, in target);
                var saveBurstOnDyingTrash = dungeonSaveBurst && pack.IsDyingPack();
                var isUntimedDungeonBossFinish = dungeonSaveBurst
                    && frame.Encounter.IsDungeon == true
                    && !pack.IsDungeonTrash
                    && target.IsDummy != true
                    && fightRemainingMs == long.MaxValue
                    && (FrameQuery.HpPercent(target) ?? 100) <= 5;
                holdBurst = saveBurstOnDyingTrash || isUntimedDungeonBossFinish;

                dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
                moonFluteAvailable = moonFluteEnabled && IsSpellAvailable(frame, MoonFlute);
                holdForMoonFlute = moonFluteAvailable
                    && waxingLeft == 0
                    && !holdBurst
                    && !fightEnding
                    && !downtimeImminent
                    && !timelineBurstHold
                    && !downtimeBurstHold
                    && fightRemainingMs > 18_000
                    && HasMajorBurstReadySoon(frame, in target, dotBlacklisted, 6_000);

                var raidBuffLeft = FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, target.ObjectId, excludePlayerSource: true);
                spendMajorBurst = waxingLeft > 0
                    || !moonFluteAvailable
                    || fightEnding
                    || (raidBuffLeft > 0 && !holdForMoonFlute);
            }
        }

        var ctx = new BlueMageOgcdContext(
            this,
            frame,
            context,
            level,
            circleHits,
            healEnabled,
            waxingLeft,
            canRunSurpanakhaChain,
            canRunCombatOgcd,
            in target,
            native,
            fightRemainingMs,
            nextDowntimeInMs,
            fightEnding,
            downtimeImminent,
            timelineBurstHold,
            downtimeBurstHold,
            holdBurst,
            dotBlacklisted,
            moonFluteAvailable,
            holdForMoonFlute,
            spendMajorBurst,
            aoeEnabled);

        return BlueMageOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private static ResolverResult PickPull(ICombatFrame frame, ICallbackContext? context)
    {
        if (!frame.ExecutionWindow.CanSubmitGcd
            || !TryLevel(frame, out _)
            || frame.Encounter.InCombat == true
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.Player.IsDead == true
            || frame.Encounter.IsBetweenAreas == true
            || frame.Encounter.DutyState == DutyState.Complete)
        {
            return ResolverResult.NoDecision;
        }

        var healEnabled = ReadBoolSetting(context, BlueMageSettings.Heal);
        var cleanseEnabled = ReadBoolSetting(context, BlueMageSettings.Cleanse);
        return PickPrecombatGcd(frame, healEnabled, cleanseEnabled, out _);
    }

    private static ResolverResult PickPrecombatGcd(ICombatFrame frame, bool healEnabled, bool cleanseEnabled, out string? matchedRuleId)
    {
        matchedRuleId = null;
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.Player.IsDead == true
            || frame.Encounter.IsBetweenAreas == true
            || frame.Encounter.DutyState == DutyState.Complete)
            return ResolverResult.NoDecision;

        if (cleanseEnabled && BlueMageHealing.SelectCleanse(frame) is { } cleanse)
        {
            matchedRuleId = "blu.gcd.cleanse";
            return cleanse;
        }

        if (healEnabled && BlueMageHealing.SelectRaiseGcd(frame) is { } raise)
        {
            matchedRuleId = "blu.gcd.raise";
            return raise;
        }

        // 脱战时若尚未模仿进攻职能且队友中有可模仿目标，自动复制进攻以太。
        if (!HasStatus(frame, MimicryDpsStatus)
            && !HasStatus(frame, MimicryHealerStatus)
            && !HasStatus(frame, MimicryTankStatus)
            && !FrameQuery.CannotHardcast(frame)
            && Ready(frame, AethericMimicry))
        {
            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId != 0
                    && member.ObjectId != frame.Player.ObjectId
                    && member.IsDead != true
                    && member.IsTargetable == true
                    && member.Role is JobRole.MeleeDps or JobRole.RangedDps or JobRole.MagicDps
                    && TargetQuery.CanReach(frame, AethericMimicry.Key, member.ObjectId,
                        FrameQuery.HitboxDistanceYalms(frame.Player, member) is <= AttackRange))
                {
                    matchedRuleId = "blu.gcd.aetheric-mimicry";
                    return IntentBuild.Gcd(AethericMimicry.Key, ActionTarget.ForObjectId(member.ObjectId));
                }
            }
        }

        return ResolverResult.NoDecision;
    }

    private static bool CanCastGcdAction(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        bool forecast,
        bool swiftcastActive,
        long gcdLeadMs,
        long waxingLeft,
        long targetAvailableMs)
    {
        if (!Ready(frame, in action, null, forecast) || !CanCastWithMovement(frame, in action))
            return false;
        if (forecast)
            return true;

        var castMs = swiftcastActive ? 0L : Math.Max(0L, FrameQuery.Action(frame, action.Key)?.CastTimeMs ?? 0L);
        var commitMs = gcdLeadMs + castMs;
        if (waxingLeft > 0 && waxingLeft <= commitMs + WaxingExitSafetyMs)
            return false;

        return targetAvailableMs > commitMs + TargetExitSafetyMs;
    }

    internal static bool HasMajorBurstReady(ICombatFrame frame, in EntitySnapshot target, bool dotBlacklisted)
    {
        if (HasMajorBurstReadySoon(frame, in target, dotBlacklisted, 3_500))
            return true;

        // 仅装备了小爆发技能（如地火/轰雷/渔叉/穿甲）时也支持开启月之笛。
        var hasAnyMajor120Slotted = (!dotBlacklisted && IsSpellAvailable(frame, Nightbloom))
            || IsSpellAvailable(frame, BothEnds)
            || IsSpellAvailable(frame, SeaShanty)
            || IsSpellAvailable(frame, BeingMortal)
            || IsSpellAvailable(frame, PhantomFlurry);
        if (!hasAnyMajor120Slotted)
        {
            var native = target.IsHostile == true ? (ulong?)null : target.ObjectId;
            return (Ready(frame, Surpanakha) && IsTargetInSelfAoe(frame, in target, SurpanakhaRadius)
                    && (FrameQuery.Action(frame, Surpanakha.Key)?.CurrentCharges ?? 0) >= 2)
                || (Ready(frame, TripleTrident, native) && IsTargetReachable(frame, TripleTrident, in target, MeleeRange))
                || (Ready(frame, ShockStrike, native) && IsTargetReachable(frame, ShockStrike, in target, AttackRange))
                || (Ready(frame, MatraMagic, native) && IsTargetReachable(frame, MatraMagic, in target, AttackRange));
        }

        return false;
    }

    internal static bool HasMajorBurstReadySoon(ICombatFrame frame, in EntitySnapshot target, bool dotBlacklisted, long withinMs) =>
        (!dotBlacklisted && InRangeAndReadySoon(frame, in target, Nightbloom, NightbloomRadius, withinMs))
        || InRangeAndReadySoon(frame, in target, BothEnds, BothEndsRadius, withinMs)
        || InRangeAndReadySoon(frame, in target, SeaShanty, SeaShantyRadius, withinMs)
        || InRangeAndReadySoon(frame, in target, BeingMortal, BeingMortalRadius, withinMs)
        || InRangeAndReadySoon(frame, in target, PhantomFlurry, PhantomFlurryRadius, withinMs);

    private static bool InRangeAndReadySoon(ICombatFrame frame, in EntitySnapshot target, in ActionCatalogEntry action,
        float radius, long withinMs) =>
        IsTargetInSelfAoe(frame, in target, radius) && IsSpellAvailable(frame, in action)
        && (Ready(frame, in action) || CooldownRemaining(frame, in action) is > 0 and var cd && cd <= withinMs);

    private static bool IsReadyToChainSurpanakha(ICombatFrame frame) =>
        !frame.AoeDisabled
        && FrameQuery.Action(frame, Surpanakha.Key) is { IsUnlocked: true, CurrentCharges: > 0, CooldownRemainingMs: <= 600 };

    internal static bool HasAnyDeepFreeze(ICombatFrame frame)
    {
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsHostile != true || entity.IsDead == true || entity.IsTargetable != true || entity.IsDummy == true)
                continue;
            if (FrameQuery.HitboxDistanceYalms(frame.Player, entity) is not <= UltravibrationRadius)
                continue;
            if (FrameQuery.Status(frame, entity.ObjectId, DeepFreezeStatus) is not null)
                return true;
        }

        return false;
    }

    private long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);
        return _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
    }

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;
        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= 35_000 && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        SettingQuery.ReadBoolOrDefault(context, key, fallback);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.BlueMage, MinLevel, MaxLevel, out level);

    internal static bool IsSpellAvailable(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: { } actual }
        && (!frame.AoeDisabled || !action.HasOffensiveAoe(actual));

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && (action.RequiresReplacementResolution || current == action.CanonicalId)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
        {
            return true;
        }

        return forecast
            && ActionReadyQuery.TryReadyByResolved(state, action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && (action.RequiresReplacementResolution || future == action.CanonicalId);
    }

    private DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        return FrameMemo.GetDungeonPack(ref _packMemo, frame, in target);
    }

    internal static bool CanCastWithMovement(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!FrameQuery.CannotHardcast(frame) || HasStatus(frame, SwiftcastStatus))
            return true;
        return (FrameQuery.Action(frame, action.Key)?.CastTimeMs ?? 0) <= 0;
    }

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, BlazeRadius);

    internal static bool IsTargetReachable(ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target,
        float maxRange, bool preQueuing = false)
    {
        var applyPreQueueMargin = preQueuing && frame.Player.IsMoving == true && maxRange <= MeleeRange;
        if (!applyPreQueueMargin)
            return TargetQuery.CanReach(frame, action.Key, in target, maxRange);

        if (!TargetQuery.IsReachableOrUnknown(frame, action.Key, target.ObjectId))
            return false;

        var effectiveRange = MathF.Max(0.5f, maxRange - PreQueueMeleeRangeBufferYalms);
        return FrameQuery.HitboxDistanceYalms(frame.Player, target) is { } d && d <= effectiveRange;
    }

    private static long QueueLeadMs(ICombatFrame frame, ActionKind kind)
    {
        var animLead = Math.Max(0L, frame.ExecutionWindow.AnimationLockRemainingMs ?? 0L);
        var castLead = frame.Player.IsCasting == true ? Math.Max(0L, frame.Player.CastRemainingMs ?? 0L) : 0L;
        var gcdLead = kind == ActionKind.Gcd ? Math.Max(0L, frame.ExecutionWindow.GcdRemainingMs ?? 0L) : 0L;
        return Math.Max(gcdLead, Math.Max(animLead, castLead));
    }

    private static long TargetAvailableRemainingMs(TimelineSchedule? schedule, in EntitySnapshot target, long nowMs, long nextDowntimeInMs)
    {
        var remaining = nextDowntimeInMs;
        if (schedule?.Targets is not { Count: > 0 } targets)
            return remaining;

        for (var i = 0; i < targets.Count; i++)
        {
            var entry = targets[i];
            var matched = entry.ObjectId != 0 ? entry.ObjectId == target.ObjectId : entry.DataId == target.DataId;
            if (!matched)
                continue;

            if (entry.DespawnMs is { } despawn)
                remaining = Math.Min(remaining, Math.Max(0L, despawn - nowMs));

            var intervals = entry.Targetable;
            if (intervals.Count > 0)
            {
                var windowEnd = 0L;
                for (var j = 0; j < intervals.Count; j++)
                {
                    var interval = intervals[j];
                    if (nowMs >= interval.StartMs && nowMs < interval.EndMs)
                    {
                        windowEnd = interval.EndMs - nowMs;
                        break;
                    }
                }

                remaining = Math.Min(remaining, windowEnd);
            }
        }

        return remaining;
    }

    internal static bool IsTargetInSelfAoe(ICombatFrame frame, in EntitySnapshot target, float radius)
    {
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } targetPos)
            return false;
        return new AoeCircle(origin, radius).Contains(target)
            || Vector3.Distance(origin, targetPos) <= radius;
    }

    internal static long CooldownRemaining(ICombatFrame frame, in ActionCatalogEntry action) =>
        Math.Max(0, FrameQuery.Action(frame, action.Key)?.CooldownRemainingMs ?? long.MaxValue);

    internal static bool WillCap(ICombatFrame frame, in ActionCatalogEntry action, long withinMs) =>
        FrameQuery.Action(frame, action.Key) is { CurrentCharges: { } current, MaximumCharges: { } maximum, NextChargeRemainingMs: var nextMs }
        && (current >= maximum || (current == maximum - 1 && nextMs <= withinMs));

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    internal static long TargetStatusRemaining(ICombatFrame frame, ulong targetObjectId, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, targetObjectId, statusId) ?? 0;
}
