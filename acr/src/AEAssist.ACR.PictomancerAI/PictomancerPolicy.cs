using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Pictomancer.PictomancerActions;
using static AEAssist4.JobPack.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>按画布、即时状态与下次星空复唱选择单体、群体与移动动作。</summary>
internal static class PictomancerPolicy
{
    private const long CreatureReserveMs = 28_000;
    private const long PortraitReserveMs = 48_000;
    private const long MadeenReserveMs = 72_000;
    private const long WeaponReserveMs = 16_000;
    private const long PaletteReserveMs = 12_000;
    private const long OpeningWindowMs = 12_000;

    public static ResolverResult Gcd(ICombatFrame frame) =>
        TrySuggested(frame, ActionKind.Gcd, out var result) ? result : PickGcd(frame);

    public static ResolverResult Ogcd(ICombatFrame frame) =>
        TrySuggested(frame, ActionKind.Ogcd, out var result) ? result : PickOgcd(frame);

    private static bool TrySuggested(ICombatFrame frame, ActionKind kind, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !PictomancerTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd ? PickGcd(frame, candidate) : PickOgcd(frame, candidate);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal static ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        bool CanUse(ActionCatalogEntry action, ulong? native = null) => Ready(frame, action, native, forecast);
        var creatureMotif = frame.AoeDisabled ? null : CreatureMotif(gauge, level);
        var weaponMissing = !frame.AoeDisabled && (gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) == 0;
        var landscapeMissing = (gauge.CanvasFlags & PictomancerCanvasFlags.Landscape) == 0;
        var starryLeft = Remaining(frame, Starry);
        var hammerLeft = Remaining(frame, Hammer);
        var swift = Remaining(frame, Swift) > 0;
        var canPaint = frame.Player.IsMoving != true || swift || frame.Encounter.InCombat != true;
        var starryCd = StarryCooldown(frame);
        if (frame.Encounter.InCombat != true)
        {
            if (creatureMotif is { } prePaint && CanUse(prePaint))
                return Paint(prePaint);
            if (weaponMissing && CanUse(HammerMotif))
                return Paint(HammerMotif);
            return !frame.BurstDisabled && landscapeMissing && CanUse(StarrySkyMotif)
                ? Paint(StarrySkyMotif) : ResolverResult.NoDecision;
        }

        var prepareLandscape = !frame.BurstDisabled && landscapeMissing && starryLeft == 0
            && starryCd <= WeaponReserveMs && CanUse(StarrySkyMotif);
        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            // 停机阶段优先补下一次能兑现的画，不消耗当前画布。
            if (!canPaint)
                return ResolverResult.NoDecision;
            if (!frame.BurstDisabled && landscapeMissing && starryLeft == 0 && CanUse(StarrySkyMotif))
                return Paint(StarrySkyMotif);
            if (creatureMotif is { } downtimeMotif && CanUse(downtimeMotif))
                return Paint(downtimeMotif);
            return weaponMissing && hammerLeft == 0 && CanUse(HammerMotif)
                ? Paint(HammerMotif) : ResolverResult.NoDecision;
        }

        var aoe = IsPack(frame, target, circleHits);
        var subtracting = HasStatus(frame, Subtractive);
        var filler = Color(frame, level, aoe, subtracting);
        var rainbow = Remaining(frame, RainbowReady) > 0 && CanUse(Rainbow, native);
        var prism = Remaining(frame, PrismReady) > 0 && CanUse(Prism, native);
        var inverted = HasStatus(frame, Monochrome);
        var comet = gauge.Paint > 0 && inverted && CanUse(Comet, native);
        var holy = gauge.Paint > 0 && !inverted && CanUse(Holy, native);
        var hammer = HammerSpell(frame, level, hammerLeft, native, forecast);
        var readyFiller = CanUse(filler, native) && (frame.Player.IsMoving != true || swift);

        if (starryLeft > 0)
        {
            // 幻景耗尽后立即打瞬发彩虹和重锤，让短复唱占据团辅的后半段。
            if (rainbow)
                return Hit(Rainbow);
            var accelerated = HasStatus(frame, Inspiration) && HasStatus(frame, Hyperphantasia);
            if (!accelerated && hammer is { } burstHammer)
                return Hit(burstHammer);
            var finishingSubtractive = filler == Magenta || filler == AreaMagenta;
            if (prism && (Remaining(frame, PrismReady) <= SubtractiveRecastMs || !subtracting))
                return Hit(Prism);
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

        var reservePalette = !frame.BurstDisabled && starryCd <= PaletteReserveMs;
        var reserveWeapon = !frame.BurstDisabled && starryCd <= WeaponReserveMs;
        var moving = frame.Player.IsMoving == true;
        var hammerUrgent = hammerLeft <= (level >= HammerComboLevel ? 3 : 1) * NormalRecastMs + 600;

        if (comet && (moving || !reservePalette || gauge.Paint == PaintCap)
            && (!subtracting || moving || gauge.Paint == PaintCap || gauge.Palette >= PaletteCost))
            return Hit(Comet);
        if (hammer is { } urgentHammer && (moving || hammerUrgent || aoe))
            return Hit(urgentHammer);

        if (canPaint)
        {
            if (prepareLandscape && (starryCd <= 2 * MotifRecastMs || !subtracting))
                return Paint(StarrySkyMotif);
            if (creatureMotif is { } creature && CanUse(creature)
                && ShouldPaintCreature(frame, gauge, level, starryCd, aoe, subtracting))
                return Paint(creature);
            if (weaponMissing && hammerLeft == 0 && CanUse(HammerMotif)
                && (reserveWeapon || aoe || moving && swift || level < HammerComboLevel && !subtracting))
                return Paint(HammerMotif);
        }

        if (hammer is { } availableHammer && !subtracting && !reserveWeapon)
            return Hit(availableHammer);
        var paintWouldOvercap = gauge.Paint == PaintCap && (filler == Blue || filler == AreaBlue
            || filler == Magenta || filler == AreaMagenta);
        if (holy && (paintWouldOvercap || moving && !swift || aoe && gauge.Paint >= 2))
            return Hit(Holy);
        return readyFiller ? Hit(filler) : ResolverResult.NoDecision;
    }

    internal static ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null, int? circleHits = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        var starryLeft = Remaining(frame, Starry);
        var starryCd = StarryCooldown(frame);
        var opening = IsOpening(frame);
        var moon = CreatureMuse(gauge.CanvasFlags);
        var portrait = (gauge.CreatureFlags & PictomancerCreatureFlags.MadeenPortrait) != 0 ? Madeen : Moogle;
        var hasPortrait = (gauge.CreatureFlags & Portrait) != 0;
        var canPortrait = hasPortrait && Ready(frame, portrait, native);
        var canMuse = moon is { } muse && Ready(frame, muse, native);
        var spendMuse = canMuse && moon is { } prepared
            && (starryLeft > 0 || opening && prepared == PomMuse || frame.BurstDisabled
                || starryCd > CreatureReserveMs || WillCap(frame, prepared, starryCd + MotifRecastMs));
        var overwrites = hasPortrait && (moon == WingMuse || moon == MawMuse);
        var openingNeedsWing = !frame.AoeDisabled && opening && level >= RainbowLevel && starryCd == 0
            && (moon == PomMuse || CreatureMotif(gauge, level) == WingMotif);

        if (!frame.BurstDisabled && Ready(frame, StarryMuse) && !openingNeedsWing
            && (frame.ExecutionWindow.SecondHalfOpen || frame.ExecutionWindow.CanSubmitIdleOgcd))
            return Ability(StarryMuse, allowIdle: true);

        var freePalette = HasStatus(frame, FreePalette);
        var subtracting = HasStatus(frame, Subtractive);
        var inverted = HasStatus(frame, Monochrome);
        var spendBeforeStarry = starryCd is > 0 and <= 3500
            && (level < CometLevel || gauge.Paint > 0);
        var imminent = !frame.BurstDisabled && starryCd <= PaletteReserveMs;
        if (!subtracting && (!inverted || frame.AoeDisabled) && (freePalette || gauge.Palette >= PaletteCost)
            && (!imminent || freePalette || spendBeforeStarry || gauge.Palette == PaletteCap || starryLeft > 0)
            && Ready(frame, Palette))
            return Ability(Palette);

        var portraitReserve = portrait == Madeen ? MadeenReserveMs : PortraitReserveMs;
        if (canPortrait && (overwrites && spendMuse || starryLeft > 0 || frame.BurstDisabled || starryCd > portraitReserve))
            return Strike(portrait);

        if (spendMuse && !overwrites && moon is { } creature)
            return Strike(creature);

        var aoe = IsPack(frame, target, circleHits);
        if (!frame.AoeDisabled && (gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) != 0 && Remaining(frame, Hammer) == 0
            && (starryLeft > 0 || !frame.BurstDisabled && starryCd <= 3500 || aoe || frame.Player.IsMoving == true
                || frame.BurstDisabled || level < HammerComboLevel) && Ready(frame, HammerMuse))
            return Ability(HammerMuse, allowIdle: frame.Player.IsMoving == true);

        if (frame.Player.CurrentMp is < 7000 && Remaining(frame, LucidStatus) == 0 && Ready(frame, Lucid))
            return Ability(Lucid);

        var movingWithoutInstant = frame.Player.IsMoving == true && (frame.AoeDisabled || gauge.Paint == 0
            && Remaining(frame, Hammer) == 0 && Remaining(frame, RainbowReady) == 0 && Remaining(frame, PrismReady) == 0);
        return movingWithoutInstant && Remaining(frame, Swift) == 0 && Ready(frame, Swiftcast)
            ? Ability(Swiftcast, allowIdle: true) : ResolverResult.NoDecision;
    }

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
            return TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static bool IsPack(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        !frame.AoeDisabled && (circleHits ?? TargetQuery.CountAdmittedInCircle(frame, target.PositionYalms, SplashRadius)) >= 3;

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

    private static bool ShouldPaintCreature(ICombatFrame frame, PictomancerGauge gauge, byte level,
        long starryCd, bool aoe, bool subtracting)
    {
        if (IsOpening(frame) && !frame.BurstDisabled && starryCd == 0
            && CreatureMotif(gauge, level) == WingMotif)
            return true;
        var moon = NextCreature(gauge.CreatureFlags, level) switch
        {
            PictomancerCanvasFlags.Wing => WingMuse,
            PictomancerCanvasFlags.Claw => ClawMuse,
            PictomancerCanvasFlags.Maw => MawMuse,
            _ => PomMuse
        };
        var charges = FrameQuery.Action(frame, moon.Key);
        return WillCap(frame, moon, MotifRecastMs + SubtractiveRecastMs)
            || !frame.BurstDisabled && starryCd <= CreatureReserveMs && charges?.CurrentCharges > 0
            || !subtracting && charges?.CurrentCharges >= (aoe ? 1 : 2);
    }

    private static bool WillCap(ICombatFrame frame, ActionCatalogEntry muse, long withinMs) =>
        FrameQuery.Action(frame, muse.Key) is { CurrentCharges: { } current, MaximumCharges: { } maximum }
        && (current >= maximum || current == maximum - 1
            && FrameQuery.Action(frame, muse.Key)?.NextChargeRemainingMs <= withinMs);

    private static ActionCatalogEntry Color(ICombatFrame frame, byte level, bool aoe, bool subtracting)
    {
        var next = Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0);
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

    private static ResolverResult Paint(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    private static ResolverResult Ability(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });
    private static ResolverResult Strike(ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
