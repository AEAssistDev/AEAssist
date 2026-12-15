using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Monk;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>按身形、功力、斗气、震脚必杀技、团辅与时间轴前瞻管理武僧跨帧状态与纯优先级调度。</summary>
internal sealed class MonkPolicy(ICombatTimeline? timelineSource = null)
{
    private enum BlitzTargetKind : byte
    {
        None = 0,
        Lunar = 1,
        Solar = 2,
        Phantom = 3,
        Celestial = 4
    }

    private const long ProcMarginMs = 250;
    private const long PullLeadMs = 500;
    private const long OpenerBurstDelayMs = 4_800;
    private const long TimelineBurstHoldLimitMs = 25_000;
    private const long RiddleOfWindAlignHorizonMs = 6_000;
    private const long FightEndDumpGcds = 4;
    private const long DowntimeDumpGcds = 2;
    private const long PerfectBalanceProtectGraceMs = 1_000;
    private const long ChakraBurstYieldHorizonMs = 1_000;
    private const byte ChakraHardOvercapThreshold = 9;
    private const int BloodbathHpPercent = 60;
    private const int EarthsReplyHpPercent = 80;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 5_000,
        ExcludePlayerSource: true,
        CarryHorizonMs: 15_000);

    private readonly AcrTimelineView _timeline = new();
    private bool _hasObservedSession;
    private uint _territoryId;
    private ulong _runtimeSessionId;
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private bool _lunarOpen;
    private bool _solarOpen;
    private MonkNadi _prevNadi;
    private BlitzTargetKind _pendingBlitzKind;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _trashMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    public void Reset()
    {
        _timeline.Reset();
        _hasObservedSession = false;
        _territoryId = 0;
        _runtimeSessionId = 0;
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _lunarOpen = false;
        _solarOpen = false;
        _prevNadi = MonkNadi.None;
        _pendingBlitzKind = BlitzTargetKind.None;
        _trashMemo.Reset();
        _raidMemo.Reset();
    }

    public void Observe(ICombatFrame frame)
    {
        if (_hasObservedSession
            && (frame.Header.TerritoryId != _territoryId || frame.Header.RuntimeSessionId != _runtimeSessionId))
        {
            Reset();
        }

        _hasObservedSession = true;
        _territoryId = frame.Header.TerritoryId;
        _runtimeSessionId = frame.Header.RuntimeSessionId;
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        if (frame.JobGauge?.Monk is { } gauge)
            UpdateNadiTracking(frame, in gauge);
    }

    public ResolverResult Pull(ICombatFrame frame, ICallbackContext? context)
    {
        if (!TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat == true
            || frame.Encounter.DutyState == DutyState.Complete
            || frame.Encounter.IsBetweenAreas == true)
            return ResolverResult.NoDecision;

        var prePullMs = frame.ExecutionWindow.PrePullOpenMs ?? frame.Encounter.CountdownRemainingMs;
        var target = AttackTarget(frame);

        if (prePullMs is > 0 and <= PullLeadMs
            && SettingQuery.ReadBoolOrDefault(context, MonkSettings.CountdownPull, false)
            && target is ({ IsBoss: true } or { IsDummy: true }))
        {
            var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target.Value);
            var hostile = ActionTarget.ForObjectId(target.Value.ObjectId);
            var opener = level >= DragonKickLevel && gauge.OpoOpoFury == 0 ? DragonKick : Bootshine;
            if (ReadyOnTarget(frame, opener, target, distance is <= MeleeRange))
                return IntentBuild.Gcd(opener.Key, hostile, prePull: true);

            var holdThunderclapMoving = SettingQuery.ReadBoolOrDefault(context, MonkSettings.HoldThunderclapWhileMoving, true);
            if (level >= ThunderclapLevel
                && (!holdThunderclapMoving || frame.Player.IsMoving != true)
                && frame.WorldHints.IsDashSafe != false
                && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
                && distance is > MeleeRange and <= ThunderclapRange
                && ReadyOnTarget(frame, Thunderclap, target, distance is <= ThunderclapRange))
            {
                return IntentBuild.Ogcd(Thunderclap.Key, target: hostile) with
                {
                    Intent = IntentBuild.Ogcd(Thunderclap.Key, target: hostile).Intent with { PrePull = true }
                };
            }

            return ResolverResult.NoDecision;
        }

        if (SettingQuery.ReadBoolOrDefault(context, MonkSettings.AutoMeditation, true)
            && level >= SteelPeakLevel
            && gauge.Chakra < ChakraCap
            && Ready(frame, SteeledMeditation))
        {
            return IntentBuild.Gcd(SteeledMeditation.Key, ActionTarget.Self, prePull: true);
        }

        if (SettingQuery.ReadBoolOrDefault(context, MonkSettings.AutoFormShift, true)
            && level >= FormShiftLevel
            && ReadPerfectBalanceStacks(frame) == 0
            && CountBeastChakras(in gauge) < BeastChakraCount
            && gauge.BlitzRemainingMs <= 0
            && !HasStatus(frame, FormlessFistStatus)
            && (prePullMs is > PullLeadMs and <= 15_000
                || (prePullMs is not (> 0 and <= PullLeadMs)
                    && (target is { IsDummy: true } || frame.Encounter.IsDungeon == true)))
            && Ready(frame, FormShift))
        {
            return IntentBuild.Gcd(FormShift.Key, ActionTarget.Self, prePull: true);
        }

        return ResolverResult.NoDecision;
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext context) =>
        PickGcd(frame, context, forecast: false, out _);

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext context, out string? matchedRuleId) =>
        PickGcd(frame, context, forecast: false, out matchedRuleId);

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context) =>
        PickOgcd(frame, context, out _);

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, out string? matchedRuleId) =>
        PickOgcd(frame, context, out matchedRuleId);

    internal byte EvaluateDesiredPositional(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        var predicted = PickGcd(frame, context, forecast: true, out _);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, ICallbackContext? context, bool forecast, out string? matchedRuleId)
    {
        if (!TryState(frame, out var level, out var gauge))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var target = AttackTarget(frame);
        var inCountdown = TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.ExecutionWindow.PrePullOpenMs is > 0
            || frame.Encounter.CountdownRemainingMs is > 0;
        var targetEngagedOutsideCountdown = !inCountdown
            && (target is { InCombat: true } || FrameQuery.IsCurrentTargetInCombat(frame));
        if (frame.Encounter.InCombat != true && (inCountdown || (!frame.IsProactiveAttack && !targetEngagedOutsideCountdown)))
        {
            if (forecast)
            {
                matchedRuleId = null;
                return ResolverResult.NoDecision;
            }

            var pullResult = Pull(frame, context);
            matchedRuleId = pullResult.Outcome == ResolverOutcome.NoDecision ? null : "mnk.gcd.pull";
            return pullResult;
        }

        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var meleeReachable = CanReach(frame, Bootshine, target, withinMeleeRange);
        var nativeMeleeBlocked = withinMeleeRange
            && target is { } meleeTarget
            && frame.IsActionTargetReachable(Bootshine.Key, meleeTarget.ObjectId) == false;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = NearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var queueLeadMs = QueueLeadMs(frame, ActionKind.Gcd);
        var fightRemainingMs = _timeline.FightRemainingMs(timelineNowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(timelineNowMs);
        var isDowntimeNow = _timeline.IsDowntimeAt(timelineNowMs)
            || (queueLeadMs > 0 && downtimeInMs <= queueLeadMs);
        if (queueLeadMs > 0
            && target is { } preQueuedEnemy
            && TargetAvailableRemainingMs(preQueuedEnemy, timelineNowMs) <= queueLeadMs)
        {
            target = null;
            distance = null;
            withinMeleeRange = false;
            meleeReachable = false;
            nativeMeleeBlocked = false;
            hostile = default;
        }

        var fightEnding = fightRemainingMs <= FightEndDumpGcds * gcdMs;
        var finalGcdBeforeEndOrDowntime = fightRemainingMs <= gcdMs + ProcMarginMs
            || (downtimeInMs is > 0 && downtimeInMs <= gcdMs + ProcMarginMs);

        // 停手/无可攻击目标时使用斗气或演武蓄力
        if (isDowntimeNow || (target is null && hits == 0))
        {
            var downtimeResult = PickDowntimeGcd(frame, context, level, in gauge);
            matchedRuleId = downtimeResult.Outcome == ResolverOutcome.NoDecision ? null : "mnk.gcd.downtime-prep";
            return downtimeResult;
        }

        var firesReplyLeft = Remaining(frame, FiresRuminationStatus);
        var windsReplyLeft = Remaining(frame, WindsRuminationStatus);
        var dumpSoon = fightEnding || (downtimeInMs is > 0 && downtimeInMs <= DowntimeDumpGcds * gcdMs);
        var pbStacks = ReadPerfectBalanceStacks(frame);
        var pbGraceActive = CountBeastChakras(in gauge) < BeastChakraCount && IsPerfectBalanceRecentlyUsed(frame);
        var blitzPending = gauge.BlitzRemainingMs > 0 && !frame.AoeDisabled;
        var protectPerfectBalance = meleeReachable
            && !dumpSoon
            && (pbStacks > 0 || pbGraceActive || blitzPending);

        var areaOnly = hits > 0 && !meleeReachable && !nativeMeleeBlocked;
        var useAoeCombo = hits >= 3 || areaOnly;
        // 满级三目标仅魔猿用群攻，盗龙与猛豹仍按功力循环。近战够不到时保留群攻兜底。
        var useAoeFinishers = areaOnly || hits >= (level >= MeleeMasteryIILevel ? 4 : 3);
        var hasFormless = HasStatus(frame, FormlessFistStatus);
        var rofCd = FrameQuery.Action(frame, RiddleOfFire.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var holdWindsForRof = !frame.BurstDisabled
            && level >= RiddleOfFireLevel
            && !HasStatus(frame, RiddleOfFireStatus)
            && rofCd is > 0 and <= 10_000
            && windsReplyLeft > rofCd + gcdMs + ProcMarginMs
            && fightRemainingMs > rofCd + 2 * gcdMs
            && downtimeInMs > rofCd + 2 * gcdMs;

        var ctx = new MonkGcdContext(
            this,
            frame,
            context,
            level,
            in gauge,
            target,
            hostile,
            distance,
            withinMeleeRange,
            meleeReachable,
            nativeMeleeBlocked,
            hits,
            gcdMs,
            fightRemainingMs,
            downtimeInMs,
            fightEnding,
            finalGcdBeforeEndOrDowntime,
            firesReplyLeft,
            windsReplyLeft,
            dumpSoon,
            pbStacks,
            protectPerfectBalance,
            hasFormless,
            areaOnly,
            useAoeCombo,
            useAoeFinishers,
            holdWindsForRof,
            forecast);

        return MonkGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private ResolverResult PickOgcd(ICombatFrame frame, IResolverContext context, out string? matchedRuleId)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        // 1. 自保与金刚周天
        if (PickPersonalDefense(frame, level) is { } defense)
        {
            matchedRuleId = "mnk.ogcd.personal-defense";
            return defense;
        }

        var target = AttackTarget(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var ogcdLeadMs = QueueLeadMs(frame, ActionKind.Ogcd);
        if (ogcdLeadMs > 0
            && target is { } preQueuedOgcdEnemy
            && TargetAvailableRemainingMs(preQueuedOgcdEnemy, timelineNowMs) <= ogcdLeadMs)
        {
            target = null;
        }

        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var meleeReachable = CanReach(frame, Bootshine, target, withinMeleeRange);
        var nativeMeleeBlocked = withinMeleeRange
            && target is { } meleeTarget
            && frame.IsActionTargetReachable(Bootshine.Key, meleeTarget.ObjectId) == false;
        var hits = NearbyTargets(frame);
        var hasUptime = meleeReachable || (hits > 0 && !nativeMeleeBlocked);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        var singlePotency = level >= ForbiddenChakraLevel ? (level >= MeleeMasteryLevel ? 400 : 310) : 180;
        var aoePotency = level >= EnlightenmentLevel ? 160 : 100;
        if (!hasUptime)
        {
            // 离开近战时不为单个远处目标耗空五档斗气，保留给回到近战后的阴阳斗气斩。
            if (!frame.AoeDisabled && level >= HowlingFistLevel && gauge.Chakra >= ChakraCost
                && ChakraLineHits(frame, target) * aoePotency > singlePotency
                && ReadyOnTarget(frame, HowlingFist, target, distance is <= EnlightenmentLineLength))
            {
                matchedRuleId = "mnk.ogcd.howling-fist-ranged";
                return IntentBuild.Ogcd(HowlingFist.Key, target: hostile);
            }

            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var gcdMs = GcdDuration(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(timelineNowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(timelineNowMs);
        if (ogcdLeadMs > 0 && downtimeInMs <= ogcdLeadMs)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var fightEnding = fightRemainingMs <= FightEndDumpGcds * gcdMs;
        var downtimeSoon = downtimeInMs is > 0 && downtimeInMs <= DowntimeDumpGcds * gcdMs;

        var rofActive = HasStatus(frame, RiddleOfFireStatus);
        var brotherhoodActive = HasStatus(frame, BrotherhoodStatus);
        var inOwnBurst = rofActive || brotherhoodActive || FrameQuery.RecentlyUsedAction(frame, RiddleOfFire.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, _timeline, timelineNowMs, inOwnBurst,
            in BurstOptions, cachedRaidRemainingMs: ReadRaidBuffRemainingCached(frame, target?.ObjectId));

        var timelineAllowsBurst = _timeline.IsBurstAllowed(timelineNowMs)
            || (_timeline.NextAllowedBurstInMs(timelineNowMs) is var nextBurstIn
                && (nextBurstIn > TimelineBurstHoldLimitMs || fightRemainingMs <= nextBurstIn + 15_000));
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, MonkSettings.DungeonSaveBurst, true);
        var pack = target is { } targetEnemy ? MeasureTrashCached(frame, targetEnemy) : default;
        var trashSave = pack.IsDungeonTrash && saveBurst;
        var bossNearlyDead = saveBurst
            && frame.Encounter.IsDungeon == true
            && fightRemainingMs == long.MaxValue
            && target is { IsDummy: not true } dungeonTarget
            && FrameQuery.HpPercent(dungeonTarget) is <= 5;
        var holdLongTrashBurst = (trashSave && !pack.HasHealthyPack()) || bossNearlyDead;
        var holdShortTrashBurst = (trashSave && pack.IsDyingPack()) || bossNearlyDead;

        // 起手在双龙脚+双掌打(+破碎拳)之后对齐开场团辅窗（~3.5s 起）
        var elapsedMs = TimelineNowMs(frame);
        var openerSettled = elapsedMs >= OpenerBurstDelayMs
            || level < TwinSnakesLevel
            || HasStatus(frame, BrotherhoodStatus)
            || raid.RemainingMs > 0;

        var allowBurstWindow = !frame.BurstDisabled && hasUptime && !downtimeSoon && timelineAllowsBurst;
        var waitForExpectedSupport = !fightEnding
            && raid.RemainingMs <= 0
            && raid.ExpectedInMs is > 0 and <= 2_500
            && fightRemainingMs > raid.ExpectedInMs.Value + 15_000
            && downtimeInMs > raid.ExpectedInMs.Value + 15_000;
        var rofCd = FrameQuery.Action(frame, RiddleOfFire.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var brotherhoodCd = FrameQuery.Action(frame, Brotherhood.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var waitForBrotherhood = level >= BrotherhoodLevel
            && !brotherhoodActive
            && brotherhoodCd is > 0 and <= 4_000
            && fightRemainingMs > brotherhoodCd + 12_000;

        var rofImminent = allowBurstWindow
            && !holdShortTrashBurst
            && level >= RiddleOfFireLevel
            && !rofActive
            && openerSettled
            && !waitForExpectedSupport
            && !waitForBrotherhood
            && fightRemainingMs > 8_000
            && downtimeInMs > 8_000
            && rofCd is > 0 and <= ChakraBurstYieldHorizonMs;
        var brotherhoodImminent = allowBurstWindow
            && !holdLongTrashBurst
            && level >= BrotherhoodLevel
            && !brotherhoodActive
            && openerSettled
            && !waitForExpectedSupport
            && fightRemainingMs > 10_000
            && downtimeInMs > 10_000
            && brotherhoodCd is > 0 and <= ChakraBurstYieldHorizonMs;
        var supportImminent = allowBurstWindow
            && !fightEnding
            && raid.RemainingMs <= 0
            && raid.ExpectedInMs is > 0 and <= ChakraBurstYieldHorizonMs
            && fightRemainingMs > raid.ExpectedInMs.Value + 15_000
            && downtimeInMs > raid.ExpectedInMs.Value + 15_000;
        var yieldChakraForBurst = gauge.Chakra < ChakraHardOvercapThreshold
            && (rofImminent || brotherhoodImminent || supportImminent);

        var waitRowForRof = !frame.BurstDisabled
            && level >= RiddleOfFireLevel
            && !rofActive
            && rofCd is > 0 and <= RiddleOfWindAlignHorizonMs
            && fightRemainingMs > rofCd + 15_000
            && downtimeInMs > rofCd + 15_000;

        var ctx = new MonkOgcdContext(
            this,
            frame,
            context,
            level,
            in gauge,
            target,
            hostile,
            distance,
            withinMeleeRange,
            meleeReachable,
            hasUptime,
            gcdMs,
            fightRemainingMs,
            downtimeInMs,
            fightEnding,
            singlePotency,
            aoePotency,
            rofActive,
            brotherhoodActive,
            in pack,
            trashSave,
            bossNearlyDead,
            holdLongTrashBurst,
            holdShortTrashBurst,
            openerSettled,
            allowBurstWindow,
            waitForExpectedSupport,
            rofCd,
            waitForBrotherhood,
            waitRowForRof,
            yieldChakraForBurst);

        return MonkOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal static ResolverResult PickDowntimeGcd(
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        in MonkGauge gauge)
    {
        if (frame.Encounter.DutyState == DutyState.Complete || frame.Encounter.IsBetweenAreas == true)
            return ResolverResult.NoDecision;

        if (SettingQuery.ReadBoolOrDefault(context, MonkSettings.AutoMeditation, true)
            && level >= SteelPeakLevel
            && gauge.Chakra < ChakraCap
            && Ready(frame, SteeledMeditation))
        {
            return IntentBuild.Gcd(SteeledMeditation.Key, ActionTarget.Self);
        }

        if (SettingQuery.ReadBoolOrDefault(context, MonkSettings.AutoFormShift, true)
            && level >= FormShiftLevel
            && ReadPerfectBalanceStacks(frame) == 0
            && CountBeastChakras(in gauge) < BeastChakraCount
            && gauge.BlitzRemainingMs <= 0
            && !HasStatus(frame, FormlessFistStatus)
            && Ready(frame, FormShift))
        {
            return IntentBuild.Gcd(FormShift.Key, ActionTarget.Self);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult? PickPersonalDefense(ICombatFrame frame, byte level)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;

        if (level >= RiddleOfEarthLevel
            && HasStatus(frame, EarthsRuminationStatus)
            && Ready(frame, EarthsReply))
        {
            var ruminationLeft = Remaining(frame, EarthsRuminationStatus);
            var allyLow = HasAllyBelowHp(frame, EarthsReplyHpPercent);
            if (hp <= EarthsReplyHpPercent || allyLow || (ruminationLeft <= 3_000 && HasAllyBelowHp(frame, 95)))
                return SelfOgcd(EarthsReply);
        }

        if (level >= BloodbathLevel
            && hp <= BloodbathHpPercent
            && Ready(frame, Bloodbath)
            && NearbyTargets(frame) > 0)
        {
            return SelfOgcd(Bloodbath);
        }

        return null;
    }

    internal bool TryPickBlitz(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        int hits,
        bool forecast,
        out ActionCatalogEntry action,
        out ActionTarget actionTarget)
    {
        action = default;
        actionTarget = default;
        if (level < MasterfulBlitzLevel)
            return false;

        var blitzState = FrameQuery.Action(frame, MasterfulBlitz.Key);
        var resolvedOk = ActionReadyQuery.TryReadyResolved(blitzState, MasterfulBlitz, frame.AoeDisabled, out var resolvedBlitzId)
            || (forecast && ActionReadyQuery.TryReadyByResolved(blitzState, MasterfulBlitz,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out resolvedBlitzId));
        if (resolvedOk
            && Accepts(MasterfulBlitz, resolvedBlitzId)
            && resolvedBlitzId != MasterfulBlitzId)
        {
            var selfBlitz = resolvedBlitzId is ElixirFieldId or ElixirBurstId or FlintStrikeId or RisingPhoenixId;
            if (selfBlitz ? hits > 0 : CanReach(frame, MasterfulBlitz, target, withinMeleeRange))
            {
                if (!forecast)
                    _pendingBlitzKind = ClassifyBlitzId(resolvedBlitzId);
                action = MasterfulBlitz;
                actionTarget = selfBlitz ? ActionTarget.Self : ActionTarget.ForObjectId(target!.Value.ObjectId);
                return true;
            }
        }

        if (CountBeastChakras(in gauge) < BeastChakraCount)
            return false;

        if (IsLunarNadiOpen(in gauge) && IsSolarNadiOpen(in gauge))
        {
            var rush = level >= PhantomRushLevel ? PhantomRush : TornadoKick;
            if (ReadyOnTarget(frame, rush, target, withinMeleeRange, forecast))
            {
                if (!forecast)
                    _pendingBlitzKind = BlitzTargetKind.Phantom;
                action = rush;
                actionTarget = ActionTarget.ForObjectId(target!.Value.ObjectId);
                return true;
            }

            if (level < PhantomRushLevel && ReadyOnTarget(frame, TornadoKick, target, withinMeleeRange, forecast))
            {
                if (!forecast)
                    _pendingBlitzKind = BlitzTargetKind.Phantom;
                action = TornadoKick;
                actionTarget = ActionTarget.ForObjectId(target!.Value.ObjectId);
                return true;
            }
        }

        if (IsAllSameBeastChakra(in gauge))
        {
            var elixir = level >= BeastChakraMasteryLevel ? ElixirBurst : ElixirField;
            if (hits > 0 && Ready(frame, elixir, forecast))
            {
                if (!forecast)
                    _pendingBlitzKind = BlitzTargetKind.Lunar;
                action = elixir;
                actionTarget = ActionTarget.Self;
                return true;
            }

            if (level < BeastChakraMasteryLevel && hits > 0 && Ready(frame, ElixirField, forecast))
            {
                if (!forecast)
                    _pendingBlitzKind = BlitzTargetKind.Lunar;
                action = ElixirField;
                actionTarget = ActionTarget.Self;
                return true;
            }
        }

        if (IsAllDistinctBeastChakra(in gauge))
        {
            var phoenix = level >= RisingPhoenixLevel ? RisingPhoenix : FlintStrike;
            if (hits > 0 && Ready(frame, phoenix, forecast))
            {
                if (!forecast)
                    _pendingBlitzKind = BlitzTargetKind.Solar;
                action = phoenix;
                actionTarget = ActionTarget.Self;
                return true;
            }

            if (level < RisingPhoenixLevel && hits > 0 && Ready(frame, FlintStrike, forecast))
            {
                if (!forecast)
                    _pendingBlitzKind = BlitzTargetKind.Solar;
                action = FlintStrike;
                actionTarget = ActionTarget.Self;
                return true;
            }
        }

        if (!(IsLunarNadiOpen(in gauge) && IsSolarNadiOpen(in gauge))
            && !IsAllSameBeastChakra(in gauge)
            && !IsAllDistinctBeastChakra(in gauge)
            && ReadyOnTarget(frame, CelestialRevolution, target, withinMeleeRange, forecast))
        {
            if (!forecast)
                _pendingBlitzKind = BlitzTargetKind.Celestial;
            action = CelestialRevolution;
            actionTarget = ActionTarget.ForObjectId(target!.Value.ObjectId);
            return true;
        }

        return false;
    }

    internal bool IsLunarNadiOpen(in MonkGauge gauge) =>
        gauge.Nadi != MonkNadi.None ? (gauge.Nadi & MonkNadi.Lunar) != 0 : _lunarOpen;

    internal bool IsSolarNadiOpen(in MonkGauge gauge) =>
        gauge.Nadi != MonkNadi.None ? (gauge.Nadi & MonkNadi.Solar) != 0 : _solarOpen;

    private void UpdateNadiTracking(ICombatFrame frame, in MonkGauge gauge)
    {
        if (frame.Player.IsDead == true)
        {
            _lunarOpen = false;
            _solarOpen = false;
            _prevNadi = MonkNadi.None;
            _pendingBlitzKind = BlitzTargetKind.None;
            return;
        }

        var blitzResolved = FrameQuery.Action(frame, MasterfulBlitz.Key)?.ResolvedId ?? 0;
        if (blitzResolved is PhantomRushId or TornadoKickId)
        {
            _lunarOpen = true;
            _solarOpen = true;
        }
        else if (gauge.Nadi != MonkNadi.None)
        {
            _lunarOpen = (gauge.Nadi & MonkNadi.Lunar) != 0;
            _solarOpen = (gauge.Nadi & MonkNadi.Solar) != 0;
            _pendingBlitzKind = BlitzTargetKind.None;
        }
        else
        {
            var consumedBoth = ((_prevNadi & MonkNadi.Lunar) != 0 && (_prevNadi & MonkNadi.Solar) != 0)
                || FrameQuery.RecentlyUsedAction(frame, PhantomRush.Key, 1_500)
                || FrameQuery.RecentlyUsedAction(frame, TornadoKick.Key, 1_500)
                || (_pendingBlitzKind == BlitzTargetKind.Phantom
                    && FrameQuery.RecentlyUsedAction(frame, MasterfulBlitz.Key, 1_500));
            if (consumedBoth)
            {
                _lunarOpen = false;
                _solarOpen = false;
                _pendingBlitzKind = BlitzTargetKind.None;
            }
            else if (_prevNadi == MonkNadi.Lunar
                && (FrameQuery.RecentlyUsedAction(frame, RisingPhoenix.Key, 1_500)
                    || FrameQuery.RecentlyUsedAction(frame, FlintStrike.Key, 1_500)
                    || FrameQuery.RecentlyUsedAction(frame, CelestialRevolution.Key, 1_500)
                    || (_pendingBlitzKind is BlitzTargetKind.Solar or BlitzTargetKind.Celestial
                        && FrameQuery.RecentlyUsedAction(frame, MasterfulBlitz.Key, 1_500))))
            {
                _lunarOpen = true;
                _solarOpen = true;
                _pendingBlitzKind = BlitzTargetKind.None;
            }
            else if (_prevNadi == MonkNadi.Solar
                && (FrameQuery.RecentlyUsedAction(frame, ElixirBurst.Key, 1_500)
                    || FrameQuery.RecentlyUsedAction(frame, ElixirField.Key, 1_500)
                    || FrameQuery.RecentlyUsedAction(frame, CelestialRevolution.Key, 1_500)
                    || (_pendingBlitzKind is BlitzTargetKind.Lunar or BlitzTargetKind.Celestial
                        && FrameQuery.RecentlyUsedAction(frame, MasterfulBlitz.Key, 1_500))))
            {
                _lunarOpen = true;
                _solarOpen = true;
                _pendingBlitzKind = BlitzTargetKind.None;
            }
            else if (_prevNadi is MonkNadi.Lunar or MonkNadi.Solar)
            {
                _lunarOpen = false;
                _solarOpen = false;
                _pendingBlitzKind = BlitzTargetKind.None;
            }
            else if (CountBeastChakras(in gauge) == 0)
            {
                // 兽形查克拉超时过期时仅清理待定必杀技标记，不抹除已开启的命轮。
                _pendingBlitzKind = BlitzTargetKind.None;
            }
        }

        _prevNadi = gauge.Nadi;
    }

    private static BlitzTargetKind ClassifyBlitzId(uint resolvedId) => resolvedId switch
    {
        PhantomRushId or TornadoKickId => BlitzTargetKind.Phantom,
        RisingPhoenixId or FlintStrikeId => BlitzTargetKind.Solar,
        ElixirBurstId or ElixirFieldId => BlitzTargetKind.Lunar,
        CelestialRevolutionId => BlitzTargetKind.Celestial,
        _ => BlitzTargetKind.None
    };

    internal static byte CountBeastChakras(in MonkGauge gauge)
    {
        byte count = 0;
        if (gauge.BeastChakra1 != MonkBeastChakra.None) count++;
        if (gauge.BeastChakra2 != MonkBeastChakra.None) count++;
        if (gauge.BeastChakra3 != MonkBeastChakra.None) count++;
        return count;
    }

    internal static bool HasBeastChakra(in MonkGauge gauge, MonkBeastChakra kind) =>
        gauge.BeastChakra1 == kind || gauge.BeastChakra2 == kind || gauge.BeastChakra3 == kind;

    private static bool IsAllSameBeastChakra(in MonkGauge gauge) =>
        gauge.BeastChakra1 != MonkBeastChakra.None
        && gauge.BeastChakra1 == gauge.BeastChakra2
        && gauge.BeastChakra2 == gauge.BeastChakra3;

    private static bool IsAllDistinctBeastChakra(in MonkGauge gauge) =>
        gauge.BeastChakra1 != MonkBeastChakra.None
        && gauge.BeastChakra2 != MonkBeastChakra.None
        && gauge.BeastChakra3 != MonkBeastChakra.None
        && gauge.BeastChakra1 != gauge.BeastChakra2
        && gauge.BeastChakra2 != gauge.BeastChakra3
        && gauge.BeastChakra1 != gauge.BeastChakra3;

    private long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is > 0 and { } elapsed)
            return elapsed;
        return _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
    }

    internal static bool TryState(ICombatFrame frame, out byte level, out MonkGauge gauge)
    {
        gauge = frame.JobGauge?.Monk ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Monk is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var id)
            && Accepts(action, id))
            return true;

        return forecast
            && ActionReadyQuery.TryReadyByResolved(state, action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future)
            && Accepts(action, future);
    }

    internal static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange, bool forecast = false) =>
        Ready(frame, action, forecast) && CanReach(frame, action, target, withinRange);

    private DungeonPackMetrics MeasureTrashCached(ICombatFrame frame, in EntitySnapshot target) =>
        FrameMemo.GetDungeonPack(ref _trashMemo, frame, in target);

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong? targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId, excludePlayerSource: true);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static bool HasAllyBelowHp(ICombatFrame frame, int threshold)
    {
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId != 0
                && member.IsDead != true
                && FrameQuery.HpPercent(member) is { } hp
                && hp <= threshold
                && FrameQuery.HitboxDistanceYalms(frame.Player, member) is <= CircleRadius)
            {
                return true;
            }
        }

        return false;
    }

    internal static int ChakraLineHits(ICombatFrame frame, EntitySnapshot? target)
    {
        if (frame.Player.PositionYalms is not { } origin || target?.PositionYalms is not { } position)
            return 0;

        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;
        return FrameQuery.CountHostileHits(frame, new AoeRect(origin, facing, EnlightenmentLineLength, EnlightenmentLineHalfWidth));
    }

    private static int NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        return FrameQuery.CountHostileHits(frame, new AoeCircle(position, CircleRadius));
    }

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private static long QueueLeadMs(ICombatFrame frame, ActionKind kind)
    {
        var animLead = Math.Max(0L, frame.ExecutionWindow.AnimationLockRemainingMs ?? 0L);
        var castLead = frame.Player.IsCasting == true ? Math.Max(0L, frame.Player.CastRemainingMs ?? 0L) : 0L;
        var gcdLead = kind == ActionKind.Gcd ? Math.Max(0L, frame.ExecutionWindow.GcdRemainingMs ?? 0L) : 0L;
        return Math.Max(gcdLead, Math.Max(animLead, castLead));
    }

    private long TargetAvailableRemainingMs(in EntitySnapshot target, long nowMs)
    {
        var remaining = _timeline.NextDowntimeInMs(nowMs);
        if (timelineSource?.Current?.Targets is not { Count: > 0 } targets)
            return remaining;

        var matchedAny = false;
        for (var i = 0; i < targets.Count; i++)
        {
            var entry = targets[i];
            var matched = entry.ObjectId != 0 ? entry.ObjectId == target.ObjectId : entry.DataId == target.DataId;
            if (!matched)
                continue;

            matchedAny = true;
            remaining = Math.Min(remaining, EntryAvailableRemainingMs(entry, nowMs));
        }

        if (!matchedAny && target.IsDummy == true)
            remaining = Math.Min(remaining, EntryAvailableRemainingMs(targets[0], nowMs));

        return remaining;
    }

    private static long EntryAvailableRemainingMs(TimelineTarget entry, long nowMs)
    {
        var remaining = entry.DespawnMs is { } despawn ? Math.Max(0L, despawn - nowMs) : long.MaxValue;
        var intervals = entry.Targetable;
        if (intervals.Count == 0)
            return remaining;

        for (var j = 0; j < intervals.Count; j++)
        {
            var interval = intervals[j];
            if (nowMs >= interval.StartMs && nowMs < interval.EndMs)
                return Math.Min(remaining, interval.EndMs - nowMs);
        }

        return 0L;
    }

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2_000;

    internal static byte ReadPerfectBalanceStacks(ICombatFrame frame)
    {
        var pb = FrameQuery.Status(frame, frame.Player.ObjectId, PerfectBalanceStatus);
        return pb is { RemainingMs: null or > 0 } ? (pb.Value.Stacks ?? (byte)1) : (byte)0;
    }

    internal static bool IsPerfectBalanceRecentlyUsed(ICombatFrame frame) =>
        FrameQuery.RecentlyUsedAction(frame, PerfectBalance.Key, PerfectBalanceProtectGraceMs)
        || (FrameQuery.Action(frame, PerfectBalance.Key) is { NextChargeRemainingMs: > 0 and <= PerfectBalanceRecastMs } pb
            && PerfectBalanceRecastMs - pb.NextChargeRemainingMs <= PerfectBalanceProtectGraceMs);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) is > 0;

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
}
