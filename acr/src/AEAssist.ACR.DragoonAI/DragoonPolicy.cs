using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>按 7.58 龙骑士 5 段双循环、天龙眼、苍天龙血与时间轴/团辅对齐选择零分配动作。</summary>
internal sealed class DragoonPolicy(ICombatTimeline? timelineSource = null)
{
    private const long CountdownPullLeadMs = 500;
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 4_500;
    private const long UrgentProcMs = 4_500;
    private const long OpenerWindowMs = 15_000;
    private const long OpenerLitanyMinElapsedMs = 4_500;
    private const long PowerSurgeRefreshThresholdMs = 16_000;
    private const long DotRefreshThresholdMs = 11_000;
    private const long SecondaryDotRefreshThresholdMs = 5_000;
    private const long CoreBuffWaitMs = 2_500;
    private const long StardiverMinGcdRemainingMs = 1_200;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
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
    public byte FirstmindsFocus { get; private set; }
    public bool LifeActive { get; private set; }
    public long LifeRemainingMs { get; private set; }
    public long PowerSurgeRemainingMs { get; private set; }
    public long LanceChargeRemainingMs { get; private set; }
    public long LanceChargeCooldownMs { get; private set; }
    public long BattleLitanyRemainingMs { get; private set; }
    public long BattleLitanyCooldownMs { get; private set; }
    public long GeirskogulCooldownMs { get; private set; }
    public bool HasDiveReady { get; private set; }
    public bool HasNastrondReady { get; private set; }
    public bool HasDragonsFlight { get; private set; }
    public bool HasStarcrossReady { get; private set; }
    public bool HasDraconianFire { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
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
        FirstmindsFocus = 0;
        LifeActive = false;
        LifeRemainingMs = 0;
        PowerSurgeRemainingMs = 0;
        LanceChargeRemainingMs = 0;
        LanceChargeCooldownMs = 0;
        BattleLitanyRemainingMs = 0;
        BattleLitanyCooldownMs = 0;
        GeirskogulCooldownMs = 0;
        HasDiveReady = false;
        HasNastrondReady = false;
        HasDragonsFlight = false;
        HasStarcrossReady = false;
        HasDraconianFire = false;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        var gauge = frame.JobGauge?.Dragoon;
        FirstmindsFocus = gauge?.FirstmindsFocus ?? 0;
        LifeActive = gauge?.IsLifeOfTheDragonActive ?? false;
        LifeRemainingMs = gauge is { IsLifeOfTheDragonActive: true } g ? Math.Max(0, g.LifeOfTheDragonRemainingMs) : 0;
        PowerSurgeRemainingMs = Math.Max(0, Remaining(frame, PowerSurgeStatus));
        LanceChargeRemainingMs = Math.Max(0, Remaining(frame, LanceChargeStatus));
        LanceChargeCooldownMs = Cooldown(frame, LanceCharge);
        BattleLitanyRemainingMs = Math.Max(0, Remaining(frame, BattleLitanyStatus));
        BattleLitanyCooldownMs = Cooldown(frame, BattleLitany);
        GeirskogulCooldownMs = Cooldown(frame, Geirskogul);
        HasDiveReady = Remaining(frame, DiveReadyStatus) > 0;
        HasNastrondReady = Remaining(frame, NastrondReadyStatus) > 0;
        HasDragonsFlight = Remaining(frame, DragonsFlightStatus) > 0;
        HasStarcrossReady = Remaining(frame, StarcrossReadyStatus) > 0;
        HasDraconianFire = Remaining(frame, DraconianFireStatus) > 0;
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested)
            ? suggested
            : PickGcd(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "drg-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested)
            ? suggested
            : PickOgcd(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "drg-ogcd", in result);
        return result;
    }

    private void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, IResolverContext? context, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate))
            return false;

        var maxRange = MaxRangeForKey(advice.ActionKey);
        if (!DragoonTargeting.CanAim(frame, candidate, advice.ActionKey, maxRange))
            return false;

        var lineHits = frame.Player.PositionYalms is { } origin && candidate.PositionYalms is { } pos
            ? DragoonTargeting.CountLineHits(origin, pos, frame.Player.FacingRadians, frame.Entities.Span, DoomSpikeLineLength)
            : 1;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, context, candidate, lineHits)
            : PickOgcd(frame, context, candidate, lineHits);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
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

    internal ResolverResult PickGcd(ICombatFrame frame, ICallbackContext? context = null,
        EntitySnapshot? aimedAt = null, int? lineHits = null, bool forecast = false)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out _))
            return ResolverResult.NoDecision;

        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return CountdownPull(frame, context);

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack)
        {
            if (TargetQuery.TryAttackTarget(frame, out var preTarget, out var preNative, RangedReach)
                && preTarget.InCombat == true)
            {
                _timeline.Refresh(timelineSource);
                var preDist = FrameQuery.HitboxDistanceYalms(frame.Player, preTarget);
                var preHits = LineHits(frame, preTarget, lineHits);
                var preAoe = !frame.AoeDisabled && level >= DoomSpikeLevel && preHits >= 3;
                var preDraconianFire = Remaining(frame, DraconianFireStatus) > 0;

                if (preAoe)
                {
                    if (preDraconianFire && level >= DraconianFuryLevel
                        && ReadyOnTarget(frame, DraconianFury, preTarget, preDist, DoomSpikeLineLength, preNative, forecast))
                        return HostileGcd(DraconianFury, preTarget);
                    if (ReadyOnTarget(frame, DoomSpike, preTarget, preDist, DoomSpikeLineLength, preNative, forecast))
                        return HostileGcd(DoomSpike, preTarget);
                }

                if (preDraconianFire && level >= RaidenThrustLevel
                    && ReadyOnTarget(frame, RaidenThrust, preTarget, preDist, MeleeRange, preNative, forecast))
                    return HostileGcd(RaidenThrust, preTarget);
                if (ReadyOnTarget(frame, TrueThrust, preTarget, preDist, MeleeRange, preNative, forecast))
                    return HostileGcd(TrueThrust, preTarget);
                if (level >= PiercingTalonLevel
                    && ReadyOnTarget(frame, PiercingTalon, preTarget, preDist, RangedReach, preNative, forecast))
                    return HostileGcd(PiercingTalon, preTarget);
            }

            return ResolverResult.NoDecision;
        }

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var gcdMs = GcdDuration(frame);
        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);

        var hits = LineHits(frame, target, lineHits);
        var aoe = !frame.AoeDisabled && level >= DoomSpikeLevel && hits >= 3;
        var comboAction = frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0u;
        var draconianFire = Remaining(frame, DraconianFireStatus) > 0;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DragoonSettings.DungeonSaveBurst, true);

        // 群体 3 段连击（3+ 直线目标）
        if (aoe)
        {
            if (comboAction == SonicThrustId && level >= CoerthanTormentLevel
                && ReadyOnTarget(frame, CoerthanTorment, target, distance, DoomSpikeLineLength, native, forecast))
                return HostileGcd(CoerthanTorment, target);

            if (comboAction is DoomSpikeId or DraconianFuryId && level >= SonicThrustLevel
                && ReadyOnTarget(frame, SonicThrust, target, distance, DoomSpikeLineLength, native, forecast))
                return HostileGcd(SonicThrust, target);

            if (draconianFire && level >= DraconianFuryLevel
                && ReadyOnTarget(frame, DraconianFury, target, distance, DoomSpikeLineLength, native, forecast))
                return HostileGcd(DraconianFury, target);

            if (ReadyOnTarget(frame, DoomSpike, target, distance, DoomSpikeLineLength, native, forecast))
                return HostileGcd(DoomSpike, target);
        }

        // 近战范围内优先维持单体 5 段交替连击
        var meleeEntry = comboAction == 0 && draconianFire && level >= RaidenThrustLevel ? RaidenThrust : TrueThrust;
        if (CanReach(frame, meleeEntry, target, distance, MeleeRange))
        {
            if (comboAction is FangAndClawId or WheelingThrustId && level >= DrakesbaneLevel
                && ReadyOnTarget(frame, Drakesbane, target, distance, MeleeRange, native, forecast))
                return HostileGcd(Drakesbane, target);

            if (comboAction is FullThrustId or HeavensThrustId && level >= FangAndClawLevel
                && ReadyOnTarget(frame, FangAndClaw, target, distance, MeleeRange, native, forecast))
                return HostileGcd(FangAndClaw, target);

            if (comboAction is ChaosThrustId or ChaoticSpringId && level >= WheelingThrustLevel
                && ReadyOnTarget(frame, WheelingThrust, target, distance, MeleeRange, native, forecast))
                return HostileGcd(WheelingThrust, target);

            if (comboAction is VorpalThrustId or LanceBarrageId && level >= FullThrustLevel
                && ReadyOnTarget(frame, FullThrust, target, distance, MeleeRange, native, forecast))
                return HostileGcd(FullThrust, target);

            if (comboAction is DisembowelId or SpiralBlowId && level >= ChaosThrustLevel)
            {
                var dotStatusId = level >= ChaoticSpringLevel ? ChaoticSpringStatus : ChaosThrustStatus;
                var primaryDot = FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0;
                if (aimedAt is null
                    && (primaryDot > DotRefreshThresholdMs || _timeline.IsDotBlacklisted(target.DataId))
                    && fightRemainingMs >= FightEndDumpMs
                    && downtimeInMs >= 10_000
                    && TryFindSecondaryDotTarget(frame, target.ObjectId, level, saveBurst,
                        DotRefreshThresholdMs, forecast, out var secondaryTarget))
                {
                    return HostileGcd(ChaosThrust, secondaryTarget);
                }

                if (ReadyOnTarget(frame, ChaosThrust, target, distance, MeleeRange, native, forecast))
                    return HostileGcd(ChaosThrust, target);
            }

            if (comboAction is TrueThrustId or RaidenThrustId)
            {
                if (ShouldTakeDisembowelBranch(frame, target, level, gcdMs, nowMs, fightRemainingMs, downtimeInMs,
                        saveBurst, allowSecondaryDot: aimedAt is null, forecast)
                    && ReadyOnTarget(frame, Disembowel, target, distance, MeleeRange, native, forecast))
                    return HostileGcd(Disembowel, target);

                if (level >= VorpalThrustLevel
                    && ReadyOnTarget(frame, VorpalThrust, target, distance, MeleeRange, native, forecast))
                    return HostileGcd(VorpalThrust, target);
            }

            if (draconianFire && level >= RaidenThrustLevel
                && ReadyOnTarget(frame, RaidenThrust, target, distance, MeleeRange, native, forecast))
                return HostileGcd(RaidenThrust, target);

            if (ReadyOnTarget(frame, TrueThrust, target, distance, MeleeRange, native, forecast))
                return HostileGcd(TrueThrust, target);
        }

        // 远离近战时：若主目标在 10 米内且龙枪临期则以死天枪→音速刺续龙枪，否则使用贯穿尖过渡
        var lineCheckEntry = comboAction is DoomSpikeId or DraconianFuryId
            ? SonicThrust
            : (draconianFire && level >= DraconianFuryLevel ? DraconianFury : DoomSpike);
        if (aimedAt is null && !frame.AoeDisabled && level >= SonicThrustLevel
            && CanReach(frame, lineCheckEntry, target, distance, DoomSpikeLineLength))
        {
            var powerSurgeLeft = Remaining(frame, PowerSurgeStatus);
            if (comboAction is DoomSpikeId or DraconianFuryId
                && ReadyOnTarget(frame, SonicThrust, target, distance, DoomSpikeLineLength, native, forecast))
                return HostileGcd(SonicThrust, target);

            var refreshBeforeGap = fightRemainingMs > 12_000 && powerSurgeLeft <= 20_000
                && (downtimeInMs is > 0 and <= 6_000 || AllTargetsUntargetableSoon(nowMs, 6_000));
            if (powerSurgeLeft <= 5_400 || refreshBeforeGap)
            {
                if (draconianFire && level >= DraconianFuryLevel
                    && ReadyOnTarget(frame, DraconianFury, target, distance, DoomSpikeLineLength, native, forecast))
                    return HostileGcd(DraconianFury, target);

                if (ReadyOnTarget(frame, DoomSpike, target, distance, DoomSpikeLineLength, native, forecast))
                    return HostileGcd(DoomSpike, target);
            }
        }

        return level >= PiercingTalonLevel && ReadyOnTarget(frame, PiercingTalon, target, distance, RangedReach, native, forecast)
            ? HostileGcd(PiercingTalon, target)
            : ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, ICallbackContext? context = null,
        EntitySnapshot? aimedAt = null, int? lineHits = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = downtimeInMs is > 0 and <= DowntimeDumpMs;
        var downtimeBurstHold = downtimeInMs is > 0 and <= 10_000;
        var litanyBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs, 35_000);
        var shortBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs, 30_000);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DragoonSettings.DungeonSaveBurst, true);
        var pack = MeasureTrashCached(frame, target);
        var trashSave = pack.IsDungeonTrash && saveBurst;
        var holdLongTrashBurst = trashSave && !pack.HasHealthyPack();
        var holdShortTrashBurst = trashSave && pack.IsDyingPack();

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var hits = LineHits(frame, target, lineHits);
        var aoe = !frame.AoeDisabled && level >= DoomSpikeLevel && hits >= 3;
        var comboAction = frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0u;

        var powerSurgeLeft = Remaining(frame, PowerSurgeStatus);
        var openerWaitingPowerSurge = level >= DisembowelLevel
            && frame.Encounter.CombatElapsedMs is >= 0 and < OpenerWindowMs
            && powerSurgeLeft <= 0;
        var openerEarlyForLitany = frame.Encounter.CombatElapsedMs is >= 0 and < OpenerLitanyMinElapsedMs;

        var lanceChargeLeft = Remaining(frame, LanceChargeStatus);
        var battleLitanyLeft = Remaining(frame, BattleLitanyStatus);
        var lifeLeft = gauge.IsLifeOfTheDragonActive ? Math.Max(0, gauge.LifeOfTheDragonRemainingMs) : 0;
        var raidBuffLeft = ReadRaidBuffRemainingCached(frame, target.ObjectId);
        var inOwnBurst = lanceChargeLeft > 0 || battleLitanyLeft > 0 || lifeLeft > 0;
        var inHighBuff = inOwnBurst || raidBuffLeft > 0;

        var lanceChargeCd = Cooldown(frame, LanceCharge);
        var battleLitanyCd = Cooldown(frame, BattleLitany);
        var geirskogulCd = Cooldown(frame, Geirskogul);
        var hasPartyLitany = HasStatus(frame, BattleLitanyStatus);
        var lifeSurgeLeft = Remaining(frame, LifeSurgeStatus);
        var starcrossLeft = Remaining(frame, StarcrossReadyStatus);
        var nastrondLeft = Remaining(frame, NastrondReadyStatus);
        var dragonsFlightLeft = Remaining(frame, DragonsFlightStatus);
        var diveReadyLeft = Remaining(frame, DiveReadyStatus);

        var moving = frame.Player.IsMoving == true;
        var holdJumpMoving = moving && SettingQuery.ReadBoolOrDefault(context, DragoonSettings.HoldJumpWhileMoving, true);
        var stardiverCd = Cooldown(frame, Stardiver);
        var elapsedInCurrentGcdMs = Math.Max(0, GcdDuration(frame) - (frame.ExecutionWindow.GcdRemainingMs ?? 0));
        var stardiverSingleWeaveBusy = frame.ExecutionWindow.ConfirmedWeaveCount > 0
            && stardiverCd < long.MaxValue
            && (StardiverRecastMs - stardiverCd) <= elapsedInCurrentGcdMs;

        var dashSafe = frame.WorldHints.IsDashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement;

        // 1. 临期预备与即将过期的苍天龙血坠星冲抢救（防止过期）
        if (starcrossLeft is > 0 and <= UrgentProcMs && ReadyOnTarget(frame, Starcross, target, distance, DiveRange, native))
            return HostileOgcd(Starcross, target);
        if (nastrondLeft is > 0 and <= UrgentProcMs && ReadyOnTarget(frame, Nastrond, target, distance, DragonLineLength, native))
            return HostileOgcd(Nastrond, target);
        if (dashSafe && level >= StardiverLevel && lifeLeft is > 0 and <= UrgentProcMs
            && ReadyOnTarget(frame, Stardiver, target, distance, DiveRange, native))
            return HostileOgcd(Stardiver, target);
        if (dragonsFlightLeft is > 0 and <= UrgentProcMs && ReadyOnTarget(frame, RiseOfTheDragon, target, distance, DiveRange, native))
            return HostileOgcd(RiseOfTheDragon, target);
        if (diveReadyLeft is > 0 and <= UrgentProcMs && ReadyOnTarget(frame, MirageDive, target, distance, DiveRange, native))
            return HostileOgcd(MirageDive, target);

        // 2. 爆发药（可选开关，双数分钟战斗连祷窗开启）
        if (SettingQuery.ReadBoolOrDefault(context, DragoonSettings.Potion, false)
            && !frame.BurstDisabled
            && !holdLongTrashBurst
            && !openerWaitingPowerSurge
            && !litanyBurstHold
            && !downtimeBurstHold
            && (battleLitanyLeft > 0 || (level >= BattleLitanyLevel && !openerEarlyForLitany && battleLitanyCd <= 2_500))
            && FrameQuery.ActionReady(frame, Potion.Key))
            return IntentBuild.Potion(Potion.Key);

        // 3. 猛枪 (60s) 与 战斗连祷 (120s) 与 武神枪 (60s -> 苍天龙血)
        var waitForLitany = level >= BattleLitanyLevel && !frame.BurstDisabled && !litanyBurstHold && battleLitanyCd is > 0 and <= 6_000;
        if (level >= LanceChargeLevel && !frame.BurstDisabled && !holdShortTrashBurst && !openerWaitingPowerSurge
            && !shortBurstHold && !downtimeBurstHold && !waitForLitany
            && fightRemainingMs > 6_000
            && Ready(frame, LanceCharge))
            return SelfOgcd(LanceCharge);

        if (level >= BattleLitanyLevel && !frame.BurstDisabled && !holdLongTrashBurst && !openerWaitingPowerSurge && !openerEarlyForLitany
            && !litanyBurstHold && !downtimeBurstHold && !hasPartyLitany
            && fightRemainingMs > 8_000
            && Ready(frame, BattleLitany))
            return SelfOgcd(BattleLitany);

        var waitForLanceCharge = level >= LanceChargeLevel && !frame.BurstDisabled && lanceChargeLeft == 0
            && (lanceChargeCd <= 5_000 || shortBurstHold);
        if (level >= GeirskogulLevel && !frame.BurstDisabled && !holdShortTrashBurst && !openerWaitingPowerSurge
            && !waitForLanceCharge && !downtimeBurstHold
            && fightRemainingMs > 6_000
            && ReadyOnTarget(frame, Geirskogul, target, distance, DragonLineLength, native))
            return HostileOgcd(Geirskogul, target);

        // 核心 Buff（猛枪 / 战斗连祷 / 武神枪）即将就位时短暂等待齐开，避免高威能力技提前空泄。
        var lanceChargeImminent = level >= LanceChargeLevel && !frame.BurstDisabled && !holdShortTrashBurst
            && !downtimeBurstHold && !shortBurstHold && !waitForLitany && fightRemainingMs > 6_000
            && lanceChargeLeft == 0 && lanceChargeCd <= CoreBuffWaitMs;
        var battleLitanyWaitUntilReadyMs = openerEarlyForLitany && frame.Encounter.CombatElapsedMs is { } elapsedMs
            ? Math.Max(battleLitanyCd, OpenerLitanyMinElapsedMs - elapsedMs)
            : battleLitanyCd;
        var battleLitanyImminent = level >= BattleLitanyLevel && !frame.BurstDisabled && !holdLongTrashBurst
            && !downtimeBurstHold && !litanyBurstHold && !hasPartyLitany && fightRemainingMs > 8_000
            && battleLitanyLeft == 0 && battleLitanyWaitUntilReadyMs <= CoreBuffWaitMs;
        var geirskogulImminent = level >= GeirskogulLevel && !frame.BurstDisabled && !holdShortTrashBurst
            && !downtimeBurstHold && !waitForLanceCharge && fightRemainingMs > 6_000
            && lifeLeft == 0 && geirskogulCd <= CoreBuffWaitMs;
        var waitForCoreBuffs = !fightEnding && !downtimeImminent
            && (lanceChargeImminent || battleLitanyImminent || geirskogulImminent);

        // 4. 龙剑按下一发战技的射程判断，直线群攻不要求贴身；88+ 四人本小怪留 1 层给 Boss。
        var lifeSurgeState = FrameQuery.Action(frame, LifeSurge.Key);
        var lifeSurgeAllowedInTrash = !trashSave
            || (!pack.IsDyingPack()
                && (level < EnhancedLifeSurgeLevel
                    || (lifeSurgeState?.MaximumCharges ?? 1) < 2
                    || NearChargeCap(lifeSurgeState, 3 * GcdDuration(frame))));
        if (level >= LifeSurgeLevel && lifeSurgeLeft == 0 && !openerWaitingPowerSurge
            && !stardiverSingleWeaveBusy
            && lifeSurgeAllowedInTrash
            && (aoe ? CanReach(frame, DoomSpike, target, distance, DoomSpikeLineLength)
                    : CanReach(frame, TrueThrust, target, distance, MeleeRange))
            && ShouldUseLifeSurge(level, aoe, comboAction, inHighBuff, fightEnding)
            && Ready(frame, LifeSurge))
            return SelfOgcd(LifeSurge);

        // 5. 天龙点睛防溢出：2 层时在下一发龙眼雷电/龙眼苍穹前必泄，或在爆发/终战/停手前打出；四人本残血小怪不溢出时留层。
        var nextGrantsFocus = comboAction is DrakesbaneId or CoerthanTormentId
            || (comboAction == 0 && Remaining(frame, DraconianFireStatus) > 0);
        if (level >= WyrmwindThrustLevel && gauge.FirstmindsFocus >= WyrmwindFocusCost
            && !stardiverSingleWeaveBusy
            && (!holdShortTrashBurst || nextGrantsFocus)
            && (nextGrantsFocus
                || (!waitForCoreBuffs
                    && (inHighBuff || fightEnding || downtimeImminent || lanceChargeCd > 12_500 || frame.BurstDisabled)))
            && ReadyOnTarget(frame, WyrmwindThrust, target, distance, DragonLineLength, native))
            return HostileOgcd(WyrmwindThrust, target);

        // 6. 爆发期高威能力技倾泻：渡星冲 -> 死者之岸 -> 坠星冲（高动画锁单插） -> 龙炎冲 -> 龙炎升
        if (level >= StarcrossLevel && starcrossLeft > 0
            && !stardiverSingleWeaveBusy
            && (!waitForCoreBuffs || starcrossLeft <= 6_000 || fightEnding || downtimeImminent)
            && ReadyOnTarget(frame, Starcross, target, distance, DiveRange, native))
            return HostileOgcd(Starcross, target);

        if (level >= NastrondLevel && nastrondLeft > 0
            && !stardiverSingleWeaveBusy
            && (!waitForCoreBuffs || nastrondLeft <= 6_000 || fightEnding || downtimeImminent)
            && ReadyOnTarget(frame, Nastrond, target, distance, DragonLineLength, native))
            return HostileOgcd(Nastrond, target);

        var stardiverCleanWeave = frame.ExecutionWindow is { ConfirmedWeaveCount: 0, SubmittedWeaveReservations: 0 }
            && frame.ExecutionWindow.GcdRemainingMs is null or 0 or >= StardiverMinGcdRemainingMs;
        var stardiverUrgent = lifeLeft <= 6_000 || fightEnding || downtimeImminent;
        if (dashSafe && level >= StardiverLevel && lifeLeft > 0
            && (stardiverUrgent || (!waitForCoreBuffs && !holdJumpMoving && stardiverCleanWeave))
            && ReadyOnTarget(frame, Stardiver, target, distance, DiveRange, native))
            return HostileOgcd(Stardiver, target);

        if (dashSafe && level >= DragonfireDiveLevel && !frame.BurstDisabled && !holdLongTrashBurst && !openerWaitingPowerSurge
            && !litanyBurstHold && !downtimeBurstHold && !waitForCoreBuffs && !stardiverSingleWeaveBusy
            && (!holdJumpMoving || fightEnding || downtimeImminent)
            && (inHighBuff || fightEnding || (battleLitanyCd > 15_000 && lanceChargeCd > 15_000))
            && ReadyOnTarget(frame, DragonfireDive, target, distance, DiveRange, native))
            return HostileOgcd(DragonfireDive, target);

        if (level >= RiseOfTheDragonLevel && dragonsFlightLeft > 0
            && !stardiverSingleWeaveBusy
            && (dragonsFlightLeft <= 8_000 || fightEnding || downtimeImminent || (!waitForCoreBuffs && inHighBuff))
            && ReadyOnTarget(frame, RiseOfTheDragon, target, distance, DiveRange, native))
            return HostileOgcd(RiseOfTheDragon, target);

        // 7. 高跳 / 跳跃（30s CD 对齐循环）与 双幻象冲（向猛枪 / 武神枪爆发窗对齐）
        var holdJumpForBurst = !frame.BurstDisabled && !fightEnding && !downtimeImminent
            && ((lanceChargeCd is > 0 and <= 3_000 && lanceChargeLeft == 0 && !shortBurstHold)
                || (battleLitanyWaitUntilReadyMs is > 0 and <= 3_000 && battleLitanyLeft == 0 && !litanyBurstHold && !hasPartyLitany && !holdLongTrashBurst)
                || (level >= GeirskogulLevel && !holdShortTrashBurst && lifeLeft == 0 && geirskogulCd is > 0 and <= 3_000));
        if (level >= JumpLevel && !openerWaitingPowerSurge && !holdJumpForBurst && !stardiverSingleWeaveBusy
            && (!holdJumpMoving || fightEnding || downtimeImminent)
            && !downtimeImminent
            && ReadyOnTarget(frame, Jump, target, distance, DiveRange, native))
            return HostileOgcd(Jump, target);

        var burstWindowDelayMs = Math.Max(
            level >= LanceChargeLevel && lanceChargeLeft == 0 && !shortBurstHold ? lanceChargeCd : 0,
            level >= GeirskogulLevel && lifeLeft == 0 && !holdShortTrashBurst ? geirskogulCd : 0);
        var holdMirageForBurst = !frame.BurstDisabled && !fightEnding && !downtimeImminent && diveReadyLeft > 6_000
            && ((burstWindowDelayMs is > 0 and <= 9_000
                    && diveReadyLeft > burstWindowDelayMs + 4_500
                    && fightRemainingMs > burstWindowDelayMs + 2_500
                    && downtimeInMs > burstWindowDelayMs + 2_500)
                || (battleLitanyWaitUntilReadyMs is > 0 and <= 3_500 && battleLitanyLeft == 0 && !litanyBurstHold && !hasPartyLitany && !holdLongTrashBurst)
                || waitForCoreBuffs);
        if (level >= MirageDiveLevel && diveReadyLeft > 0 && !holdMirageForBurst
            && !stardiverSingleWeaveBusy
            && ReadyOnTarget(frame, MirageDive, target, distance, DiveRange, native))
            return HostileOgcd(MirageDive, target);

        return ResolverResult.NoDecision;
    }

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

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong targetObjectId)
    {
        if (_raidCacheSampledAtMs == frame.Header.SampledAtMs
            && _raidCacheSessionId == frame.Header.RuntimeSessionId
            && _raidCacheTargetId == targetObjectId
            && _raidCacheStatuses.Equals(frame.Statuses))
        {
            return _raidCacheRemainingMs;
        }

        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource: true);
        _raidCacheSampledAtMs = frame.Header.SampledAtMs;
        _raidCacheSessionId = frame.Header.RuntimeSessionId;
        _raidCacheTargetId = targetObjectId;
        _raidCacheStatuses = frame.Statuses;
        _raidCacheRemainingMs = remaining;
        return remaining;
    }

    private static ResolverResult CountdownPull(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.ExecutionWindow.PrePullOpenMs is not (> 0 and { } countdown)
            || !SettingQuery.ReadBoolOrDefault(context, DragoonSettings.CountdownPull, true))
            return ResolverResult.NoDecision;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            || target is not ({ IsBoss: true } or { IsDummy: true }))
            return ResolverResult.StopLane;

        if (countdown > CountdownPullLeadMs)
            return ResolverResult.StopLane;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        if (ReadyOnTarget(frame, TrueThrust, target, distance, MeleeRange, native))
            return IntentBuild.Gcd(TrueThrust.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true);

        return ReadyOnTarget(frame, PiercingTalon, target, distance, RangedReach, native)
            ? IntentBuild.Gcd(PiercingTalon.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true)
            : ResolverResult.StopLane;
    }

    private bool ShouldTakeDisembowelBranch(ICombatFrame frame, in EntitySnapshot target, byte level, long gcdMs,
        long nowMs, long fightRemainingMs, long downtimeInMs, bool saveBurst, bool allowSecondaryDot, bool forecast)
    {
        if (level < DisembowelLevel)
            return false;

        var pack = MeasureTrashCached(frame, target);
        if (pack.IsDungeonTrash && saveBurst && pack.IsDyingPack())
            return false;

        var powerSurgeLeft = Remaining(frame, PowerSurgeStatus);
        if (level < ChaosThrustLevel)
            return powerSurgeLeft <= 4 * gcdMs;

        if (powerSurgeLeft <= PowerSurgeRefreshThresholdMs)
            return true;

        if (fightRemainingMs > 12_000 && powerSurgeLeft <= 20_000
            && (downtimeInMs is > 0 and <= 6_000 || AllTargetsUntargetableSoon(nowMs, 6_000)))
            return true;

        if (fightRemainingMs < 12_000 || downtimeInMs < 10_000)
            return false;

        var dotStatusId = level >= ChaoticSpringLevel ? ChaoticSpringStatus : ChaosThrustStatus;
        if (!_timeline.IsDotBlacklisted(target.DataId))
        {
            var dotRemaining = FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0;
            if (dotRemaining <= DotRefreshThresholdMs)
                return true;
        }

        return allowSecondaryDot
            && TryFindSecondaryDotTarget(frame, target.ObjectId, level, saveBurst,
                SecondaryDotRefreshThresholdMs, forecast, out _);
    }

    private bool TryFindSecondaryDotTarget(ICombatFrame frame, ulong primaryId, byte level, bool saveBurst,
        long refreshThresholdMs, bool forecast, out EntitySnapshot secondaryTarget)
    {
        Span<ulong> candidateIds = stackalloc ulong[8];
        var count = TargetSelection.Collect(frame, candidateIds);
        if (count <= 1)
        {
            secondaryTarget = default;
            return false;
        }

        var dotStatusId = level >= ChaoticSpringLevel ? ChaoticSpringStatus : ChaosThrustStatus;
        var bestRemaining = long.MaxValue;
        secondaryTarget = default;
        var found = false;

        for (var i = 0; i < count; i++)
        {
            var id = candidateIds[i];
            if (id == 0 || id == primaryId)
                continue;
            if (!FrameQuery.TryFindEntity(frame, id, out var candidate)
                || candidate is not { IsHostile: true, IsTargetable: true, IsDead: false }
                || _timeline.IsDotBlacklisted(candidate.DataId))
                continue;

            var candPack = MeasureTrashCached(frame, candidate);
            if (candPack.IsDungeonTrash && saveBurst && !candPack.HasHealthyPack())
                continue;

            var candDistance = FrameQuery.HitboxDistanceYalms(frame.Player, candidate);
            if (!ReadyOnTarget(frame, ChaosThrust, candidate, candDistance, MeleeRange, native: null, forecast))
                continue;

            var remaining = FrameQuery.OwnedStatusRemaining(frame, candidate.ObjectId, dotStatusId) ?? 0;
            if (remaining > refreshThresholdMs || remaining >= bestRemaining)
                continue;

            bestRemaining = remaining;
            secondaryTarget = candidate;
            found = true;
        }

        return found;
    }

    private bool AllTargetsUntargetableSoon(long nowMs, long windowMs)
    {
        if (timelineSource?.Current?.Targets is not { Count: > 0 } targets)
            return false;

        var checkAt = nowMs + windowMs;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.DespawnMs <= checkAt || target.SpawnMs > checkAt)
                continue;
            var intervals = target.Targetable;
            if (intervals.Count == 0)
                return false;
            for (var j = 0; j < intervals.Count; j++)
            {
                if (intervals[j].StartMs <= checkAt && intervals[j].EndMs > checkAt)
                    return false;
            }
        }
        return true;
    }

    private static bool ShouldUseLifeSurge(byte level, bool aoe, uint comboAction,
        bool inHighBuff, bool fightEnding)
    {
        if (aoe)
        {
            if (level >= CoerthanTormentLevel)
                return comboAction == SonicThrustId;
            return comboAction is DoomSpikeId or DraconianFuryId;
        }

        if (comboAction is VorpalThrustId or LanceBarrageId && level >= FullThrustLevel)
            return true;

        if (comboAction is FangAndClawId or WheelingThrustId && level >= DrakesbaneLevel)
            return true;

        if (level < FullThrustLevel && comboAction is TrueThrustId or RaidenThrustId)
            return true;

        // 满充能起手也等云蒸龙变，龙剑不作用于樱花的持续伤害。仅保留终战倾泻。
        if (!fightEnding)
            return false;

        return (comboAction is FullThrustId or HeavensThrustId && level >= FangAndClawLevel)
            || (comboAction is ChaosThrustId or ChaoticSpringId && level >= WheelingThrustLevel)
            || (inHighBuff && comboAction is DisembowelId or SpiralBlowId && level >= ChaosThrustLevel);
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

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs, long maxHoldMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;
        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= maxHoldMs && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    internal static bool TryState(ICombatFrame frame, out byte level, out DragoonGauge gauge)
    {
        gauge = frame.JobGauge?.Dragoon ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Dragoon, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Dragoon is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && Accepts(action, current) && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;

        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && Accepts(action, future);
    }

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target,
        float? distance, float maxRange, ulong? native = null, bool forecast = false) =>
        Ready(frame, action, native, forecast) && CanReach(frame, action, target, distance, maxRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target,
        float? distance, float maxRange)
    {
        if (target.IsHostile != true && FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId != target.ObjectId)
            return false;

        return TargetQuery.CanReach(frame, action.Key, target.ObjectId, distance is { } d && d <= maxRange);
    }

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || (charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon));

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native, RangedReach);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static int LineHits(ICombatFrame frame, in EntitySnapshot target, int? lineHits)
    {
        if (frame.AoeDisabled)
            return 1;
        if (lineHits is { } precomputed)
            return precomputed;
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } pos)
            return 1;
        return DragoonTargeting.CountLineHits(origin, pos, frame.Player.FacingRadians, frame.Entities.Span, DoomSpikeLineLength);
    }

    private static float MaxRangeForKey(ActionCatalogKey key)
    {
        if (key == DoomSpike.Key || key == DraconianFury.Key || key == SonicThrust.Key || key == CoerthanTorment.Key)
            return DoomSpikeLineLength;
        if (key == Geirskogul.Key || key == Nastrond.Key || key == WyrmwindThrust.Key)
            return DragonLineLength;
        return DiveRange;
    }

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : BaseGcdMs;

    private static long Cooldown(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? Math.Max(0, ms) : long.MaxValue;

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static ResolverResult HostileGcd(in ActionCatalogEntry action, in EntitySnapshot target) =>
        IntentBuild.Gcd(action.Key, ActionTarget.ForObjectId(target.ObjectId));

    private static ResolverResult HostileOgcd(in ActionCatalogEntry action, in EntitySnapshot target) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(target.ObjectId));

    private static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
}
