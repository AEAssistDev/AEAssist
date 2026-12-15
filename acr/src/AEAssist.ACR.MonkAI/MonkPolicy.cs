using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Monk;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>按身形、功力、斗气、震脚必杀技、团辅与时间轴前瞻选择零分配武僧动作。</summary>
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
    private long _trashCacheSampledAtMs = long.MinValue;
    private ulong _trashCacheSessionId;
    private ReadOnlyMemory<EntitySnapshot> _trashCacheEntities;
    private ulong _trashCacheTargetId;
    private DungeonPackMetrics _trashCacheValue;
    private long _raidCacheSampledAtMs = long.MinValue;
    private ulong _raidCacheSessionId;
    private ReadOnlyMemory<StatusSnapshot> _raidCacheStatuses;
    private ulong _raidCacheTargetId;
    private long _raidCacheRemainingMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Chakra { get; private set; }
    public byte BeastChakraCountNow { get; private set; }
    public bool LunarNadiOpen { get; private set; }
    public bool SolarNadiOpen { get; private set; }
    public int OpoOpoFury { get; private set; }
    public int RaptorFury { get; private set; }
    public int CoeurlFury { get; private set; }
    public byte ActiveFormKind { get; private set; }
    public byte PerfectBalanceStacksNow { get; private set; }
    public long RiddleOfFireRemainingMs { get; private set; }
    public long RiddleOfFireCooldownMs { get; private set; }
    public long BrotherhoodRemainingMs { get; private set; }
    public long BrotherhoodCooldownMs { get; private set; }
    public long RiddleOfWindRemainingMs { get; private set; }
    public long RiddleOfWindCooldownMs { get; private set; }
    public uint PerfectBalanceCharges { get; private set; }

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
        _trashCacheSampledAtMs = long.MinValue;
        _trashCacheSessionId = 0;
        _trashCacheEntities = default;
        _trashCacheTargetId = 0;
        _trashCacheValue = default;
        _raidCacheSampledAtMs = long.MinValue;
        _raidCacheSessionId = 0;
        _raidCacheStatuses = default;
        _raidCacheTargetId = 0;
        _raidCacheRemainingMs = 0;

        Chakra = 0;
        BeastChakraCountNow = 0;
        LunarNadiOpen = false;
        SolarNadiOpen = false;
        OpoOpoFury = 0;
        RaptorFury = 0;
        CoeurlFury = 0;
        ActiveFormKind = 0;
        PerfectBalanceStacksNow = 0;
        RiddleOfFireRemainingMs = 0;
        RiddleOfFireCooldownMs = 0;
        BrotherhoodRemainingMs = 0;
        BrotherhoodCooldownMs = 0;
        RiddleOfWindRemainingMs = 0;
        RiddleOfWindCooldownMs = 0;
        PerfectBalanceCharges = 0;
        Trace.Clear();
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
        {
            UpdateNadiTracking(frame, in gauge);
            Chakra = gauge.Chakra;
            BeastChakraCountNow = CountBeastChakras(in gauge);
            OpoOpoFury = gauge.OpoOpoFury;
            RaptorFury = gauge.RaptorFury;
            CoeurlFury = gauge.CoeurlFury;
        }
        else
        {
            Chakra = 0;
            BeastChakraCountNow = 0;
            OpoOpoFury = 0;
            RaptorFury = 0;
            CoeurlFury = 0;
        }

        LunarNadiOpen = _lunarOpen;
        SolarNadiOpen = _solarOpen;

        PerfectBalanceStacksNow = ReadPerfectBalanceStacks(frame);
        ActiveFormKind = PerfectBalanceStacksNow > 0 ? (byte)5
            : HasStatus(frame, FormlessFistStatus) ? (byte)4
            : HasStatus(frame, CoeurlFormStatus) ? (byte)3
            : HasStatus(frame, RaptorFormStatus) ? (byte)2
            : HasStatus(frame, OpoOpoFormStatus) ? (byte)1
            : (byte)0;

        RiddleOfFireRemainingMs = Math.Max(0, Remaining(frame, RiddleOfFireStatus));
        RiddleOfFireCooldownMs = Math.Max(0, FrameQuery.Action(frame, RiddleOfFire.Key)?.CooldownRemainingMs ?? 0);
        BrotherhoodRemainingMs = Math.Max(0, Remaining(frame, BrotherhoodStatus));
        BrotherhoodCooldownMs = Math.Max(0, FrameQuery.Action(frame, Brotherhood.Key)?.CooldownRemainingMs ?? 0);
        RiddleOfWindRemainingMs = Math.Max(0, Remaining(frame, RiddleOfWindStatus));
        RiddleOfWindCooldownMs = Math.Max(0, FrameQuery.Action(frame, RiddleOfWind.Key)?.CooldownRemainingMs ?? 0);
        PerfectBalanceCharges = FrameQuery.Action(frame, PerfectBalance.Key)?.CurrentCharges ?? 0;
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

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext context)
    {
        var result = PickGcd(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "mnk-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        var result = PickOgcd(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "mnk-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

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

        var predicted = PickGcd(frame, context, forecast: true);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    private ResolverResult PickGcd(ICombatFrame frame, ICallbackContext? context, bool forecast = false)
    {
        if (!TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame);
        var inCountdown = TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.ExecutionWindow.PrePullOpenMs is > 0
            || frame.Encounter.CountdownRemainingMs is > 0;
        var targetEngagedOutsideCountdown = !inCountdown
            && (target is { InCombat: true } || FrameQuery.IsCurrentTargetInCombat(frame));
        if (frame.Encounter.InCombat != true && (inCountdown || (!frame.IsProactiveAttack && !targetEngagedOutsideCountdown)))
            return forecast ? ResolverResult.NoDecision : Pull(frame, context);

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
            return PickDowntimeGcd(frame, context, level, in gauge);

        // 1. 必杀技（三枚兽形查克拉已集齐）
        if (TryPickBlitz(frame, level, in gauge, target, withinMeleeRange, hits, forecast, out var blitzAction, out var blitzTarget))
            return IntentBuild.Gcd(blitzAction.Key, blitzTarget);

        // 2. 六合星导脚（终战或停手前最后一拍高威收尾）
        if (finalGcdBeforeEndOrDowntime
            && level >= SixSidedStarLevel
            && ReadyOnTarget(frame, SixSidedStar, target, withinMeleeRange, forecast))
        {
            return IntentBuild.Gcd(SixSidedStar.Key, hostile);
        }

        // 3. 临期 100 级爆发回应战技（震脚期间、释放后 1s 内及未打必杀技前防覆盖保护）
        var firesReplyLeft = Remaining(frame, FiresRuminationStatus);
        var windsReplyLeft = Remaining(frame, WindsRuminationStatus);
        var dumpSoon = fightEnding || (downtimeInMs is > 0 && downtimeInMs <= DowntimeDumpGcds * gcdMs);
        var pbStacks = PerfectBalanceStacksNow > 0 ? PerfectBalanceStacksNow : ReadPerfectBalanceStacks(frame);
        var pbGraceActive = CountBeastChakras(in gauge) < BeastChakraCount && IsPerfectBalanceRecentlyUsed(frame);
        var blitzPending = gauge.BlitzRemainingMs > 0 && !frame.AoeDisabled;
        var protectPerfectBalance = meleeReachable
            && !dumpSoon
            && (pbStacks > 0 || pbGraceActive || blitzPending);

        if (firesReplyLeft > 0
            && !protectPerfectBalance
            && (firesReplyLeft <= 2 * gcdMs + ProcMarginMs || dumpSoon || !meleeReachable)
            && ReadyOnTarget(frame, FiresReply, target, distance is <= FiresReplyRange, forecast))
        {
            return IntentBuild.Gcd(FiresReply.Key, hostile);
        }

        if (windsReplyLeft > 0
            && !protectPerfectBalance
            && (windsReplyLeft <= 2 * gcdMs + ProcMarginMs || dumpSoon || !meleeReachable)
            && ReadyOnTarget(frame, WindsReply, target, distance is <= EnlightenmentLineLength, forecast))
        {
            return IntentBuild.Gcd(WindsReply.Key, hostile);
        }

        var areaOnly = hits > 0 && !meleeReachable && !nativeMeleeBlocked;
        var useAoeCombo = hits >= 3 || areaOnly;
        // 满级三目标仅魔猿用群攻，盗龙与猛豹仍按功力循环。近战够不到时保留群攻兜底。
        var useAoeFinishers = areaOnly || hits >= (level >= MeleeMasteryIILevel ? 4 : 3);

        // 4. 震脚中：按目标命轮构建三枚兽形查克拉
        if (pbStacks > 0)
        {
            if (PickPerfectBalanceGcd(frame, level, in gauge, target, withinMeleeRange, useAoeCombo, useAoeFinishers, forecast) is { } pbSkill)
                return WeaponSkill(pbSkill, hostile);
        }

        // 5. 常规高威回应战技（绝空拳短对齐即将到来的红莲极意；乾坤斗气弹不覆盖已有的无相身形）
        var hasFormless = HasStatus(frame, FormlessFistStatus);
        if (firesReplyLeft > 0
            && !protectPerfectBalance
            && !hasFormless
            && ReadyOnTarget(frame, FiresReply, target, distance is <= FiresReplyRange, forecast))
        {
            return IntentBuild.Gcd(FiresReply.Key, hostile);
        }

        var rofCd = FrameQuery.Action(frame, RiddleOfFire.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var holdWindsForRof = !frame.BurstDisabled
            && level >= RiddleOfFireLevel
            && !HasStatus(frame, RiddleOfFireStatus)
            && rofCd is > 0 and <= 10_000
            && windsReplyLeft > rofCd + gcdMs + ProcMarginMs
            && fightRemainingMs > rofCd + 2 * gcdMs
            && downtimeInMs > rofCd + 2 * gcdMs;
        if (windsReplyLeft > 0
            && !protectPerfectBalance
            && !holdWindsForRof
            && ReadyOnTarget(frame, WindsReply, target, distance is <= EnlightenmentLineLength, forecast))
        {
            return IntentBuild.Gcd(WindsReply.Key, hostile);
        }

        // 6. AoE 群体循环（>=3 目标，或近战单体够不到但自身 5 码范围内有敌人）
        if (useAoeCombo)
        {
            if (PickAoeFormGcd(frame, level, hasFormless, useAoeFinishers, areaOnly, forecast) is { } aoeSkill)
                return IntentBuild.Gcd(aoeSkill.Key, ActionTarget.Self);
        }

        // 7. 单体身形与功力循环
        if (PickSingleFormGcd(frame, level, in gauge, target, withinMeleeRange, hasFormless, forecast) is { } singleSkill)
            return WeaponSkill(singleSkill, hostile);

        // 8. 远离目标且无远程战技时：斗气或演武准备
        return PickDowntimeGcd(frame, context, level, in gauge);
    }

    private ResolverResult PickOgcd(ICombatFrame frame, IResolverContext context)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        // 1. 自保与金刚周天
        if (PickPersonalDefense(frame, level) is { } defense)
            return defense;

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
                return IntentBuild.Ogcd(HowlingFist.Key, target: hostile);
            return ResolverResult.NoDecision;
        }

        var gcdMs = GcdDuration(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(timelineNowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(timelineNowMs);
        if (ogcdLeadMs > 0 && downtimeInMs <= ogcdLeadMs)
            return ResolverResult.NoDecision;
        var fightEnding = fightRemainingMs <= FightEndDumpGcds * gcdMs;
        var downtimeSoon = downtimeInMs is > 0 && downtimeInMs <= DowntimeDumpGcds * gcdMs;

        var rofActive = HasStatus(frame, RiddleOfFireStatus);
        var brotherhoodActive = HasStatus(frame, BrotherhoodStatus);
        var inOwnBurst = rofActive || brotherhoodActive || FrameQuery.RecentlyUsedAction(frame, RiddleOfFire.Key, 20_000);
        var raid = MonkPartyBurst.Read(frame, target, _timeline, timelineNowMs, inOwnBurst,
            ReadRaidBuffRemainingCached(frame, target?.ObjectId));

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

        // 2. 起手在双龙脚+双掌打(+破碎拳)之后对齐开场团辅窗（~3.5s 起）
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

        var brotherhoodReady = allowBurstWindow
            && !holdLongTrashBurst
            && level >= BrotherhoodLevel
            && openerSettled
            && !waitForExpectedSupport
            && !PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, BrotherhoodStatus)
            && fightRemainingMs > 10_000
            && downtimeInMs > 10_000
            && Ready(frame, Brotherhood);

        if (brotherhoodReady)
            return SelfOgcd(Brotherhood);

        // 红莲极意：对齐义结金兰（若金兰即将在 <= 4s 内就绪则略微等待重叠，否则立开）
        var waitForBrotherhood = level >= BrotherhoodLevel
            && !brotherhoodActive
            && brotherhoodCd is > 0 and <= 4_000
            && fightRemainingMs > brotherhoodCd + 12_000;

        if (allowBurstWindow
            && !holdShortTrashBurst
            && level >= RiddleOfFireLevel
            && openerSettled
            && !waitForExpectedSupport
            && !waitForBrotherhood
            && fightRemainingMs > 8_000
            && downtimeInMs > 8_000
            && Ready(frame, RiddleOfFire))
        {
            return SelfOgcd(RiddleOfFire);
        }

        // 3. 偶数分钟爆发药（红莲+金兰期间对 Boss/木桩）
        if (!frame.BurstDisabled
            && meleeReachable
            && (rofActive || brotherhoodActive)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && MonkPartyBurst.Phase(frame) is <= 25_000
            && SettingQuery.ReadBoolOrDefault(context, MonkSettings.Potion, false)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 4. 满 5 斗气倾泻；若红莲极意/义结金兰/预期团辅极临近（<= 1s）且未临近 10 档溢出，让路高优爆发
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

        if (gauge.Chakra >= ChakraCost && !yieldChakraForBurst)
        {
            if (level >= HowlingFistLevel
                && !frame.AoeDisabled
                && (!meleeReachable || ChakraLineHits(frame, target) * aoePotency > singlePotency)
                && ReadyOnTarget(frame, HowlingFist, target, distance is <= EnlightenmentLineLength))
            {
                return IntentBuild.Ogcd(HowlingFist.Key, target: hostile);
            }

            if (ReadyOnTarget(frame, SteelPeak, target, withinMeleeRange))
                return IntentBuild.Ogcd(SteelPeak.Key, target: hostile);
        }

        // 5. 疾风极意：卡 CD 释放；若红莲极意在 6s 内就绪且有余裕则对齐红莲
        var waitRowForRof = !frame.BurstDisabled
            && level >= RiddleOfFireLevel
            && !rofActive
            && rofCd is > 0 and <= RiddleOfWindAlignHorizonMs
            && fightRemainingMs > rofCd + 15_000
            && downtimeInMs > rofCd + 15_000;

        if (!frame.BurstDisabled
            && !holdLongTrashBurst
            && hasUptime
            && openerSettled
            && !waitRowForRof
            && fightRemainingMs > 6_000
            && downtimeInMs > 6_000
            && Ready(frame, RiddleOfWind))
        {
            return SelfOgcd(RiddleOfWind);
        }

        // 6. 震脚：红莲极意期间优先开启，或防 2/2 充能溢出，或终战倾泻（四人本小怪留 1 层给 Boss；必杀技未打完前不连开）
        var pbState = FrameQuery.Action(frame, PerfectBalance.Key);
        var hasThreeBeast = CountBeastChakras(in gauge) >= BeastChakraCount;
        var hasFormless = HasStatus(frame, FormlessFistStatus);
        var urgentRofFinish = rofActive && Remaining(frame, RiddleOfFireStatus) <= 4 * gcdMs;
        if (hasUptime
            && level >= PerfectBalanceLevel
            && PerfectBalanceStacksNow == 0
            && !hasThreeBeast
            && gauge.BlitzRemainingMs <= 0
            && !IsPerfectBalanceRecentlyUsed(frame)
            && (!hasFormless || urgentRofFinish)
            && Ready(frame, PerfectBalance))
        {
            var pbOvercapSoon = NearChargeCap(pbState, 3 * gcdMs)
                && (frame.BurstDisabled || level < RiddleOfFireLevel || rofCd > 10_000);
            var pbInBurst = !frame.BurstDisabled && (rofActive || level < RiddleOfFireLevel);
            var pbAllowedInTrash = !bossNearlyDead
                && (!trashSave
                    || (!pack.IsDyingPack()
                        && ((pbState?.MaximumCharges ?? 1) < 2 || NearChargeCap(pbState, 3 * gcdMs))));
            if (pbAllowedInTrash && (pbInBurst || pbOvercapSoon || (fightEnding && fightRemainingMs >= 3 * gcdMs)))
                return SelfOgcd(PerfectBalance);
        }

        // 7. 可选自动真北（目标非全向且下一发真实 GCD 需要背/侧身位，排除 AoE/必杀/无相身形/斗气弹/绝空拳）
        if (SettingQuery.ReadBoolOrDefault(context, MonkSettings.AutoTrueNorth, false)
            && meleeReachable
            && target is not { IsOmnidirectional: true }
            && level >= TrueNorthLevel
            && !HasStatus(frame, TrueNorthStatus)
            && frame.ExecutionWindow.RemainingWeaveCapacity >= 1
            && Ready(frame, TrueNorth)
            && PickGcd(frame, context, forecast: true) is { Outcome: ResolverOutcome.Execute, Intent.Kind: ActionKind.Gcd } nextGcd
            && FrameQuery.Action(frame, nextGcd.Intent.ActionKey)?.ResolvedId is { } nextGcdId
            && JobActionPositional.Of(nextGcdId) is JobActionPositional.Rear or JobActionPositional.Flank)
        {
            return SelfOgcd(TrueNorth);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult PickDowntimeGcd(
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

    private bool TryPickBlitz(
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

    private ActionCatalogEntry? PickPerfectBalanceGcd(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool useAoe,
        bool useAoeFinishers,
        bool forecast)
    {
        // 若已有混合双命轮（梦幻斗舞）或仅有太阳命轮（需太阴），或双命轮皆无（先开太阴）：构建 3 枚同形（优先魔猿）
        var wantDistinct = IsLunarNadiOpen(in gauge) && !IsSolarNadiOpen(in gauge);

        if (!wantDistinct)
        {
            var desired = DetermineSameChakraTarget(in gauge);
            if (desired == MonkBeastChakra.OpoOpo)
            {
                if (useAoe && Ready(frame, ArmOfTheDestroyer, forecast))
                    return ArmOfTheDestroyer;
                if (PickOpoOpoSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } opo)
                    return opo;
            }
            else if (desired == MonkBeastChakra.Raptor)
            {
                if (useAoeFinishers && Ready(frame, FourPointFury, forecast))
                    return FourPointFury;
                if (PickRaptorSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } rap)
                    return rap;
            }
            else if (desired == MonkBeastChakra.Coeurl)
            {
                if (useAoeFinishers && Ready(frame, Rockbreaker, forecast))
                    return Rockbreaker;
                if (PickCoeurlSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } coe)
                    return coe;
            }
        }

        // 需要太阳命轮（或同形已走歪为不同形）：补全尚未拥有的身形
        var hasOpo = HasBeastChakra(in gauge, MonkBeastChakra.OpoOpo);
        var hasRaptor = HasBeastChakra(in gauge, MonkBeastChakra.Raptor);
        var hasCoeurl = HasBeastChakra(in gauge, MonkBeastChakra.Coeurl);

        if (!hasOpo)
        {
            if (useAoe && Ready(frame, ArmOfTheDestroyer, forecast))
                return ArmOfTheDestroyer;
            if (PickOpoOpoSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } opo)
                return opo;
        }

        if (!hasRaptor)
        {
            if (useAoeFinishers && Ready(frame, FourPointFury, forecast))
                return FourPointFury;
            if (PickRaptorSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } rap)
                return rap;
        }

        if (!hasCoeurl)
        {
            if (useAoeFinishers && Ready(frame, Rockbreaker, forecast))
                return Rockbreaker;
            if (PickCoeurlSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } coe)
                return coe;
        }

        return useAoe && Ready(frame, ArmOfTheDestroyer, forecast)
            ? ArmOfTheDestroyer
            : PickOpoOpoSingle(frame, level, in gauge, target, withinMeleeRange, forecast);
    }

    private MonkBeastChakra DetermineSameChakraTarget(in MonkGauge gauge)
    {
        if (gauge.BeastChakra1 == MonkBeastChakra.None)
            return MonkBeastChakra.OpoOpo;

        if (gauge.BeastChakra2 == MonkBeastChakra.None || gauge.BeastChakra1 == gauge.BeastChakra2)
            return gauge.BeastChakra1;

        // 已有两枚不同兽形时若尚无太阳命轮，则改凑三异形凤凰舞（比翻天脚多 300 威力）。
        if (!IsSolarNadiOpen(in gauge))
            return ThirdDistinctChakra(gauge.BeastChakra1, gauge.BeastChakra2);

        return MonkBeastChakra.OpoOpo;
    }

    private static MonkBeastChakra ThirdDistinctChakra(MonkBeastChakra a, MonkBeastChakra b)
    {
        if (a != MonkBeastChakra.OpoOpo && b != MonkBeastChakra.OpoOpo)
            return MonkBeastChakra.OpoOpo;
        if (a != MonkBeastChakra.Raptor && b != MonkBeastChakra.Raptor)
            return MonkBeastChakra.Raptor;
        return MonkBeastChakra.Coeurl;
    }

    private static ActionCatalogEntry? PickAoeFormGcd(ICombatFrame frame, byte level, bool hasFormless, bool useAoeFinishers, bool areaOnly, bool forecast)
    {
        if (!hasFormless && !areaOnly)
        {
            // 同步到 30–44 级时用单体盗龙推进到地烈劲，避免一直重复破坏神冲。
            if (HasStatus(frame, RaptorFormStatus) && (!useAoeFinishers || level is >= RockbreakerLevel and < FourPointFuryLevel))
                return null;
            if (HasStatus(frame, CoeurlFormStatus) && !useAoeFinishers)
                return null;
        }
        if (!hasFormless && HasStatus(frame, CoeurlFormStatus) && level >= RockbreakerLevel && Ready(frame, Rockbreaker, forecast))
            return Rockbreaker;
        if (!hasFormless && HasStatus(frame, RaptorFormStatus) && level >= FourPointFuryLevel && Ready(frame, FourPointFury, forecast))
            return FourPointFury;
        return Ready(frame, ArmOfTheDestroyer, forecast) ? ArmOfTheDestroyer : null;
    }

    private static ActionCatalogEntry? PickSingleFormGcd(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool hasFormless,
        bool forecast)
    {
        if (!hasFormless)
        {
            if (HasStatus(frame, CoeurlFormStatus)
                && PickCoeurlSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } coeurl)
            {
                return coeurl;
            }

            if (HasStatus(frame, RaptorFormStatus)
                && PickRaptorSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } raptor)
            {
                return raptor;
            }
        }

        return PickOpoOpoSingle(frame, level, in gauge, target, withinMeleeRange, forecast);
    }

    private static ActionCatalogEntry? PickOpoOpoSingle(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool forecast)
    {
        if (level >= DragonKickLevel && gauge.OpoOpoFury == 0 && ReadyOnTarget(frame, DragonKick, target, withinMeleeRange, forecast))
            return DragonKick;
        return ReadyOnTarget(frame, Bootshine, target, withinMeleeRange, forecast) ? Bootshine : null;
    }

    private static ActionCatalogEntry? PickRaptorSingle(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool forecast)
    {
        if (level >= TwinSnakesLevel && gauge.RaptorFury == 0 && ReadyOnTarget(frame, TwinSnakes, target, withinMeleeRange, forecast))
            return TwinSnakes;
        return ReadyOnTarget(frame, TrueStrike, target, withinMeleeRange, forecast) ? TrueStrike : null;
    }

    private static ActionCatalogEntry? PickCoeurlSingle(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool forecast)
    {
        if (level >= DemolishLevel && gauge.CoeurlFury == 0 && ReadyOnTarget(frame, Demolish, target, withinMeleeRange, forecast))
            return Demolish;
        return ReadyOnTarget(frame, SnapPunch, target, withinMeleeRange, forecast) ? SnapPunch : null;
    }

    private bool IsLunarNadiOpen(in MonkGauge gauge) =>
        gauge.Nadi != MonkNadi.None ? (gauge.Nadi & MonkNadi.Lunar) != 0 : _lunarOpen;

    private bool IsSolarNadiOpen(in MonkGauge gauge) =>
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

    private static byte CountBeastChakras(in MonkGauge gauge)
    {
        byte count = 0;
        if (gauge.BeastChakra1 != MonkBeastChakra.None) count++;
        if (gauge.BeastChakra2 != MonkBeastChakra.None) count++;
        if (gauge.BeastChakra3 != MonkBeastChakra.None) count++;
        return count;
    }

    private static bool HasBeastChakra(in MonkGauge gauge, MonkBeastChakra kind) =>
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

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange, bool forecast = false) =>
        Ready(frame, action, forecast) && CanReach(frame, action, target, withinRange);

    private DungeonPackMetrics MeasureTrashCached(ICombatFrame frame, in EntitySnapshot target)
    {
        if (_trashCacheSampledAtMs == frame.Header.SampledAtMs
            && _trashCacheSessionId == frame.Header.RuntimeSessionId
            && _trashCacheTargetId == target.ObjectId
            && _trashCacheEntities.Equals(frame.Entities))
        {
            return _trashCacheValue;
        }

        var metrics = DungeonTrashQuery.Measure(frame, target);
        _trashCacheSampledAtMs = frame.Header.SampledAtMs;
        _trashCacheSessionId = frame.Header.RuntimeSessionId;
        _trashCacheTargetId = target.ObjectId;
        _trashCacheEntities = frame.Entities;
        _trashCacheValue = metrics;
        return metrics;
    }

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong? targetObjectId)
    {
        var targetId = targetObjectId is > 0 ? targetObjectId.Value : 0UL;
        if (_raidCacheSampledAtMs == frame.Header.SampledAtMs
            && _raidCacheSessionId == frame.Header.RuntimeSessionId
            && _raidCacheTargetId == targetId
            && _raidCacheStatuses.Equals(frame.Statuses))
        {
            return _raidCacheRemainingMs;
        }

        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource: true);
        _raidCacheSampledAtMs = frame.Header.SampledAtMs;
        _raidCacheSessionId = frame.Header.RuntimeSessionId;
        _raidCacheTargetId = targetId;
        _raidCacheStatuses = frame.Statuses;
        _raidCacheRemainingMs = remaining;
        return remaining;
    }

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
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

    private static int ChakraLineHits(ICombatFrame frame, EntitySnapshot? target)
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

    private static byte ReadPerfectBalanceStacks(ICombatFrame frame)
    {
        var pb = FrameQuery.Status(frame, frame.Player.ObjectId, PerfectBalanceStatus);
        return pb is { RemainingMs: null or > 0 } ? (pb.Value.Stacks ?? (byte)1) : (byte)0;
    }

    private static bool IsPerfectBalanceRecentlyUsed(ICombatFrame frame) =>
        FrameQuery.RecentlyUsedAction(frame, PerfectBalance.Key, PerfectBalanceProtectGraceMs)
        || (FrameQuery.Action(frame, PerfectBalance.Key) is { NextChargeRemainingMs: > 0 and <= PerfectBalanceRecastMs } pb
            && PerfectBalanceRecastMs - pb.NextChargeRemainingMs <= PerfectBalanceProtectGraceMs);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) is > 0;

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    private static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
}
