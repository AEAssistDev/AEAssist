using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Pictomancer.PictomancerActions;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>按画布、即时状态、时间轴窗口与下次星空复唱选择单体、群体与移动动作。</summary>
internal sealed class PictomancerPolicy(ICombatTimeline? timelineSource = null)
{
    private const long CreatureReserveMs = 28_000;
    private const long PortraitReserveMs = 48_000;
    private const long MadeenReserveMs = 72_000;
    private const long WeaponReserveMs = 16_000;
    private const long PaletteReserveMs = 12_000;
    private const long OpeningWindowMs = 12_000;
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 4_500;
    private const long UrgentProcMs = 4_500;
    private const long TrashStarrySettledMs = 1_500;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _packMetricsSampledAtMs = long.MinValue;
    private ulong _packMetricsTargetId;
    private int _packMetricsEntityCount = -1;
    private DungeonPackMetrics _packMetrics;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte PaletteGauge { get; private set; }
    public byte PaintCharges { get; private set; }
    public PictomancerCanvasFlags CanvasFlags { get; private set; }
    public long StarryRemainingMs { get; private set; }
    public long StarryCooldownMs { get; private set; }
    public bool SubtractiveActive { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMetricsSampledAtMs = long.MinValue;
        _packMetricsTargetId = 0;
        _packMetricsEntityCount = -1;
        _packMetrics = default;
        PaletteGauge = 0;
        PaintCharges = 0;
        CanvasFlags = PictomancerCanvasFlags.None;
        StarryRemainingMs = 0;
        StarryCooldownMs = 0;
        SubtractiveActive = false;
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

        var gauge = frame.JobGauge?.Pictomancer;
        PaletteGauge = gauge?.Palette ?? 0;
        PaintCharges = gauge?.Paint ?? 0;
        CanvasFlags = gauge?.CanvasFlags ?? PictomancerCanvasFlags.None;
        StarryRemainingMs = Math.Max(0, Remaining(frame, Starry));
        StarryCooldownMs = Math.Max(0, FrameQuery.Action(frame, StarryMuse.Key)?.CooldownRemainingMs ?? 0);
        SubtractiveActive = HasStatus(frame, Subtractive);
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested)
            ? suggested
            : PickGcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "pct-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null, MotionStateTracker? motion = null)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested, motion)
            ? suggested
            : PickOgcd(frame, context: context, motion: motion);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "pct-ogcd", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context = null, MotionStateTracker? motion = null)
    {
        var result = PickOgcd(frame, context: context, motion: motion);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "pct-idle-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, ICallbackContext? context, out ResolverResult result,
        MotionStateTracker? motion = null)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !PictomancerTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, context: context)
            : PickOgcd(frame, candidate, context: context, motion: motion);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false, ICallbackContext? context = null)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack)
            return PickPrecombatGcd(frame, level, gauge, context);

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);

        bool CanUse(ActionCatalogEntry action, ulong? native = null) => Ready(frame, action, native, forecast);
        var creatureMotif = CreatureMotif(gauge, level);
        var weaponMissing = (gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) == 0;
        var landscapeMissing = (gauge.CanvasFlags & PictomancerCanvasFlags.Landscape) == 0;
        var starryLeft = Remaining(frame, Starry);
        var hammerLeft = Remaining(frame, Hammer);
        var swift = Remaining(frame, Swift) > 0;
        var canPaint = !FrameQuery.CannotHardcast(frame) || swift;
        var rawStarryCd = StarryCooldown(frame);
        var starryCd = EffectiveStarryCooldown(rawStarryCd, nowMs, fightRemainingMs);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            // 停机阶段优先补下一次能兑现的画，不消耗当前画布。
            if (!canPaint)
                return ResolverResult.NoDecision;
            if (!frame.BurstDisabled && landscapeMissing && starryLeft == 0
                && fightRemainingMs >= 14_000 && rawStarryCd + MotifRecastMs <= fightRemainingMs
                && CanUse(StarrySkyMotif))
                return Paint(StarrySkyMotif);
            if (creatureMotif is { } downtimeMotif && fightRemainingMs >= 5_000 && CanUse(downtimeMotif))
                return Paint(downtimeMotif);
            return weaponMissing && hammerLeft == 0 && fightRemainingMs >= 8_000 && CanUse(HammerMotif)
                ? Paint(HammerMotif) : ResolverResult.NoDecision;
        }

        var waitForAllyStarry = !frame.BurstDisabled && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, Starry, starryCd);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var prepareLandscape = !frame.BurstDisabled && landscapeMissing && starryLeft == 0
            && !fightEnding && fightRemainingMs >= 14_000 && rawStarryCd + MotifRecastMs <= fightRemainingMs
            && starryCd <= WeaponReserveMs && CanUse(StarrySkyMotif);
        var hits = CircleHits(frame, target, circleHits);
        var aoe = hits >= 3;
        var cleave2 = hits >= 2;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, PictomancerSettings.DungeonSaveBurst, true);
        var pack = MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var subtracting = HasStatus(frame, Subtractive);
        var filler = Color(frame, level, aoe, subtracting);
        var rainbow = Remaining(frame, RainbowReady) > 0 && CanUse(Rainbow, native);
        var prism = Remaining(frame, PrismReady) > 0 && CanUse(Prism, native);
        var inverted = HasStatus(frame, Monochrome);
        var comet = gauge.Paint > 0 && inverted && CanUse(Comet, native);
        var holy = gauge.Paint > 0 && !inverted && CanUse(Holy, native);
        var hammer = HammerSpell(frame, level, hammerLeft, native, forecast);
        var readyFiller = CanUse(filler, native) && (!FrameQuery.CannotHardcast(frame) || swift);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inHighBuff = raidBuffLeft > 0;

        if (Remaining(frame, PrismReady) is > 0 and <= UrgentProcMs && prism)
            return Hit(Prism);
        if (Remaining(frame, RainbowReady) is > 0 and <= UrgentProcMs && rainbow)
            return Hit(Rainbow);

        if (starryLeft > 0)
        {
            // 幻景耗尽后立即打瞬发彩虹和重锤，让短复唱占据团辅的后半段。
            if (rainbow)
                return Hit(Rainbow);
            var accelerated = HasStatus(frame, Inspiration) && HasStatus(frame, Hyperphantasia);
            if (hammer is { } burstHammer)
            {
                // 星空内通常先消耗加速层。若再打一发加速魔法就会掉锤，先保住剩余锤击。
                var followUps = level < HammerComboLevel || burstHammer == Polish ? 0 : burstHammer == Brush ? 1 : 2;
                var delayMs = NormalRecastMs * HyperphantasiaSpeed + followUps * NormalRecastMs;
                if (!accelerated || hammerLeft <= delayMs)
                    return Hit(burstHammer);
            }
            var finishingSubtractive = filler == Magenta || filler == AreaMagenta;
            if (prism && (Remaining(frame, PrismReady) <= SubtractiveRecastMs || !subtracting))
                return Hit(Prism);
            if (aoe && accelerated && holy && (!subtracting || gauge.Paint >= 2))
                return Hit(Holy);
            if (comet && (!subtracting || finishingSubtractive && gauge.Paint == PaintCap || !readyFiller))
                return Hit(Comet);
            if (subtracting && readyFiller)
                return Hit(filler);
            if (prism)
                return Hit(Prism);
            if (accelerated)
            {
                if (holy)
                    return Hit(Holy);
                if (readyFiller)
                    return Hit(filler);
            }
            if (hammer is { } instantHammer)
                return Hit(instantHammer);
            if (holy)
                return Hit(Holy);
            return readyFiller ? Hit(filler) : ResolverResult.NoDecision;
        }

        if (prism)
            return Hit(Prism);
        if (rainbow)
            return Hit(Rainbow);

        var reservePalette = !frame.BurstDisabled && !fightEnding && starryCd <= PaletteReserveMs;
        var reserveWeapon = !frame.BurstDisabled && !fightEnding && starryCd <= WeaponReserveMs;
        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var hammerUrgent = hammerLeft <= (level >= HammerComboLevel ? 3 : 1) * NormalRecastMs + 600;
        var raidBuffEnding = raidBuffLeft is > 0 and <= 2_800;
        var paletteCapping = !subtracting && inverted && gauge.Palette >= PaletteCap - PaletteGain;

        if (comet && (waitForAllyStarry || fightEnding || raidBuffEnding || paletteCapping
            || (cannotHardcast || !reservePalette || inHighBuff || gauge.Paint == PaintCap)
            && (!subtracting || cannotHardcast || gauge.Paint == PaintCap || gauge.Palette >= PaletteCost)))
            return Hit(Comet);
        var fillerHammer = level >= HammerComboLevel && starryCd > 30_000 && WillCap(frame, HammerMuse, starryCd);
        if (canPaint && !frame.AoeDisabled && !fightEnding && !holdDungeonBurst && !cannotHardcast && !hammerUrgent && creatureMotif is { } capCreature
            && fightRemainingMs >= 5_000 && CanUse(capCreature)
            && WillCap(frame, NextCreatureMuse(gauge, level), 11_000))
            return Paint(capCreature);

        if (hammer is { } urgentHammer && (waitForAllyStarry || fightEnding || cannotHardcast || hammerUrgent || aoe
            || fillerHammer || inHighBuff && !reserveWeapon))
            return Hit(urgentHammer);

        if (canPaint && !fightEnding && !holdDungeonBurst)
        {
            if (!waitForAllyStarry && prepareLandscape && (starryCd <= 2 * MotifRecastMs || !subtracting))
                return Paint(StarrySkyMotif);
            if (!frame.AoeDisabled && creatureMotif is { } creature && fightRemainingMs >= 5_000 && CanUse(creature)
                && ShouldPaintCreature(frame, gauge, level, rawStarryCd, starryCd, aoe, subtracting))
                return Paint(creature);
            if (!frame.AoeDisabled && weaponMissing && hammerLeft == 0 && fightRemainingMs >= 8_000 && CanUse(HammerMotif)
                && (reserveWeapon || waitForAllyStarry || aoe || fillerHammer
                    || (cannotHardcast && swift) || level < HammerComboLevel && !subtracting))
                return Paint(HammerMotif);
            if (waitForAllyStarry && prepareLandscape && !subtracting)
                return Paint(StarrySkyMotif);
        }

        if (hammer is { } availableHammer && !subtracting && !reserveWeapon)
            return Hit(availableHammer);

        var fillerCastMs = FrameQuery.Action(frame, filler.Key)?.CastTimeMs ?? 0;
        var fightEndClip = fightRemainingMs < long.MaxValue && fillerCastMs > 0 && fillerCastMs >= fightRemainingMs - 200;

        var paintWouldOvercap = gauge.Paint == PaintCap && (filler == Blue || filler == AreaBlue
            || filler == Magenta || filler == AreaMagenta);
        if (holy && (paintWouldOvercap || (cannotHardcast && !swift) || aoe && (gauge.Paint >= 2 || !subtracting)
            || cleave2 && !subtracting && (gauge.Paint >= 2 || gauge.Palette < PaletteCost)
            || fightEndClip || fightRemainingMs <= 3_500))
            return Hit(Holy);
        return readyFiller ? Hit(filler) : ResolverResult.NoDecision;
    }

    private static ResolverResult PickPrecombatGcd(
        ICombatFrame frame, byte level, PictomancerGauge gauge, ICallbackContext? context)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return ResolverResult.NoDecision;

        var pull = TryAttackTarget(frame, null, out var target, out var native)
            ? OpeningAttack(frame, level, gauge, target, native)
            : ResolverResult.NoDecision;
        // 队友已开怪时，能打到就先参战，空画布随后由战斗循环处理。
        if (target.InCombat == true && pull.Outcome == ResolverOutcome.Execute)
            return pull;

        // 先对自身补画，准备完成后仍返回攻击意图，由宿主决定是否允许主动开怪。
        var paint = PrepareCanvases(frame, level, gauge, context);
        return paint.Outcome == ResolverOutcome.Execute ? paint : pull;
    }

    private static ResolverResult PrepareCanvases(
        ICombatFrame frame, byte level, PictomancerGauge gauge, ICallbackContext? context)
    {
        if (frame.Encounter.DutyState == DutyState.Complete
            || frame.Encounter.IsBetweenAreas == true
            || !SettingQuery.ReadBoolOrDefault(context, PictomancerSettings.AutoPaint, true)
            || (FrameQuery.CannotHardcast(frame) && Remaining(frame, Swift) == 0))
            return ResolverResult.NoDecision;

        if (CreatureMotif(gauge, level) is { } creature && Ready(frame, creature))
            return Paint(creature);
        if ((gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) == 0 && Ready(frame, HammerMotif))
            return Paint(HammerMotif);
        if (!frame.BurstDisabled && (gauge.CanvasFlags & PictomancerCanvasFlags.Landscape) == 0 && Ready(frame, StarrySkyMotif))
            return Paint(StarrySkyMotif);
        return ResolverResult.NoDecision;
    }

    private static ResolverResult OpeningAttack(
        ICombatFrame frame, byte level, PictomancerGauge gauge, in EntitySnapshot target, ulong? native)
    {
        var targetId = target.ObjectId;
        var withinAttackRange = FrameQuery.HitboxDistanceYalms(frame.Player, target) is <= AttackRange;
        bool CanHit(ActionCatalogEntry action) => Ready(frame, action, native)
            && TargetQuery.CanReach(frame, action.Key, targetId, withinAttackRange);

        if (Remaining(frame, PrismReady) > 0 && CanHit(Prism))
            return Hit(Prism);

        if (HammerSpell(frame, level, Remaining(frame, Hammer), native, forecast: false) is { } hammer && CanHit(hammer))
            return Hit(hammer);

        var aoe = CircleHits(frame, target, null) >= 3;
        var color = Color(frame, level, aoe, subtracting: HasStatus(frame, Subtractive));
        if ((!FrameQuery.CannotHardcast(frame) || Remaining(frame, Swift) > 0) && CanHit(color))
            return Hit(color);

        var pigment = HasStatus(frame, Monochrome) ? Comet : Holy;
        if (gauge.Paint > 0 && CanHit(pigment))
            return Hit(pigment);
        if (Remaining(frame, RainbowReady) > 0 && CanHit(Rainbow))
            return Hit(Rainbow);
        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, ICallbackContext? context = null, MotionStateTracker? motion = null)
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
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, PictomancerSettings.DungeonSaveBurst, true);
        var pack = MeasurePack(frame, in target);
        var isDungeonTrash = pack.IsDungeonTrash && saveBurst;
        var holdDungeonBurst = isDungeonTrash && !pack.HasHealthyPack();

        var starryLeft = Remaining(frame, Starry);
        var rawStarryCd = StarryCooldown(frame);
        var starryCd = EffectiveStarryCooldown(rawStarryCd, nowMs, fightRemainingMs);
        var starryReady = !frame.BurstDisabled && Ready(frame, StarryMuse);
        var waitForAllyStarry = !frame.BurstDisabled
            && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, Starry, starryReady ? 0 : rawStarryCd);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inHighBuff = raidBuffLeft > 0;
        // 避让期间照常打能独立使用的爆发动作，自身星空状态仍单独判定。
        var spendBurst = starryLeft > 0 || waitForAllyStarry || fightEnding;
        var opening = IsOpening(frame);
        var moon = CreatureMuse(gauge.CanvasFlags);
        var portrait = (gauge.CreatureFlags & PictomancerCreatureFlags.MadeenPortrait) != 0 ? Madeen : Moogle;
        var hasPortrait = (gauge.CreatureFlags & Portrait) != 0;
        var canPortrait = hasPortrait && Ready(frame, portrait, native);
        var canMuse = moon is { } muse && Ready(frame, muse, native);
        var creatureCharges = moon is { } preparedInfo ? FrameQuery.Action(frame, preparedInfo.Key) : null;
        var dungeonCreatureReady = !isDungeonTrash
            || starryLeft > 0
            || (creatureCharges?.MaximumCharges ?? 1) < 2
            || (moon is { } preparedForCap && WillCap(frame, preparedForCap, 12_000));
        var spendMuse = canMuse && !holdDungeonBurst && dungeonCreatureReady && moon is { } prepared
            && (spendBurst || opening && prepared == PomMuse || frame.BurstDisabled
                || starryCd > CreatureReserveMs || WillCap(frame, prepared, starryCd + MotifRecastMs)
                || (downtimeImminent && WillCap(frame, prepared, 18_000))
                || (inHighBuff && starryCd > 8_000));
        var overwrites = hasPortrait && (moon == WingMuse || moon == MawMuse);
        var openingNeedsWing = !frame.AoeDisabled && opening && level >= RainbowLevel && rawStarryCd == 0
            && (moon == PomMuse || CreatureMotif(gauge, level) == WingMotif);

        var stationaryForStarry = !pack.IsDungeonTrash || IsSettledForStarry(frame, motion);
        if (starryReady && frame.Player.IsMoving != true && stationaryForStarry && !holdDungeonBurst
            && !waitForAllyStarry && !openingNeedsWing && !timelineBurstHold && !downtimeBurstHold
            && fightRemainingMs > 8_000
            && (frame.ExecutionWindow.SecondHalfOpen || frame.ExecutionWindow.CanSubmitIdleOgcd))
            return Ability(StarryMuse, allowIdle: true);

        // 满层或即将溢出生物构想时优先消耗，避免停机恢复期后持续卡层数。
        if (canMuse && !holdDungeonBurst && !overwrites && moon is { } cappingCreature && WillCap(frame, cappingCreature, 4_500))
            return Strike(cappingCreature);

        var freePalette = HasStatus(frame, FreePalette);
        var subtracting = HasStatus(frame, Subtractive);
        var inverted = HasStatus(frame, Monochrome);
        var spendBeforeStarry = starryCd is > 0 and <= 3500
            && !timelineBurstHold && !downtimeBurstHold
            && (level < CometLevel || gauge.Paint > 0);
        var imminent = !frame.BurstDisabled && starryCd <= PaletteReserveMs;
        if (!subtracting && (!inverted || frame.AoeDisabled) && (freePalette || gauge.Palette >= PaletteCost)
            && (!imminent || freePalette || spendBeforeStarry || gauge.Palette == PaletteCap || spendBurst)
            && (!fightEnding || fightRemainingMs >= 5_000 || gauge.Paint > 0)
            && Ready(frame, Palette))
            return Ability(Palette);

        var portraitReserve = portrait == Madeen ? MadeenReserveMs : PortraitReserveMs;
        if (canPortrait && !holdDungeonBurst && (overwrites && spendMuse || spendBurst || frame.BurstDisabled
            || starryCd > portraitReserve || (inHighBuff && starryCd > 8_000)))
            return Strike(portrait);

        if (spendMuse && !overwrites && moon is { } creature)
            return Strike(creature);

        var aoe = CircleHits(frame, target, circleHits) >= 3;
        if (!frame.AoeDisabled && !holdDungeonBurst
            && (gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) != 0 && Remaining(frame, Hammer) == 0
            && (!downtimeImminent || frame.Player.IsMoving == true || fightEnding)
            && (spendBurst || !frame.BurstDisabled && starryCd <= 3500 || aoe
                || (level >= HammerComboLevel && starryCd > 30_000 && WillCap(frame, HammerMuse, starryCd))
                || frame.Player.IsMoving == true || frame.BurstDisabled || level < HammerComboLevel)
            && Ready(frame, HammerMuse))
            return Ability(HammerMuse, allowIdle: frame.Player.IsMoving == true);

        var movingWithoutInstant = frame.Player.IsMoving == true && (frame.AoeDisabled || gauge.Paint == 0
            && Remaining(frame, Hammer) == 0 && Remaining(frame, RainbowReady) == 0 && Remaining(frame, PrismReady) == 0);
        return !holdDungeonBurst && movingWithoutInstant && Remaining(frame, Swift) == 0 && Ready(frame, Swiftcast)
            ? Ability(Swiftcast, allowIdle: true) : ResolverResult.NoDecision;
    }

    private static bool IsSettledForStarry(ICombatFrame frame, MotionStateTracker? motion) =>
        motion is not null
            ? motion.IsSettled(frame, TrashStarrySettledMs)
            : frame.Player.IsMoving != true;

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

    private long EffectiveStarryCooldown(long rawStarryCd, long nowMs, long fightRemainingMs)
    {
        if (!IsTimelineBurstHeld(nowMs, fightRemainingMs))
            return rawStarryCd;
        return Math.Max(rawStarryCd, _timeline.NextAllowedBurstInMs(nowMs));
    }

    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        SettingQuery.ReadBoolOrDefault(context, key, fallback);

    internal static bool HasAttackTarget(ICombatFrame frame) =>
        TryAttackTarget(frame, null, out _, out _);

    internal static bool TryState(ICombatFrame frame, out byte level, out PictomancerGauge gauge)
    {
        gauge = frame.JobGauge?.Pictomancer ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Pictomancer is not null;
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

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
        {
            if (!TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange)
                || !TargetQuery.IsReachableOrUnknown(frame, Red.Key, target.ObjectId))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.CanReach(frame, Red.Key, target, AttackRange);
    }

    private static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    internal static ActionCatalogEntry? CreatureMotif(PictomancerGauge gauge, byte level)
    {
        if ((gauge.CanvasFlags & CreatureCanvas) != 0)
            return null;
        return NextCreature(gauge.CreatureFlags, level) switch
        {
            PictomancerCanvasFlags.Wing => WingMotif,
            PictomancerCanvasFlags.Claw => ClawMotif,
            PictomancerCanvasFlags.Maw => MawMotif,
            _ => PomMotif
        };
    }

    private static ActionCatalogEntry? CreatureMuse(PictomancerCanvasFlags canvas) => (canvas & CreatureCanvas) switch
    {
        PictomancerCanvasFlags.Pom => PomMuse,
        PictomancerCanvasFlags.Wing => WingMuse,
        PictomancerCanvasFlags.Claw => ClawMuse,
        PictomancerCanvasFlags.Maw => MawMuse,
        _ => null
    };

    private static ActionCatalogEntry NextCreatureMuse(PictomancerGauge gauge, byte level) =>
        NextCreature(gauge.CreatureFlags, level) switch
        {
            PictomancerCanvasFlags.Wing => WingMuse,
            PictomancerCanvasFlags.Claw => ClawMuse,
            PictomancerCanvasFlags.Maw => MawMuse,
            _ => PomMuse
        };

    private static bool ShouldPaintCreature(ICombatFrame frame, PictomancerGauge gauge, byte level,
        long rawStarryCd, long starryCd, bool aoe, bool subtracting)
    {
        if (IsOpening(frame) && !frame.BurstDisabled && rawStarryCd == 0
            && CreatureMotif(gauge, level) == WingMotif)
            return true;
        var moon = NextCreatureMuse(gauge, level);
        var charges = FrameQuery.Action(frame, moon.Key);
        return WillCap(frame, moon, MotifRecastMs + SubtractiveRecastMs + NormalRecastMs)
            || !frame.BurstDisabled && starryCd <= CreatureReserveMs && charges?.CurrentCharges > 0
            || !subtracting && charges?.CurrentCharges >= (aoe ? 1 : 2);
    }

    private static bool WillCap(ICombatFrame frame, ActionCatalogEntry muse, long withinMs) =>
        FrameQuery.Action(frame, muse.Key) is { CurrentCharges: { } current, MaximumCharges: { } maximum, NextChargeRemainingMs: var nextMs }
        && (current >= maximum || current == maximum - 1 && nextMs <= withinMs);

    private static ActionCatalogEntry Color(ICombatFrame frame, byte level, bool aoe, bool subtracting)
    {
        var next = Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0);
        if (level < 15)
            return level >= 5 && Remaining(frame, Hue) > next ? Green : Red;
        return (subtracting, aoe, Remaining(frame, HueTwo) > next, Remaining(frame, Hue) > next) switch
        {
            (false, false, true, _) => Blue,
            (false, false, _, true) => Green,
            (false, false, _, _) => Red,
            (false, true, true, _) => level >= AreaBlueLevel ? AreaBlue : Blue,
            (false, true, _, true) => level >= AreaGreenLevel ? AreaGreen : Green,
            (false, true, _, _) => level >= AreaRedLevel ? AreaRed : Red,
            (true, false, true, _) => Magenta,
            (true, false, _, true) => Yellow,
            (true, false, _, _) => Cyan,
            (true, true, true, _) => AreaMagenta,
            (true, true, _, true) => AreaYellow,
            _ => AreaCyan
        };
    }

    private static ActionCatalogEntry? HammerSpell(ICombatFrame frame, byte level, long remaining, ulong? native, bool forecast)
    {
        if (remaining <= 0)
            return null;
        if (level >= HammerComboLevel)
        {
            if (forecast && FrameQuery.Status(frame, frame.Player.ObjectId, Hammer)?.Stacks is >= 1 and <= 3 and { } stacks)
            {
                var next = stacks switch { 1 => Polish, 2 => Brush, _ => Stamp };
                return Ready(frame, next, native, forecast: true) ? next : null;
            }
            if (Ready(frame, Polish, native))
                return Polish;
            if (Ready(frame, Brush, native))
                return Brush;
        }
        return Ready(frame, Stamp, native, forecast) ? Stamp : null;
    }

    private static bool IsOpening(ICombatFrame frame) => frame.Encounter.CombatElapsedMs is >= 0 and < OpeningWindowMs;
    private static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    // 国服减色混合与色调反转是无倒计时的状态，存在时剩余时间可以为 0。
    private static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private static long StarryCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, StarryMuse.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms : StarryRecastMs;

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

    private static ResolverResult Paint(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    private static ResolverResult Ability(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });
    private static ResolverResult Strike(ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
