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
    private const long BreathRefreshMs = 6_000;
    private const long SongOfTormentRefreshMs = 3_000;
    private const long FinalStingWindowMs = 4_500;
    private const long StatusLandGuardMs = 2_500;
    private const long WaxingExitSafetyMs = 900;
    private const long TargetExitSafetyMs = 200;
    private const float PreQueueMeleeRangeBufferYalms = 0.75f;

    private readonly AcrTimelineView _timeline = new();
    public BlueMageMitigation Mitigation { get; } = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _packMetricsSampledAtMs = long.MinValue;
    private ulong _packMetricsTargetId;
    private int _packMetricsEntityCount = -1;
    private DungeonPackMetrics _packMetrics;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public bool WaxingActive { get; private set; }
    public bool WaningActive { get; private set; }
    public long WaxingRemainingMs { get; private set; }
    public long NightbloomCooldownMs { get; private set; }
    public int SurpanakhaCharges { get; private set; }
    public int WingedStacks { get; private set; }
    public int PlayerMp { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        Mitigation.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMetricsSampledAtMs = long.MinValue;
        _packMetricsTargetId = 0;
        _packMetricsEntityCount = -1;
        _packMetrics = default;
        WaxingActive = false;
        WaningActive = false;
        WaxingRemainingMs = 0;
        NightbloomCooldownMs = 0;
        SurpanakhaCharges = 0;
        WingedStacks = 0;
        PlayerMp = 0;
        Trace.Clear();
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

        WaxingRemainingMs = Math.Max(0, Remaining(frame, WaxingNocturneStatus));
        WaxingActive = WaxingRemainingMs > 0;
        WaningActive = HasStatus(frame, WaningNocturneStatus);
        NightbloomCooldownMs = Math.Max(0, FrameQuery.Action(frame, Nightbloom.Key)?.CooldownRemainingMs ?? 0);
        SurpanakhaCharges = FrameQuery.Action(frame, Surpanakha.Key)?.CurrentCharges ?? 0;
        WingedStacks = FrameQuery.Status(frame, frame.Player.ObjectId, WingedReprobationStatus)?.Stacks ?? 0;
        PlayerMp = (int)(frame.Player.CurrentMp ?? 0);
    }

    public ResolverResult Pull(ICombatFrame frame, ICallbackContext? context = null)
    {
        var result = PickPull(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "blu-pull", in result);
        return result;
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        var result = TrySuggested(frame, context, ActionKind.Gcd, out var suggested)
            ? suggested
            : PickGcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "blu-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext context)
    {
        var result = TrySuggested(frame, context, ActionKind.Ogcd, out var suggested)
            ? suggested
            : PickOgcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "blu-ogcd", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context = null)
    {
        var result = PickOgcd(frame, context: context);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "blu-idle-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ICallbackContext context, ActionKind kind, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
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
            ? PickGcd(frame, candidate, context: context)
            : PickOgcd(frame, candidate, context: context);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false, ICallbackContext? context = null)
    {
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
            return PickPrecombatGcd(frame, healEnabled, cleanseEnabled);

        if (cleanseEnabled && BlueMageHealing.SelectCleanse(frame) is { } cleanse)
            return cleanse;

        var waxingLeft = Remaining(frame, WaxingNocturneStatus);
        var party = new BlueMageParty(frame);
        if (healEnabled && BlueMageHealing.SelectHeal(frame, in party, emergencyOnly: waxingLeft > 0) is { } heal)
            return heal;

        if (healEnabled && waxingLeft == 0 && BlueMageHealing.SelectRaiseGcd(frame) is { } raise)
            return raise;

        if (!forecast && Mitigation.ShouldUseGobskin(frame))
            return IntentBuild.Gcd(Gobskin.Key, ActionTarget.Self);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= DowntimeHoldBurstMs;

        var gcdLeadMs = forecast ? 0L : QueueLeadMs(frame, ActionKind.Gcd);
        var targetAvailableMs = TargetAvailableRemainingMs(timelineSource?.Current, target, nowMs, nextDowntimeInMs);
        var swiftcastActive = HasStatus(frame, SwiftcastStatus);

        long EffectiveCastMs(ActionCatalogEntry action) =>
            swiftcastActive ? 0L : Math.Max(0L, FrameQuery.Action(frame, action.Key)?.CastTimeMs ?? 0L);

        bool CanCast(ActionCatalogEntry action, ulong? nativeTarget = null)
        {
            if (!Ready(frame, action, nativeTarget, forecast) || !CanCastWithMovement(frame, action))
                return false;
            if (forecast)
                return true;

            var commitMs = gcdLeadMs + EffectiveCastMs(action);
            if (waxingLeft > 0 && waxingLeft <= commitMs + WaxingExitSafetyMs)
                return false;

            return targetAvailableMs > commitMs + TargetExitSafetyMs;
        }

        bool CanReachTarget(ActionCatalogEntry action, float maxRange) =>
            IsTargetReachable(frame, action, target, maxRange, !forecast && gcdLeadMs > 0);

        var hits = CircleHits(frame, target, circleHits);
        var aoe = hits >= 3;
        var cleave2 = hits >= 2;
        var pack = MeasurePack(frame, in target);
        var saveBurstOnDyingTrash = dungeonSaveBurst && pack.IsDyingPack();
        var isUntimedDungeonBossFinish = dungeonSaveBurst
            && frame.Encounter.IsDungeon == true
            && !pack.IsDungeonTrash
            && target.IsDummy != true
            && fightRemainingMs == long.MaxValue
            && (FrameQuery.HpPercent(target) ?? 100) <= 5;
        var holdBurst = saveBurstOnDyingTrash || isUntimedDungeonBossFinish;
        var dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
        var bristleActive = HasStatus(frame, BristleStatus);
        var bristlePending = FrameQuery.RecentlyUsedAction(frame, Bristle.Key, StatusLandGuardMs);
        var harmonizeActive = HasStatus(frame, HarmonizeStatus);
        var harmonizePending = FrameQuery.RecentlyUsedAction(frame, Whistle.Key, StatusLandGuardMs);
        var tingleActive = HasStatus(frame, TingleStatus);
        var tinglePending = FrameQuery.RecentlyUsedAction(frame, Tingle.Key, StatusLandGuardMs);

        // 0. 终战终极针斩杀（需用户开启开关）。
        if (finalStingEnabled
            && fightRemainingMs <= FinalStingWindowMs
            && !HasStatus(frame, BrushWithDeathStatus)
            && CanCast(FinalSting, native)
            && CanReachTarget(FinalSting, MeleeRange))
        {
            return IntentBuild.Gcd(FinalSting.Key);
        }

        // 1. 群怪冻结 + 超振动连携。
        if (!frame.AoeDisabled && aoe && IsTargetInSelfAoe(frame, target, UltravibrationRadius)
            && HasAnyDeepFreeze(frame) && CanCast(Ultravibration))
        {
            return IntentBuild.Gcd(Ultravibration.Key, ActionTarget.Self);
        }

        // 2. 月之笛爆发前置与开启判定。
        var canOpenMoonFlute = moonFluteEnabled
            && waxingLeft == 0
            && !holdBurst
            && !FrameQuery.RecentlyUsedAction(frame, MoonFlute.Key, 5_000)
            && !timelineBurstHold
            && !downtimeBurstHold
            && fightRemainingMs > 18_000
            && HasMajorBurstReady(frame, target, dotBlacklisted)
            && CanCast(MoonFlute);

        // 3. 持续伤害与怒发冲冠快照（非斩杀/非即将停手/非黑名单/非残血小怪）。
        var canApplyLongDot = !dotBlacklisted && !holdBurst && fightRemainingMs >= 18_000 && nextDowntimeInMs > 12_000;
        var breathRemainingMs = TargetStatusRemaining(frame, target.ObjectId, BreathOfMagicStatus);
        var breathNeedsForMoonFlute = canOpenMoonFlute
            && canApplyLongDot
            && IsTargetInSelfAoe(frame, target, BreathOfMagicRadius)
            && IsSpellAvailable(frame, BreathOfMagic)
            && !FrameQuery.RecentlyUsedAction(frame, BreathOfMagic.Key, StatusLandGuardMs)
            && breathRemainingMs <= WaxingNocturneDurationMs + WaningNocturneDurationMs + gcdLeadMs;
        var needsBreath = breathNeedsForMoonFlute || (canApplyLongDot
            && IsTargetInSelfAoe(frame, target, BreathOfMagicRadius)
            && IsSpellAvailable(frame, BreathOfMagic)
            && !FrameQuery.RecentlyUsedAction(frame, BreathOfMagic.Key, StatusLandGuardMs)
            && breathRemainingMs <= BreathRefreshMs + gcdLeadMs);
        var needsMortalFlame = canApplyLongDot
            && fightRemainingMs >= 24_000
            && IsSpellAvailable(frame, MortalFlame)
            && !FrameQuery.RecentlyUsedAction(frame, MortalFlame.Key, StatusLandGuardMs)
            && TargetStatusRemaining(frame, target.ObjectId, MortalFlameStatus) <= 0;
        var nightbloomImminent = IsSpellAvailable(frame, Nightbloom)
            && IsTargetInSelfAoe(frame, target, NightbloomRadius)
            && CooldownRemaining(frame, Nightbloom) <= 6_000
            && !timelineBurstHold
            && !downtimeBurstHold;
        var needsSongOfTorment = !dotBlacklisted
            && !holdBurst
            && !aoe
            && fightRemainingMs >= 15_000
            && nextDowntimeInMs > 10_000
            && !nightbloomImminent
            && IsSpellAvailable(frame, SongOfTorment)
            && !FrameQuery.RecentlyUsedAction(frame, SongOfTorment.Key, StatusLandGuardMs)
            && TargetStatusRemaining(frame, target.ObjectId, BleedingStatus) <= SongOfTormentRefreshMs + gcdLeadMs;

        // 怒发冲冠快照魔法吐息 / 必灭之炎（月之笛外优先准备，避免在月之笛内读增益）。
        if (waxingLeft == 0 && (needsBreath || needsMortalFlame)
            && !bristleActive && !bristlePending && !harmonizeActive && !tingleActive
            && CanCast(Bristle))
        {
            return IntentBuild.Gcd(Bristle.Key, ActionTarget.Self);
        }

        if (needsBreath && CanCast(BreathOfMagic))
            return IntentBuild.Gcd(BreathOfMagic.Key, ActionTarget.Self);

        if (needsMortalFlame && CanCast(MortalFlame, native) && CanReachTarget(MortalFlame, AttackRange))
            return IntentBuild.Gcd(MortalFlame.Key);

        // 月之笛前用口笛为渔叉三段增伤（30 秒持续时间可完整覆盖月之笛）。
        var tripleReadySoon = IsSpellAvailable(frame, TripleTrident)
            && CooldownRemaining(frame, TripleTrident) <= 5_000
            && CanReachTarget(TripleTrident, MeleeRange);
        if (waxingLeft == 0 && canOpenMoonFlute && tripleReadySoon
            && !harmonizeActive && !harmonizePending && !bristleActive && CanCast(Whistle))
        {
            return IntentBuild.Gcd(Whistle.Key, ActionTarget.Self);
        }

        if (canOpenMoonFlute)
            return IntentBuild.Gcd(MoonFlute.Key, ActionTarget.Self);

        // 4. 月之笛狂战士化 15 秒爆发内优先级。
        if (waxingLeft > 0)
        {
            if (TargetStatusRemaining(frame, target.ObjectId, OffGuardStatus) <= 0
                && !FrameQuery.RecentlyUsedAction(frame, OffGuard.Key, StatusLandGuardMs)
                && !FrameQuery.RecentlyUsedAction(frame, PeculiarLight.Key, StatusLandGuardMs))
            {
                if (cleave2 && !frame.AoeDisabled && IsTargetInSelfAoe(frame, target, PeculiarLightRadius)
                    && TargetStatusRemaining(frame, target.ObjectId, PeculiarLightStatus) <= 0
                    && CanCast(PeculiarLight))
                {
                    return IntentBuild.Gcd(PeculiarLight.Key, ActionTarget.Self);
                }

                if (CanCast(OffGuard, native) && CanReachTarget(OffGuard, AttackRange))
                    return IntentBuild.Gcd(OffGuard.Key);
            }

            if (!holdBurst && CanCast(TripleTrident, native) && CanReachTarget(TripleTrident, MeleeRange))
            {
                if (!tingleActive && !tinglePending && !harmonizeActive && waxingLeft >= 7_000 && !bristleActive && CanCast(Tingle, native)
                    && CanReachTarget(Tingle, TingleRange))
                {
                    return IntentBuild.Gcd(Tingle.Key);
                }

                return IntentBuild.Gcd(TripleTrident.Key);
            }

            // 穿甲散弹蓄有两层以上且 120s 超级能力技已泻出时，优先用短读条魔法打开能力技插槽，避免连续 2s 硬读条挤掉四连窗口。
            var needWeaveSlotForSurpanakha = !swiftcastActive
                && !frame.AoeDisabled
                && waxingLeft >= 3_500
                && IsTargetInSelfAoe(frame, target, SurpanakhaRadius)
                && Ready(frame, Surpanakha)
                && (FrameQuery.Action(frame, Surpanakha.Key)?.CurrentCharges ?? 0) >= 2
                && !(IsTargetInSelfAoe(frame, target, NightbloomRadius) && Ready(frame, Nightbloom) && !dotBlacklisted)
                && !(IsTargetInSelfAoe(frame, target, BothEndsRadius) && Ready(frame, BothEnds) && (!IsSpellAvailable(frame, Nightbloom) || dotBlacklisted || fightEnding))
                && !(IsTargetInSelfAoe(frame, target, SeaShantyRadius) && Ready(frame, SeaShanty))
                && !(IsTargetInSelfAoe(frame, target, BeingMortalRadius) && Ready(frame, BeingMortal));
            if (needWeaveSlotForSurpanakha)
            {
                if (!harmonizeActive && CanCast(WingedReprobation, native) && CanReachTarget(WingedReprobation, AttackRange))
                    return IntentBuild.Gcd(WingedReprobation.Key);
                if (!harmonizeActive && CanCast(SharpenedKnife, native) && CanReachTarget(SharpenedKnife, MeleeRange))
                    return IntentBuild.Gcd(SharpenedKnife.Key);
                if (CanCast(SonicBoom, native) && CanReachTarget(SonicBoom, AttackRange))
                    return IntentBuild.Gcd(SonicBoom.Key);
            }

            if (!holdBurst && CanCast(MatraMagic, native) && CanReachTarget(MatraMagic, AttackRange))
                return IntentBuild.Gcd(MatraMagic.Key);

            if (HasStatus(frame, WingedRedemptionStatus) && CanCast(ConvictionMarcato, native)
                && CanReachTarget(ConvictionMarcato, AttackRange))
            {
                return IntentBuild.Gcd(ConvictionMarcato.Key);
            }

            if (CanCast(WingedReprobation, native) && CanReachTarget(WingedReprobation, AttackRange))
                return IntentBuild.Gcd(WingedReprobation.Key);

            if (CanCast(RoseOfDestruction, native) && CanReachTarget(RoseOfDestruction, AttackRange))
                return IntentBuild.Gcd(RoseOfDestruction.Key);

            if (HasStatus(frame, TouchOfFrostStatus) && CanCast(ColdFog))
                return IntentBuild.Gcd(ColdFog.Key, ActionTarget.Self);

            if (CanCast(MagicHammer, native) && CanReachTarget(MagicHammer, AttackRange))
                return IntentBuild.Gcd(MagicHammer.Key);

            if (needsSongOfTorment && !bristleActive && !bristlePending && !harmonizeActive && waxingLeft >= 5_000 && CanCast(Bristle))
                return IntentBuild.Gcd(Bristle.Key, ActionTarget.Self);

            if (needsSongOfTorment && CanCast(SongOfTorment, native) && CanReachTarget(SongOfTorment, AttackRange))
                return IntentBuild.Gcd(SongOfTorment.Key);
        }

        // 5. 常态循环：易伤、高威独立冷却 GCD、断罪飞翔与苦闷之歌。
        var moonFluteSoon = moonFluteEnabled && !holdBurst && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 18_000
            && IsSpellAvailable(frame, MoonFlute) && HasMajorBurstReadySoon(frame, target, dotBlacklisted, 8_000);

        if (HasStatus(frame, TouchOfFrostStatus) && CanCast(ColdFog))
            return IntentBuild.Gcd(ColdFog.Key, ActionTarget.Self);

        if (HasStatus(frame, WingedRedemptionStatus) && CanCast(ConvictionMarcato, native)
            && CanReachTarget(ConvictionMarcato, AttackRange))
        {
            return IntentBuild.Gcd(ConvictionMarcato.Key);
        }

        if (!moonFluteSoon)
        {
            if (TargetStatusRemaining(frame, target.ObjectId, OffGuardStatus) <= 0
                && TargetStatusRemaining(frame, target.ObjectId, PeculiarLightStatus) <= 0
                && !FrameQuery.RecentlyUsedAction(frame, OffGuard.Key, StatusLandGuardMs)
                && !FrameQuery.RecentlyUsedAction(frame, PeculiarLight.Key, StatusLandGuardMs))
            {
                if (cleave2 && !frame.AoeDisabled && IsTargetInSelfAoe(frame, target, PeculiarLightRadius)
                    && CanCast(PeculiarLight))
                {
                    return IntentBuild.Gcd(PeculiarLight.Key, ActionTarget.Self);
                }

                if (CanCast(OffGuard, native) && CanReachTarget(OffGuard, AttackRange))
                    return IntentBuild.Gcd(OffGuard.Key);
            }

            if (!holdBurst && CanCast(MatraMagic, native) && CanReachTarget(MatraMagic, AttackRange)
                && (!moonFluteEnabled || !IsSpellAvailable(frame, MoonFlute) || fightEnding))
            {
                return IntentBuild.Gcd(MatraMagic.Key);
            }

            if (!holdBurst && CanCast(TripleTrident, native) && CanReachTarget(TripleTrident, MeleeRange)
                && (!moonFluteEnabled || !IsSpellAvailable(frame, MoonFlute) || fightEnding || CooldownRemaining(frame, Nightbloom) > 25_000))
            {
                if (!harmonizeActive && !harmonizePending && !bristleActive && !fightEnding && CanCast(Whistle))
                    return IntentBuild.Gcd(Whistle.Key, ActionTarget.Self);
                if (!tingleActive && !tinglePending && !fightEnding && CanCast(Tingle, native) && CanReachTarget(Tingle, TingleRange))
                    return IntentBuild.Gcd(Tingle.Key);
                return IntentBuild.Gcd(TripleTrident.Key);
            }
        }

        if (CanCast(RoseOfDestruction, native) && CanReachTarget(RoseOfDestruction, AttackRange)
            && (!moonFluteSoon || fightEnding || downtimeImminent))
        {
            return IntentBuild.Gcd(RoseOfDestruction.Key);
        }

        if (CanCast(WingedReprobation, native) && CanReachTarget(WingedReprobation, AttackRange))
            return IntentBuild.Gcd(WingedReprobation.Key);

        if (needsSongOfTorment)
        {
            if (!bristleActive && !bristlePending && !harmonizeActive && !tingleActive && CanCast(Bristle))
                return IntentBuild.Gcd(Bristle.Key, ActionTarget.Self);
            if (CanCast(SongOfTorment, native) && CanReachTarget(SongOfTorment, AttackRange))
                return IntentBuild.Gcd(SongOfTorment.Key);
        }

        if (CanCast(MagicHammer, native) && CanReachTarget(MagicHammer, AttackRange)
            && (frame.Player.CurrentMp < 8_500 || !moonFluteSoon))
        {
            return IntentBuild.Gcd(MagicHammer.Key);
        }

        if (CanCast(CandyCane, native) && CanReachTarget(CandyCane, AttackRange)
            && frame.Player.CurrentMp < 8_000)
        {
            return IntentBuild.Gcd(CandyCane.Key);
        }

        var reserveMpForRestore = frame.Player.CurrentMp < 800
            && ((IsSpellAvailable(frame, MagicHammer) && CooldownRemaining(frame, MagicHammer) <= 6_000)
                || (IsSpellAvailable(frame, CandyCane) && CooldownRemaining(frame, CandyCane) <= 6_000));

        // 6. 2+ 目标顺劈 / 群体填充（220p + 50% 溅射 = 330p > 单体 220p）。
        if (!frame.AoeDisabled && cleave2)
        {
            if (IsTargetInSelfAoe(frame, target, RamsVoiceRadius) && CanCast(RamsVoice))
                return IntentBuild.Gcd(RamsVoice.Key, ActionTarget.Self);
            if (IsTargetInSelfAoe(frame, target, HydroPullRadius) && CanCast(HydroPull))
                return IntentBuild.Gcd(HydroPull.Key, ActionTarget.Self);
            if (CanCast(Blaze, native) && CanReachTarget(Blaze, AttackRange))
                return IntentBuild.Gcd(Blaze.Key);
            if (aoe && CanCast(Tingle, native) && CanReachTarget(Tingle, TingleRange))
                return IntentBuild.Gcd(Tingle.Key);
        }

        // 7. 禁读条/移动中瞬发填充（哥布林乱拳）。
        if (FrameQuery.CannotHardcast(frame) && !swiftcastActive)
        {
            if (CanCast(GoblinPunch, native) && CanReachTarget(GoblinPunch, MeleeRange))
                return IntentBuild.Gcd(GoblinPunch.Key);
            return ResolverResult.NoDecision;
        }

        // 8. 单体填充：强力守护时哥布林乱拳，否则近战锋利菜刀 / 远程音爆 / 基础水炮。
        if (HasStatus(frame, MightyGuardStatus)
            && CanCast(GoblinPunch, native)
            && CanReachTarget(GoblinPunch, MeleeRange))
        {
            return IntentBuild.Gcd(GoblinPunch.Key);
        }

        if (!reserveMpForRestore && CanCast(SharpenedKnife, native) && CanReachTarget(SharpenedKnife, MeleeRange))
            return IntentBuild.Gcd(SharpenedKnife.Key);

        if (!reserveMpForRestore && CanCast(SonicBoom, native) && CanReachTarget(SonicBoom, AttackRange))
            return IntentBuild.Gcd(SonicBoom.Key);

        if (!reserveMpForRestore && CanCast(GoblinPunch, native) && CanReachTarget(GoblinPunch, MeleeRange))
            return IntentBuild.Gcd(GoblinPunch.Key);

        if (!reserveMpForRestore && CanCast(WaterCannon, native) && CanReachTarget(WaterCannon, AttackRange))
            return IntentBuild.Gcd(WaterCannon.Key);

        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, ICallbackContext? context = null)
    {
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
                return IntentBuild.Ogcd(PhantomFlurry.Key, target: ActionTarget.Self);
            }

            return ResolverResult.NoDecision;
        }

        var healEnabled = ReadBoolSetting(context, BlueMageSettings.Heal);
        if (healEnabled && BlueMageHealing.NeedsSwiftcastForRaise(frame))
            return IntentBuild.Ogcd(Swiftcast.Key, target: ActionTarget.Self);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        // 月之笛刚读完、狂战士化尚未落地的短暂间隔内暂不提前泻出蛮神爆发，避免丢失 50% 增伤快照。
        if (waxingLeft == 0 && FrameQuery.RecentlyUsedAction(frame, MoonFlute.Key, 3_000))
            return ResolverResult.NoDecision;

        // 1. 穿甲散弹连击中优先续满 4 段，防止其他能力技/魔法破坏连击层数。
        if (HasStatus(frame, SurpanakhaFuryStatus)
            && !frame.AoeDisabled
            && IsTargetInSelfAoe(frame, target, SurpanakhaRadius)
            && Ready(frame, Surpanakha))
        {
            return IntentBuild.Ogcd(Surpanakha.Key, target: ActionTarget.Self);
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var targetAvailableMs = TargetAvailableRemainingMs(timelineSource?.Current, target, nowMs, nextDowntimeInMs);
        if (targetAvailableMs <= ogcdLeadMs + TargetExitSafetyMs)
            return ResolverResult.NoDecision;

        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= DowntimeHoldBurstMs;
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
        var holdBurst = saveBurstOnDyingTrash || isUntimedDungeonBossFinish;

        var dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
        var moonFluteAvailable = moonFluteEnabled && IsSpellAvailable(frame, MoonFlute);
        var holdForMoonFlute = moonFluteAvailable
            && waxingLeft == 0
            && !holdBurst
            && !fightEnding
            && !downtimeImminent
            && !timelineBurstHold
            && !downtimeBurstHold
            && fightRemainingMs > 18_000
            && HasMajorBurstReadySoon(frame, target, dotBlacklisted, 6_000);

        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var spendMajorBurst = waxingLeft > 0
            || !moonFluteAvailable
            || fightEnding
            || raidBuffLeft > 0 && !holdForMoonFlute;

        var aoeEnabled = !frame.AoeDisabled;

        // 2. 120s 超级爆发能力技（月下彼岸花 / 如意大旋风 / 咕噜咕噜 / 终有一死）。
        if (!holdBurst && spendMajorBurst && aoeEnabled)
        {
            if (IsTargetInSelfAoe(frame, target, NightbloomRadius) && Ready(frame, Nightbloom))
            {
                // 终战或黑名单无法跳满 DoT 时切如意大旋风（600p 直伤）。
                if ((fightEnding || dotBlacklisted || nextDowntimeInMs is > 0 and <= 15_000)
                    && IsTargetInSelfAoe(frame, target, BothEndsRadius)
                    && Ready(frame, BothEnds))
                {
                    return IntentBuild.Ogcd(BothEnds.Key, target: ActionTarget.Self);
                }

                if (!dotBlacklisted)
                    return IntentBuild.Ogcd(Nightbloom.Key, target: ActionTarget.Self);
            }

            if (IsTargetInSelfAoe(frame, target, BothEndsRadius) && Ready(frame, BothEnds)
                && (!IsSpellAvailable(frame, Nightbloom) || !IsTargetInSelfAoe(frame, target, NightbloomRadius) || dotBlacklisted || fightEnding))
            {
                return IntentBuild.Ogcd(BothEnds.Key, target: ActionTarget.Self);
            }

            if (IsTargetInSelfAoe(frame, target, SeaShantyRadius) && Ready(frame, SeaShanty))
                return IntentBuild.Ogcd(SeaShanty.Key, target: ActionTarget.Self);

            if (IsTargetInSelfAoe(frame, target, BeingMortalRadius) && Ready(frame, BeingMortal))
                return IntentBuild.Ogcd(BeingMortal.Key, target: ActionTarget.Self);
        }

        // 3. 穿甲散弹（月之笛内高收益四连倾泻或常态防溢出，残血小怪波次保留）。
        if (!holdBurst && aoeEnabled && IsTargetInSelfAoe(frame, target, SurpanakhaRadius) && Ready(frame, Surpanakha))
        {
            var charges = FrameQuery.Action(frame, Surpanakha.Key)?.CurrentCharges ?? 0;
            var willCap = WillCap(frame, Surpanakha, 6_000);
            if ((waxingLeft >= 3_000 && charges >= 2) || !moonFluteAvailable || fightEnding || (!holdForMoonFlute && (charges >= 4 || willCap)))
                return IntentBuild.Ogcd(Surpanakha.Key, target: ActionTarget.Self);
        }

        // 4. 60s / 90s 蛮神能力技（轰雷 / 冰雪乱舞 / 正义飞踢 / 类星体）。
        var holdMidOgcd = holdBurst || holdForMoonFlute || (moonFluteAvailable && waxingLeft == 0 && !fightEnding
            && !dotBlacklisted && IsTargetInSelfAoe(frame, target, NightbloomRadius)
            && IsSpellAvailable(frame, Nightbloom) && CooldownRemaining(frame, Nightbloom) <= 8_000);
        if (!holdMidOgcd && aoeEnabled)
        {
            if (Ready(frame, ShockStrike, native) && IsTargetReachable(frame, ShockStrike, target, AttackRange))
                return IntentBuild.Ogcd(ShockStrike.Key);

            if (IsTargetInSelfAoe(frame, target, GlassDanceRadius) && Ready(frame, GlassDance)
                && (waxingLeft > 0 || !moonFluteAvailable || fightEnding || CooldownRemaining(frame, Nightbloom) > 25_000))
            {
                return IntentBuild.Ogcd(GlassDance.Key, target: ActionTarget.Self);
            }

            if (frame.WorldHints.IsDashSafe != false
                && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
                && Ready(frame, JKick, native)
                && IsTargetReachable(frame, JKick, target, AttackRange))
                return IntentBuild.Ogcd(JKick.Key);

            if (IsTargetInSelfAoe(frame, target, QuasarRadius) && Ready(frame, Quasar))
                return IntentBuild.Ogcd(Quasar.Key, target: ActionTarget.Self);
        }

        // 5. 30s 蛮神能力技（地火喷发 / 飞翎雨）。
        var holdShortOgcd = holdForMoonFlute && CooldownRemaining(frame, MoonFlute) <= 3_000
            && HasMajorBurstReadySoon(frame, target, dotBlacklisted, 4_000);
        if (!holdShortOgcd && aoeEnabled && target.PositionYalms is { } targetPos && Geometry.IsFinite(targetPos))
        {
            var preferEruption = waxingLeft > 0 || fightRemainingMs < 6_000 || dotBlacklisted || nextDowntimeInMs is > 0 and <= 6_000;
            if (preferEruption && Ready(frame, Eruption) && TargetQuery.CanReach(frame, Eruption.Key, in target, AttackRange))
                return IntentBuild.Ogcd(Eruption.Key, target: ActionTarget.ForLocation(targetPos));

            if (Ready(frame, FeatherRain) && TargetQuery.CanReach(frame, FeatherRain.Key, in target, FeatherRainRange))
                return IntentBuild.Ogcd(FeatherRain.Key, target: ActionTarget.ForLocation(targetPos));

            if (Ready(frame, Eruption) && TargetQuery.CanReach(frame, Eruption.Key, in target, AttackRange))
                return IntentBuild.Ogcd(Eruption.Key, target: ActionTarget.ForLocation(targetPos));
        }

        // 6. 鬼宿脚收尾：月之笛结束前最后约 6 秒或其余爆发倾泻完毕后引导（移动或残血保留）。
        if (!holdBurst
            && frame.Player.IsMoving != true
            && aoeEnabled
            && IsTargetInSelfAoe(frame, target, PhantomFlurryRadius)
            && Ready(frame, PhantomFlurry)
            && (!moonFluteAvailable || fightEnding || (waxingLeft is >= 1_500 and <= 6_500)))
        {
            return IntentBuild.Ogcd(PhantomFlurry.Key, target: ActionTarget.Self);
        }

        // 7. 即刻咏唱：移动无可用瞬发 GCD、瞬发开启月之笛或加速月之笛内高威力长读条魔法（经前瞻核验）。
        if (level >= SwiftcastLevel && !HasStatus(frame, SwiftcastStatus) && Ready(frame, Swiftcast))
        {
            var canApplyLongDot = !dotBlacklisted && !holdBurst && fightRemainingMs >= 18_000 && nextDowntimeInMs > 12_000;
            var pendingBreath = canApplyLongDot
                && IsTargetInSelfAoe(frame, target, BreathOfMagicRadius)
                && IsSpellAvailable(frame, BreathOfMagic)
                && !FrameQuery.RecentlyUsedAction(frame, BreathOfMagic.Key, StatusLandGuardMs)
                && TargetStatusRemaining(frame, target.ObjectId, BreathOfMagicStatus) <= BreathRefreshMs;
            var pendingMortal = canApplyLongDot
                && fightRemainingMs >= 24_000
                && IsSpellAvailable(frame, MortalFlame)
                && !FrameQuery.RecentlyUsedAction(frame, MortalFlame.Key, StatusLandGuardMs)
                && TargetStatusRemaining(frame, target.ObjectId, MortalFlameStatus) <= 0;
            var pendingWhistle = IsSpellAvailable(frame, Whistle)
                && IsSpellAvailable(frame, TripleTrident)
                && CooldownRemaining(frame, TripleTrident) <= 5_000
                && IsTargetReachable(frame, TripleTrident, target, MeleeRange)
                && !HasStatus(frame, HarmonizeStatus)
                && !FrameQuery.RecentlyUsedAction(frame, Whistle.Key, StatusLandGuardMs)
                && !HasStatus(frame, BristleStatus);
            var swiftForMoonFlute = !holdBurst
                && moonFluteAvailable
                && waxingLeft == 0
                && !timelineBurstHold
                && !downtimeBurstHold
                && fightRemainingMs > 18_000
                && !pendingBreath
                && !pendingMortal
                && !pendingWhistle
                && HasMajorBurstReady(frame, target, dotBlacklisted);

            var moving = frame.Player.IsMoving == true;
            var hasReadyInstantForMovement = Ready(frame, GoblinPunch, native, forecast: true)
                && IsTargetReachable(frame, GoblinPunch, target, MeleeRange);
            var nextGcdNeedsCast = false;
            if (!moving)
            {
                var nextGcd = PickGcd(frame, target, circleHits, forecast: true, context: context);
                nextGcdNeedsCast = nextGcd.Outcome == ResolverOutcome.Execute
                    && (FrameQuery.Action(frame, nextGcd.Intent.ActionKey)?.CastTimeMs ?? 0) > 0;
            }

            var swiftForMoving = moving
                && !holdBurst
                && (!hasReadyInstantForMovement || swiftForMoonFlute);
            var swiftForWaxingBurst = !moving
                && !holdBurst
                && nextGcdNeedsCast
                && waxingLeft is >= 2_000 and <= 8_000
                && ((Ready(frame, MatraMagic, native, forecast: true) && IsTargetReachable(frame, MatraMagic, target, AttackRange))
                    || (Ready(frame, RoseOfDestruction, native, forecast: true) && IsTargetReachable(frame, RoseOfDestruction, target, AttackRange)));

            if (swiftForMoving
                || (!moving && swiftForMoonFlute && nextGcdNeedsCast)
                || swiftForWaxingBurst)
            {
                return ResolverResult.Execute(IntentBuild.Ogcd(Swiftcast.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
            }
        }

        return ResolverResult.NoDecision;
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
        return PickPrecombatGcd(frame, healEnabled, cleanseEnabled);
    }

    private static ResolverResult PickPrecombatGcd(ICombatFrame frame, bool healEnabled, bool cleanseEnabled)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.Player.IsDead == true
            || frame.Encounter.IsBetweenAreas == true
            || frame.Encounter.DutyState == DutyState.Complete)
            return ResolverResult.NoDecision;

        if (cleanseEnabled && BlueMageHealing.SelectCleanse(frame) is { } cleanse)
            return cleanse;

        if (healEnabled && BlueMageHealing.SelectRaiseGcd(frame) is { } raise)
            return raise;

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
                    return IntentBuild.Gcd(AethericMimicry.Key, ActionTarget.ForObjectId(member.ObjectId));
                }
            }
        }

        return ResolverResult.NoDecision;
    }

    private static bool HasMajorBurstReady(ICombatFrame frame, in EntitySnapshot target, bool dotBlacklisted)
    {
        if (HasMajorBurstReadySoon(frame, target, dotBlacklisted, 3_500))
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
            return (Ready(frame, Surpanakha) && IsTargetInSelfAoe(frame, target, SurpanakhaRadius)
                    && (FrameQuery.Action(frame, Surpanakha.Key)?.CurrentCharges ?? 0) >= 2)
                || (Ready(frame, TripleTrident, native) && IsTargetReachable(frame, TripleTrident, target, MeleeRange))
                || (Ready(frame, ShockStrike, native) && IsTargetReachable(frame, ShockStrike, target, AttackRange))
                || (Ready(frame, MatraMagic, native) && IsTargetReachable(frame, MatraMagic, target, AttackRange));
        }

        return false;
    }

    private static bool HasMajorBurstReadySoon(ICombatFrame frame, in EntitySnapshot target, bool dotBlacklisted, long withinMs) =>
        (!dotBlacklisted && InRangeAndReadySoon(frame, target, Nightbloom, NightbloomRadius, withinMs))
        || InRangeAndReadySoon(frame, target, BothEnds, BothEndsRadius, withinMs)
        || InRangeAndReadySoon(frame, target, SeaShanty, SeaShantyRadius, withinMs)
        || InRangeAndReadySoon(frame, target, BeingMortal, BeingMortalRadius, withinMs)
        || InRangeAndReadySoon(frame, target, PhantomFlurry, PhantomFlurryRadius, withinMs);

    private static bool InRangeAndReadySoon(ICombatFrame frame, in EntitySnapshot target, in ActionCatalogEntry action,
        float radius, long withinMs) =>
        IsTargetInSelfAoe(frame, target, radius) && IsSpellAvailable(frame, action)
        && (Ready(frame, action) || CooldownRemaining(frame, action) is > 0 and var cd && cd <= withinMs);

    private static bool IsReadyToChainSurpanakha(ICombatFrame frame) =>
        !frame.AoeDisabled
        && FrameQuery.Action(frame, Surpanakha.Key) is { IsUnlocked: true, CurrentCharges: > 0, CooldownRemainingMs: <= 600 };

    private static bool HasAnyDeepFreeze(ICombatFrame frame)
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

        var sampledAtMs = frame.Header.SampledAtMs;
        var entityCount = frame.Entities.Length;
        if (sampledAtMs == _packMetricsSampledAtMs
            && target.ObjectId == _packMetricsTargetId
            && entityCount == _packMetricsEntityCount)
            return _packMetrics;

        _packMetrics = DungeonTrashQuery.Measure(frame, in target);
        _packMetricsSampledAtMs = sampledAtMs;
        _packMetricsTargetId = target.ObjectId;
        _packMetricsEntityCount = entityCount;
        return _packMetrics;
    }

    private static bool CanCastWithMovement(ICombatFrame frame, in ActionCatalogEntry action)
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

    private static bool IsTargetReachable(ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target,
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

    private static bool IsTargetInSelfAoe(ICombatFrame frame, in EntitySnapshot target, float radius)
    {
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } targetPos)
            return false;
        return new AoeCircle(origin, radius).Contains(target)
            || Vector3.Distance(origin, targetPos) <= radius;
    }

    private static long CooldownRemaining(ICombatFrame frame, in ActionCatalogEntry action) =>
        Math.Max(0, FrameQuery.Action(frame, action.Key)?.CooldownRemainingMs ?? long.MaxValue);

    private static bool WillCap(ICombatFrame frame, in ActionCatalogEntry action, long withinMs) =>
        FrameQuery.Action(frame, action.Key) is { CurrentCharges: { } current, MaximumCharges: { } maximum, NextChargeRemainingMs: var nextMs }
        && (current >= maximum || (current == maximum - 1 && nextMs <= withinMs));

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static long TargetStatusRemaining(ICombatFrame frame, ulong targetObjectId, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, targetObjectId, statusId) ?? 0;
}
