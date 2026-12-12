using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>按连续咏唱、黑白魔元平衡、近战/收尾连击与时间轴窗口选择赤魔法师 GCD 与 oGCD 动作。</summary>
internal sealed class RedMagePolicy(ICombatTimeline? timelineSource = null)
{
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 5_000;
    private const long UrgentProcMs = 4_500;
    private const long EmboldenHoldWindowMs = 15_000;
    private const long ManaficationEmboldenAlignMs = 12_000;
    private const long ChargeOvercapBufferMs = 5_000;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte WhiteMana { get; private set; }
    public byte BlackMana { get; private set; }
    public byte ManaStacks { get; private set; }
    public bool DualcastActive { get; private set; }
    public long EmboldenRemainingMs { get; private set; }
    public long EmboldenCooldownMs { get; private set; }
    public byte MagickedSwordplayStacks { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        WhiteMana = 0;
        BlackMana = 0;
        ManaStacks = 0;
        DualcastActive = false;
        EmboldenRemainingMs = 0;
        EmboldenCooldownMs = 0;
        MagickedSwordplayStacks = 0;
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

        var gauge = frame.JobGauge?.RedMage;
        WhiteMana = gauge?.WhiteMana ?? 0;
        BlackMana = gauge?.BlackMana ?? 0;
        ManaStacks = gauge?.ManaStacks ?? 0;
        DualcastActive = Remaining(frame, DualcastStatus) > 0;
        EmboldenRemainingMs = Math.Max(0, Remaining(frame, EmboldenSelfStatus));
        EmboldenCooldownMs = Math.Max(0, FrameQuery.Action(frame, Embolden.Key)?.CooldownRemainingMs ?? 0);
        MagickedSwordplayStacks = (byte)Stacks(frame, MagickedSwordplayStatus);
    }

    public ResolverResult Gcd(ICombatFrame frame)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, out var suggested) ? suggested : PickGcd(frame);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "rdm-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, out var suggested) ? suggested : PickOgcd(frame);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "rdm-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !RedMageTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd ? PickGcd(frame, candidate) : PickOgcd(frame, candidate);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, int? coneHits = null, bool forecast = false)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd)
            || !TryState(frame, out var level, out var gauge)
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true)
            return PickPrecombatGcd(frame, level, target, native);

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;

        bool CanUse(ActionCatalogEntry action) => Ready(frame, action, native, forecast);

        var moving = frame.Player.IsMoving == true;
        var dualcast = Remaining(frame, DualcastStatus) > 0;
        var swift = Remaining(frame, SwiftcastStatus) > 0;
        var accel = Remaining(frame, AccelerationStatus) > 0;
        var grandImpactLeft = Remaining(frame, GrandImpactReadyStatus);
        var verfireLeft = Remaining(frame, VerfireReadyStatus);
        var verstoneLeft = Remaining(frame, VerstoneReadyStatus);
        var swordplay = Stacks(frame, MagickedSwordplayStatus);
        var swordplayLeft = Remaining(frame, MagickedSwordplayStatus);
        var manaficationRange = HasStatus(frame, ManaficationStatus);
        var emboldenLeft = Remaining(frame, EmboldenSelfStatus);
        var emboldenCd = EmboldenCooldown(frame);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inBurst = emboldenLeft > 0 || raidBuffLeft > 0;

        var combo = frame.Player.Combo is { RemainingMs: > 0, LastActionId: var comboId } ? comboId : 0u;
        var cHits = CircleHits(frame, target, circleHits);
        var mHits = ConeHits(frame, target, coneHits);
        var aoeSpell = cHits >= 3;
        var aoeCleve2 = cHits >= 2;
        var aoeMelee = mHits >= 3 && level >= MoulinetLevel;

        var white = gauge.WhiteMana;
        var black = gauge.BlackMana;
        var stacks = gauge.ManaStacks;

        // 1. 决断 / 焦热 / 赤核爆 / 赤神圣收尾连击优先完成，防止魔元化或连击超时断裂。
        if (combo == Scorch.CanonicalId && level >= ResolutionLevel && CanUse(Resolution))
            return Hit(Resolution);
        if ((combo == Verflare.CanonicalId || combo == Verholy.CanonicalId) && level >= ScorchLevel && CanUse(Scorch))
            return Hit(Scorch);
        if (stacks >= ManaStacksCap && level >= VerflareLevel)
        {
            if (PickFinisher(frame, level, white, black, verfireLeft, verstoneLeft, native, forecast) is { } finisher)
                return Hit(finisher);
        }

        // 2. 已开启的魔法剑技连击优先打完。
        var meleeRange = manaficationRange ? SpellRange : MeleeRange;
        var canReachMelee = CanReach(frame, EnchantedRiposte, target, meleeRange);
        var canReachMoulinet = CanReach(frame, EnchantedMoulinet, target, MoulinetRange);
        if (combo == EnchantedMoulinetDeux.CanonicalId && canReachMoulinet && CanUse(EnchantedMoulinetTrois))
            return Hit(EnchantedMoulinetTrois);
        if (combo == EnchantedMoulinet.CanonicalId && canReachMoulinet && CanUse(EnchantedMoulinetDeux))
            return Hit(EnchantedMoulinetDeux);
        if ((combo == EnchantedZwerchhau.CanonicalId || combo == Zwerchhau.CanonicalId)
            && canReachMelee && level >= RedoublementLevel && CanUse(EnchantedRedoublement))
            return Hit(EnchantedRedoublement);
        if ((combo == EnchantedRiposte.CanonicalId || combo == Riposte.CanonicalId)
            && canReachMelee && level >= ZwerchhauLevel && CanUse(EnchantedZwerchhau))
            return Hit(EnchantedZwerchhau);

        // 3. 临期显贵冲击优先抢救，防止过期浪费。
        if (grandImpactLeft is > 0 and <= UrgentProcMs && level >= GrandImpactLevel && CanUse(GrandImpact))
            return Hit(GrandImpact);

        // 4. 消耗连续咏唱 / 促进 / 即刻咏唱打出瞬发高威长读条魔法。
        if (dualcast || swift || accel)
        {
            if (aoeSpell || (aoeCleve2 && accel && !dualcast))
            {
                if (level >= ImpactLevel && CanUse(Impact))
                    return Hit(Impact);
                if (level >= ScatterLevel && CanUse(Scatter))
                    return Hit(Scatter);
            }

            if (PickDualcastSpell(frame, level, white, black, verfireLeft, verstoneLeft, native, forecast) is { } longSpell)
                return Hit(longSpell);
        }

        // 5. 进近战魔法剑连击（魔法剑术充能 / 爆发期 / 终战停手 / 防止魔元溢出）。
        var entryManaReq = MeleeEntryManaCost(level);
        var canAffordMelee = swordplay > 0 || (white >= entryManaReq && black >= entryManaReq);
        var holdForEmbolden = !frame.BurstDisabled && !fightEnding && !downtimeImminent
            && swordplay == 0 && emboldenLeft == 0 && raidBuffLeft == 0
            && emboldenCd <= EmboldenHoldWindowMs
            && Math.Min(white, black) < 82
            && Math.Max(white, black) < 92;
        var urgentSwordplay = swordplay > 0 && swordplayLeft <= 8_000;
        var shouldEnterMelee = canAffordMelee
            && (!dualcast || urgentSwordplay || fightEnding)
            && (!holdForEmbolden || inBurst || swordplay > 0 || fightEnding || downtimeImminent);

        if (shouldEnterMelee)
        {
            if (aoeMelee && canReachMoulinet && CanUse(EnchantedMoulinet))
                return Hit(EnchantedMoulinet);
            if (canReachMelee && CanUse(EnchantedRiposte))
                return Hit(EnchantedRiposte);
        }

        // 6. 显贵冲击（600p 瞬发，不消耗连续咏唱且提供双插能力技窗口）。
        if (grandImpactLeft > 0 && level >= GrandImpactLevel && CanUse(GrandImpact))
            return Hit(GrandImpact);

        // 7. 移动中或终战最后时刻用魔续斩兜底，避免断 GCD。
        if (CanUse(EnchantedReprise) && white >= RepriseManaCost && black >= RepriseManaCost
            && (moving || (fightEnding && fightRemainingMs <= 2_600)))
            return Hit(EnchantedReprise);

        if (moving)
            return ResolverResult.NoDecision;

        // 8. 常规读条起步：群怪用赤震雷/赤烈风，单体优先平衡消耗赤火炎/赤飞石，再回退激荡/震荡/摇荡。
        if (aoeSpell)
        {
            if (PickAoeStarter(frame, level, white, black, native, forecast) is { } aoeStarter)
                return Hit(aoeStarter);
        }

        if (PickSingleProc(frame, level, white, black, verfireLeft, verstoneLeft, native, forecast) is { } procSpell)
            return Hit(procSpell);

        if (PickJolt(frame, level, native, forecast) is { } joltSpell)
            return Hit(joltSpell);

        return canReachMelee && CanUse(Riposte) ? Hit(Riposte) : ResolverResult.NoDecision;
    }

    private static ResolverResult PickPrecombatGcd(ICombatFrame frame, byte level, in EntitySnapshot target, ulong? native)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return ResolverResult.NoDecision;

        if (target.InCombat != true || frame.Player.IsMoving == true)
            return ResolverResult.NoDecision;

        if (level >= VeraeroIIILevel && Ready(frame, VeraeroIII, native))
            return Hit(VeraeroIII);
        if (level >= VerthunderIIILevel && Ready(frame, VerthunderIII, native))
            return Hit(VerthunderIII);
        if (level >= VeraeroLevel && Ready(frame, Veraero, native))
            return Hit(Veraero);
        if (level >= VerthunderLevel && Ready(frame, Verthunder, native))
            return Hit(Verthunder);
        return PickJolt(frame, level, native, forecast: false) is { } jolt ? Hit(jolt) : ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null, int? circleHits = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= 10_000;

        var emboldenLeft = Remaining(frame, EmboldenSelfStatus);
        var emboldenCd = EmboldenCooldown(frame);
        var emboldenReady = !frame.BurstDisabled && level >= EmboldenLevel && Ready(frame, Embolden);
        var waitForAllyEmbolden = !frame.BurstDisabled && HasOverlappingPartyEmbolden(frame, emboldenReady ? 0 : emboldenCd);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inBurst = emboldenLeft > 0 || raidBuffLeft > 0 || fightEnding;
        var swordplay = Stacks(frame, MagickedSwordplayStatus);
        var combo = frame.Player.Combo is { RemainingMs: > 0, LastActionId: var comboId } ? comboId : 0u;
        var inCombo = combo != 0 || gauge.ManaStacks > 0;

        // 1. 鼓励：避开队友同源鼓励与时间轴禁爆发/停手窗口，开窗即织入以覆盖整轮近战与能力技爆发。
        if (emboldenReady && !waitForAllyEmbolden && !timelineBurstHold && !downtimeBurstHold
            && fightRemainingMs > 8_000)
            return SelfAbility(Embolden, allowIdle: true);

        // 2. 魔元化：优先对齐鼓励爆发，不覆盖活跃魔法剑术或近战连击，防止魔元溢出。
        var manaHigh = Math.Min(gauge.WhiteMana, gauge.BlackMana) >= 50 && Math.Max(gauge.WhiteMana, gauge.BlackMana) >= 82;
        var alignEmbolden = emboldenLeft > 0 || emboldenCd <= ManaficationEmboldenAlignMs || frame.BurstDisabled || fightEnding;
        if (!frame.BurstDisabled && level >= ManaficationLevel && swordplay == 0 && !inCombo && !manaHigh
            && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 8_000
            && alignEmbolden && !waitForAllyEmbolden && Ready(frame, Manafication))
            return SelfAbility(Manafication);

        // 3. 荆棘环绕（鼓励附带）与光芒四射（魔元化附带）。
        var thornedLeft = Remaining(frame, ThornedFlourishStatus);
        if (thornedLeft > 0 && level >= ViceOfThornsLevel && Ready(frame, ViceOfThorns, native))
            return Strike(ViceOfThorns);

        var prefulgenceLeft = Remaining(frame, PrefulgenceReadyStatus);
        if (prefulgenceLeft > 0 && level >= PrefulgenceLevel && Ready(frame, Prefulgence, native)
            && (inBurst || prefulgenceLeft <= 6_000 || emboldenCd > 10_000 || fightRemainingMs <= 6_000))
            return Strike(Prefulgence);

        // 4. 飞刺与六分反击：高威力短冷却，卡 CD 释放。
        if (level >= FlecheLevel && Ready(frame, Fleche, native))
            return Strike(Fleche);
        if (level >= ContreSixteLevel && Ready(frame, ContreSixte, native))
            return Strike(ContreSixte);

        // 5. 促进：不覆盖已有促进/显贵冲击/连续咏唱，防满层溢出或服务爆发/移动。
        var dualcast = HasStatus(frame, DualcastStatus);
        var accelActive = HasStatus(frame, AccelerationStatus);
        var grandImpactActive = HasStatus(frame, GrandImpactReadyStatus);
        if (level >= AccelerationLevel && !accelActive && !grandImpactActive && !dualcast
            && Ready(frame, Acceleration))
        {
            var needProc = !HasStatus(frame, VerfireReadyStatus) && !HasStatus(frame, VerstoneReadyStatus);
            var moving = frame.Player.IsMoving == true;
            var aoe2 = CircleHits(frame, target, circleHits) >= 2;
            var capSoon = WillCap(frame, Acceleration, ChargeOvercapBufferMs);
            var spareCharge = FrameQuery.Action(frame, Acceleration.Key) is { CurrentCharges: >= 2 };
            if (capSoon || moving || inBurst || downtimeImminent || aoe2 || (spareCharge && needProc))
                return SelfAbility(Acceleration, allowIdle: moving);
        }

        // 6. 交剑与短兵相接：爆发期/终战倾泻，平时保留一层防溢出。
        var canEngage = level >= EngagementLevel && Ready(frame, Engagement, native)
            && CanReach(frame, Engagement, target, MeleeRange);
        if (canEngage && (inBurst || downtimeImminent || WillCap(frame, Engagement, ChargeOvercapBufferMs)))
            return Strike(Engagement);

        var canCorps = level >= CorpsACorpsLevel && Ready(frame, CorpsACorps, native)
            && CanReach(frame, CorpsACorps, target, SpellRange);
        if (canCorps && (inBurst || downtimeImminent || WillCap(frame, CorpsACorps, ChargeOvercapBufferMs)))
            return Strike(CorpsACorps);

        // 7. 醒梦回蓝。
        if (level >= LucidDreamingLevel && frame.Player.CurrentMp is < 7000
            && Remaining(frame, LucidDreamingStatus) == 0 && Ready(frame, LucidDreaming))
            return SelfAbility(LucidDreaming);

        // 8. 即刻咏唱：移动救场或将 360p 激荡转化为 440p 赤暴雷/赤暴风。
        if (level >= SwiftcastLevel && !dualcast && !accelActive && !grandImpactActive
            && gauge.ManaStacks < ManaStacksCap && combo == 0
            && Remaining(frame, SwiftcastStatus) == 0 && Ready(frame, Swiftcast))
        {
            var moving = frame.Player.IsMoving == true;
            if (moving || inBurst || emboldenCd > 40_000)
                return SelfAbility(Swiftcast, allowIdle: moving);
        }

        return ResolverResult.NoDecision;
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

    internal static bool TryState(ICombatFrame frame, out byte level, out RedMageGauge gauge)
    {
        gauge = frame.JobGauge?.RedMage ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.RedMage, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.RedMage is not null;
    }

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && current == action.CanonicalId && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && future == action.CanonicalId;
    }

    internal static bool CanReach(ICombatFrame frame, ActionCatalogEntry action, in EntitySnapshot target, float fallbackRange) =>
        frame.IsActionTargetReachable(action.Key, target.ObjectId)
        ?? (FrameQuery.HitboxDistanceYalms(frame.Player, target) is { } dist && dist <= fallbackRange);

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native, SpellRange);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    private static int ConeHits(ICombatFrame frame, in EntitySnapshot target, int? coneHits)
    {
        if (frame.AoeDisabled)
            return 1;
        if (coneHits is { } precomputed)
            return precomputed;
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } targetPos)
            return 1;

        var dir = targetPos - origin;
        var facing = dir.X != 0 || dir.Z != 0
            ? MathF.Atan2(dir.X, dir.Z)
            : frame.Player.FacingRadians ?? 0f;
        var cone = new AoeCone(origin, facing, MoulinetRange, MoulinetConeHalfAngleRadians);
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsHostile == true && entity.IsDead != true && entity.IsTargetable != false
                && cone.Contains(entity))
                count++;
        }

        return Math.Max(1, count);
    }

    private static byte MeleeEntryManaCost(byte level) => level switch
    {
        >= RedoublementLevel => (byte)(RiposteManaCost + ZwerchhauManaCost + RedoublementManaCost),
        >= ZwerchhauLevel => (byte)(RiposteManaCost + ZwerchhauManaCost),
        _ => RiposteManaCost
    };

    private static ActionCatalogEntry? PickFinisher(
        ICombatFrame frame, byte level, byte white, byte black, long verfireLeft, long verstoneLeft,
        ulong? native, bool forecast)
    {
        var canFlare = level >= VerflareLevel && Ready(frame, Verflare, native, forecast);
        var canHoly = level >= VerholyLevel && Ready(frame, Verholy, native, forecast);
        if (!canFlare && !canHoly)
            return null;
        if (canHoly && !canFlare)
            return Verholy;
        if (canFlare && !canHoly)
            return Verflare;

        // 只有一种触发时优先补另一种，终结技增加 11 点魔元后仍须避免失衡。
        const int finisherManaGain = 11;
        if (verstoneLeft == 0 && verfireLeft > 0 && white + finisherManaGain - black < ManaImbalanceThreshold)
            return Verholy;
        if (verfireLeft == 0 && verstoneLeft > 0 && black + finisherManaGain - white < ManaImbalanceThreshold)
            return Verflare;
        return white <= black ? Verholy : Verflare;
    }

    private static ActionCatalogEntry? PickDualcastSpell(
        ICombatFrame frame, byte level, byte white, byte black, long verfireLeft, long verstoneLeft,
        ulong? native, bool forecast)
    {
        var thunder = level >= VerthunderIIILevel ? VerthunderIII : Verthunder;
        var aero = level >= VeraeroIIILevel ? VeraeroIII : Veraero;
        var canThunder = level >= VerthunderLevel && Ready(frame, thunder, native, forecast);
        var canAero = level >= VeraeroLevel && Ready(frame, aero, native, forecast);

        if (canThunder && !canAero)
            return thunder;
        if (canAero && !canThunder)
            return aero;
        if (canThunder && canAero)
        {
            if (black < white)
                return thunder;
            if (white < black)
                return aero;
            if (verfireLeft == 0 && verstoneLeft > 0)
                return thunder;
            return aero;
        }

        return PickJolt(frame, level, native, forecast);
    }

    private static ActionCatalogEntry? PickAoeStarter(
        ICombatFrame frame, byte level, byte white, byte black, ulong? native, bool forecast)
    {
        var canThunderII = level >= VerthunderIILevel && Ready(frame, VerthunderII, native, forecast);
        var canAeroII = level >= VeraeroIILevel && Ready(frame, VeraeroII, native, forecast);
        if (canThunderII && canAeroII)
            return black <= white ? VerthunderII : VeraeroII;
        if (canAeroII)
            return VeraeroII;
        if (canThunderII)
            return VerthunderII;
        if (level >= ImpactLevel && Ready(frame, Impact, native, forecast))
            return Impact;
        if (level >= ScatterLevel && Ready(frame, Scatter, native, forecast))
            return Scatter;
        return PickJolt(frame, level, native, forecast);
    }

    private static ActionCatalogEntry? PickSingleProc(
        ICombatFrame frame, byte level, byte white, byte black, long verfireLeft, long verstoneLeft,
        ulong? native, bool forecast)
    {
        var canFire = level >= VerfireLevel && verfireLeft > 0 && Ready(frame, Verfire, native, forecast);
        var canStone = level >= VerstoneLevel && verstoneLeft > 0 && Ready(frame, Verstone, native, forecast);
        if (!canFire && !canStone)
            return null;
        if (canFire && canStone)
        {
            if (verfireLeft <= UrgentProcMs && verstoneLeft > UrgentProcMs)
                return Verfire;
            if (verstoneLeft <= UrgentProcMs && verfireLeft > UrgentProcMs)
                return Verstone;
            return black <= white ? Verfire : Verstone;
        }

        if (canFire && (black - white < ManaImbalanceThreshold || verfireLeft <= UrgentProcMs))
            return Verfire;
        if (canStone && (white - black < ManaImbalanceThreshold || verstoneLeft <= UrgentProcMs))
            return Verstone;
        return null;
    }

    private static ActionCatalogEntry? PickJolt(ICombatFrame frame, byte level, ulong? native, bool forecast)
    {
        if (level >= JoltIIILevel && Ready(frame, JoltIII, native, forecast))
            return JoltIII;
        if (level >= JoltIILevel && Ready(frame, JoltII, native, forecast))
            return JoltII;
        if (level >= JoltLevel && Ready(frame, Jolt, native, forecast))
            return Jolt;
        return null;
    }

    private static bool WillCap(ICombatFrame frame, ActionCatalogEntry action, long withinMs) =>
        FrameQuery.Action(frame, action.Key) is
        {
            CurrentCharges: { } current,
            MaximumCharges: { } maximum,
            NextChargeRemainingMs: var nextMs
        }
        && (current >= maximum || (current == maximum - 1 && nextMs <= withinMs));

    private static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    private static int Stacks(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source, Stacks: { } stacks }
        && source == frame.Player.ObjectId
            ? stacks
            : 0;

    private static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private static long EmboldenCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, Embolden.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms
            : EmboldenRecastMs;

    private static bool HasOverlappingPartyEmbolden(ICombatFrame frame, long readyInMs)
    {
        var player = frame.Player.ObjectId;
        var party = frame.Party.Span;
        var waitMs = Math.Max(0, readyInMs);
        foreach (ref readonly var caster in party)
        {
            if (caster.JobId != JobId.RedMage || caster.ObjectId == 0 || caster.ObjectId == player)
                continue;

            foreach (ref readonly var status in frame.Statuses.Span)
            {
                if (status.StatusId != EmboldenPartyStatus || status.SourceObjectId != caster.ObjectId
                    || status.RemainingMs is not { } remaining || remaining <= waitMs)
                    continue;

                if (status.TargetObjectId == player)
                    return true;

                foreach (ref readonly var member in party)
                {
                    if (member.ObjectId == status.TargetObjectId)
                        return true;
                }
            }
        }

        return false;
    }

    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);

    private static ResolverResult SelfAbility(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });

    private static ResolverResult Strike(ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
